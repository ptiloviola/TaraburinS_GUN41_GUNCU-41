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
        private readonly List<int> _computedOvertakeSigns = new List<int>(64);
        private readonly List<float> _computedOvertakeTimers = new List<float>(64);
        private readonly List<int> _neighborIndicesBuffer = new List<int>(32);

        public CrowdSteeringSystem(RuntimeBalanceService balanceService)
        {
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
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
                            hardOverlapCorrection += edgeNormal * (wallPen * 0.22f * hardResolve);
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
                            hardOverlapCorrection += pushDir * (penetration * 0.5f * hardResolve);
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

                    // 3) Asymmetric Predictive Collision Avoidance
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
                    // When passing on a relatively clear flank, add a slight surge so the overtake finishes briskly
                    if (chosenFlankPressure < 1.1f)
                    {
                        overtakingSpeedBonus = 0.10f * strongestOvertakeUrgency;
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
                float finalSpeedMultiplier = 1f;

                if (self.IsMoving)
                {
                    float goalFade = Mathf.Clamp01(self.DistanceToGoal / Mathf.Max(0.5f, balance.WanderGoalFadeDistance));
                    float corridorWanderFade = Mathf.InverseLerp(0.85f, 2.0f, wallEdgeDistance);
                    float lateralNoise = Mathf.PerlinNoise(self.PerlinSeed, elapsedTime * balance.LateralWanderFrequency) * 2f - 1f;
                    wanderForce = selfRightDir * (lateralNoise * balance.LateralWanderAmplitude * goalFade * corridorWanderFade);

                    float pulseNoise = Mathf.PerlinNoise(self.PerlinSeed + 37.3f, elapsedTime * balance.SpeedPulseFrequency) * 2f - 1f;
                    float speedPulse = 1f + pulseNoise * balance.SpeedPulseAmplitude * goalFade;

                    // Speed reacts smoothly to crowd density ahead: burst in open space, ease off in thick traffic
                    float congestionNorm = Mathf.Clamp01(forwardCongestion / 2.6f);
                    // High-rank or desperately hungry wolves resist congestion slowdown more aggressively
                    float aggressionFactor = self.IsDesperatelyHungry ? 0.55f : Mathf.Lerp(1.0f, 0.72f, self.Dominance / 100f);
                    float densitySpeed = Mathf.Lerp(
                        1f + Mathf.Max(0f, balance.OpenSpaceSpeedBoost),
                        1f - Mathf.Clamp01(balance.CrowdSlowdownMax) * aggressionFactor,
                        congestionNorm);

                    finalSpeedMultiplier = (densitySpeed + overtakingSpeedBonus) * speedPulse;
                }

                Vector3 targetSteering = separationForce
                                         + wallClearanceForce
                                         + highRankAvoidanceForce
                                         + predictiveAvoidanceForce
                                         + overtakeForce
                                         + alignmentForce
                                         + wanderForce;
                targetSteering.y = 0f;

                // Keep lateral steering bounded relative to forward speed to prevent sideways skating;
                // keep idle/lying wolves anchored
                float dynamicCap = self.IsMoving
                    ? Mathf.Min(balance.MaxSteeringSpeed + (strongestOvertakeUrgency > 0.05f ? 0.6f : 0f), Mathf.Max(0.95f, self.Velocity.magnitude * 0.36f))
                    : Mathf.Min(balance.MaxSteeringSpeed, 0.30f);

                if (targetSteering.sqrMagnitude > dynamicCap * dynamicCap)
                {
                    targetSteering = targetSteering.normalized * dynamicCap;
                }

                // Frame-rate independent, bounded depenetration (never catapults wolves out of dense packs,
                // and keeps pivoting/stationary wolves from being surfed sideways at 2.6 m/s)
                float maxHardStep = self.IsMoving
                    ? Mathf.Min(0.075f, 2.4f * deltaTime)
                    : Mathf.Min(0.04f, 1.15f * deltaTime);
                if (hardOverlapCorrection.sqrMagnitude > maxHardStep * maxHardStep)
                {
                    hardOverlapCorrection = hardOverlapCorrection.normalized * maxHardStep;
                }

                _computedDisplacements.Add(targetSteering);
                _hardCorrections.Add(hardOverlapCorrection);
                _computedSpeedMultipliers.Add(finalSpeedMultiplier);
                _computedOvertakeSigns.Add(nextOvertakeSign);
                _computedOvertakeTimers.Add(nextOvertakeTimer);
            }

            // Phase 3: Apply low-pass smoothed steering, overtake commitment & density-modulated speed
            float lerpT = Mathf.Clamp01(balance.SteeringResponsiveness * deltaTime);
            for (int i = 0; i < count; i++)
            {
                MoveAgent agent = agents[i];
                Vector3 smoothed = Vector3.Lerp(agent.SmoothedSteering, _computedDisplacements[i], lerpT);
                agent.SmoothedSteering = smoothed;
                agent.PreferredOvertakeSign = _computedOvertakeSigns[i];
                agent.OvertakeCommitTimer = _computedOvertakeTimers[i];

                Vector3 totalMove = smoothed * deltaTime + _hardCorrections[i];
                if (agent.IsLyingDown)
                {
                    // Don't slide sleeping wolves across the grass unless deeply overlapped
                    totalMove = _hardCorrections[i] * 0.35f;
                }

                if (totalMove.sqrMagnitude > 0.00001f)
                {
                    agent.ApplySeparationOffset(totalMove);
                }

                agent.SetDynamicSpeedMultiplier(_computedSpeedMultipliers[i]);
            }
        }

        private static float ComputeDominanceYieldFactor(float selfDominance, float otherDominance, float yieldBias)
        {
            float diff = (otherDominance - selfDominance) / 100f;
            float factor = 1f + diff * yieldBias;
            return Mathf.Clamp(factor, 0.25f, 1.75f);
        }
    }
}
