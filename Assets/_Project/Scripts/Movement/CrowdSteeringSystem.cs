using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;

namespace WolfPack.Movement
{
    public sealed class CrowdSteeringSystem
    {
        private const float OvertakeCommitDuration = 0.75f;
        private const float NavMeshBakedEdgeOffset = 0.50f;

        private readonly RuntimeBalanceService _balanceService;
        private readonly SpatialHashGrid _grid = new SpatialHashGrid();
        private readonly List<WolfSteeringSnapshot> _snapshots = new List<WolfSteeringSnapshot>(64);
        private readonly List<Vector3> _computedDisplacements = new List<Vector3>(64);
        private readonly List<Vector3> _hardCorrections = new List<Vector3>(64);
        private readonly List<float> _computedSpeedMultipliers = new List<float>(64);
        private readonly List<float> _computedCorridorScales = new List<float>(64);
        private readonly List<float> _computedForwardCongestions = new List<float>(64);
        private readonly List<bool> _computedDynamicThreats = new List<bool>(64);
        private readonly List<bool> _computedOvertakingClearFlanks = new List<bool>(64);
        private readonly List<bool> _computedForwardContacts = new List<bool>(64);
        private readonly List<float> _computedForwardContactCaps = new List<float>(64);
        private readonly List<int> _computedOvertakeSigns = new List<int>(64);
        private readonly List<float> _computedOvertakeTimers = new List<float>(64);
        private readonly List<int> _neighborIndicesBuffer = new List<int>(32);
        private readonly List<int> _densityQueryBuffer = new List<int>(32);
        private readonly List<MovingObstacle> _dynamicObstacles = new List<MovingObstacle>(8);

        public CrowdSteeringSystem(RuntimeBalanceService balanceService)
        {
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public int CountAgentsNear(Vector3 worldPos, float radius)
        {
            if (_snapshots.Count == 0 || radius <= 0.05f)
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

        public void RegisterDynamicObstacle(MovingObstacle obstacle)
        {
            if (obstacle != null && !_dynamicObstacles.Contains(obstacle))
            {
                _dynamicObstacles.Add(obstacle);
            }
        }

        public void UnregisterDynamicObstacle(MovingObstacle obstacle)
        {
            if (obstacle != null)
            {
                _dynamicObstacles.Remove(obstacle);
            }
        }

        public void Tick(IReadOnlyList<MoveAgent> agents, float deltaTime, float elapsedTime)
        {
            int count = agents.Count;
            if (count == 0 || deltaTime <= 0f)
            {
                return;
            }

            CrowdSteeringBalanceData balance = _balanceService.Steering;
            _grid.SetCellSize(balance.SpatialCellSize);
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

            // Phase 1: Capture immutable Read-Only Snapshot & populate O(N) SpatialHashGrid
            for (int i = 0; i < count; i++)
            {
                MoveAgent agent = agents[i];
                Vector3 pos = agent.Position;
                Vector3 vel = agent.Velocity;
                vel.y = 0f;

                bool isMoving = agent.HasActiveDestination && !agent.IsPivotingInPlace && vel.sqrMagnitude > 0.04f;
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

            float bodyFront = balance.BodyLengthFront > 0.1f ? balance.BodyLengthFront : 1.28f;
            float bodyBack = balance.BodyLengthBack > 0.1f ? balance.BodyLengthBack : 1.15f;
            float capsuleRadius = balance.BodyCapsuleRadius > 0.1f ? balance.BodyCapsuleRadius : 0.54f;
            float hardResolve = balance.HardOverlapResolution > 0.05f ? balance.HardOverlapResolution : 0.88f;
            float wallClearanceMargin = Mathf.Max(0f, balance.WallClearanceMargin);
            float maxScale = 1.25f;
            float capsuleQueryRadius = (bodyFront + bodyBack + capsuleRadius * 2f) * maxScale;

            float densityRadius = balance.CrowdDensityRadius > 1.0f ? balance.CrowdDensityRadius : 3.8f;
            float overtakeLookahead = balance.OvertakeLookaheadDistance > 1.0f ? balance.OvertakeLookaheadDistance : 4.2f;

            float maxQueryRadius = Mathf.Max(
                capsuleQueryRadius,
                Mathf.Max(
                    Mathf.Max(balance.AvoidanceRadius, balance.AlignmentRadius),
                    Mathf.Max(balance.HighRankAvoidanceRadius, Mathf.Max(densityRadius, overtakeLookahead))));

            // Phase 2: Compute steering forces, density-aware speed, active overtaking & capsule separation
            for (int i = 0; i < count; i++)
            {
                WolfSteeringSnapshot self = _snapshots[i];
                _grid.QueryNeighbors(self.Position, maxQueryRadius, _neighborIndicesBuffer);

                Vector3 selfFwd = self.Forward;
                selfFwd.y = 0f;
                if (selfFwd.sqrMagnitude < 0.001f) selfFwd = Vector3.forward;
                else selfFwd.Normalize();

                Vector3 selfMoveDir = self.IsMoving ? self.Velocity.normalized : selfFwd;
                Vector3 selfRightDir = Vector3.Cross(Vector3.up, selfMoveDir);

                float selfScale = Mathf.Clamp(self.VisualScale, 0.8f, 1.35f);
                float selfFrontLen = bodyFront * selfScale;
                float selfBackLen = bodyBack * selfScale;
                float selfCapRadius = capsuleRadius * selfScale;
                Vector3 selfTail = self.Position - selfFwd * selfBackLen;
                Vector3 selfSnout = self.Position + selfFwd * selfFrontLen;

                Vector3 separationForce = Vector3.zero;
                Vector3 hardOverlapCorrection = Vector3.zero;
                Vector3 wallClearanceForce = Vector3.zero;
                Vector3 highRankAvoidanceForce = Vector3.zero;
                float wallEdgeDistance = 4.0f;

                // 0) Oriented Snout & Tail Wall Clearance (prevents noses/tails clipping into static & dynamic obstacles)
                if (NavMesh.FindClosestEdge(self.Position, out NavMeshHit edgeHit, NavMesh.AllAreas))
                {
                    wallEdgeDistance = edgeHit.distance;
                    Vector3 edgeNormal = edgeHit.normal;
                    edgeNormal.y = 0f;
                    if (edgeNormal.sqrMagnitude > 0.001f)
                    {
                        edgeNormal.Normalize();
                        float fwdDotNormal = Vector3.Dot(selfFwd, edgeNormal);
                        float axialExtent = fwdDotNormal < 0f ? selfFrontLen : selfBackLen;
                        float cosTheta = Mathf.Abs(fwdDotNormal);
                        float sinTheta = Mathf.Sqrt(Mathf.Max(0f, 1f - cosTheta * cosTheta));
                        float orientedReach = Mathf.Sqrt(
                            axialExtent * axialExtent * cosTheta * cosTheta
                            + selfCapRadius * selfCapRadius * sinTheta * sinTheta);

                        float requiredEdgeDist = Mathf.Clamp(orientedReach + wallClearanceMargin - NavMeshBakedEdgeOffset, 0f, 0.85f);
                        float distFromEdge = edgeHit.distance;
                        if (distFromEdge < requiredEdgeDist)
                        {
                            float wallPen = Mathf.Min(requiredEdgeDist - distFromEdge, 0.45f);
                            wallClearanceForce = edgeNormal * (wallPen * balance.SeparationWeight * 0.75f);
                            if (wallPen > 0.14f)
                            {
                                hardOverlapCorrection += edgeNormal * ((wallPen - 0.14f) * 3.0f * hardResolve * deltaTime);
                            }
                        }
                    }
                }
                Vector3 predictiveAvoidanceForce = Vector3.zero;
                Vector3 alignmentSum = Vector3.zero;
                int alignmentCount = 0;

                float forwardCongestion = 0f;
                float leftFlankPressure = 0f;
                float rightFlankPressure = 0f;
                float strongestOvertakeUrgency = 0f;
                float blockerLateralBias = 0f;
                bool hasForwardContact = false;
                float forwardContactSpeedCap = 999f;

                float minSepSqr = balance.MinSeparationDistance * balance.MinSeparationDistance;
                float avoidRadSqr = balance.AvoidanceRadius * balance.AvoidanceRadius;
                float alignRadSqr = balance.AlignmentRadius * balance.AlignmentRadius;
                float highRankRadSqr = balance.HighRankAvoidanceRadius * balance.HighRankAvoidanceRadius;
                float overtakeLaneHalfWidth = Mathf.Max(1.05f, balance.MinSeparationDistance * 0.88f);

                for (int n = 0; n < _neighborIndicesBuffer.Count; n++)
                {
                    int otherIdx = _neighborIndicesBuffer[n];
                    if (otherIdx == i)
                    {
                        continue;
                    }

                    WolfSteeringSnapshot other = _snapshots[otherIdx];
                    Vector3 toSelf = self.Position - other.Position;
                    toSelf.y = 0f;
                    float sqrDist = toSelf.sqrMagnitude;

                    // Dominance yield factor: lower-dominance wolf yields much more than alpha
                    float yieldFactor = ComputeDominanceYieldFactor(self.Dominance, other.Dominance, balance.DominanceYieldBias);

                    // 1) Exact 2D Oriented Capsule-vs-Capsule Separation (Scale-aware Tail-to-Snout mesh bounds)
                    if (sqrDist < capsuleQueryRadius * capsuleQueryRadius)
                    {
                        Vector3 otherFwd = other.Forward;
                        otherFwd.y = 0f;
                        if (otherFwd.sqrMagnitude < 0.001f) otherFwd = Vector3.forward;
                        else otherFwd.Normalize();

                        float otherScale = Mathf.Clamp(other.VisualScale, 0.8f, 1.35f);
                        Vector3 otherTail = other.Position - otherFwd * (bodyBack * otherScale);
                        Vector3 otherSnout = other.Position + otherFwd * (bodyFront * otherScale);

                        Algorithms.ClosestPointsBetweenSegmentsXZ(
                            selfTail, selfSnout,
                            otherTail, otherSnout,
                            out Vector3 closestSelf,
                            out Vector3 closestOther);

                        Vector3 sepDelta = closestSelf - closestOther;
                        sepDelta.y = 0f;
                        float sepSqr = sepDelta.sqrMagnitude;
                        float minCapsuleDist = selfCapRadius + capsuleRadius * otherScale;

                        if (sepSqr < minCapsuleDist * minCapsuleDist)
                        {
                            float sepDist = sepSqr > 0.0001f ? Mathf.Sqrt(sepSqr) : 0.01f;
                            Vector3 pushDir;
                            if (sepSqr > 0.0001f)
                            {
                                pushDir = sepDelta / sepDist;
                            }
                            else if (sqrDist > 0.0001f)
                            {
                                pushDir = toSelf / Mathf.Sqrt(sqrDist);
                            }
                            else
                            {
                                pushDir = new Vector3(Mathf.Cos(i * 2.399f + otherIdx), 0f, Mathf.Sin(i * 2.399f + otherIdx));
                            }

                            float penetration = minCapsuleDist - sepDist;
                            bool isBumpingAhead = self.IsMoving
                                                  && penetration > 0.04f
                                                  && Vector3.Dot(-toSelf, selfFwd) > 0.20f;
                            if (isBumpingAhead)
                            {
                                hasForwardContact = true;
                                float blockerFwdSpeed = Mathf.Max(0f, Vector3.Dot(other.Velocity, selfMoveDir));
                                float yieldSpeed = Mathf.Clamp(blockerFwdSpeed * 0.90f, 1.65f, self.DesiredSpeed);
                                if (yieldSpeed < forwardContactSpeedCap)
                                {
                                    forwardContactSpeedCap = yieldSpeed;
                                }
                            }

                            if (penetration > 0.08f)
                            {
                                // When bumping into a wolf ahead, soften lateral shove and rely on forward speed-yield
                                // so wolves brake smoothly behind packmates instead of crab-sliding sideways!
                                float contactLateralScale = isBumpingAhead ? 0.55f : 1.0f;
                                hardOverlapCorrection += pushDir * ((penetration - 0.08f) * 4.2f * hardResolve * contactLateralScale * deltaTime);
                            }
                            separationForce += pushDir * (penetration * balance.SeparationWeight * yieldFactor);
                        }
                    }

                    // 1b) High-Rank Personal Space Avoidance: low-rank wolves yield laterally to high-rank alphas
                    float rankDeficit = other.Dominance - self.Dominance;
                    if (!self.IsDesperatelyHungry && rankDeficit >= balance.HighRankAvoidanceGap && sqrDist < highRankRadSqr && sqrDist > 0.0001f)
                    {
                        float dist = Mathf.Sqrt(sqrDist);
                        Vector3 awayDir = toSelf / dist;
                        if (self.IsMoving)
                        {
                            awayDir -= selfMoveDir * Vector3.Dot(awayDir, selfMoveDir);
                            if (awayDir.sqrMagnitude > 0.001f) awayDir.Normalize();
                        }

                        float proximity = 1f - Mathf.Clamp01(dist / balance.HighRankAvoidanceRadius);
                        float rankScale = Mathf.Clamp01(rankDeficit / 50f);
                        highRankAvoidanceForce += awayDir * (proximity * rankScale * balance.HighRankAvoidanceWeight);
                    }

                    if (!self.IsMoving)
                    {
                        continue;
                    }

                    // 2) Forward Crowd Density + Lane-Aware Active Overtaking (detect slower/stopped wolves blocking our lane)
                    if (sqrDist > 0.0001f)
                    {
                        float dist = Mathf.Sqrt(sqrDist);
                        Vector3 toOther = -toSelf;
                        float forwardProj = Vector3.Dot(toOther, selfMoveDir);
                        float lateralProj = Vector3.Dot(toOther, selfRightDir);

                        if (forwardProj > 0.15f && dist < densityRadius)
                        {
                            float proximity = 1f - (dist / densityRadius);
                            float coneAlignment = Mathf.Clamp01(forwardProj / dist);
                            float weight = proximity * coneAlignment;
                            forwardCongestion += weight;

                            if (lateralProj < -0.15f)
                            {
                                leftFlankPressure += proximity;
                            }
                            else if (lateralProj > 0.15f)
                            {
                                rightFlankPressure += proximity;
                            }
                        }

                        if (balance.OvertakeLateralWeight > 0.01f
                            && forwardProj > 0.35f
                            && forwardProj < overtakeLookahead
                            && Mathf.Abs(lateralProj) < overtakeLaneHalfWidth)
                        {
                            float otherForwardSpeed = Vector3.Dot(other.Velocity, selfMoveDir);
                            bool otherIsSlower = !other.IsMoving || otherForwardSpeed < self.DesiredSpeed * 0.88f;
                            if (otherIsSlower)
                            {
                                float speedAdvantage = Mathf.Clamp01((self.DesiredSpeed - Mathf.Max(0f, otherForwardSpeed)) / Mathf.Max(1.0f, self.DesiredSpeed));
                                float closeness = 1f - (forwardProj / overtakeLookahead);
                                float laneOverlap = 1f - (Mathf.Abs(lateralProj) / overtakeLaneHalfWidth);
                                float urgency = closeness * (0.45f + 0.55f * laneOverlap) * (0.45f + 0.55f * speedAdvantage);
                                if (urgency > strongestOvertakeUrgency)
                                {
                                    strongestOvertakeUrgency = urgency;
                                    blockerLateralBias = lateralProj;
                                }
                            }
                        }
                    }

                    // 3) Asymmetric Predictive Collision Avoidance + deterministic right-hand head-on passing
                    if (sqrDist < avoidRadSqr)
                    {
                        Vector3 futureSelf = self.Position + self.Velocity * balance.PredictiveLookaheadTime;
                        Vector3 futureOther = other.Position + other.Velocity * balance.PredictiveLookaheadTime;
                        Vector3 futureDelta = futureSelf - futureOther;
                        futureDelta.y = 0f;
                        float futureSqr = futureDelta.sqrMagnitude;

                        if (futureSqr < minSepSqr * 1.45f)
                        {
                            float futureDist = futureSqr > 0.0001f ? Mathf.Sqrt(futureSqr) : 0.01f;
                            Vector3 evadeDir = futureSqr > 0.0001f ? futureDelta / futureDist : selfRightDir;
                            float urgency = 1f - Mathf.Clamp01(futureDist / (balance.MinSeparationDistance * 1.2f));

                            // When two wolves meet head-on in a corridor, bias both slightly to their own right
                            // so they pass cleanly shoulder-to-shoulder instead of deadlocking nose-to-nose.
                            if (other.IsMoving && other.Velocity.sqrMagnitude > 0.04f)
                            {
                                Vector3 otherMoveDir = other.Velocity.normalized;
                                if (Vector3.Dot(selfMoveDir, otherMoveDir) < -0.50f)
                                {
                                    evadeDir = (evadeDir + selfRightDir * 0.85f).normalized;
                                }
                            }

                            predictiveAvoidanceForce += evadeDir * (urgency * balance.PredictiveAvoidanceWeight * yieldFactor);
                        }
                    }

                    // 4) Pack Alignment (subtle heading harmony with moving packmates)
                    if (other.IsMoving && sqrDist < alignRadSqr)
                    {
                        alignmentSum += other.Velocity.normalized;
                        alignmentCount++;
                    }
                }

                // Resolve lane-aware overtaking side with hysteresis (prevents left/right oscillation behind a slower wolf)
                Vector3 overtakeForce = Vector3.zero;
                int nextOvertakeSign = self.PreferredOvertakeSign;
                float nextOvertakeTimer = Mathf.Max(0f, self.OvertakeCommitTimer - deltaTime);
                float overtakingSpeedBonus = 0f;
                bool isOvertakingClearFlank = false;

                if (self.IsMoving && strongestOvertakeUrgency > 0.04f && self.DistanceToGoal > 1.25f)
                {
                    if (nextOvertakeTimer <= 0f || nextOvertakeSign == 0)
                    {
                        // Prefer the less crowded flank; nudge away from blocker's offset
                        float leftScore = leftFlankPressure + (blockerLateralBias < 0f ? 0.45f : 0f);
                        float rightScore = rightFlankPressure + (blockerLateralBias > 0f ? 0.45f : 0f);
                        if (Mathf.Abs(leftScore - rightScore) > 0.12f)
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
                    overtakeForce = selfRightDir * (nextOvertakeSign * strongestOvertakeUrgency * balance.OvertakeLateralWeight);
                    // When passing on a relatively clear flank, keep gallop alive and add a slight surge so faster/higher-rank wolves pass cleanly
                    if (chosenFlankPressure < 0.85f && strongestOvertakeUrgency > 0.06f && !hasForwardContact)
                    {
                        isOvertakingClearFlank = true;
                        overtakingSpeedBonus = 0.12f * strongestOvertakeUrgency;
                    }
                    else if (chosenFlankPressure < 1.1f)
                    {
                        overtakingSpeedBonus = 0.08f * strongestOvertakeUrgency;
                    }
                }
                else if (nextOvertakeTimer <= 0f)
                {
                    nextOvertakeSign = 0;
                }

                Vector3 alignmentForce = Vector3.zero;
                if (self.IsMoving && alignmentCount > 0)
                {
                    Vector3 avgHeading = alignmentSum / alignmentCount;
                    Vector3 alignDelta = avgHeading - selfMoveDir;
                    alignDelta.y = 0f;
                    // Soften alignment while actively overtaking so faster wolves break cleanly out of slow lines
                    float alignDamp = 1f - Mathf.Clamp01(strongestOvertakeUrgency * 0.8f);
                    alignmentForce = alignDelta * (balance.AlignmentWeight * alignDamp);
                }

                // 5) Continuous Perlin Noise Fluctuations + Density-Driven Speed Modulation
                Vector3 wanderForce = Vector3.zero;
                Vector3 dynamicObstacleAvoidForce = Vector3.zero;
                bool hasDynamicObstacleThreat = false;
                float finalSpeedMultiplier = 1f;

                if (self.IsMoving)
                {
                    float sprintRatio = Mathf.InverseLerp(3.2f, 7.2f, self.DesiredSpeed);
                    float goalFade = Mathf.Clamp01(self.DistanceToGoal / Mathf.Max(0.5f, balance.WanderGoalFadeDistance));
                    float corridorWanderFade = Mathf.InverseLerp(0.85f, 2.0f, wallEdgeDistance);
                    float lateralNoise = Mathf.PerlinNoise(self.PerlinSeed, elapsedTime * balance.LateralWanderFrequency) * 2f - 1f;
                    // Playful wander while patrolling/walking; calm focused stride while sprinting so open-field runners don't zig-zag
                    float sprintWanderScale = Mathf.Lerp(1.0f, 0.24f, sprintRatio);
                    wanderForce = selfRightDir * (lateralNoise * balance.LateralWanderAmplitude * goalFade * corridorWanderFade * sprintWanderScale);

                    float pulseNoise = Mathf.PerlinNoise(self.PerlinSeed + 37.3f, elapsedTime * balance.SpeedPulseFrequency) * 2f - 1f;
                    float sprintPulseScale = Mathf.Lerp(1.0f, 0.45f, sprintRatio);
                    float speedPulse = 1f + pulseNoise * balance.SpeedPulseAmplitude * goalFade * sprintPulseScale;

                    // Speed reacts smoothly to crowd density ahead: burst in open space, ease off in thick traffic
                    float congestionNorm = Mathf.Clamp01(forwardCongestion / 2.6f);
                    // High-rank or desperately hungry wolves resist congestion slowdown more aggressively
                    float aggressionFactor = self.IsDesperatelyHungry ? 0.55f : Mathf.Lerp(1.0f, 0.72f, self.Dominance / 100f);
                    float densitySpeed = Mathf.Lerp(
                        1f + Mathf.Max(0f, balance.OpenSpaceSpeedBoost),
                        1f - Mathf.Clamp01(balance.CrowdSlowdownMax) * aggressionFactor,
                        congestionNorm);

                    // 6) Predictive avoidance for non-carving MovingObstacles (e.g. sliding orange cubes)
                    // Gives running wolves real 4.5m vision around moving blocks without NavMesh carving storms!
                    float dynamicObsSlowdown = 1f;
                    if (_dynamicObstacles.Count > 0)
                    {
                        dynamicObstacleAvoidForce = ComputeDynamicObstacleAvoidance(
                            self.Position,
                            selfMoveDir,
                            self.DesiredSpeed,
                            balance.DynamicObstacleLookahead > 0.5f ? balance.DynamicObstacleLookahead : 6.8f,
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

                // Keep soft steering bounded for heading-based arc curving (never teleports wolves sideways)
                float capBoost = (strongestOvertakeUrgency > 0.05f ? 0.6f : 0f) + (hasDynamicObstacleThreat ? 3.5f : 0f);
                float dynamicCap = self.IsMoving
                    ? Mathf.Min(balance.MaxSteeringSpeed + capBoost, Mathf.Max(1.4f, self.DesiredSpeed * (hasDynamicObstacleThreat ? 1.05f : 0.58f)))
                    : 0f;

                if (dynamicCap <= 0.001f)
                {
                    targetSteering = Vector3.zero;
                }
                else if (targetSteering.sqrMagnitude > dynamicCap * dynamicCap)
                {
                    targetSteering = targetSteering.normalized * dynamicCap;
                }

                // Frame-rate independent, soft physical capsule depenetration ONLY for real mesh overlap.
                // Keep lateral shove gentler at sprint speeds so side-by-side sprinters never visibly crab-slide.
                float hardSpeedLimit = self.IsMoving
                    ? Mathf.Lerp(1.15f, 0.70f, Mathf.InverseLerp(3.2f, 6.8f, self.Velocity.magnitude))
                    : 0.70f;
                float maxHardStep = self.IsMoving
                    ? Mathf.Min(0.036f, hardSpeedLimit * deltaTime)
                    : Mathf.Min(0.025f, 0.70f * deltaTime);
                if (hardOverlapCorrection.sqrMagnitude > maxHardStep * maxHardStep)
                {
                    hardOverlapCorrection = hardOverlapCorrection.normalized * maxHardStep;
                }

                float corridorSteerScale = Mathf.Lerp(0.42f, 1.0f, Mathf.InverseLerp(0.75f, 2.2f, wallEdgeDistance));

                // Discount forward congestion when a faster/high-rank wolf has an open passing flank
                // so Alphas & faster wolves overtake in full gallop instead of dropping to walk behind slower packmates!
                float effectiveForwardCongestion = forwardCongestion;
                if (isOvertakingClearFlank)
                {
                    float rankOvertakeDiscount = Mathf.Lerp(0.54f, 0.36f, self.Dominance / 100f);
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

            // Phase 3: Feed low-pass smoothed steering into MoveAgent heading (non-holonomic arcing),
            // and ONLY apply positional depenetration for real physical capsule overlap!
            float smoothRate = Mathf.Min(balance.SteeringResponsiveness, 4.6f);
            float normalLerpT = Mathf.Clamp01(smoothRate * deltaTime);
            float urgentLerpT = Mathf.Clamp01(11f * deltaTime);
            for (int i = 0; i < count; i++)
            {
                MoveAgent agent = agents[i];
                bool urgentThreat = _computedDynamicThreats[i];
                Vector3 smoothed = Vector3.Lerp(agent.SmoothedSteering, _computedDisplacements[i], urgentThreat ? urgentLerpT : normalLerpT);
                agent.SmoothedSteering = smoothed;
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
                    hardMove *= 0.30f;
                }

                if (hardMove.sqrMagnitude > 0.00001f)
                {
                    agent.ApplySeparationOffset(hardMove);
                }

                agent.SetDynamicSpeedMultiplier(_computedSpeedMultipliers[i]);
            }
        }

        private Vector3 ComputeDynamicObstacleAvoidance(
            Vector3 wolfPos,
            Vector3 wolfMoveDir,
            float desiredSpeed,
            float maxLookahead,
            out bool hasThreat,
            out float speedScale)
        {
            hasThreat = false;
            speedScale = 1f;
            Vector3 totalAvoid = Vector3.zero;
            float clampedMax = Mathf.Clamp(maxLookahead, 2.5f, 12.0f);
            float lookaheadDist = Mathf.Clamp(desiredSpeed * 0.85f, Mathf.Min(3.0f, clampedMax), clampedMax);
            float lookaheadTime = lookaheadDist / Mathf.Max(2.0f, desiredSpeed);

            for (int k = 0; k < _dynamicObstacles.Count; k++)
            {
                MovingObstacle obs = _dynamicObstacles[k];
                if (obs == null || !obs.isActiveAndEnabled)
                {
                    continue;
                }

                Transform obsTr = obs.transform;
                Vector3 toObs = obsTr.position - wolfPos;
                toObs.y = 0f;
                if (toObs.sqrMagnitude > 196f) // > 14m broadphase reject
                {
                    continue;
                }

                Vector3 lossy = obsTr.lossyScale;
                float scaleX = Mathf.Max(0.1f, Mathf.Abs(lossy.x));
                float scaleZ = Mathf.Max(0.1f, Mathf.Abs(lossy.z));
                float halfWorldX = 0.5f * scaleX + 1.48f;
                float halfWorldZ = 0.5f * scaleZ + 1.48f;

                Vector3 obsVel = obs.CurrentVelocity;
                obsVel.y = 0f;

                float earliestHitT = 2f;
                for (int s = 0; s <= 5; s++)
                {
                    float frac = s * 0.20f;
                    Vector3 sampleWolf = wolfPos + wolfMoveDir * (lookaheadDist * frac);
                    Vector3 sampleObsCenter = obsTr.position + obsVel * (lookaheadTime * frac * 0.95f);
                    Vector3 delta = sampleWolf - sampleObsCenter;
                    Vector3 localDelta = Quaternion.Inverse(obsTr.rotation) * delta;
                    if (Mathf.Abs(localDelta.x) < halfWorldX && Mathf.Abs(localDelta.z) < halfWorldZ)
                    {
                        earliestHitT = frac;
                        break;
                    }
                }

                if (earliestHitT <= 1.0f)
                {
                    hasThreat = true;
                    Vector3 curLocal = Quaternion.Inverse(obsTr.rotation) * (wolfPos - obsTr.position);
                    Vector3 localObsVel = Quaternion.Inverse(obsTr.rotation) * obsVel;
                    float urgency = 1f - earliestHitT * 0.60f;
                    float pushOutMag = earliestHitT < 0.25f ? 0.68f : 0.48f;

                    // Steer cleanly along the blocking face toward the safer/trailing end (pass BEHIND a sliding block!)
                    Vector3 localSteer;
                    float penRatioX = Mathf.Abs(curLocal.x) / Mathf.Max(0.1f, halfWorldX);
                    float penRatioZ = Mathf.Abs(curLocal.z) / Mathf.Max(0.1f, halfWorldZ);
                    if (penRatioZ >= penRatioX)
                    {
                        float passSignX = Mathf.Abs(localObsVel.x) > 0.35f
                            ? (localObsVel.x > 0f ? -1f : 1f)
                            : (curLocal.x >= 0f ? 1f : -1f);
                        float pushOutZ = curLocal.z >= 0f ? pushOutMag : -pushOutMag;
                        localSteer = new Vector3(passSignX, 0f, pushOutZ).normalized;
                    }
                    else
                    {
                        float passSignZ = Mathf.Abs(localObsVel.z) > 0.35f
                            ? (localObsVel.z > 0f ? -1f : 1f)
                            : (curLocal.z >= 0f ? 1f : -1f);
                        float pushOutX = curLocal.x >= 0f ? pushOutMag : -pushOutMag;
                        localSteer = new Vector3(pushOutX, 0f, passSignZ).normalized;
                    }

                    Vector3 worldSteer = obsTr.rotation * localSteer;
                    worldSteer.y = 0f;
                    if (worldSteer.sqrMagnitude > 0.001f)
                    {
                        totalAvoid += worldSteer.normalized * (urgency * 9.2f);
                    }

                    if (earliestHitT < 0.45f)
                    {
                        speedScale = Mathf.Min(speedScale, Mathf.Lerp(0.55f, 0.88f, earliestHitT / 0.45f));
                    }
                }
            }

            return totalAvoid;
        }

        private static float ComputeDominanceYieldFactor(float selfDominance, float otherDominance, float yieldBias)
        {
            float diff = (otherDominance - selfDominance) / 100f;
            float factor = 1f + diff * yieldBias;
            return Mathf.Clamp(factor, 0.25f, 1.75f);
        }
    }
}
