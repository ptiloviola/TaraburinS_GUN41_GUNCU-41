using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Organic pack steering, social rank yielding &amp; 24-Ray Context Map dynamic obstacle navigation (Layer 3.1).
    /// Runs AFTER PathDirectionEcsSystem (on fresh PathGuidance.DesiredPathDir of the current frame)
    /// and BEFORE WolfLocomotionEcsSystem.
    /// - Velocity-based, exponentially damped, FPS-independent capsule depenetration (0 tremor, low foot slip).
    /// - Social hierarchy &amp; future Utility AI hooks (Dominance / IsAlpha / PersonalSpaceScale / YieldResistance):
    ///   stronger/faster wolves naturally press forward while lower-rank wolves yield cleanly; anchored wolves
    ///   (eating/sleeping/fighting in future stages) stay calm while the pack parts politely around them.
    /// - Organic river-like corridor flow: wide density sensing forces packed corridors into calm Walk,
    ///   smoothly filtered GaitSpeedCap removes stop-go flicker, and gentle neighbor alignment creates fluid streams.
    /// - Active obstacle-impact escape maneuver (EscapeTimer / EscapeWaypoint set by ObstacleCollisionEcsSystem)
    ///   plus 24-Ray Context Map for moving blocks and rotating turnstiles.
    /// Zero GC allocations.
    /// </summary>
    public sealed class CrowdSteeringEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float UnlimitedSpeedCap = 999f;
        private const float MinDirSqrMagnitude = 0.04f;
        private const int InitialPackCapacity = 512;

        // SpatialHashGrid & crowd neighborhood parameters
        private const float SpatialGridCellSize = 4.0f;
        private const float NeighborQueryRadius = 4.8f;

        // Velocity-based FPS-independent depenetration (crisp body separation with 0 tremor!)
        private const float DepenetrationDeadzoneMeters = 0.015f;
        private const float DepenetrationSpeedPerMeter = 10.5f;
        private const float MaxDepenetrationSpeed = 4.5f;
        private const float DepenetrationSmoothRate = 20.0f;
        private const float ForwardRamPenetrationThreshold = 0.05f;
        private const float MinRamContactSpeedCap = 0.60f;

        // Asymmetric social-rank yielding (Alpha / high Dominance hold lane; lower rank yields)
        private const float BaseYieldFactor = 0.50f;
        private const float DominanceYieldInfluence = 0.24f;
        private const float AlphaYieldBonus = 0.14f;
        private const float MinYieldFactor = 0.12f;
        private const float MaxYieldFactor = 0.88f;

        // Organic corridor density, alignment & overtaking
        private const float SeparationSoftMargin = 0.60f;
        private const float SeparationSteerGain = 0.80f;
        private const float ForwardConeMinDot = 0.15f;
        private const float ForwardConeMaxDist = 4.6f;
        private const float ShoulderDensityRadius = 2.5f;
        private const float LaneContactMaxDist = 2.9f;
        private const float LaneContactExtraWidth = 0.35f;
        private const float OvertakeCommitDuration = 0.70f;
        private const float OvertakeWallCheckDist = 2.2f;
        private const float OvertakeSteerWeight = 0.80f;
        private const float FlowAlignmentWeight = 0.22f;
        private const float MaxCrowdSteerDeflectDeg = 42f;
        private const float MinContactCrawlSpeed = 0.45f;
        private const float DefaultCongestionLimit = 1.15f;
        private const float CongestionOnsetScale = 0.52f;
        private const float CongestionSlowSpan = 0.75f;
        private const float PureCorridorWalkMultiplier = 1.02f;
        private const float SpeedCapBrakeSmoothRate = 9.5f;
        private const float SpeedCapRelaxSmoothRate = 2.2f;

        // Post-impact evasive maneuver (set by ObstacleCollisionEcsSystem)
        private const float EscapeArrivalDistSqr = 0.64f;
        private const float EscapeMaxSpeed = 3.2f;

        // 36-direction Context Map (every 10 deg around baseDir) for precise narrow turnstile doorway threading
        private const int RayCount = 36;
        private static readonly float[] RayCos;
        private static readonly float[] RaySin;

        // Dynamic obstacle broadphase & probe lengths
        private const float BlockBroadphaseDistSqr = 225f; // 15 m
        private const float TurnstileBroadphaseMargin = 7.5f;
        private const float MinProbeDist = 4.6f;
        private const float MaxProbeDist = 9.0f;
        private const float ProbeSpeedScale = 0.95f;
        private const float MinEffectiveSpeed = 2.6f;

        // Prediction horizons & body clearance (matches snout extent)
        private const float BlockPredictSeconds = 0.45f;
        private const float TurnstilePredictSeconds = 0.35f;
        private const float BlockPaddingMeters = 0.90f;
        private const float BladePaddingMeters = 0.62f;
        private const float HubPaddingMeters = 1.00f;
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
        private const float DynamicSteerSmoothDegPerSec = 360f;
        private const float CrowdSteerSmoothDegPerSec = 240f;
        private const float WaitStopClearDist = 2.0f;
        private const float WaitMinCrawlSpeed = 0.15f;
        private const float PartialWindowMaxSpeed = 3.4f;

        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly DynamicObstacleRegistry _obstacleRegistry;
        private readonly SpatialHashGrid _grid = new SpatialHashGrid();
        private ProtoWorld _world;

        // Dense snapshot arrays (grown only if active wolves > capacity, 0 GC in steady state)
        private ProtoEntity[] _entities = new ProtoEntity[InitialPackCapacity];
        private Vector3[] _pos = new Vector3[InitialPackCapacity];
        private Vector3[] _fwd = new Vector3[InitialPackCapacity];
        private Vector3[] _vel = new Vector3[InitialPackCapacity];
        private float[] _speed = new float[InitialPackCapacity];
        private float[] _radius = new float[InitialPackCapacity];
        private float[] _lenFront = new float[InitialPackCapacity];
        private float[] _lenBack = new float[InitialPackCapacity];
        private float[] _dominance = new float[InitialPackCapacity];
        private float[] _personalSpace = new float[InitialPackCapacity];
        private float[] _yieldResistance = new float[InitialPackCapacity];
        private bool[] _isAlpha = new bool[InitialPackCapacity];
        private bool[] _isMoving = new bool[InitialPackCapacity];

        // Per-wolf scratch buffers (0 GC)
        private readonly List<int> _neighborScratch = new List<int>(64);
        private readonly List<MovingObstacle> _nearBlocks = new List<MovingObstacle>(8);
        private readonly List<RotatingTurnstile> _nearTurnstiles = new List<RotatingTurnstile>(4);
        private readonly float[] _rayClearance = new float[RayCount];

        static CrowdSteeringEcsSystem()
        {
            RayCos = new float[RayCount];
            RaySin = new float[RayCount];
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
            _grid.SetCellSize(SpatialGridCellSize);
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            float rawDt = Time.deltaTime;
            float dt = rawDt > 0.0001f ? Mathf.Min(rawDt, MaxSimDeltaTime) : 0.016f;
            float maxDynSteerRotateRad = DynamicSteerSmoothDegPerSec * Mathf.Deg2Rad * dt;
            float maxCrowdSteerRotateRad = CrowdSteerSmoothDegPerSec * Mathf.Deg2Rad * dt;
            float maxCrowdDeflectRad = MaxCrowdSteerDeflectDeg * Mathf.Deg2Rad;
            float depenSmoothExpT = 1f - Mathf.Exp(-DepenetrationSmoothRate * dt);
            float speedBrakeExpT = 1f - Mathf.Exp(-SpeedCapBrakeSmoothRate * dt);
            float speedRelaxExpT = 1f - Mathf.Exp(-SpeedCapRelaxSmoothRate * dt);

            ref readonly WolfBalanceData wolfCfg = ref _balanceService.Wolf;
            float patrolWalkSpeed = Mathf.Max(1.0f, wolfCfg.PatrolWalkSpeed);
            float pureCorridorWalkSpeed = Mathf.Max(1.6f, patrolWalkSpeed * PureCorridorWalkMultiplier);
            float congestionLimit = Mathf.Clamp(wolfCfg.SprintCrowdCongestionLimit > 0.1f ? wolfCfg.SprintCrowdCongestionLimit : DefaultCongestionLimit, 0.3f, 2.8f);

            IReadOnlyList<MovingObstacle> allBlocks = _obstacleRegistry.MovingObstacles;
            IReadOnlyList<RotatingTurnstile> allTurnstiles = _obstacleRegistry.Turnstiles;

            // Pass 1: Pack active wolves into dense arrays & populate SpatialHashGrid
            _grid.Clear();
            int count = 0;
            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                if (count >= _entities.Length)
                {
                    GrowSnapshotArrays(_entities.Length * 2);
                }

                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref Velocity vel = ref _aspect.Velocity.Get(entity);
                ref BodyCapsule cap = ref _aspect.BodyCapsule.Get(entity);
                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);

                _entities[count] = entity;
                _pos[count] = pos.Value;
                _fwd[count] = heading.Forward;
                _vel[count] = vel.Value;
                _speed[count] = vel.ForwardSpeed;
                _radius[count] = cap.Radius > 0.05f ? cap.Radius : 0.46f;
                _lenFront[count] = cap.LengthFront > 0.05f ? cap.LengthFront : 0.65f;
                _lenBack[count] = cap.LengthBack > 0.05f ? cap.LengthBack : 0.55f;
                _dominance[count] = identity.Dominance;
                _personalSpace[count] = identity.PersonalSpaceScale > 0.2f ? identity.PersonalSpaceScale : 1.0f;
                _yieldResistance[count] = Mathf.Clamp01(identity.YieldResistance);
                _isAlpha[count] = identity.IsAlpha;
                _isMoving[count] = _aspect.MovingTag.Has(entity);

                _grid.Insert(count, pos.Value);
                count++;
            }

            // Pass 2: Compute damped social depenetration, organic river-flow steering & dynamic avoidance
            for (int i = 0; i < count; i++)
            {
                ProtoEntity entity = _entities[i];
                Vector3 wolfPos = _pos[i];
                Vector3 wolfFwd = _fwd[i];
                float myRadius = _radius[i];
                float myLenFront = _lenFront[i];
                float myLenBack = _lenBack[i];
                float myDom = _dominance[i];
                float mySpace = _personalSpace[i];
                float myResist = _yieldResistance[i];
                bool myAlpha = _isAlpha[i];
                bool isMoving = _isMoving[i];

                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
                ref SteeringState state = ref _aspect.SteeringState.Get(entity);
                ref SteeringOutput output = ref _aspect.SteeringOutput.Get(entity);

                Vector3 baseDir = isMoving && guidance.DesiredPathDir.sqrMagnitude > MinDirSqrMagnitude
                    ? guidance.DesiredPathDir
                    : wolfFwd;
                Vector3 rightOfBase = new Vector3(baseDir.z, 0f, -baseDir.x);

                // Query local crowd neighbors
                Vector3 depenVelAccum = Vector3.zero;
                Vector3 sepSteerAccum = Vector3.zero;
                Vector3 alignFwdAccum = Vector3.zero;
                float alignWeightSum = 0f;
                float localDensity = 0f;
                float leftCrowdWeight = 0f;
                float rightCrowdWeight = 0f;
                bool hasForwardContact = false;
                float forwardContactSpeedCap = UnlimitedSpeedCap;
                bool hasLaneBlocker = false;

                if (count > 1)
                {
                    Vector3 myHead = wolfPos + wolfFwd * myLenFront;
                    Vector3 myTail = wolfPos - wolfFwd * myLenBack;

                    _grid.QueryNeighbors(wolfPos, NeighborQueryRadius, _neighborScratch);
                    int nCount = _neighborScratch.Count;
                    for (int n = 0; n < nCount; n++)
                    {
                        int j = _neighborScratch[n];
                        if (j == i)
                        {
                            continue;
                        }

                        Vector3 otherPos = _pos[j];
                        Vector3 toOther = otherPos - wolfPos;
                        toOther.y = 0f;
                        float centerDistSqr = toOther.sqrMagnitude;
                        if (centerDistSqr > NeighborQueryRadius * NeighborQueryRadius)
                        {
                            continue;
                        }

                        float otherRadius = _radius[j];
                        float combinedR = myRadius + otherRadius;
                        float spaceMult = Mathf.Max(mySpace, _personalSpace[j]);

                        // Asymmetric social-rank yielding: stronger/Alpha wolves press forward, weaker yield
                        float yieldFactor = ComputeYieldFactor(myDom, myAlpha, myResist, _dominance[j], _isAlpha[j], _yieldResistance[j]);

                        // 1) Velocity-based FPS-independent capsule depenetration (0 tremor!)
                        Vector3 otherFwd = _fwd[j];
                        Vector3 otherHead = otherPos + otherFwd * _lenFront[j];
                        Vector3 otherTail = otherPos - otherFwd * _lenBack[j];
                        Geometry2D.ClosestPointsBetweenSegmentsXZ(myTail, myHead, otherTail, otherHead, out Vector3 c1, out Vector3 c2);

                        Vector3 sepVec = c1 - c2;
                        sepVec.y = 0f;
                        float segDistSqr = sepVec.sqrMagnitude;
                        float softLimit = combinedR + SeparationSoftMargin * spaceMult;

                        if (segDistSqr < combinedR * combinedR)
                        {
                            float segDist = Mathf.Sqrt(segDistSqr);
                            float pen = combinedR - segDist;
                            if (pen > DepenetrationDeadzoneMeters)
                            {
                                Vector3 pushDir = segDist > 0.001f
                                    ? sepVec / segDist
                                    : ((i < j ? 1f : -1f) * rightOfBase);
                                float effectivePen = pen - DepenetrationDeadzoneMeters;
                                depenVelAccum += pushDir * (effectivePen * DepenetrationSpeedPerMeter * yieldFactor);
                            }

                            // Traffic-matched forward contact cap: match a slower neighbor's forward speed (1.0x,
                            // NEVER exponential 0.85x decay and NEVER hard-freezing to 0.10 m/s while the leader moves!)
                            if (isMoving && pen > ForwardRamPenetrationThreshold && Vector3.Dot(c2 - wolfPos, wolfFwd) > 0.15f)
                            {
                                float otherFwdAlongMe = Mathf.Max(0f, Vector3.Dot(_vel[j], wolfFwd));
                                if (!_isMoving[j] || otherFwdAlongMe < _speed[i])
                                {
                                    float ramCap = Mathf.Max(MinRamContactSpeedCap, otherFwdAlongMe);
                                    if (ramCap < forwardContactSpeedCap)
                                    {
                                        forwardContactSpeedCap = ramCap;
                                        hasForwardContact = true;
                                    }

                                    hasLaneBlocker = true;
                                }
                            }
                        }

                        if (!isMoving)
                        {
                            continue;
                        }

                        // Soft lateral separation respecting personal space (social/resting/eating spacing)
                        if (segDistSqr < softLimit * softLimit && segDistSqr > 0.0001f)
                        {
                            float segDist = Mathf.Sqrt(segDistSqr);
                            float softT = 1f - Mathf.Clamp01((segDist - combinedR * 0.7f) / Mathf.Max(0.15f, softLimit - combinedR * 0.7f));
                            sepSteerAccum += (sepVec / segDist) * (softT * SeparationSteerGain * yieldFactor);
                        }

                        // 2) Organic density sensing (wide forward cone + shoulder-to-shoulder corridor density)
                        if (centerDistSqr > 0.0004f)
                        {
                            float centerDist = Mathf.Sqrt(centerDistSqr);
                            Vector3 toOtherDir = toOther / centerDist;
                            float fwdDot = Vector3.Dot(toOtherDir, baseDir);
                            float latSigned = Vector3.Dot(toOther, rightOfBase);
                            float latAbs = Mathf.Abs(latSigned);

                            if (fwdDot > ForwardConeMinDot && centerDist < ForwardConeMaxDist)
                            {
                                float fwdDist = centerDist * fwdDot;

                                if (latAbs < combinedR + 1.35f)
                                {
                                    float prox = 1f - Mathf.Clamp01(centerDist / ForwardConeMaxDist);
                                    localDensity += prox * (0.55f + 0.65f * fwdDot);

                                    if (latSigned >= 0f)
                                    {
                                        rightCrowdWeight += prox;
                                    }
                                    else
                                    {
                                        leftCrowdWeight += prox;
                                    }

                                    // Boids flow alignment with moving packmates heading in a compatible direction
                                    if (_isMoving[j] && _speed[j] > 0.6f && Vector3.Dot(otherFwd, baseDir) > 0.35f)
                                    {
                                        alignFwdAccum += otherFwd * prox;
                                        alignWeightSum += prox;
                                    }
                                }

                                // Direct lane blocker ahead -> match traffic speed & trigger smooth flank overtake
                                if (fwdDist < LaneContactMaxDist && latAbs < combinedR + LaneContactExtraWidth)
                                {
                                    float otherFwdSpeed = Vector3.Dot(_vel[j], baseDir);
                                    // Higher-rank/faster wolves actively overtake slower wolves; weaker wolves follow calmly
                                    bool otherIsSlower = !_isMoving[j] || otherFwdSpeed < _speed[i] - 0.35f;
                                    if (otherIsSlower)
                                    {
                                        hasLaneBlocker = true;
                                        float followT = Mathf.Clamp01((fwdDist - combinedR) / Mathf.Max(0.4f, LaneContactMaxDist - combinedR));
                                        float matchSpeed = Mathf.Max(MinContactCrawlSpeed, Mathf.Max(0f, otherFwdSpeed) + Mathf.Lerp(0.15f, 1.25f, followT));
                                        if (matchSpeed < forwardContactSpeedCap)
                                        {
                                            forwardContactSpeedCap = matchSpeed;
                                            hasForwardContact = true;
                                        }
                                    }
                                }
                            }
                            else if (centerDist < ShoulderDensityRadius)
                            {
                                // Shoulder-to-shoulder neighbors inside a tight maze corridor also contribute to pack walk feel
                                float sideProx = 1f - Mathf.Clamp01(centerDist / ShoulderDensityRadius);
                                localDensity += sideProx * 0.40f;
                            }
                        }
                    }
                }

                // Proactive lateral steering around ALL resting corpses: wolves, hunters & dead sheep (0 cost when none exist!)
                if (isMoving && _aspect.CorpseMeat.Len() > 0)
                {
                    const float corpseAvoidRadius = 2.25f;
                    const float corpseAvoidRadiusSqr = corpseAvoidRadius * corpseAvoidRadius;
                    bool isEatingCorpse = _aspect.EatCorpseRef.Has(entity);
                    ProtoPackedEntity eatTarget = isEatingCorpse ? _aspect.EatCorpseRef.Get(entity).CorpseEntity : default;

                    foreach (ProtoEntity corpse in _aspect.EdibleCorpses)
                    {
                        if (isEatingCorpse && _world != null && eatTarget.TryUnpack(_world, out ProtoEntity eatenEnt) && eatenEnt == corpse)
                        {
                            continue;
                        }

                        Vector3 toCorpse = _aspect.Position.Get(corpse).Value - wolfPos;
                        toCorpse.y = 0f;
                        float dSqr = toCorpse.sqrMagnitude;
                        if (dSqr > corpseAvoidRadiusSqr || dSqr < 0.0004f)
                        {
                            continue;
                        }

                        float d = Mathf.Sqrt(dSqr);
                        Vector3 toCorpseDir = toCorpse / d;
                        if (Vector3.Dot(toCorpseDir, baseDir) > -0.15f)
                        {
                            float lat = Vector3.Dot(toCorpse, rightOfBase);
                            float sideSign = Mathf.Abs(lat) > 0.08f
                                ? (lat >= 0f ? -1f : 1f)
                                : ((((int)entity) & 1) == 0 ? 1f : -1f);
                            float prox = 1f - Mathf.Clamp01(d / corpseAvoidRadius);
                            sepSteerAccum += rightOfBase * (sideSign * prox * 3.2f) - toCorpseDir * (prox * 1.35f);
                        }
                    }
                }

                // Clamp & exponentially smooth depenetration velocity, then integrate by dt -> ZERO TREMOR!
                float depenVelSqr = depenVelAccum.sqrMagnitude;
                if (depenVelSqr > MaxDepenetrationSpeed * MaxDepenetrationSpeed)
                {
                    depenVelAccum = depenVelAccum * (MaxDepenetrationSpeed / Mathf.Sqrt(depenVelSqr));
                }

                state.SmoothedSteering = Vector3.Lerp(state.SmoothedSteering, depenVelAccum, depenSmoothExpT);
                Vector3 frameDepen = state.SmoothedSteering * dt;

                if (!isMoving)
                {
                    state.ContextChosenDir = wolfFwd;
                    state.ForwardCongestion = 0f;
                    state.CorridorSteerScale = 1f;
                    state.OvertakeCommitTimer = 0f;
                    state.EscapeTimer = Mathf.Max(0f, state.EscapeTimer - dt);
                    state.GaitSpeedCap = UnlimitedSpeedCap;

                    output.VelocityOffset = Vector3.zero;
                    output.ContextSteerDir = wolfFwd;
                    output.HardDepenetration = frameDepen;
                    output.SpeedCapMultiplier = 1f;
                    output.TrafficSpeedCap = UnlimitedSpeedCap;
                    output.HasDynamicObstacleThreat = false;
                    output.IsOvertakingClearFlank = false;
                    output.HasForwardContact = false;
                    output.ForwardContactSpeedCap = UnlimitedSpeedCap;
                    continue;
                }

                // 3) Priority 0: Active post-impact evasive maneuver (wolf hit by moving block / turnstile blade)
                Vector3 targetSteerDir = baseDir;
                float rawSpeedCap = UnlimitedSpeedCap;
                bool hasDynamicThreat = false;
                bool isOvertaking = false;
                bool inImpactEscape = false;

                if (state.EscapeTimer > 0f)
                {
                    state.EscapeTimer = Mathf.Max(0f, state.EscapeTimer - dt);
                    Vector3 toEscape = state.EscapeWaypoint - wolfPos;
                    toEscape.y = 0f;
                    if (toEscape.sqrMagnitude > EscapeArrivalDistSqr)
                    {
                        targetSteerDir = toEscape.normalized;
                        rawSpeedCap = EscapeMaxSpeed;
                        hasDynamicThreat = true;
                        inImpactEscape = true;
                    }
                    else
                    {
                        state.EscapeTimer = 0f;
                    }
                }

                // 4) Priority 1: 24-Ray Context Map for moving orange blocks & rotating blue turnstiles
                if (!inImpactEscape)
                {
                    CollectNearbyObstacles(wolfPos, allBlocks, allTurnstiles);

                    if (_nearBlocks.Count > 0 || _nearTurnstiles.Count > 0)
                    {
                        float effectiveSpeed = Mathf.Max(MinEffectiveSpeed, Mathf.Max(_speed[i], patrolWalkSpeed));
                        float probeDist = Mathf.Clamp(effectiveSpeed * ProbeSpeedScale, MinProbeDist, MaxProbeDist);

                        float forwardDynClearT = EvaluateDynamicClearance(wolfPos, baseDir, probeDist);
                        if (forwardDynClearT < 0.99f)
                        {
                            hasDynamicThreat = true;
                            Vector3 prevDir = state.ContextChosenDir.sqrMagnitude > MinDirSqrMagnitude
                                ? state.ContextChosenDir
                                : baseDir;

                            SolveContextMap24(
                                wolfPos,
                                baseDir,
                                prevDir,
                                probeDist,
                                forwardDynClearT,
                                out targetSteerDir,
                                out rawSpeedCap);
                        }
                    }
                }

                // 5) Priority 2: Organic crowd flow alignment, rank-aware overtaking & lateral separation
                if (state.OvertakeCommitTimer > 0f)
                {
                    state.OvertakeCommitTimer = Mathf.Max(0f, state.OvertakeCommitTimer - dt);
                }

                if (!hasDynamicThreat)
                {
                    Vector3 crowdBias = sepSteerAccum;

                    if (hasLaneBlocker)
                    {
                        if (state.OvertakeCommitTimer <= 0f || state.PreferredOvertakeSign == 0)
                        {
                            int desiredSign = leftCrowdWeight <= rightCrowdWeight ? -1 : 1;
                            Vector3 testDir = (baseDir + rightOfBase * (desiredSign * 0.75f)).normalized;
                            if (NavMesh.Raycast(wolfPos, wolfPos + testDir * OvertakeWallCheckDist, out _, NavMesh.AllAreas))
                            {
                                Vector3 altDir = (baseDir - rightOfBase * (desiredSign * 0.75f)).normalized;
                                if (!NavMesh.Raycast(wolfPos, wolfPos + altDir * OvertakeWallCheckDist, out _, NavMesh.AllAreas))
                                {
                                    desiredSign = -desiredSign;
                                }
                            }

                            state.PreferredOvertakeSign = desiredSign;
                            state.OvertakeCommitTimer = OvertakeCommitDuration;
                        }

                        crowdBias += rightOfBase * (state.PreferredOvertakeSign * OvertakeSteerWeight);
                        isOvertaking = true;
                    }

                    // Blend gentle Boids alignment with nearby pack flow when crowded
                    Vector3 flowBase = baseDir;
                    if (alignWeightSum > 0.25f && alignFwdAccum.sqrMagnitude > 0.01f)
                    {
                        Vector3 avgFlow = alignFwdAccum.normalized;
                        float alignBlend = Mathf.Clamp01(localDensity * 0.45f) * FlowAlignmentWeight;
                        flowBase = Vector3.Slerp(baseDir, avgFlow, alignBlend);
                        flowBase.y = 0f;
                        if (flowBase.sqrMagnitude > 0.001f)
                        {
                            flowBase.Normalize();
                        }
                    }

                    // Keep only lateral component of crowdBias so separation never pulls a wolf backward against its path
                    float latBias = Vector3.Dot(crowdBias, rightOfBase);
                    if (Mathf.Abs(latBias) > 0.04f)
                    {
                        Vector3 lateralVec = rightOfBase * Mathf.Clamp(latBias, -1.15f, 1.15f);
                        Vector3 candidate = (flowBase + lateralVec).normalized;
                        targetSteerDir = Vector3.RotateTowards(baseDir, candidate, maxCrowdDeflectRad, 0f);
                        targetSteerDir.y = 0f;
                        targetSteerDir = targetSteerDir.sqrMagnitude > 0.0004f ? targetSteerDir.normalized : flowBase;
                    }
                    else
                    {
                        targetSteerDir = flowBase;
                    }
                }

                // 6) Continuous, smoothly filtered congestion & lane-contact speed regulation (zero stop-go flicker!)
                state.ForwardCongestion = Mathf.Lerp(state.ForwardCongestion, localDensity, 1f - Mathf.Exp(-6.5f * dt));
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                float targetSpeedCap = Mathf.Min(intent.DesiredSpeed, rawSpeedCap);

                float congestionStart = congestionLimit * CongestionOnsetScale;
                if (state.ForwardCongestion > congestionStart)
                {
                    float congT = Mathf.SmoothStep(
                        0f,
                        1f,
                        Mathf.InverseLerp(congestionStart, congestionStart + CongestionSlowSpan, state.ForwardCongestion));
                    float congCap = Mathf.Lerp(intent.DesiredSpeed, pureCorridorWalkSpeed, congT);
                    if (congCap < targetSpeedCap)
                    {
                        targetSpeedCap = congCap;
                    }
                }

                if (hasForwardContact && !hasDynamicThreat && forwardContactSpeedCap < targetSpeedCap)
                {
                    targetSpeedCap = forwardContactSpeedCap;
                }

                if (state.GaitSpeedCap > intent.DesiredSpeed + 5f || state.GaitSpeedCap <= 0.01f)
                {
                    state.GaitSpeedCap = targetSpeedCap;
                }
                else
                {
                    float capExpT = targetSpeedCap < state.GaitSpeedCap ? speedBrakeExpT : speedRelaxExpT;
                    state.GaitSpeedCap = Mathf.Lerp(state.GaitSpeedCap, targetSpeedCap, capExpT);
                }

                // 7) Smooth final steering direction
                Vector3 finalSteerDir;
                if (!hasDynamicThreat && !isOvertaking && sepSteerAccum.sqrMagnitude < 0.002f
                    && (state.ContextChosenDir.sqrMagnitude < MinDirSqrMagnitude
                        || Vector3.Dot(state.ContextChosenDir, targetSteerDir) > 0.996f))
                {
                    finalSteerDir = targetSteerDir;
                }
                else
                {
                    Vector3 prevDir = state.ContextChosenDir.sqrMagnitude > MinDirSqrMagnitude
                        ? state.ContextChosenDir
                        : baseDir;
                    float maxRot = hasDynamicThreat ? maxDynSteerRotateRad : maxCrowdSteerRotateRad;
                    finalSteerDir = Vector3.RotateTowards(prevDir, targetSteerDir, maxRot, 0f);
                    finalSteerDir.y = 0f;
                    finalSteerDir = finalSteerDir.sqrMagnitude > 0.0004f ? finalSteerDir.normalized : targetSteerDir;
                }

                state.ContextChosenDir = finalSteerDir;
                state.CorridorSteerScale = 1f;

                output.VelocityOffset = Vector3.zero;
                output.ContextSteerDir = finalSteerDir;
                output.HardDepenetration = frameDepen;
                output.SpeedCapMultiplier = 1f;
                output.TrafficSpeedCap = state.GaitSpeedCap;
                output.HasDynamicObstacleThreat = hasDynamicThreat;
                output.IsOvertakingClearFlank = isOvertaking;
                output.HasForwardContact = false; // already smoothly folded into state.GaitSpeedCap!
                output.ForwardContactSpeedCap = UnlimitedSpeedCap;
            }
        }

        private static float ComputeYieldFactor(
            float myDom,
            bool myAlpha,
            float myResist,
            float otherDom,
            bool otherAlpha,
            float otherResist)
        {
            float domDelta = Mathf.Clamp((otherDom - myDom) * 0.01f, -1f, 1f);
            float alphaDelta = (otherAlpha ? AlphaYieldBonus : 0f) - (myAlpha ? AlphaYieldBonus : 0f);
            float resistDelta = (otherResist - myResist) * 0.35f;
            float factor = BaseYieldFactor + domDelta * DominanceYieldInfluence + alphaDelta + resistDelta;
            // Anchored wolves (e.g. sleeping/eating with YieldResistance near 1.0) resist being pushed
            factor *= (1f - myResist * 0.75f);
            return Mathf.Clamp(factor, MinYieldFactor, MaxYieldFactor);
        }

        private void GrowSnapshotArrays(int newCapacity)
        {
            Array.Resize(ref _entities, newCapacity);
            Array.Resize(ref _pos, newCapacity);
            Array.Resize(ref _fwd, newCapacity);
            Array.Resize(ref _vel, newCapacity);
            Array.Resize(ref _speed, newCapacity);
            Array.Resize(ref _radius, newCapacity);
            Array.Resize(ref _lenFront, newCapacity);
            Array.Resize(ref _lenBack, newCapacity);
            Array.Resize(ref _dominance, newCapacity);
            Array.Resize(ref _personalSpace, newCapacity);
            Array.Resize(ref _yieldResistance, newCapacity);
            Array.Resize(ref _isAlpha, newCapacity);
            Array.Resize(ref _isMoving, newCapacity);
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

        private void SolveContextMap24(
            Vector3 wolfPos,
            Vector3 baseDir,
            Vector3 prevDir,
            float probeDist,
            float forwardDynClearT,
            out Vector3 bestDir,
            out float speedCap)
        {
            Vector3 rightOfBase = new Vector3(baseDir.z, 0f, -baseDir.x);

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

                float interest = RayCos[r];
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

        private float EvaluateDynamicClearance(Vector3 wolfPos, Vector3 rayDir, float probeDist)
        {
            float minClearT = 1f;
            Vector3 rayEnd = wolfPos + rayDir * probeDist;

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

            for (int t = 0; t < _nearTurnstiles.Count; t++)
            {
                RotatingTurnstile ts = _nearTurnstiles[t];
                Vector3 hubPos = ts.RotorTransform.position;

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
