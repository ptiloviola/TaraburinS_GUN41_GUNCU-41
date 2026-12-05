using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Balance;

namespace WolfPack.Movement
{
    public sealed class CrowdSteeringSystem
    {
        private readonly RuntimeBalanceService _balanceService;
        private readonly SpatialHashGrid _grid = new SpatialHashGrid();
        private readonly List<WolfSteeringSnapshot> _snapshots = new List<WolfSteeringSnapshot>(64);
        private readonly List<Vector3> _computedDisplacements = new List<Vector3>(64);
        private readonly List<Vector3> _hardCorrections = new List<Vector3>(64);
        private readonly List<float> _computedSpeedMultipliers = new List<float>(64);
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

            // Phase 1: Capture immutable Read-Only Snapshot & populate O(N) SpatialHashGrid
            for (int i = 0; i < count; i++)
            {
                MoveAgent agent = agents[i];
                Vector3 pos = agent.Position;
                Vector3 vel = agent.Velocity;
                vel.y = 0f;

                bool isMoving = agent.HasActiveDestination && vel.sqrMagnitude > 0.04f;
                WolfSteeringSnapshot snapshot = new WolfSteeringSnapshot(
                    pos,
                    vel,
                    agent.Forward,
                    agent.Dominance,
                    agent.PerlinSeed,
                    agent.DistanceToGoal,
                    isMoving,
                    agent.IsDesperatelyHungry);

                _snapshots.Add(snapshot);
                _grid.Insert(i, pos);
            }

            float bodyFront = balance.BodyLengthFront > 0.1f ? balance.BodyLengthFront : 1.0f;
            float bodyBack = balance.BodyLengthBack > 0.1f ? balance.BodyLengthBack : 0.85f;
            float capsuleRadius = balance.BodyCapsuleRadius > 0.1f ? balance.BodyCapsuleRadius : 0.44f;
            float hardResolve = balance.HardOverlapResolution > 0.05f ? balance.HardOverlapResolution : 0.72f;
            float combinedCapsuleDiameter = capsuleRadius * 2f;
            float capsuleQueryRadius = bodyFront + bodyBack + combinedCapsuleDiameter;

            float maxQueryRadius = Mathf.Max(
                capsuleQueryRadius,
                Mathf.Max(
                    balance.AvoidanceRadius,
                    Mathf.Max(balance.AlignmentRadius, balance.HighRankAvoidanceRadius)));

            // Phase 2: Compute steering forces & exact 2D oriented capsule-vs-capsule overlap (nose-to-tail)
            for (int i = 0; i < count; i++)
            {
                WolfSteeringSnapshot self = _snapshots[i];
                _grid.QueryNeighbors(self.Position, maxQueryRadius, _neighborIndicesBuffer);

                Vector3 selfFwd = self.Forward;
                selfFwd.y = 0f;
                if (selfFwd.sqrMagnitude < 0.001f) selfFwd = Vector3.forward;
                else selfFwd.Normalize();

                Vector3 selfTail = self.Position - selfFwd * bodyBack;
                Vector3 selfSnout = self.Position + selfFwd * bodyFront;

                Vector3 separationForce = Vector3.zero;
                Vector3 hardOverlapCorrection = Vector3.zero;
                Vector3 highRankAvoidanceForce = Vector3.zero;
                Vector3 predictiveAvoidanceForce = Vector3.zero;
                Vector3 alignmentSum = Vector3.zero;
                int alignmentCount = 0;

                float minSepSqr = balance.MinSeparationDistance * balance.MinSeparationDistance;
                float avoidRadSqr = balance.AvoidanceRadius * balance.AvoidanceRadius;
                float alignRadSqr = balance.AlignmentRadius * balance.AlignmentRadius;
                float highRankRadSqr = balance.HighRankAvoidanceRadius * balance.HighRankAvoidanceRadius;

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

                    // 1) Exact 2D Oriented Capsule-vs-Capsule Separation (Tail-to-Snout mesh bounds)
                    if (sqrDist < capsuleQueryRadius * capsuleQueryRadius)
                    {
                        Vector3 otherFwd = other.Forward;
                        otherFwd.y = 0f;
                        if (otherFwd.sqrMagnitude < 0.001f) otherFwd = Vector3.forward;
                        else otherFwd.Normalize();

                        Vector3 otherTail = other.Position - otherFwd * bodyBack;
                        Vector3 otherSnout = other.Position + otherFwd * bodyFront;

                        Algorithms.ClosestPointsBetweenSegmentsXZ(
                            selfTail, selfSnout,
                            otherTail, otherSnout,
                            out Vector3 closestSelf,
                            out Vector3 closestOther);

                        Vector3 sepDelta = closestSelf - closestOther;
                        sepDelta.y = 0f;
                        float sepSqr = sepDelta.sqrMagnitude;
                        float minCapsuleDist = combinedCapsuleDiameter;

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
                            // Direct position projection prevents deep nose/flank/tail penetration
                            hardOverlapCorrection += pushDir * (penetration * 0.5f * hardResolve);
                            separationForce += pushDir * (penetration * balance.SeparationWeight * yieldFactor);
                        }
                    }

                    // 1b) High-Rank Personal Space Avoidance: low-rank wolves yield laterally to high-rank alphas
                    // Desperately hungry wolves ignore rank fear and push through!
                    float rankDeficit = other.Dominance - self.Dominance;
                    if (!self.IsDesperatelyHungry && rankDeficit >= balance.HighRankAvoidanceGap && sqrDist < highRankRadSqr && sqrDist > 0.0001f)
                    {
                        float dist = Mathf.Sqrt(sqrDist);
                        Vector3 awayDir = toSelf / dist;
                        if (self.IsMoving)
                        {
                            // Keep avoidance lateral when moving so it never pushes the wolf backwards away from a command
                            Vector3 moveDir = self.Velocity.normalized;
                            awayDir -= moveDir * Vector3.Dot(awayDir, moveDir);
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

                    // 2) Asymmetric Predictive Collision Avoidance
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
                            Vector3 evadeDir = futureSqr > 0.0001f ? futureDelta / futureDist : Vector3.Cross(Vector3.up, self.Forward);
                            float urgency = 1f - Mathf.Clamp01(futureDist / (balance.MinSeparationDistance * 1.2f));
                            predictiveAvoidanceForce += evadeDir * (urgency * balance.PredictiveAvoidanceWeight * yieldFactor);
                        }
                    }

                    // 3) Pack Alignment (subtle heading harmony with moving packmates)
                    if (other.IsMoving && sqrDist < alignRadSqr)
                    {
                        alignmentSum += other.Velocity.normalized;
                        alignmentCount++;
                    }
                }

                Vector3 alignmentForce = Vector3.zero;
                if (self.IsMoving && alignmentCount > 0)
                {
                    Vector3 avgHeading = (alignmentSum / alignmentCount);
                    Vector3 selfHeading = self.Velocity.normalized;
                    Vector3 alignDelta = avgHeading - selfHeading;
                    alignDelta.y = 0f;
                    alignmentForce = alignDelta * balance.AlignmentWeight;
                }

                // 4) Continuous Perlin Noise Fluctuations (lateral wander + speed pulse, faded to 0 near goal)
                Vector3 wanderForce = Vector3.zero;
                float speedPulse = 1f;

                if (self.IsMoving)
                {
                    float goalFade = Mathf.Clamp01(self.DistanceToGoal / Mathf.Max(0.5f, balance.WanderGoalFadeDistance));
                    float lateralNoise = (Mathf.PerlinNoise(self.PerlinSeed, elapsedTime * balance.LateralWanderFrequency) * 2f - 1f);
                    Vector3 right = Vector3.Cross(Vector3.up, self.Velocity.normalized);
                    wanderForce = right * (lateralNoise * balance.LateralWanderAmplitude * goalFade);

                    float pulseNoise = (Mathf.PerlinNoise(self.PerlinSeed + 37.3f, elapsedTime * balance.SpeedPulseFrequency) * 2f - 1f);
                    speedPulse = 1f + pulseNoise * balance.SpeedPulseAmplitude * goalFade;
                }

                Vector3 targetSteering = separationForce + highRankAvoidanceForce + predictiveAvoidanceForce + alignmentForce + wanderForce;
                targetSteering.y = 0f;

                // Never let steering overpower movement or cause fast sliding while idle
                float dynamicCap = self.IsMoving
                    ? Mathf.Min(balance.MaxSteeringSpeed, Mathf.Max(1.2f, self.Velocity.magnitude * 0.45f))
                    : Mathf.Min(balance.MaxSteeringSpeed, 0.85f);

                if (targetSteering.sqrMagnitude > dynamicCap * dynamicCap)
                {
                    targetSteering = targetSteering.normalized * dynamicCap;
                }

                // Clamp single-frame hard overlap resolution so it never teleports wolves
                const float maxHardStep = 0.22f;
                if (hardOverlapCorrection.sqrMagnitude > maxHardStep * maxHardStep)
                {
                    hardOverlapCorrection = hardOverlapCorrection.normalized * maxHardStep;
                }

                _computedDisplacements.Add(targetSteering);
                _hardCorrections.Add(hardOverlapCorrection);
                _computedSpeedMultipliers.Add(speedPulse);
            }

            // Phase 3: Apply low-pass smoothed steering + hard capsule penetration resolution
            float lerpT = Mathf.Clamp01(balance.SteeringResponsiveness * deltaTime);
            for (int i = 0; i < count; i++)
            {
                MoveAgent agent = agents[i];
                Vector3 smoothed = Vector3.Lerp(agent.SmoothedSteering, _computedDisplacements[i], lerpT);
                agent.SmoothedSteering = smoothed;

                Vector3 totalMove = smoothed * deltaTime + _hardCorrections[i];
                if (totalMove.sqrMagnitude > 0.00001f)
                {
                    agent.ApplySeparationOffset(totalMove);
                }

                agent.SetDynamicSpeedMultiplier(_computedSpeedMultipliers[i]);
            }
        }

        private static float ComputeDominanceYieldFactor(float selfDominance, float otherDominance, float yieldBias)
        {
            // Difference in [-1, 1]: positive if other is more dominant -> self yields more
            float diff = (otherDominance - selfDominance) / 100f;
            float factor = 1f + diff * yieldBias;
            return Mathf.Clamp(factor, 0.25f, 1.75f);
        }
    }
}
