using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;

namespace WolfPack.Movement
{
    public sealed class CrowdSteeringSystem
    {
        private const int InitialAgentBufferCapacity = 64;
        private const int NeighborBufferCapacity = 32;

        private const float OvertakeCommitDuration = 0.75f;
        private const float NavMeshBakedEdgeOffset = 0.50f;
        private const float MinQueryRadiusThreshold = 0.05f;
        private const float MovingSpeedSqrThreshold = 0.04f;
        private const float DirectionEpsilonSqr = 0.001f;
        private const float DistanceEpsilonSqr = 0.0001f;
        private const float DistanceFallback = 0.01f;

        private const float FallbackBodyLengthFront = 1.28f;
        private const float FallbackBodyLengthBack = 1.15f;
        private const float FallbackBodyCapsuleRadius = 0.54f;
        private const float FallbackHardOverlapResolution = 0.88f;
        private const float MaxVisualScaleForQuery = 1.25f;
        private const float MinVisualScaleClamp = 0.8f;
        private const float MaxVisualScaleClamp = 1.35f;
        private const float FallbackCrowdDensityRadius = 3.8f;
        private const float FallbackOvertakeLookahead = 4.2f;

        private const float DefaultWallEdgeDistance = 4.0f;
        private const float MaxRequiredWallEdgeDist = 0.85f;
        private const float MaxWallPenetration = 0.45f;
        private const float WallClearanceWeightScale = 0.75f;
        private const float WallHardPushThreshold = 0.14f;
        private const float WallHardPushRate = 3.0f;

        private const float GoldenAngleRad = 2.399f;
        private const float ForwardBumpPenetrationThreshold = 0.04f;
        private const float ForwardBumpDotThreshold = 0.20f;
        private const float ForwardBumpYieldRatio = 0.90f;
        private const float ForwardBumpMinYieldSpeed = 1.65f;
        private const float HardOverlapPenetrationThreshold = 0.08f;
        private const float ForwardBumpLateralScale = 0.55f;
        private const float HardOverlapPushRate = 4.2f;
        private const float UnlimitedForwardContactCap = 999f;
        private const float RankDeficitNormalizeDivisor = 50f;

        private const float MinOvertakeLaneHalfWidth = 1.05f;
        private const float OvertakeLaneWidthRatio = 0.88f;
        private const float DensityMinForwardProj = 0.15f;
        private const float FlankPressureLateralThreshold = 0.15f;
        private const float OvertakeMinForwardProj = 0.35f;
        private const float OvertakeSlowerSpeedRatio = 0.88f;
        private const float OvertakeBaseWeight = 0.45f;
        private const float OvertakeFactorWeight = 0.55f;

        private const float PredictiveFutureMinSepSqrScale = 1.45f;
        private const float PredictiveUrgencyDistScale = 1.2f;
        private const float HeadOnDotThreshold = -0.50f;
        private const float HeadOnRightPassBias = 0.85f;

        private const float OvertakeUrgencyThreshold = 0.04f;
        private const float OvertakeMinGoalDistance = 1.25f;
        private const float OvertakeBlockerSidePenalty = 0.45f;
        private const float OvertakeScoreTieThreshold = 0.12f;
        private const float ClearFlankMaxPressure = 0.85f;
        private const float ClearFlankMinUrgency = 0.06f;
        private const float ClearFlankSpeedBonus = 0.12f;
        private const float PartialFlankMaxPressure = 1.1f;
        private const float PartialFlankSpeedBonus = 0.08f;
        private const float AlignmentOvertakeDampScale = 0.8f;

        private const float SprintRatioMinSpeed = 3.2f;
        private const float SprintRatioMaxSpeed = 7.2f;
        private const float CorridorWanderFadeMin = 0.85f;
        private const float CorridorWanderFadeMax = 2.0f;
        private const float SprintWanderMinScale = 0.24f;
        private const float PulseNoiseSeedOffset = 37.3f;
        private const float SprintPulseMinScale = 0.45f;
        private const float ForwardCongestionFullScale = 2.6f;
        private const float HungryCongestionResistance = 0.55f;
        private const float AlphaCongestionResistance = 0.72f;
        private const float DominanceNormalizeDivisor = 100f;

        private const float OvertakeCapBoostUrgency = 0.05f;
        private const float OvertakeCapBoost = 0.6f;
        private const float DynamicThreatCapBoost = 3.5f;
        private const float MinDynamicSteeringCap = 1.4f;
        private const float DynamicThreatSpeedCapRatio = 1.05f;
        private const float NormalSteeringSpeedCapRatio = 0.58f;
        private const float MovingHardSpeedMin = 0.70f;
        private const float MovingHardSpeedMax = 1.15f;
        private const float MovingHardSpeedLerpMin = 3.2f;
        private const float MovingHardSpeedLerpMax = 6.8f;
        private const float MovingMaxHardStep = 0.036f;
        private const float IdleMaxHardStep = 0.025f;
        private const float CorridorSteerMinScale = 0.42f;
        private const float CorridorSteerFadeMin = 0.75f;
        private const float CorridorSteerFadeMax = 2.2f;
        private const float ClearFlankOmegaCongestionDiscount = 0.54f;
        private const float ClearFlankAlphaCongestionDiscount = 0.36f;

        private const float MaxNormalSteeringSmoothRate = 4.6f;
        private const float UrgentSteeringSmoothRate = 11f;
        private const float LyingDownHardMoveScale = 0.30f;
        private const float HardMoveEpsilonSqr = 0.00001f;
        private const float MinDominanceYieldFactor = 0.25f;
        private const float MaxDominanceYieldFactor = 1.75f;

        private readonly struct SteeringFrameConfig
        {
            public readonly CrowdSteeringBalanceData Balance;
            public readonly float BodyFront;
            public readonly float BodyBack;
            public readonly float CapsuleRadius;
            public readonly float HardResolve;
            public readonly float WallClearanceMargin;
            public readonly float CapsuleQueryRadiusSqr;
            public readonly float DensityRadius;
            public readonly float OvertakeLookahead;
            public readonly float MaxQueryRadius;
            public readonly float MinSepSqr;
            public readonly float AvoidRadSqr;
            public readonly float AlignRadSqr;
            public readonly float HighRankRadSqr;
            public readonly float OvertakeLaneHalfWidth;

            public SteeringFrameConfig(in CrowdSteeringBalanceData balance)
            {
                Balance = balance;
                BodyFront = balance.BodyLengthFront > 0.1f ? balance.BodyLengthFront : FallbackBodyLengthFront;
                BodyBack = balance.BodyLengthBack > 0.1f ? balance.BodyLengthBack : FallbackBodyLengthBack;
                CapsuleRadius = balance.BodyCapsuleRadius > 0.1f ? balance.BodyCapsuleRadius : FallbackBodyCapsuleRadius;
                HardResolve = balance.HardOverlapResolution > 0.05f ? balance.HardOverlapResolution : FallbackHardOverlapResolution;
                WallClearanceMargin = Mathf.Max(0f, balance.WallClearanceMargin);

                float capsuleQueryRadius = (BodyFront + BodyBack + CapsuleRadius * 2f) * MaxVisualScaleForQuery;
                CapsuleQueryRadiusSqr = capsuleQueryRadius * capsuleQueryRadius;
                DensityRadius = balance.CrowdDensityRadius > 1.0f ? balance.CrowdDensityRadius : FallbackCrowdDensityRadius;
                OvertakeLookahead = balance.OvertakeLookaheadDistance > 1.0f ? balance.OvertakeLookaheadDistance : FallbackOvertakeLookahead;

                MaxQueryRadius = Mathf.Max(
                    capsuleQueryRadius,
                    Mathf.Max(
                        Mathf.Max(balance.AvoidanceRadius, balance.AlignmentRadius),
                        Mathf.Max(balance.HighRankAvoidanceRadius, Mathf.Max(DensityRadius, OvertakeLookahead))));

                MinSepSqr = balance.MinSeparationDistance * balance.MinSeparationDistance;
                AvoidRadSqr = balance.AvoidanceRadius * balance.AvoidanceRadius;
                AlignRadSqr = balance.AlignmentRadius * balance.AlignmentRadius;
                HighRankRadSqr = balance.HighRankAvoidanceRadius * balance.HighRankAvoidanceRadius;
                OvertakeLaneHalfWidth = Mathf.Max(MinOvertakeLaneHalfWidth, balance.MinSeparationDistance * OvertakeLaneWidthRatio);
            }
        }

        private readonly RuntimeBalanceService _balanceService;
        private readonly SpatialHashGrid _grid = new SpatialHashGrid();
        private readonly List<WolfSteeringSnapshot> _snapshots = new List<WolfSteeringSnapshot>(InitialAgentBufferCapacity);
        private readonly List<Vector3> _computedDisplacements = new List<Vector3>(InitialAgentBufferCapacity);
        private readonly List<Vector3> _hardCorrections = new List<Vector3>(InitialAgentBufferCapacity);
        private readonly List<float> _computedSpeedMultipliers = new List<float>(InitialAgentBufferCapacity);
        private readonly List<float> _computedCorridorScales = new List<float>(InitialAgentBufferCapacity);
        private readonly List<float> _computedForwardCongestions = new List<float>(InitialAgentBufferCapacity);
        private readonly List<bool> _computedDynamicThreats = new List<bool>(InitialAgentBufferCapacity);
        private readonly List<bool> _computedOvertakingClearFlanks = new List<bool>(InitialAgentBufferCapacity);
        private readonly List<bool> _computedForwardContacts = new List<bool>(InitialAgentBufferCapacity);
        private readonly List<float> _computedForwardContactCaps = new List<float>(InitialAgentBufferCapacity);
        private readonly List<int> _computedOvertakeSigns = new List<int>(InitialAgentBufferCapacity);
        private readonly List<float> _computedOvertakeTimers = new List<float>(InitialAgentBufferCapacity);
        private readonly List<int> _neighborIndicesBuffer = new List<int>(NeighborBufferCapacity);
        private readonly List<int> _densityQueryBuffer = new List<int>(NeighborBufferCapacity);
        private readonly DynamicObstacleAvoidanceSolver _dynamicObstacleSolver = new DynamicObstacleAvoidanceSolver();

        public CrowdSteeringSystem(RuntimeBalanceService balanceService)
        {
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public int CountAgentsNear(Vector3 worldPos, float radius)
        {
            if (_snapshots.Count == 0 || radius <= MinQueryRadiusThreshold)
            {
                return 0;
            }

            _grid.QueryNeighbors(worldPos, radius, _densityQueryBuffer);
            float radSqr = radius * radius;
            int count = 0;
            for (int i = 0; i < _densityQueryBuffer.Count; i++)
            {
                int idx = _densityQueryBuffer[i];
                if (idx < 0 || idx >= _snapshots.Count)
                {
                    continue;
                }

                Vector3 d = _snapshots[idx].Position - worldPos;
                d.y = 0f;
                if (d.sqrMagnitude <= radSqr)
                {
                    count++;
                }
            }

            return count;
        }

        public void RegisterDynamicObstacle(MovingObstacle obstacle) => _dynamicObstacleSolver.Register(obstacle);

        public void UnregisterDynamicObstacle(MovingObstacle obstacle) => _dynamicObstacleSolver.Unregister(obstacle);

        public void Tick(IReadOnlyList<MoveAgent> agents, float deltaTime, float elapsedTime)
        {
            int count = agents.Count;
            if (count == 0 || deltaTime <= 0f)
            {
                return;
            }

            CrowdSteeringBalanceData balance = _balanceService.Steering;
            SteeringFrameConfig frameCfg = new SteeringFrameConfig(in balance);

            ClearFrameBuffers(balance.SpatialCellSize);
            CaptureSnapshots(agents, count);

            for (int i = 0; i < count; i++)
            {
                EvaluateAgentSteering(i, in frameCfg, deltaTime, elapsedTime);
            }

            ApplySteeringOutputs(agents, count, in balance, deltaTime);
        }

        private void ClearFrameBuffers(float spatialCellSize)
        {
            _grid.SetCellSize(spatialCellSize);
            _grid.Clear();
            _snapshots.Clear();
            _computedDisplacements.Clear();
            _hardCorrections.Clear();
            _computedSpeedMultipliers.Clear();
            _computedCorridorScales.Clear();
            _computedForwardCongestions.Clear();
            _computedDynamicThreats.Clear();
            _computedOvertakingClearFlanks.Clear();
            _computedForwardContacts.Clear();
            _computedForwardContactCaps.Clear();
            _computedOvertakeSigns.Clear();
            _computedOvertakeTimers.Clear();
        }

        private void CaptureSnapshots(IReadOnlyList<MoveAgent> agents, int count)
        {
            for (int i = 0; i < count; i++)
            {
                MoveAgent agent = agents[i];
                Vector3 pos = agent.Position;
                Vector3 vel = agent.Velocity;
                vel.y = 0f;

                bool isMoving = agent.HasActiveDestination && !agent.IsPivotingInPlace && vel.sqrMagnitude > MovingSpeedSqrThreshold;
                WolfSteeringSnapshot snapshot = new WolfSteeringSnapshot(
                    pos,
                    vel,
                    agent.Forward,
                    agent.DesiredSpeed,
                    agent.VisualScale,
                    agent.Dominance,
                    agent.PerlinSeed,
                    agent.DistanceToGoal,
                    isMoving,
                    agent.IsDesperatelyHungry,
                    agent.PreferredOvertakeSign,
                    agent.OvertakeCommitTimer);

                _snapshots.Add(snapshot);
                _grid.Insert(i, pos);
            }
        }

        private void EvaluateAgentSteering(
            int selfIdx,
            in SteeringFrameConfig cfg,
            float deltaTime,
            float elapsedTime)
        {
            WolfSteeringSnapshot self = _snapshots[selfIdx];
            _grid.QueryNeighbors(self.Position, cfg.MaxQueryRadius, _neighborIndicesBuffer);

            Vector3 selfFwd = NormalizeHorizontalOrForward(self.Forward);
            Vector3 selfMoveDir = self.IsMoving ? self.Velocity.normalized : selfFwd;
            Vector3 selfRightDir = Vector3.Cross(Vector3.up, selfMoveDir);

            float selfScale = Mathf.Clamp(self.VisualScale, MinVisualScaleClamp, MaxVisualScaleClamp);
            float selfFrontLen = cfg.BodyFront * selfScale;
            float selfBackLen = cfg.BodyBack * selfScale;
            float selfCapRadius = cfg.CapsuleRadius * selfScale;
            Vector3 selfTail = self.Position - selfFwd * selfBackLen;
            Vector3 selfSnout = self.Position + selfFwd * selfFrontLen;

            Vector3 hardOverlapCorrection = Vector3.zero;
            Vector3 wallClearanceForce = ComputeWallClearance(
                self.Position,
                selfFwd,
                selfFrontLen,
                selfBackLen,
                selfCapRadius,
                in cfg,
                deltaTime,
                ref hardOverlapCorrection,
                out float wallEdgeDistance);

            Vector3 separationForce = Vector3.zero;
            Vector3 highRankAvoidanceForce = Vector3.zero;
            Vector3 predictiveAvoidanceForce = Vector3.zero;
            Vector3 alignmentSum = Vector3.zero;
            int alignmentCount = 0;

            float forwardCongestion = 0f;
            float leftFlankPressure = 0f;
            float rightFlankPressure = 0f;
            float strongestOvertakeUrgency = 0f;
            float blockerLateralBias = 0f;
            bool hasForwardContact = false;
            float forwardContactSpeedCap = UnlimitedForwardContactCap;

            for (int n = 0; n < _neighborIndicesBuffer.Count; n++)
            {
                int otherIdx = _neighborIndicesBuffer[n];
                if (otherIdx == selfIdx)
                {
                    continue;
                }

                WolfSteeringSnapshot other = _snapshots[otherIdx];
                Vector3 toSelf = self.Position - other.Position;
                toSelf.y = 0f;
                float sqrDist = toSelf.sqrMagnitude;
                float yieldFactor = ComputeDominanceYieldFactor(self.Dominance, other.Dominance, cfg.Balance.DominanceYieldBias);

                if (sqrDist < cfg.CapsuleQueryRadiusSqr)
                {
                    AccumulateCapsuleSeparation(
                        selfIdx,
                        otherIdx,
                        in self,
                        in other,
                        selfFwd,
                        selfMoveDir,
                        selfTail,
                        selfSnout,
                        selfCapRadius,
                        toSelf,
                        sqrDist,
                        yieldFactor,
                        in cfg,
                        deltaTime,
                        ref separationForce,
                        ref hardOverlapCorrection,
                        ref hasForwardContact,
                        ref forwardContactSpeedCap);
                }

                float rankDeficit = other.Dominance - self.Dominance;
                if (!self.IsDesperatelyHungry
                    && rankDeficit >= cfg.Balance.HighRankAvoidanceGap
                    && sqrDist < cfg.HighRankRadSqr
                    && sqrDist > DistanceEpsilonSqr)
                {
                    float dist = Mathf.Sqrt(sqrDist);
                    Vector3 awayDir = toSelf / dist;
                    if (self.IsMoving)
                    {
                        awayDir -= selfMoveDir * Vector3.Dot(awayDir, selfMoveDir);
                        if (awayDir.sqrMagnitude > DirectionEpsilonSqr)
                        {
                            awayDir.Normalize();
                        }
                    }

                    float proximity = 1f - Mathf.Clamp01(dist / cfg.Balance.HighRankAvoidanceRadius);
                    float rankScale = Mathf.Clamp01(rankDeficit / RankDeficitNormalizeDivisor);
                    highRankAvoidanceForce += awayDir * (proximity * rankScale * cfg.Balance.HighRankAvoidanceWeight);
                }

                if (!self.IsMoving)
                {
                    continue;
                }

                if (sqrDist > DistanceEpsilonSqr)
                {
                    AccumulateTrafficAndOvertakeMetrics(
                        in self,
                        in other,
                        selfMoveDir,
                        selfRightDir,
                        toSelf,
                        sqrDist,
                        in cfg,
                        ref forwardCongestion,
                        ref leftFlankPressure,
                        ref rightFlankPressure,
                        ref strongestOvertakeUrgency,
                        ref blockerLateralBias);
                }

                if (sqrDist < cfg.AvoidRadSqr)
                {
                    predictiveAvoidanceForce += ComputePredictiveAvoidance(
                        in self,
                        in other,
                        selfMoveDir,
                        selfRightDir,
                        yieldFactor,
                        in cfg);
                }

                if (other.IsMoving && sqrDist < cfg.AlignRadSqr)
                {
                    alignmentSum += other.Velocity.normalized;
                    alignmentCount++;
                }
            }

            Vector3 overtakeForce = ResolveOvertaking(
                in self,
                selfRightDir,
                strongestOvertakeUrgency,
                leftFlankPressure,
                rightFlankPressure,
                blockerLateralBias,
                hasForwardContact,
                cfg.Balance.OvertakeLateralWeight,
                deltaTime,
                out int nextOvertakeSign,
                out float nextOvertakeTimer,
                out float overtakingSpeedBonus,
                out bool isOvertakingClearFlank);

            Vector3 alignmentForce = Vector3.zero;
            if (self.IsMoving && alignmentCount > 0)
            {
                Vector3 alignDelta = (alignmentSum / alignmentCount) - selfMoveDir;
                alignDelta.y = 0f;
                float alignDamp = 1f - Mathf.Clamp01(strongestOvertakeUrgency * AlignmentOvertakeDampScale);
                alignmentForce = alignDelta * (cfg.Balance.AlignmentWeight * alignDamp);
            }

            Vector3 wanderForce = Vector3.zero;
            Vector3 dynamicObstacleAvoidForce = Vector3.zero;
            bool hasDynamicObstacleThreat = false;
            float finalSpeedMultiplier = 1f;

            if (self.IsMoving)
            {
                float sprintRatio = Mathf.InverseLerp(SprintRatioMinSpeed, SprintRatioMaxSpeed, self.DesiredSpeed);
                float goalFade = Mathf.Clamp01(self.DistanceToGoal / Mathf.Max(0.5f, cfg.Balance.WanderGoalFadeDistance));
                float corridorWanderFade = Mathf.InverseLerp(CorridorWanderFadeMin, CorridorWanderFadeMax, wallEdgeDistance);
                float lateralNoise = Mathf.PerlinNoise(self.PerlinSeed, elapsedTime * cfg.Balance.LateralWanderFrequency) * 2f - 1f;
                float sprintWanderScale = Mathf.Lerp(1.0f, SprintWanderMinScale, sprintRatio);
                wanderForce = selfRightDir * (lateralNoise * cfg.Balance.LateralWanderAmplitude * goalFade * corridorWanderFade * sprintWanderScale);

                float pulseNoise = Mathf.PerlinNoise(self.PerlinSeed + PulseNoiseSeedOffset, elapsedTime * cfg.Balance.SpeedPulseFrequency) * 2f - 1f;
                float sprintPulseScale = Mathf.Lerp(1.0f, SprintPulseMinScale, sprintRatio);
                float speedPulse = 1f + pulseNoise * cfg.Balance.SpeedPulseAmplitude * goalFade * sprintPulseScale;

                float congestionNorm = Mathf.Clamp01(forwardCongestion / ForwardCongestionFullScale);
                float aggressionFactor = self.IsDesperatelyHungry
                    ? HungryCongestionResistance
                    : Mathf.Lerp(1.0f, AlphaCongestionResistance, self.Dominance / DominanceNormalizeDivisor);
                float densitySpeed = Mathf.Lerp(
                    1f + Mathf.Max(0f, cfg.Balance.OpenSpaceSpeedBoost),
                    1f - Mathf.Clamp01(cfg.Balance.CrowdSlowdownMax) * aggressionFactor,
                    congestionNorm);

                float dynamicObsSlowdown = 1f;
                if (_dynamicObstacleSolver.HasObstacles)
                {
                    dynamicObstacleAvoidForce = _dynamicObstacleSolver.ComputeAvoidance(
                        self.Position,
                        selfMoveDir,
                        self.DesiredSpeed,
                        cfg.Balance.DynamicObstacleLookahead,
                        out hasDynamicObstacleThreat,
                        out dynamicObsSlowdown);
                }

                finalSpeedMultiplier = (densitySpeed + overtakingSpeedBonus) * speedPulse * dynamicObsSlowdown;
            }

            Vector3 targetSteering = separationForce
                                     + wallClearanceForce
                                     + highRankAvoidanceForce
                                     + predictiveAvoidanceForce
                                     + overtakeForce
                                     + alignmentForce
                                     + wanderForce
                                     + dynamicObstacleAvoidForce;
            targetSteering.y = 0f;

            float capBoost = (strongestOvertakeUrgency > OvertakeCapBoostUrgency ? OvertakeCapBoost : 0f)
                             + (hasDynamicObstacleThreat ? DynamicThreatCapBoost : 0f);
            float speedCapRatio = hasDynamicObstacleThreat ? DynamicThreatSpeedCapRatio : NormalSteeringSpeedCapRatio;
            float dynamicCap = self.IsMoving
                ? Mathf.Min(cfg.Balance.MaxSteeringSpeed + capBoost, Mathf.Max(MinDynamicSteeringCap, self.DesiredSpeed * speedCapRatio))
                : 0f;

            if (dynamicCap <= DirectionEpsilonSqr)
            {
                targetSteering = Vector3.zero;
            }
            else if (targetSteering.sqrMagnitude > dynamicCap * dynamicCap)
            {
                targetSteering = targetSteering.normalized * dynamicCap;
            }

            float hardSpeedLimit = self.IsMoving
                ? Mathf.Lerp(MovingHardSpeedMax, MovingHardSpeedMin, Mathf.InverseLerp(MovingHardSpeedLerpMin, MovingHardSpeedLerpMax, self.Velocity.magnitude))
                : MovingHardSpeedMin;
            float maxHardStep = self.IsMoving
                ? Mathf.Min(MovingMaxHardStep, hardSpeedLimit * deltaTime)
                : Mathf.Min(IdleMaxHardStep, MovingHardSpeedMin * deltaTime);
            if (hardOverlapCorrection.sqrMagnitude > maxHardStep * maxHardStep)
            {
                hardOverlapCorrection = hardOverlapCorrection.normalized * maxHardStep;
            }

            float corridorSteerScale = Mathf.Lerp(
                CorridorSteerMinScale,
                1.0f,
                Mathf.InverseLerp(CorridorSteerFadeMin, CorridorSteerFadeMax, wallEdgeDistance));

            float effectiveForwardCongestion = forwardCongestion;
            if (isOvertakingClearFlank)
            {
                float rankOvertakeDiscount = Mathf.Lerp(
                    ClearFlankOmegaCongestionDiscount,
                    ClearFlankAlphaCongestionDiscount,
                    self.Dominance / DominanceNormalizeDivisor);
                effectiveForwardCongestion *= rankOvertakeDiscount;
            }

            _computedDisplacements.Add(targetSteering);
            _hardCorrections.Add(hardOverlapCorrection);
            _computedSpeedMultipliers.Add(finalSpeedMultiplier);
            _computedCorridorScales.Add(corridorSteerScale);
            _computedForwardCongestions.Add(effectiveForwardCongestion);
            _computedDynamicThreats.Add(hasDynamicObstacleThreat);
            _computedOvertakingClearFlanks.Add(isOvertakingClearFlank);
            _computedForwardContacts.Add(hasForwardContact);
            _computedForwardContactCaps.Add(forwardContactSpeedCap);
            _computedOvertakeSigns.Add(nextOvertakeSign);
            _computedOvertakeTimers.Add(nextOvertakeTimer);
        }

        private static Vector3 ComputeWallClearance(
            Vector3 position,
            Vector3 selfFwd,
            float selfFrontLen,
            float selfBackLen,
            float selfCapRadius,
            in SteeringFrameConfig cfg,
            float deltaTime,
            ref Vector3 hardOverlapCorrection,
            out float wallEdgeDistance)
        {
            wallEdgeDistance = DefaultWallEdgeDistance;
            if (!NavMesh.FindClosestEdge(position, out NavMeshHit edgeHit, NavMesh.AllAreas))
            {
                return Vector3.zero;
            }

            wallEdgeDistance = edgeHit.distance;
            Vector3 edgeNormal = edgeHit.normal;
            edgeNormal.y = 0f;
            if (edgeNormal.sqrMagnitude <= DirectionEpsilonSqr)
            {
                return Vector3.zero;
            }

            edgeNormal.Normalize();
            float fwdDotNormal = Vector3.Dot(selfFwd, edgeNormal);
            float axialExtent = fwdDotNormal < 0f ? selfFrontLen : selfBackLen;
            float cosTheta = Mathf.Abs(fwdDotNormal);
            float sinTheta = Mathf.Sqrt(Mathf.Max(0f, 1f - cosTheta * cosTheta));
            float orientedReach = Mathf.Sqrt(
                axialExtent * axialExtent * cosTheta * cosTheta
                + selfCapRadius * selfCapRadius * sinTheta * sinTheta);

            float requiredEdgeDist = Mathf.Clamp(orientedReach + cfg.WallClearanceMargin - NavMeshBakedEdgeOffset, 0f, MaxRequiredWallEdgeDist);
            if (edgeHit.distance >= requiredEdgeDist)
            {
                return Vector3.zero;
            }

            float wallPen = Mathf.Min(requiredEdgeDist - edgeHit.distance, MaxWallPenetration);
            if (wallPen > WallHardPushThreshold)
            {
                hardOverlapCorrection += edgeNormal * ((wallPen - WallHardPushThreshold) * WallHardPushRate * cfg.HardResolve * deltaTime);
            }

            return edgeNormal * (wallPen * cfg.Balance.SeparationWeight * WallClearanceWeightScale);
        }

        private static void AccumulateCapsuleSeparation(
            int selfIdx,
            int otherIdx,
            in WolfSteeringSnapshot self,
            in WolfSteeringSnapshot other,
            Vector3 selfFwd,
            Vector3 selfMoveDir,
            Vector3 selfTail,
            Vector3 selfSnout,
            float selfCapRadius,
            Vector3 toSelf,
            float sqrDist,
            float yieldFactor,
            in SteeringFrameConfig cfg,
            float deltaTime,
            ref Vector3 separationForce,
            ref Vector3 hardOverlapCorrection,
            ref bool hasForwardContact,
            ref float forwardContactSpeedCap)
        {
            Vector3 otherFwd = NormalizeHorizontalOrForward(other.Forward);
            float otherScale = Mathf.Clamp(other.VisualScale, MinVisualScaleClamp, MaxVisualScaleClamp);
            Vector3 otherTail = other.Position - otherFwd * (cfg.BodyBack * otherScale);
            Vector3 otherSnout = other.Position + otherFwd * (cfg.BodyFront * otherScale);

            Geometry2D.ClosestPointsBetweenSegmentsXZ(
                selfTail,
                selfSnout,
                otherTail,
                otherSnout,
                out Vector3 closestSelf,
                out Vector3 closestOther);

            Vector3 sepDelta = closestSelf - closestOther;
            sepDelta.y = 0f;
            float sepSqr = sepDelta.sqrMagnitude;
            float minCapsuleDist = selfCapRadius + cfg.CapsuleRadius * otherScale;
            if (sepSqr >= minCapsuleDist * minCapsuleDist)
            {
                return;
            }

            float sepDist = sepSqr > DistanceEpsilonSqr ? Mathf.Sqrt(sepSqr) : DistanceFallback;
            Vector3 pushDir;
            if (sepSqr > DistanceEpsilonSqr)
            {
                pushDir = sepDelta / sepDist;
            }
            else if (sqrDist > DistanceEpsilonSqr)
            {
                pushDir = toSelf / Mathf.Sqrt(sqrDist);
            }
            else
            {
                pushDir = new Vector3(Mathf.Cos(selfIdx * GoldenAngleRad + otherIdx), 0f, Mathf.Sin(selfIdx * GoldenAngleRad + otherIdx));
            }

            float penetration = minCapsuleDist - sepDist;
            bool isBumpingAhead = self.IsMoving
                                  && penetration > ForwardBumpPenetrationThreshold
                                  && Vector3.Dot(-toSelf, selfFwd) > ForwardBumpDotThreshold;
            if (isBumpingAhead)
            {
                hasForwardContact = true;
                float blockerFwdSpeed = Mathf.Max(0f, Vector3.Dot(other.Velocity, selfMoveDir));
                float yieldSpeed = Mathf.Clamp(blockerFwdSpeed * ForwardBumpYieldRatio, ForwardBumpMinYieldSpeed, self.DesiredSpeed);
                if (yieldSpeed < forwardContactSpeedCap)
                {
                    forwardContactSpeedCap = yieldSpeed;
                }
            }

            if (penetration > HardOverlapPenetrationThreshold)
            {
                float contactLateralScale = isBumpingAhead ? ForwardBumpLateralScale : 1.0f;
                hardOverlapCorrection += pushDir * ((penetration - HardOverlapPenetrationThreshold) * HardOverlapPushRate * cfg.HardResolve * contactLateralScale * deltaTime);
            }

            separationForce += pushDir * (penetration * cfg.Balance.SeparationWeight * yieldFactor);
        }

        private static void AccumulateTrafficAndOvertakeMetrics(
            in WolfSteeringSnapshot self,
            in WolfSteeringSnapshot other,
            Vector3 selfMoveDir,
            Vector3 selfRightDir,
            Vector3 toSelf,
            float sqrDist,
            in SteeringFrameConfig cfg,
            ref float forwardCongestion,
            ref float leftFlankPressure,
            ref float rightFlankPressure,
            ref float strongestOvertakeUrgency,
            ref float blockerLateralBias)
        {
            float dist = Mathf.Sqrt(sqrDist);
            Vector3 toOther = -toSelf;
            float forwardProj = Vector3.Dot(toOther, selfMoveDir);
            float lateralProj = Vector3.Dot(toOther, selfRightDir);

            if (forwardProj > DensityMinForwardProj && dist < cfg.DensityRadius)
            {
                float proximity = 1f - (dist / cfg.DensityRadius);
                float coneAlignment = Mathf.Clamp01(forwardProj / dist);
                forwardCongestion += proximity * coneAlignment;

                if (lateralProj < -FlankPressureLateralThreshold)
                {
                    leftFlankPressure += proximity;
                }
                else if (lateralProj > FlankPressureLateralThreshold)
                {
                    rightFlankPressure += proximity;
                }
            }

            if (cfg.Balance.OvertakeLateralWeight > 0.01f
                && forwardProj > OvertakeMinForwardProj
                && forwardProj < cfg.OvertakeLookahead
                && Mathf.Abs(lateralProj) < cfg.OvertakeLaneHalfWidth)
            {
                float otherForwardSpeed = Vector3.Dot(other.Velocity, selfMoveDir);
                bool otherIsSlower = !other.IsMoving || otherForwardSpeed < self.DesiredSpeed * OvertakeSlowerSpeedRatio;
                if (otherIsSlower)
                {
                    float speedAdvantage = Mathf.Clamp01((self.DesiredSpeed - Mathf.Max(0f, otherForwardSpeed)) / Mathf.Max(1.0f, self.DesiredSpeed));
                    float closeness = 1f - (forwardProj / cfg.OvertakeLookahead);
                    float laneOverlap = 1f - (Mathf.Abs(lateralProj) / cfg.OvertakeLaneHalfWidth);
                    float urgency = closeness
                                    * (OvertakeBaseWeight + OvertakeFactorWeight * laneOverlap)
                                    * (OvertakeBaseWeight + OvertakeFactorWeight * speedAdvantage);
                    if (urgency > strongestOvertakeUrgency)
                    {
                        strongestOvertakeUrgency = urgency;
                        blockerLateralBias = lateralProj;
                    }
                }
            }
        }

        private static Vector3 ComputePredictiveAvoidance(
            in WolfSteeringSnapshot self,
            in WolfSteeringSnapshot other,
            Vector3 selfMoveDir,
            Vector3 selfRightDir,
            float yieldFactor,
            in SteeringFrameConfig cfg)
        {
            Vector3 futureSelf = self.Position + self.Velocity * cfg.Balance.PredictiveLookaheadTime;
            Vector3 futureOther = other.Position + other.Velocity * cfg.Balance.PredictiveLookaheadTime;
            Vector3 futureDelta = futureSelf - futureOther;
            futureDelta.y = 0f;
            float futureSqr = futureDelta.sqrMagnitude;
            if (futureSqr >= cfg.MinSepSqr * PredictiveFutureMinSepSqrScale)
            {
                return Vector3.zero;
            }

            float futureDist = futureSqr > DistanceEpsilonSqr ? Mathf.Sqrt(futureSqr) : DistanceFallback;
            Vector3 evadeDir = futureSqr > DistanceEpsilonSqr ? futureDelta / futureDist : selfRightDir;
            float urgency = 1f - Mathf.Clamp01(futureDist / (cfg.Balance.MinSeparationDistance * PredictiveUrgencyDistScale));

            if (other.IsMoving && other.Velocity.sqrMagnitude > MovingSpeedSqrThreshold)
            {
                Vector3 otherMoveDir = other.Velocity.normalized;
                if (Vector3.Dot(selfMoveDir, otherMoveDir) < HeadOnDotThreshold)
                {
                    evadeDir = (evadeDir + selfRightDir * HeadOnRightPassBias).normalized;
                }
            }

            return evadeDir * (urgency * cfg.Balance.PredictiveAvoidanceWeight * yieldFactor);
        }

        private static Vector3 ResolveOvertaking(
            in WolfSteeringSnapshot self,
            Vector3 selfRightDir,
            float strongestOvertakeUrgency,
            float leftFlankPressure,
            float rightFlankPressure,
            float blockerLateralBias,
            bool hasForwardContact,
            float overtakeLateralWeight,
            float deltaTime,
            out int nextOvertakeSign,
            out float nextOvertakeTimer,
            out float overtakingSpeedBonus,
            out bool isOvertakingClearFlank)
        {
            nextOvertakeSign = self.PreferredOvertakeSign;
            nextOvertakeTimer = Mathf.Max(0f, self.OvertakeCommitTimer - deltaTime);
            overtakingSpeedBonus = 0f;
            isOvertakingClearFlank = false;

            if (!self.IsMoving || strongestOvertakeUrgency <= OvertakeUrgencyThreshold || self.DistanceToGoal <= OvertakeMinGoalDistance)
            {
                if (nextOvertakeTimer <= 0f)
                {
                    nextOvertakeSign = 0;
                }

                return Vector3.zero;
            }

            if (nextOvertakeTimer <= 0f || nextOvertakeSign == 0)
            {
                float leftScore = leftFlankPressure + (blockerLateralBias < 0f ? OvertakeBlockerSidePenalty : 0f);
                float rightScore = rightFlankPressure + (blockerLateralBias > 0f ? OvertakeBlockerSidePenalty : 0f);
                if (Mathf.Abs(leftScore - rightScore) > OvertakeScoreTieThreshold)
                {
                    nextOvertakeSign = leftScore < rightScore ? -1 : 1;
                }
                else
                {
                    nextOvertakeSign = ((int)self.PerlinSeed % 2 == 0) ? 1 : -1;
                }

                nextOvertakeTimer = OvertakeCommitDuration;
            }

            float chosenFlankPressure = nextOvertakeSign < 0 ? leftFlankPressure : rightFlankPressure;
            if (chosenFlankPressure < ClearFlankMaxPressure && strongestOvertakeUrgency > ClearFlankMinUrgency && !hasForwardContact)
            {
                isOvertakingClearFlank = true;
                overtakingSpeedBonus = ClearFlankSpeedBonus * strongestOvertakeUrgency;
            }
            else if (chosenFlankPressure < PartialFlankMaxPressure)
            {
                overtakingSpeedBonus = PartialFlankSpeedBonus * strongestOvertakeUrgency;
            }

            return selfRightDir * (nextOvertakeSign * strongestOvertakeUrgency * overtakeLateralWeight);
        }

        private void ApplySteeringOutputs(
            IReadOnlyList<MoveAgent> agents,
            int count,
            in CrowdSteeringBalanceData balance,
            float deltaTime)
        {
            float smoothRate = Mathf.Min(balance.SteeringResponsiveness, MaxNormalSteeringSmoothRate);
            float normalLerpT = Mathf.Clamp01(smoothRate * deltaTime);
            float urgentLerpT = Mathf.Clamp01(UrgentSteeringSmoothRate * deltaTime);

            for (int i = 0; i < count; i++)
            {
                MoveAgent agent = agents[i];
                bool urgentThreat = _computedDynamicThreats[i];
                agent.SmoothedSteering = Vector3.Lerp(agent.SmoothedSteering, _computedDisplacements[i], urgentThreat ? urgentLerpT : normalLerpT);
                agent.CorridorSteerScale = _computedCorridorScales[i];
                agent.ForwardCongestion = _computedForwardCongestions[i];
                agent.HasDynamicObstacleThreat = urgentThreat;
                agent.IsOvertakingClearFlank = _computedOvertakingClearFlanks[i];
                agent.HasForwardContact = _computedForwardContacts[i];
                agent.ForwardContactSpeedCap = _computedForwardContactCaps[i];
                agent.PreferredOvertakeSign = _computedOvertakeSigns[i];
                agent.OvertakeCommitTimer = _computedOvertakeTimers[i];

                Vector3 hardMove = _hardCorrections[i];
                if (agent.IsLyingDown)
                {
                    hardMove *= LyingDownHardMoveScale;
                }

                if (hardMove.sqrMagnitude > HardMoveEpsilonSqr)
                {
                    agent.ApplySeparationOffset(hardMove);
                }

                agent.SetDynamicSpeedMultiplier(_computedSpeedMultipliers[i]);
            }
        }

        private static Vector3 NormalizeHorizontalOrForward(Vector3 direction)
        {
            direction.y = 0f;
            return direction.sqrMagnitude < DirectionEpsilonSqr ? Vector3.forward : direction.normalized;
        }

        private static float ComputeDominanceYieldFactor(float selfDominance, float otherDominance, float yieldBias)
        {
            float diff = (otherDominance - selfDominance) / DominanceNormalizeDivisor;
            return Mathf.Clamp(1f + diff * yieldBias, MinDominanceYieldFactor, MaxDominanceYieldFactor);
        }
    }
}
