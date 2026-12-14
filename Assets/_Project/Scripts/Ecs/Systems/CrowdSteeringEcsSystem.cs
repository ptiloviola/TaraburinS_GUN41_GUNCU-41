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
    /// 12-direction Context Steering (Andrew Fray / Game AI Pro) + smooth pack traffic flow matching.
    /// Zero GC allocations, deterministic, no vector-cancellation deadlocks on flat walls or dense packs.
    /// </summary>
    public sealed class CrowdSteeringEcsSystem : IProtoRunSystem
    {
        private const int InitialAgentCapacity = 600;
        private const int ContextSlotCount = 16;

        private const float WallDangerDistance = 1.05f;
        private const float WallHardPushDist = 0.35f;
        private const float WallHardPushRate = 2.0f;

        private const float NeighborDangerRadius = 2.40f;
        private const float NeighborDangerRadiusSqr = NeighborDangerRadius * NeighborDangerRadius;
        private const float AlignRadius = 3.2f;
        private const float AlignRadiusSqr = AlignRadius * AlignRadius;

        private const float TrafficCheckMaxDist = 2.50f;
        private const float TrafficCheckMinDist = 0.35f;
        private const float TrafficLaneHalfWidth = 0.68f;
        private const float ForwardBumpPenThreshold = 0.24f;
        private const float ForwardBumpDotThreshold = 0.45f;
        private const float HardOverlapPenThreshold = 0.24f;
        private const float HardOverlapPushRate = 1.75f;
        private const float UnlimitedSpeedCap = 999f;

        private const float MovingHardSpeedRatio = 0.12f;
        private const float MovingHardSpeedMin = 0.10f;
        private const float MovingHardSpeedMax = 0.30f;
        private const float MovingMaxHardStep = 0.010f;
        private const float IdleHardSpeedMax = 0.14f;
        private const float IdleMaxHardStep = 0.006f;

        private const float ContextHysteresisWeight = 0.20f;
        private const float PackAlignmentWeight = 0.12f;
        private const float ContextDirSmoothRate = 4.5f;
        private const float MaxWalkOffPathDeg = 30f;
        private const float MaxSprintOffPathDeg = 18f;
        private const float MaxDynamicThreatOffPathDeg = 46f;

        private static readonly Vector3[] ContextDirs = BuildContextDirections();

        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly DynamicObstacleRegistry _obstacleRegistry;
        private readonly DynamicObstacleAvoidanceSolver _dynamicObstacleSolver = new DynamicObstacleAvoidanceSolver();
        private readonly SpatialHashGrid _grid = new SpatialHashGrid();
        private readonly List<int> _neighborBuffer = new List<int>(64);

        private readonly float[] _interest = new float[ContextSlotCount];
        private readonly float[] _danger = new float[ContextSlotCount];
        private readonly float[] _scores = new float[ContextSlotCount];

        private ProtoEntity[] _entities = new ProtoEntity[InitialAgentCapacity];
        private Vector3[] _positions = new Vector3[InitialAgentCapacity];
        private Vector3[] _forwards = new Vector3[InitialAgentCapacity];
        private Vector3[] _flowDirs = new Vector3[InitialAgentCapacity];
        private Vector3[] _moveDirs = new Vector3[InitialAgentCapacity];
        private Vector3[] _velocities = new Vector3[InitialAgentCapacity];
        private float[] _radii = new float[InitialAgentCapacity];
        private float[] _lengthsFront = new float[InitialAgentCapacity];
        private float[] _lengthsBack = new float[InitialAgentCapacity];
        private float[] _capsuleReaches = new float[InitialAgentCapacity];
        private float[] _desiredSpeeds = new float[InitialAgentCapacity];
        private float[] _dominances = new float[InitialAgentCapacity];
        private float[] _wanderSeeds = new float[InitialAgentCapacity];
        private float[] _distToGoals = new float[InitialAgentCapacity];
        private bool[] _isMoving = new bool[InitialAgentCapacity];

        private int _syncedObstacleCount = -1;

        public CrowdSteeringEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService,
            DynamicObstacleRegistry obstacleRegistry)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
        }

        private static Vector3[] BuildContextDirections()
        {
            Vector3[] dirs = new Vector3[ContextSlotCount];
            float stepRad = (Mathf.PI * 2f) / ContextSlotCount;
            for (int k = 0; k < ContextSlotCount; k++)
            {
                float rad = k * stepRad;
                dirs[k] = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
            }

            return dirs;
        }

        public void Run()
        {
            float dt = Time.deltaTime;
            if (dt <= 0.0001f)
            {
                return;
            }

            SyncDynamicObstacles();

            ref readonly CrowdSteeringBalanceData cfg = ref _balanceService.Steering;
            _grid.SetCellSize(Mathf.Max(1.0f, cfg.SpatialCellSize));
            _grid.Clear();

            float bodyFrontBase = cfg.BodyLengthFront > 0.1f ? cfg.BodyLengthFront : 1.14f;
            float bodyBackBase = cfg.BodyLengthBack > 0.1f ? cfg.BodyLengthBack : 1.02f;
            float capRadBase = cfg.BodyCapsuleRadius > 0.1f ? cfg.BodyCapsuleRadius : 0.48f;
            float hardResolve = cfg.HardOverlapResolution > 0.05f ? cfg.HardOverlapResolution : 0.70f;

            // Pass 1: Gather dense arrays & populate SpatialHashGrid (0 GC)
            int count = 0;
            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                if (count >= _entities.Length)
                {
                    GrowBuffers(_entities.Length * 2);
                }

                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref Velocity vel = ref _aspect.Velocity.Get(entity);
                ref BodyCapsule cap = ref _aspect.BodyCapsule.Get(entity);
                ref WolfIdentity id = ref _aspect.WolfIdentity.Get(entity);
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                ref SteeringState state = ref _aspect.SteeringState.Get(entity);

                bool moving = _aspect.MovingTag.Has(entity) && !state.IsPivotingInPlace && vel.ForwardSpeed > 0.18f;
                Vector3 v = vel.Value;
                v.y = 0f;
                float vSqr = v.sqrMagnitude;
                Vector3 moveDir = (moving && vSqr > 0.04f) ? (v / Mathf.Sqrt(vSqr)) : heading.Forward;
                Vector3 flowDir = state.SmoothedPathDir.sqrMagnitude > 0.25f ? state.SmoothedPathDir : heading.Forward;

                float scale = Mathf.Clamp(cap.VisualScale, 0.8f, 1.35f);
                float frontLen = bodyFrontBase * scale;
                float backLen = bodyBackBase * scale;
                float radius = capRadBase * scale;

                Vector3 toGoal = intent.Destination - pos.Value;
                toGoal.y = 0f;

                _entities[count] = entity;
                _positions[count] = pos.Value;
                _forwards[count] = heading.Forward;
                _flowDirs[count] = flowDir;
                _moveDirs[count] = moveDir;
                _velocities[count] = v;
                _radii[count] = radius;
                _lengthsFront[count] = frontLen;
                _lengthsBack[count] = backLen;
                _capsuleReaches[count] = Mathf.Max(frontLen, backLen) + radius;
                _desiredSpeeds[count] = Mathf.Max(0.5f, intent.DesiredSpeed);
                _dominances[count] = id.Dominance;
                _wanderSeeds[count] = id.WanderSeed;
                _distToGoals[count] = _aspect.MovingTag.Has(entity) ? toGoal.magnitude : 0f;
                _isMoving[count] = moving;

                _grid.Insert(count, pos.Value);
                count++;
            }

            if (count == 0)
            {
                return;
            }

            float capsuleQueryRad = (bodyFrontBase + bodyBackBase + capRadBase * 2f) * 1.25f;
            float queryRadius = Mathf.Max(capsuleQueryRad, Mathf.Max(NeighborDangerRadius, AlignRadius));
            float timeNow = Time.time;

            // Pass 2: 12-Ray Context Steering + Smooth Traffic Flow Matching + Capsule Depenetration
            for (int i = 0; i < count; i++)
            {
                ProtoEntity entity = _entities[i];
                Vector3 posA = _positions[i];
                Vector3 fwdA = _forwards[i];
                Vector3 flowDirA = _flowDirs[i];
                Vector3 rightFlowA = new Vector3(flowDirA.z, 0f, -flowDirA.x);
                float radA = _radii[i];
                float domA = _dominances[i];
                bool movingA = _isMoving[i];
                float desiredSpdA = _desiredSpeeds[i];
                float distGoalA = _distToGoals[i];

                ref SteeringState state = ref _aspect.SteeringState.Get(entity);

                // Reset 12-slot Context Maps
                for (int k = 0; k < ContextSlotCount; k++)
                {
                    float align = Vector3.Dot(ContextDirs[k], flowDirA);
                    _interest[k] = align > 0f ? align : 0f;
                    _danger[k] = 0f;
                }

                // Hysteresis memory (keep chosen passing side, but never fight a sharp new player order!)
                if (movingA
                    && state.ContextChosenDir.sqrMagnitude > 0.25f
                    && Vector3.Dot(state.ContextChosenDir, flowDirA) > 0.25f)
                {
                    Vector3 prevDir = state.ContextChosenDir;
                    for (int k = 0; k < ContextSlotCount; k++)
                    {
                        float prevDot = Vector3.Dot(ContextDirs[k], prevDir);
                        if (prevDot > 0f)
                        {
                            _interest[k] += prevDot * ContextHysteresisWeight;
                        }
                    }
                }

                Vector3 hardOverlapCorrection = Vector3.zero;
                float wallEdgeDist = 4.0f;

                // 1. Static Wall Danger (slots pointing INTO wall get danger; slots PARALLEL to wall stay 0 -> full corridor sprint!)
                if (movingA && NavMesh.FindClosestEdge(posA, out NavMeshHit edgeHit, NavMesh.AllAreas))
                {
                    wallEdgeDist = edgeHit.distance;
                    if (wallEdgeDist < WallDangerDistance)
                    {
                        Vector3 inward = edgeHit.normal;
                        inward.y = 0f;
                        if (inward.sqrMagnitude > 0.001f)
                        {
                            inward.Normalize();
                            float wallUrgency = 1f - Mathf.Clamp01(wallEdgeDist / WallDangerDistance);
                            for (int k = 0; k < ContextSlotCount; k++)
                            {
                                float intoWall = Vector3.Dot(ContextDirs[k], -inward);
                                if (intoWall > 0.05f)
                                {
                                    float dVal = intoWall * wallUrgency * 0.85f;
                                    if (dVal > _danger[k])
                                    {
                                        _danger[k] = dVal;
                                    }
                                }
                            }

                            if (wallEdgeDist < WallHardPushDist)
                            {
                                hardOverlapCorrection += inward * ((WallHardPushDist - wallEdgeDist) * Mathf.Clamp01(WallHardPushRate * dt));
                            }
                        }
                    }
                }

                // 2. SpatialHashGrid Neighbors: Capsule Depenetration + Danger Projection + Traffic Flow Speed
                Vector3 segA0 = posA - fwdA * _lengthsBack[i];
                Vector3 segA1 = posA + fwdA * _lengthsFront[i];

                Vector3 alignmentSum = Vector3.zero;
                int alignCount = 0;
                float forwardCongestion = 0f;
                float trafficSpeedCap = UnlimitedSpeedCap;
                bool hasForwardContact = false;
                float forwardContactSpeedCap = UnlimitedSpeedCap;

                _grid.QueryNeighbors(posA, queryRadius, _neighborBuffer);
                int nCount = _neighborBuffer.Count;

                for (int n = 0; n < nCount; n++)
                {
                    int j = _neighborBuffer[n];
                    if (j == i)
                    {
                        continue;
                    }

                    Vector3 toSelf = posA - _positions[j];
                    toSelf.y = 0f;
                    float sqrDist = toSelf.sqrMagnitude;
                    float yieldFactor = ComputeDominanceYieldFactor(domA, _dominances[j], cfg.DominanceYieldBias);

                    // Oriented nose-to-tail capsule depenetration (prevents stacking without crab-sliding)
                    float combinedReach = _capsuleReaches[i] + _capsuleReaches[j];
                    if (sqrDist < combinedReach * combinedReach)
                    {
                        Vector3 fwdB = _forwards[j];
                        Vector3 segB0 = _positions[j] - fwdB * _lengthsBack[j];
                        Vector3 segB1 = _positions[j] + fwdB * _lengthsFront[j];

                        Geometry2D.ClosestPointsBetweenSegmentsXZ(segA0, segA1, segB0, segB1, out Vector3 cA, out Vector3 cB);
                        Vector3 cDelta = cA - cB;
                        cDelta.y = 0f;
                        float cSqr = cDelta.sqrMagnitude;
                        float radSum = radA + _radii[j];

                        if (cSqr < radSum * radSum)
                        {
                            float cDist = Mathf.Sqrt(cSqr);
                            float pen = radSum - cDist;
                            Vector3 pushDir;
                            if (cDist > 0.001f)
                            {
                                pushDir = cDelta / cDist;
                            }
                            else
                            {
                                float fallbackAng = (i * 2.399f) % 6.28318f;
                                pushDir = new Vector3(Mathf.Cos(fallbackAng), 0f, Mathf.Sin(fallbackAng));
                            }

                            float towardOtherDot = Vector3.Dot(-pushDir, flowDirA);
                            bool isForwardBump = movingA && pen > ForwardBumpPenThreshold && towardOtherDot > ForwardBumpDotThreshold;

                            if (isForwardBump)
                            {
                                hasForwardContact = true;
                                float otherFwdSpeed = Mathf.Max(0f, Vector3.Dot(_velocities[j], flowDirA));
                                float yieldCap = Mathf.Max(2.65f, otherFwdSpeed * 0.98f);
                                if (yieldCap < forwardContactSpeedCap)
                                {
                                    forwardContactSpeedCap = yieldCap;
                                }
                            }

                            if (pen > HardOverlapPenThreshold)
                            {
                                Vector3 effectivePush = pushDir;
                                if (isForwardBump)
                                {
                                    Vector3 lateral = pushDir - flowDirA * Vector3.Dot(pushDir, flowDirA);
                                    if (lateral.sqrMagnitude > 0.001f)
                                    {
                                        effectivePush = Vector3.Lerp(pushDir, lateral.normalized, 0.75f).normalized;
                                    }
                                }

                                float hardMag = (pen - HardOverlapPenThreshold) * hardResolve * yieldFactor * Mathf.Clamp01(HardOverlapPushRate * dt);
                                hardOverlapCorrection += effectivePush * hardMag;
                            }
                        }
                    }

                    if (!movingA || sqrDist <= 0.0004f)
                    {
                        continue;
                    }

                    float dist = Mathf.Sqrt(sqrDist);
                    Vector3 toOtherDir = -toSelf / dist;
                    float fwdProj = Vector3.Dot(-toSelf, flowDirA);
                    float latProj = Vector3.Dot(-toSelf, rightFlowA);
                    float absLat = Mathf.Abs(latProj);
                    float otherSpdAlong = Vector3.Dot(_velocities[j], flowDirA);

                    // Smooth traffic flow speed matching (like cars in a highway lane, no jarring stops!)
                    if (distGoalA > 1.4f && fwdProj > TrafficCheckMinDist && fwdProj < TrafficCheckMaxDist && absLat < TrafficLaneHalfWidth)
                    {
                        float prox = 1f - (fwdProj / TrafficCheckMaxDist);
                        float speedBlock = !_isMoving[j]
                            ? 1.0f
                            : Mathf.Lerp(1.0f, 0.15f, Mathf.InverseLerp(desiredSpdA * 0.35f, desiredSpdA * 0.85f, otherSpdAlong));
                        forwardCongestion += prox * speedBlock;

                        if (otherSpdAlong < desiredSpdA * 0.92f)
                        {
                            float gapT = Mathf.Clamp01((fwdProj - 1.10f) / 1.40f);
                            float minCruise = Mathf.Max(2.75f, Mathf.Max(0f, otherSpdAlong) * 0.98f);
                            float safeFollowSpd = Mathf.Lerp(minCruise, desiredSpdA, gapT);
                            if (safeFollowSpd < trafficSpeedCap)
                            {
                                trafficSpeedCap = safeFollowSpd;
                            }
                        }
                    }

                    // Neighbor Danger projection onto 12 Context slots
                    if (sqrDist < NeighborDangerRadiusSqr)
                    {
                        float prox = 1f - Mathf.Clamp01(dist / NeighborDangerRadius);
                        bool sameFlowFast = _isMoving[j]
                                            && Vector3.Dot(flowDirA, _moveDirs[j]) > 0.55f
                                            && otherSpdAlong > desiredSpdA * 0.58f;
                        float flowScale = sameFlowFast ? 0.36f : 1.0f;

                        // Head-on right-pass rule: shift danger cone slightly left so oncoming streams pass right-to-right!
                        Vector3 dangerDir = toOtherDir;
                        if (_isMoving[j] && Vector3.Dot(flowDirA, _moveDirs[j]) < -0.45f)
                        {
                            dangerDir = (toOtherDir - rightFlowA * 0.38f).normalized;
                        }

                        float dangerPeak = prox * 0.45f * yieldFactor * flowScale;
                        for (int k = 0; k < ContextSlotCount; k++)
                        {
                            float toward = Vector3.Dot(ContextDirs[k], dangerDir);
                            if (toward > 0.35f)
                            {
                                float dVal = ((toward - 0.35f) / 0.65f) * dangerPeak;
                                if (dVal > _danger[k])
                                {
                                    _danger[k] = dVal;
                                }
                            }
                        }
                    }

                    // Pack alignment
                    if (_isMoving[j] && sqrDist < AlignRadiusSqr)
                    {
                        alignmentSum += _moveDirs[j];
                        alignCount++;
                    }
                }

                // Subtle pack river alignment (only when aligned with our own Flow Field)
                if (movingA && alignCount > 0 && alignmentSum.sqrMagnitude > 0.04f)
                {
                    Vector3 avgAlign = alignmentSum.normalized;
                    if (Vector3.Dot(avgAlign, flowDirA) > 0.35f)
                    {
                        for (int k = 0; k < ContextSlotCount; k++)
                        {
                            float dotA = Vector3.Dot(ContextDirs[k], avgAlign);
                            if (dotA > 0f)
                            {
                                _interest[k] += dotA * PackAlignmentWeight;
                            }
                        }
                    }
                }

                // 3. Dynamic Obstacle Avoidance (moving orange blocks & rotating turnstile blades)
                bool hasDynamicThreat = false;
                float dynObsSlowdown = 1f;
                if (movingA && _dynamicObstacleSolver.HasObstacles)
                {
                    Vector3 dynAvoid = _dynamicObstacleSolver.ComputeAvoidance(
                        posA,
                        flowDirA,
                        desiredSpdA,
                        cfg.DynamicObstacleLookahead,
                        out hasDynamicThreat,
                        out dynObsSlowdown);

                    if (hasDynamicThreat && dynAvoid.sqrMagnitude > 0.04f)
                    {
                        Vector3 escapeDir = dynAvoid.normalized;
                        for (int k = 0; k < ContextSlotCount; k++)
                        {
                            float escDot = Vector3.Dot(ContextDirs[k], escapeDir);
                            if (escDot > 0f)
                            {
                                _interest[k] += escDot * 0.90f;
                            }
                            else
                            {
                                float dVal = (-escDot) * 0.85f;
                                if (dVal > _danger[k])
                                {
                                    _danger[k] = dVal;
                                }
                            }
                        }
                    }
                }

                // 4. Resolve 12-slot Context Map -> continuous 360-deg smooth heading (zero 30-deg stepping!)
                Vector3 chosenDir = flowDirA;
                if (movingA)
                {
                    int bestIdx = 0;
                    float bestScore = float.NegativeInfinity;
                    for (int k = 0; k < ContextSlotCount; k++)
                    {
                        float sc = _interest[k] - _danger[k];
                        _scores[k] = sc;
                        if (sc > bestScore)
                        {
                            bestScore = sc;
                            bestIdx = k;
                        }
                    }

                    if (bestScore > 0.02f)
                    {
                        int prevIdx = (bestIdx + ContextSlotCount - 1) % ContextSlotCount;
                        int nextIdx = (bestIdx + 1) % ContextSlotCount;
                        float wPrev = _scores[prevIdx] > 0f ? _scores[prevIdx] * 0.55f : 0f;
                        float wNext = _scores[nextIdx] > 0f ? _scores[nextIdx] * 0.55f : 0f;

                        Vector3 blended = ContextDirs[bestIdx]
                                          + ContextDirs[prevIdx] * wPrev
                                          + ContextDirs[nextIdx] * wNext;
                        blended.y = 0f;
                        if (blended.sqrMagnitude > 0.001f)
                        {
                            chosenDir = blended.normalized;
                        }
                    }

                    // Gentle organic lateral wander on open ground only
                    float sprintRatio = Mathf.InverseLerp(3.2f, 7.2f, desiredSpdA);
                    if (!hasDynamicThreat && wallEdgeDist > 1.8f && distGoalA > 3.5f)
                    {
                        float latNoise = Mathf.PerlinNoise(_wanderSeeds[i], timeNow * cfg.LateralWanderFrequency) * 2f - 1f;
                        float wanderDeg = latNoise * Mathf.Lerp(5.0f, 1.8f, sprintRatio);
                        chosenDir = (Quaternion.Euler(0f, wanderDeg, 0f) * chosenDir).normalized;
                    }

                    // Off-path angle safety cap: local avoidance NEVER flips a wolf backward 180 deg!
                    float maxOffDeg = hasDynamicThreat
                        ? MaxDynamicThreatOffPathDeg
                        : Mathf.Lerp(MaxWalkOffPathDeg, MaxSprintOffPathDeg, sprintRatio);
                    float offDeg = Vector3.SignedAngle(flowDirA, chosenDir, Vector3.up);
                    if (Mathf.Abs(offDeg) > maxOffDeg)
                    {
                        chosenDir = (Quaternion.Euler(0f, Mathf.Clamp(offDeg, -maxOffDeg, maxOffDeg), 0f) * flowDirA).normalized;
                    }

                    if (state.ContextChosenDir.sqrMagnitude < 0.25f || Vector3.Angle(state.ContextChosenDir, chosenDir) > 85f)
                    {
                        state.ContextChosenDir = chosenDir;
                    }
                    else
                    {
                        Vector3 smoothed = Vector3.Slerp(state.ContextChosenDir, chosenDir, Mathf.Clamp01(ContextDirSmoothRate * dt));
                        smoothed.y = 0f;
                        state.ContextChosenDir = smoothed.sqrMagnitude > 0.001f ? smoothed.normalized : chosenDir;
                    }
                }
                else
                {
                    state.ContextChosenDir = flowDirA;
                }

                // Strictly speed-proportional hard depenetration cap (eliminates sideways crab-sliding)
                float actualSpeed = _velocities[i].magnitude;
                float movingHardSpeedLimit = Mathf.Clamp(actualSpeed * MovingHardSpeedRatio, MovingHardSpeedMin, MovingHardSpeedMax);
                float maxHardStep = movingA
                    ? Mathf.Min(MovingMaxHardStep, movingHardSpeedLimit * dt)
                    : Mathf.Min(IdleMaxHardStep, IdleHardSpeedMax * dt);
                if (hardOverlapCorrection.sqrMagnitude > maxHardStep * maxHardStep)
                {
                    hardOverlapCorrection = hardOverlapCorrection.normalized * maxHardStep;
                }

                // Gentle organic speed pulse + dynamic obstacle slowdown
                float finalSpeedMult = 1f;
                if (movingA)
                {
                    float sprintRatio = Mathf.InverseLerp(3.2f, 7.2f, desiredSpdA);
                    float goalFade = Mathf.Clamp01(distGoalA / Mathf.Max(0.5f, cfg.WanderGoalFadeDistance));
                    float pulseNoise = Mathf.PerlinNoise(_wanderSeeds[i] + 37.3f, timeNow * cfg.SpeedPulseFrequency) * 2f - 1f;
                    float speedPulse = 1f + pulseNoise * cfg.SpeedPulseAmplitude * 0.7f * goalFade * Mathf.Lerp(1.0f, 0.45f, sprintRatio);
                    finalSpeedMult = speedPulse * dynObsSlowdown;
                }

                state.ForwardCongestion = Mathf.Lerp(state.ForwardCongestion, forwardCongestion, Mathf.Clamp01(6f * dt));
                state.CorridorSteerScale = Mathf.Lerp(0.45f, 1.0f, Mathf.InverseLerp(0.75f, 2.2f, wallEdgeDist));

                ref SteeringOutput output = ref _aspect.SteeringOutput.Get(entity);
                output.VelocityOffset = Vector3.zero;
                output.ContextSteerDir = state.ContextChosenDir;
                output.HardDepenetration = hardOverlapCorrection;
                output.SpeedCapMultiplier = finalSpeedMult;
                output.TrafficSpeedCap = trafficSpeedCap;
                output.HasDynamicObstacleThreat = hasDynamicThreat;
                output.IsOvertakingClearFlank = false;
                output.HasForwardContact = hasForwardContact;
                output.ForwardContactSpeedCap = forwardContactSpeedCap;
            }
        }

        private void SyncDynamicObstacles()
        {
            IReadOnlyList<MovingObstacle> list = _obstacleRegistry.MovingObstacles;
            if (list.Count == _syncedObstacleCount)
            {
                return;
            }

            _syncedObstacleCount = list.Count;
            for (int i = 0; i < list.Count; i++)
            {
                _dynamicObstacleSolver.Register(list[i]);
            }
        }

        private static float ComputeDominanceYieldFactor(float selfDom, float otherDom, float bias)
        {
            if (bias <= 0.001f)
            {
                return 1f;
            }

            float diff = Mathf.Clamp((otherDom - selfDom) / 80f, -1f, 1f);
            return Mathf.Clamp(1f + diff * 0.75f * bias, 0.25f, 1.75f);
        }

        private void GrowBuffers(int newCapacity)
        {
            Array.Resize(ref _entities, newCapacity);
            Array.Resize(ref _positions, newCapacity);
            Array.Resize(ref _forwards, newCapacity);
            Array.Resize(ref _flowDirs, newCapacity);
            Array.Resize(ref _moveDirs, newCapacity);
            Array.Resize(ref _velocities, newCapacity);
            Array.Resize(ref _radii, newCapacity);
            Array.Resize(ref _lengthsFront, newCapacity);
            Array.Resize(ref _lengthsBack, newCapacity);
            Array.Resize(ref _capsuleReaches, newCapacity);
            Array.Resize(ref _desiredSpeeds, newCapacity);
            Array.Resize(ref _dominances, newCapacity);
            Array.Resize(ref _wanderSeeds, newCapacity);
            Array.Resize(ref _distToGoals, newCapacity);
            Array.Resize(ref _isMoving, newCapacity);
        }
    }
}
