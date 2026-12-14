using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Local steering & 16-Ray Context Map dynamic obstacle navigation (Layer 2B).
    /// Runs AFTER PathDirectionEcsSystem (on fresh PathGuidance.DesiredPathDir of the current frame)
    /// and BEFORE WolfLocomotionEcsSystem.
    /// - Fast broadphase skips 95%+ of wolves that are not near any moving block or turnstile (0 raycasts).
    /// - Near moving orange blocks or rotating blue turnstiles, casts a 16-direction local Context Map
    ///   (every 22.5 deg) using exact 2D Segment-vs-OBB tests (current + predicted future pose) + NavMesh.Raycast.
    /// - Automatically spots open gaps around turnstile blade tips and clear flanks around moving blocks,
    ///   waits cleanly if a passage is momentarily sealed, and darts through the instant a window opens!
    /// - Layer 3: Crowd separation / overtaking via SpatialHashGrid will be added on top of this clean base.
    /// Zero GC allocations.
    /// </summary>
    public sealed class CrowdSteeringEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float UnlimitedSpeedCap = 999f;
        private const float MinDirSqrMagnitude = 0.04f;

        // 24-direction Context Map (every 15 deg around baseDir) for precise doorway threading
        private const int RayCount = 24;
        private static readonly float[] RayCos;
        private static readonly float[] RaySin;

        // Broadphase & probe lengths
        private const float BlockBroadphaseDistSqr = 225f; // 15 m
        private const float TurnstileBroadphaseMargin = 7.5f;
        private const float MinProbeDist = 4.6f;
        private const float MaxProbeDist = 9.0f;
        private const float ProbeSpeedScale = 0.95f;
        private const float MinEffectiveSpeed = 2.6f;

        // Prediction horizons & body clearance
        private const float BlockPredictSeconds = 0.45f;
        private const float TurnstilePredictSeconds = 0.35f;
        private const float BlockPaddingMeters = 0.85f;
        private const float BladePaddingMeters = 0.72f;
        private const float HubPaddingMeters = 0.95f;
        private const float HubBaseRadiusMeters = 0.75f;

        // Context Map scoring, center-of-gap preference & hysteresis
        private const float OpenWindowClearThreshold = 0.90f;
        private const float MinUsableClearThreshold = 0.32f;
        private const float OpenWindowBaseScore = 10.0f;
        private const float CenterOfGapBonusWeight = 1.8f;
        private const float InterestWeightOpen = 3.2f;
        private const float InterestWeightPartial = 1.4f;
        private const float ContinuityBonusWeight = 0.35f;
        private const float BehindBlockBonusWeight = 0.55f;

        // Smoothness & speed control when waiting for a sealed blade
        private const float SteerSmoothDegPerSec = 360f;
        private const float WaitStopClearDist = 2.0f;
        private const float WaitMinCrawlSpeed = 0.15f;
        private const float PartialWindowMaxSpeed = 3.4f;

        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly DynamicObstacleRegistry _obstacleRegistry;

        // Per-frame scratch arrays (zero GC)
        private readonly List<MovingObstacle> _nearBlocks = new List<MovingObstacle>(8);
        private readonly List<RotatingTurnstile> _nearTurnstiles = new List<RotatingTurnstile>(4);
        private readonly float[] _rayClearance = new float[RayCount];

        static CrowdSteeringEcsSystem()
        {
            RayCos = new float[RayCount];
            RaySin = new float[RayCount];
            // Sequential clockwise ring (0, 15, 30, ..., 345 deg) so neighbors are (r - 1) and (r + 1) mod RayCount!
            float stepRad = (360f / RayCount) * Mathf.Deg2Rad;
            for (int r = 0; r < RayCount; r++)
            {
                float rad = r * stepRad;
                RayCos[r] = Mathf.Cos(rad);
                RaySin[r] = Mathf.Sin(rad);
            }
        }

        public CrowdSteeringEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService,
            DynamicObstacleRegistry obstacleRegistry)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
        }

        public void Run()
        {
            float rawDt = Time.deltaTime;
            float dt = rawDt > 0.0001f ? Mathf.Min(rawDt, MaxSimDeltaTime) : 0.016f;
            float maxSteerRotateRad = SteerSmoothDegPerSec * Mathf.Deg2Rad * dt;

            IReadOnlyList<MovingObstacle> allBlocks = _obstacleRegistry.MovingObstacles;
            IReadOnlyList<RotatingTurnstile> allTurnstiles = _obstacleRegistry.Turnstiles;
            float patrolWalkSpeed = Mathf.Max(1.0f, _balanceService.Wolf.PatrolWalkSpeed);

            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref Velocity vel = ref _aspect.Velocity.Get(entity);
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
                ref SteeringState state = ref _aspect.SteeringState.Get(entity);
                ref SteeringOutput output = ref _aspect.SteeringOutput.Get(entity);

                bool isMoving = _aspect.MovingTag.Has(entity);
                if (!isMoving)
                {
                    state.ContextChosenDir = heading.Forward;
                    state.ForwardCongestion = 0f;
                    state.CorridorSteerScale = 1f;

                    output.VelocityOffset = Vector3.zero;
                    output.ContextSteerDir = heading.Forward;
                    output.HardDepenetration = Vector3.zero;
                    output.SpeedCapMultiplier = 1f;
                    output.TrafficSpeedCap = UnlimitedSpeedCap;
                    output.HasDynamicObstacleThreat = false;
                    output.IsOvertakingClearFlank = false;
                    output.HasForwardContact = false;
                    output.ForwardContactSpeedCap = UnlimitedSpeedCap;
                    continue;
                }

                Vector3 wolfPos = pos.Value;
                Vector3 baseDir = guidance.DesiredPathDir.sqrMagnitude > MinDirSqrMagnitude
                    ? guidance.DesiredPathDir
                    : heading.Forward;

                // 1. Fast broadphase: collect ONLY blocks/turnstiles within immediate interaction range
                CollectNearbyObstacles(wolfPos, allBlocks, allTurnstiles);

                Vector3 targetSteerDir = baseDir;
                float trafficSpeedCap = UnlimitedSpeedCap;
                bool hasDynamicThreat = false;

                if (_nearBlocks.Count > 0 || _nearTurnstiles.Count > 0)
                {
                    float effectiveSpeed = Mathf.Max(MinEffectiveSpeed, Mathf.Max(vel.ForwardSpeed, patrolWalkSpeed));
                    float probeDist = Mathf.Clamp(effectiveSpeed * ProbeSpeedScale, MinProbeDist, MaxProbeDist);

                    // 2. Quick check: if straight along baseDir has ZERO dynamic hits, don't deviate at all!
                    float forwardDynClearT = EvaluateDynamicClearance(wolfPos, baseDir, probeDist);
                    if (forwardDynClearT < 0.99f)
                    {
                        hasDynamicThreat = true;
                        Vector3 prevDir = state.ContextChosenDir.sqrMagnitude > MinDirSqrMagnitude
                            ? state.ContextChosenDir
                            : baseDir;

                        SolveContextMap16(
                            wolfPos,
                            baseDir,
                            prevDir,
                            probeDist,
                            forwardDynClearT,
                            out targetSteerDir,
                            out trafficSpeedCap);
                    }
                }

                // 3. Smooth transition when dodging or returning to baseDir; locked 1-to-1 when clear
                Vector3 finalSteerDir;
                if (!hasDynamicThreat && (state.ContextChosenDir.sqrMagnitude < MinDirSqrMagnitude
                    || Vector3.Dot(state.ContextChosenDir, targetSteerDir) > 0.996f))
                {
                    finalSteerDir = targetSteerDir;
                }
                else
                {
                    Vector3 prevDir = state.ContextChosenDir.sqrMagnitude > MinDirSqrMagnitude
                        ? state.ContextChosenDir
                        : baseDir;
                    finalSteerDir = Vector3.RotateTowards(prevDir, targetSteerDir, maxSteerRotateRad, 0f);
                    finalSteerDir.y = 0f;
                    finalSteerDir = finalSteerDir.sqrMagnitude > 0.0004f ? finalSteerDir.normalized : targetSteerDir;
                }

                state.ContextChosenDir = finalSteerDir;
                state.ForwardCongestion = 0f;
                state.CorridorSteerScale = 1f;

                output.VelocityOffset = Vector3.zero;
                output.ContextSteerDir = finalSteerDir;
                output.HardDepenetration = Vector3.zero;
                output.SpeedCapMultiplier = 1f;
                output.TrafficSpeedCap = trafficSpeedCap;
                output.HasDynamicObstacleThreat = hasDynamicThreat;
                output.IsOvertakingClearFlank = false;
                output.HasForwardContact = false;
                output.ForwardContactSpeedCap = UnlimitedSpeedCap;
            }
        }

        private void CollectNearbyObstacles(
            Vector3 wolfPos,
            IReadOnlyList<MovingObstacle> allBlocks,
            IReadOnlyList<RotatingTurnstile> allTurnstiles)
        {
            _nearBlocks.Clear();
            _nearTurnstiles.Clear();

            if (allBlocks != null)
            {
                for (int i = 0; i < allBlocks.Count; i++)
                {
                    MovingObstacle b = allBlocks[i];
                    if (b == null || !b.isActiveAndEnabled) continue;
                    Vector3 p = b.transform.position;
                    float dx = p.x - wolfPos.x;
                    float dz = p.z - wolfPos.z;
                    if (dx * dx + dz * dz <= BlockBroadphaseDistSqr)
                    {
                        _nearBlocks.Add(b);
                    }
                }
            }

            if (allTurnstiles != null)
            {
                for (int i = 0; i < allTurnstiles.Count; i++)
                {
                    RotatingTurnstile t = allTurnstiles[i];
                    if (t == null || !t.isActiveAndEnabled || t.RotorTransform == null) continue;
                    Vector3 p = t.RotorTransform.position;
                    float r = t.MaxBladeRadius + TurnstileBroadphaseMargin;
                    float dx = p.x - wolfPos.x;
                    float dz = p.z - wolfPos.z;
                    if (dx * dx + dz * dz <= r * r)
                    {
                        _nearTurnstiles.Add(t);
                    }
                }
            }
        }

        private void SolveContextMap16(
            Vector3 wolfPos,
            Vector3 baseDir,
            Vector3 prevDir,
            float probeDist,
            float forwardDynClearT,
            out Vector3 bestDir,
            out float speedCap)
        {
            Vector3 rightOfBase = new Vector3(baseDir.z, 0f, -baseDir.x);

            // Compute a gentle bias toward passing behind any nearby moving block
            Vector3 behindBlockBias = Vector3.zero;
            for (int i = 0; i < _nearBlocks.Count; i++)
            {
                Vector3 obsVel = _nearBlocks[i].CurrentVelocity;
                obsVel.y = 0f;
                if (obsVel.sqrMagnitude > 0.16f)
                {
                    behindBlockBias -= obsVel.normalized;
                }
            }

            if (behindBlockBias.sqrMagnitude > 0.01f)
            {
                behindBlockBias.Normalize();
            }

            // Pass 1: Measure exact clearance (dynamic OBBs + static NavMesh walls) on all 24 directions
            for (int r = 0; r < RayCount; r++)
            {
                Vector3 rayDir = baseDir * RayCos[r] + rightOfBase * RaySin[r];
                rayDir.y = 0f;

                float dynClearT = (r == 0) ? forwardDynClearT : EvaluateDynamicClearance(wolfPos, rayDir, probeDist);

                float staticClearT = 1f;
                if (dynClearT > MinUsableClearThreshold)
                {
                    if (NavMesh.Raycast(wolfPos, wolfPos + rayDir * probeDist, out NavMeshHit navHit, NavMesh.AllAreas))
                    {
                        staticClearT = Mathf.Clamp01(navHit.distance / probeDist);
                    }
                }

                _rayClearance[r] = Mathf.Min(dynClearT, staticClearT);
            }

            // Pass 2: Score every direction with a center-of-gap bonus from immediate neighbor rays (r-1, r+1)
            // so the wolf aims cleanly through the CENTER of open doorways instead of scraping wall corners!
            bestDir = baseDir;
            float bestScore = float.NegativeInfinity;
            float bestClearT = 0f;
            float bestInterest = -1f;

            for (int r = 0; r < RayCount; r++)
            {
                Vector3 rayDir = baseDir * RayCos[r] + rightOfBase * RaySin[r];
                rayDir.y = 0f;

                float clearT = _rayClearance[r];
                float leftClear = _rayClearance[(r + RayCount - 1) % RayCount];
                float rightClear = _rayClearance[(r + 1) % RayCount];
                float neighborMinClear = Mathf.Min(leftClear, rightClear);
                float centerOfGapBonus = neighborMinClear * CenterOfGapBonusWeight;

                float interest = RayCos[r]; // exact Dot(rayDir, baseDir)
                float continuity = Vector3.Dot(rayDir, prevDir) * ContinuityBonusWeight;
                float blockBias = behindBlockBias.sqrMagnitude > 0.01f
                    ? Vector3.Dot(rayDir, behindBlockBias) * BehindBlockBonusWeight
                    : 0f;

                float score;
                if (clearT >= OpenWindowClearThreshold)
                {
                    score = OpenWindowBaseScore + interest * InterestWeightOpen + centerOfGapBonus + continuity + blockBias;
                }
                else if (clearT >= MinUsableClearThreshold)
                {
                    score = clearT * 4.5f + interest * InterestWeightPartial + centerOfGapBonus * 0.5f + continuity + blockBias;
                }
                else
                {
                    score = -10.0f + clearT * 2.0f + interest * 0.5f;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestDir = rayDir;
                    bestClearT = clearT;
                    bestInterest = interest;
                }
            }

            // Speed control:
            // - Open window ahead -> move freely through the gap!
            // - Temporarily sealed passage (no clear forward/side window) -> brake cleanly & wait for blade to open!
            if (bestClearT >= OpenWindowClearThreshold && bestInterest > -0.25f)
            {
                speedCap = UnlimitedSpeedCap;
            }
            else if (bestClearT >= MinUsableClearThreshold)
            {
                float clearDist = bestClearT * probeDist;
                float t = Mathf.Clamp01((clearDist - 1.2f) / Mathf.Max(1.0f, probeDist - 1.2f));
                speedCap = Mathf.Lerp(1.2f, PartialWindowMaxSpeed, t);
            }
            else
            {
                float fwdDist = forwardDynClearT * probeDist;
                float t = Mathf.Clamp01(fwdDist / WaitStopClearDist);
                speedCap = Mathf.Lerp(WaitMinCrawlSpeed, 1.4f, t);
                bestDir = baseDir;
            }
        }

        /// <summary>
        /// Exact 2D Segment-vs-OBB clearance along ray [wolfPos -> wolfPos + rayDir * probeDist]
        /// against all nearby moving blocks and turnstile blades/hubs (current + predicted future pose).
        /// Returns 1.0 if completely clear, or hit fraction [0..1] of closest obstacle.
        /// </summary>
        private float EvaluateDynamicClearance(Vector3 wolfPos, Vector3 rayDir, float probeDist)
        {
            float minClearT = 1f;
            Vector3 rayEnd = wolfPos + rayDir * probeDist;

            // 1. Moving orange blocks (current + predicted +0.45s)
            for (int i = 0; i < _nearBlocks.Count; i++)
            {
                MovingObstacle block = _nearBlocks[i];
                Transform tr = block.transform;
                Vector3 lossy = tr.lossyScale;
                float halfX = 0.5f * Mathf.Max(0.1f, Mathf.Abs(lossy.x)) + BlockPaddingMeters;
                float halfZ = 0.5f * Mathf.Max(0.1f, Mathf.Abs(lossy.z)) + BlockPaddingMeters;
                Quaternion invRot = Quaternion.Inverse(tr.rotation);

                Vector3 posNow = tr.position;
                if (SegmentHitsObbXZ(wolfPos, rayEnd, posNow, invRot, halfX, halfZ, out float hitNow) && hitNow < minClearT)
                {
                    minClearT = hitNow;
                }

                Vector3 vel = block.CurrentVelocity;
                vel.y = 0f;
                if (vel.sqrMagnitude > 0.09f)
                {
                    Vector3 posFuture = posNow + vel * BlockPredictSeconds;
                    if (SegmentHitsObbXZ(wolfPos, rayEnd, posFuture, invRot, halfX, halfZ, out float hitFut) && hitFut < minClearT)
                    {
                        minClearT = hitFut;
                    }
                }
            }

            // 2. Rotating blue turnstiles (hub + both blades, current + predicted +0.35s)
            for (int t = 0; t < _nearTurnstiles.Count; t++)
            {
                RotatingTurnstile ts = _nearTurnstiles[t];
                Vector3 hubPos = ts.RotorTransform.position;

                // Central hub cylinder check (approximated as square OBB with HubBaseRadius + padding)
                float hubHalf = HubBaseRadiusMeters + HubPaddingMeters;
                if (SegmentHitsObbXZ(wolfPos, rayEnd, hubPos, Quaternion.identity, hubHalf, hubHalf, out float hitHub) && hitHub < minClearT)
                {
                    minClearT = hitHub;
                }

                Transform[] blades = ts.BladeTransforms;
                if (blades == null) continue;

                float futureYaw = ts.CurrentSpeedDegPerSec * TurnstilePredictSeconds;
                Quaternion futureDeltaRot = Quaternion.AngleAxis(futureYaw, Vector3.up);

                for (int b = 0; b < blades.Length; b++)
                {
                    Transform blade = blades[b];
                    if (blade == null) continue;

                    Vector3 lossy = blade.lossyScale;
                    float halfX = 0.5f * Mathf.Max(0.1f, Mathf.Abs(lossy.x)) + BladePaddingMeters;
                    float halfZ = 0.5f * Mathf.Max(0.1f, Mathf.Abs(lossy.z)) + BladePaddingMeters;
                    Quaternion rotNow = blade.rotation;

                    if (SegmentHitsObbXZ(wolfPos, rayEnd, hubPos, Quaternion.Inverse(rotNow), halfX, halfZ, out float hitNow) && hitNow < minClearT)
                    {
                        minClearT = hitNow;
                    }

                    if (Mathf.Abs(futureYaw) > 0.5f)
                    {
                        Quaternion rotFut = futureDeltaRot * rotNow;
                        if (SegmentHitsObbXZ(wolfPos, rayEnd, hubPos, Quaternion.Inverse(rotFut), halfX, halfZ, out float hitFut) && hitFut < minClearT)
                        {
                            minClearT = hitFut;
                        }
                    }
                }
            }

            return minClearT;
        }

        /// <summary>
        /// Exact 2D Slab-method Segment-vs-OBB intersection in XZ plane (0 GC).
        /// If the ray starts inside the inflated padding but moves strictly OUTWARD away from the box center,
        /// the escape ray is allowed so a wolf close to a blade always sees clear exit directions!
        /// </summary>
        private static bool SegmentHitsObbXZ(
            Vector3 startWorld,
            Vector3 endWorld,
            Vector3 boxCenter,
            Quaternion invBoxRot,
            float halfX,
            float halfZ,
            out float hitT)
        {
            Vector3 p0 = invBoxRot * (startWorld - boxCenter);
            Vector3 p1 = invBoxRot * (endWorld - boxCenter);
            float dx = p1.x - p0.x;
            float dz = p1.z - p0.z;

            // If starting inside inflated padding, allow escape ONLY when moving strictly away from the NEAREST OBB face!
            // (Critical for long thin turnstile blades where radial p0*d would be dominated by the 8m blade length!)
            if (Mathf.Abs(p0.x) <= halfX && Mathf.Abs(p0.z) <= halfZ)
            {
                float normX = Mathf.Abs(p0.x) / Mathf.Max(0.05f, halfX);
                float normZ = Mathf.Abs(p0.z) / Mathf.Max(0.05f, halfZ);
                bool movingOutward = normZ >= normX
                    ? (p0.z >= 0f ? dz > 0.05f : dz < -0.05f)
                    : (p0.x >= 0f ? dx > 0.05f : dx < -0.05f);

                if (movingOutward)
                {
                    hitT = 1f;
                    return false;
                }

                hitT = 0f;
                return true;
            }

            float tMin = 0f;
            float tMax = 1f;

            if (Mathf.Abs(dx) < 0.00001f)
            {
                if (p0.x < -halfX || p0.x > halfX)
                {
                    hitT = 1f;
                    return false;
                }
            }
            else
            {
                float invD = 1f / dx;
                float t1 = (-halfX - p0.x) * invD;
                float t2 = (halfX - p0.x) * invD;
                if (t1 > t2)
                {
                    float tmp = t1;
                    t1 = t2;
                    t2 = tmp;
                }

                if (t1 > tMin) tMin = t1;
                if (t2 < tMax) tMax = t2;
                if (tMin > tMax)
                {
                    hitT = 1f;
                    return false;
                }
            }

            if (Mathf.Abs(dz) < 0.00001f)
            {
                if (p0.z < -halfZ || p0.z > halfZ)
                {
                    hitT = 1f;
                    return false;
                }
            }
            else
            {
                float invD = 1f / dz;
                float t1 = (-halfZ - p0.z) * invD;
                float t2 = (halfZ - p0.z) * invD;
                if (t1 > t2)
                {
                    float tmp = t1;
                    t1 = t2;
                    t2 = tmp;
                }

                if (t1 > tMin) tMin = t1;
                if (t2 < tMax) tMax = t2;
                if (tMin > tMax)
                {
                    hitT = 1f;
                    return false;
                }
            }

            hitT = tMin;
            return true;
        }
    }
}
