using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;

namespace WolfPack.Ecs
{
    public sealed class CrowdSteeringEcsSystem : IProtoRunSystem
    {
        private const int InitialAgentCapacity = 600;
        private const float MaxHardDepenetrationSpeed = 3.2f;
        private const float MaxHardDepenetrationStep = 0.08f;
        private const float DensityConeDotThreshold = 0.25f;

        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly SpatialHashGrid _grid = new SpatialHashGrid();
        private readonly List<int> _neighborBuffer = new List<int>(64);

        private ProtoEntity[] _entities = new ProtoEntity[InitialAgentCapacity];
        private Vector3[] _positions = new Vector3[InitialAgentCapacity];
        private Vector3[] _forwards = new Vector3[InitialAgentCapacity];
        private Vector3[] _velocities = new Vector3[InitialAgentCapacity];
        private float[] _radii = new float[InitialAgentCapacity];
        private float[] _lengthsFront = new float[InitialAgentCapacity];
        private float[] _lengthsBack = new float[InitialAgentCapacity];
        private float[] _dominances = new float[InitialAgentCapacity];
        private float[] _wanderSeeds = new float[InitialAgentCapacity];
        private bool[] _isMoving = new bool[InitialAgentCapacity];

        public CrowdSteeringEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void Run()
        {
            float dt = Time.deltaTime;
            if (dt <= 0.0001f)
            {
                return;
            }

            ref readonly CrowdSteeringBalanceData cfg = ref _balanceService.Steering;
            _grid.SetCellSize(Mathf.Max(1.0f, cfg.SpatialCellSize));
            _grid.Clear();

            // Pass 1: Gather contiguous dense arrays & populate spatial hash grid (zero GC)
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

                _entities[count] = entity;
                _positions[count] = pos.Value;
                _forwards[count] = heading.Forward;
                _velocities[count] = vel.Value;
                _radii[count] = cap.Radius;
                _lengthsFront[count] = cap.LengthFront;
                _lengthsBack[count] = cap.LengthBack;
                _dominances[count] = id.Dominance;
                _wanderSeeds[count] = id.WanderSeed;
                _isMoving[count] = _aspect.MovingTag.Has(entity);

                _grid.Insert(count, pos.Value);
                count++;
            }

            if (count == 0)
            {
                return;
            }

            float minSep = Mathf.Max(0.5f, cfg.MinSeparationDistance);
            float minSepSqr = minSep * minSep;
            float alignRadius = Mathf.Max(1.0f, cfg.AlignmentRadius);
            float alignRadiusSqr = alignRadius * alignRadius;
            float densityRadius = Mathf.Max(1.5f, cfg.CrowdDensityRadius);
            float densityRadiusSqr = densityRadius * densityRadius;
            float queryRadius = Mathf.Max(minSep, Mathf.Max(alignRadius, densityRadius));
            float hardResolve = Mathf.Clamp01(cfg.HardOverlapResolution);
            float maxSteerSpeed = Mathf.Max(0.5f, cfg.MaxSteeringSpeed);
            float steerRespT = Mathf.Clamp01(cfg.SteeringResponsiveness * dt);
            float timeNow = Time.time;

            // Pass 2: Evaluate O(1) spatial-grid neighborhood forces per wolf
            for (int i = 0; i < count; i++)
            {
                ProtoEntity entity = _entities[i];
                Vector3 posA = _positions[i];
                Vector3 fwdA = _forwards[i];
                float radA = _radii[i];
                float domA = _dominances[i];
                bool movingA = _isMoving[i];

                Vector3 segA0 = posA - fwdA * _lengthsBack[i];
                Vector3 segA1 = posA + fwdA * _lengthsFront[i];

                Vector3 separationSum = Vector3.zero;
                Vector3 alignmentSum = Vector3.zero;
                Vector3 hardPushSum = Vector3.zero;
                int alignCount = 0;
                float forwardDensity = 0f;

                _grid.QueryNeighbors(posA, queryRadius, _neighborBuffer);
                int nCount = _neighborBuffer.Count;

                for (int n = 0; n < nCount; n++)
                {
                    int j = _neighborBuffer[n];
                    if (j == i)
                    {
                        continue;
                    }

                    Vector3 posB = _positions[j];
                    float dx = posA.x - posB.x;
                    float dz = posA.z - posB.z;
                    float distSqr = dx * dx + dz * dz;

                    // Broad-phase capsule overlap check
                    float radSum = radA + _radii[j];
                    float capsuleBroad = radSum + _lengthsFront[i] + _lengthsFront[j];
                    if (distSqr < capsuleBroad * capsuleBroad)
                    {
                        Vector3 fwdB = _forwards[j];
                        Vector3 segB0 = posB - fwdB * _lengthsBack[j];
                        Vector3 segB1 = posB + fwdB * _lengthsFront[j];

                        Geometry2D.ClosestPointsBetweenSegmentsXZ(segA0, segA1, segB0, segB1, out Vector3 cA, out Vector3 cB);
                        float cdx = cA.x - cB.x;
                        float cdz = cA.z - cB.z;
                        float cDistSqr = cdx * cdx + cdz * cdz;
                        if (cDistSqr < radSum * radSum)
                        {
                            float cDist = Mathf.Sqrt(cDistSqr);
                            float pen = radSum - cDist;
                            float nx;
                            float nz;
                            if (cDist > 0.001f)
                            {
                                nx = cdx / cDist;
                                nz = cdz / cDist;
                            }
                            else
                            {
                                float fallbackAngle = (i * 1.618f) % 6.28318f;
                                nx = Mathf.Cos(fallbackAngle);
                                nz = Mathf.Sin(fallbackAngle);
                            }

                            float yieldWeight = ComputeDominanceYield(domA, _dominances[j], cfg.DominanceYieldBias);
                            // Frame-rate independent depenetration so 120-300 FPS never causes sideways jitter/launching
                            float pushMag = pen * hardResolve * yieldWeight * Mathf.Clamp01(14f * dt);
                            hardPushSum.x += nx * pushMag;
                            hardPushSum.z += nz * pushMag;
                        }
                    }

                    // Soft separation
                    if (distSqr > 0.0004f && distSqr < minSepSqr)
                    {
                        float dist = Mathf.Sqrt(distSqr);
                        float strength = (minSep - dist) / minSep;
                        float yieldWeight = ComputeDominanceYield(domA, _dominances[j], cfg.DominanceYieldBias);
                        float w = strength * cfg.SeparationWeight * yieldWeight / dist;
                        separationSum.x += dx * w;
                        separationSum.z += dz * w;
                    }

                    // Pack alignment & forward crowd density (only needed when moving)
                    if (movingA)
                    {
                        if (_isMoving[j] && distSqr < alignRadiusSqr)
                        {
                            alignmentSum += _velocities[j];
                            alignCount++;
                        }

                        if (distSqr > 0.01f && distSqr < densityRadiusSqr)
                        {
                            float invDist = 1f / Mathf.Sqrt(distSqr);
                            float toBx = -dx * invDist;
                            float toBz = -dz * invDist;
                            float dotFwd = toBx * fwdA.x + toBz * fwdA.z;
                            if (dotFwd > DensityConeDotThreshold)
                            {
                                float prox = 1f - (Mathf.Sqrt(distSqr) / densityRadius);
                                forwardDensity += prox * dotFwd;
                            }
                        }
                    }
                }

                Vector3 rawSteer = separationSum;
                if (movingA && alignCount > 0 && cfg.AlignmentWeight > 0.001f)
                {
                    Vector3 avgVel = alignmentSum / alignCount;
                    rawSteer += (avgVel - _velocities[i]) * cfg.AlignmentWeight;
                }

                // Subtle organic lateral wander while moving far from destination
                if (movingA && cfg.LateralWanderAmplitude > 0.01f)
                {
                    float noise = Mathf.PerlinNoise(_wanderSeeds[i], timeNow * cfg.LateralWanderFrequency) * 2f - 1f;
                    Vector3 rightA = new Vector3(fwdA.z, 0f, -fwdA.x);
                    rawSteer += rightA * (noise * cfg.LateralWanderAmplitude * 0.45f);
                }

                rawSteer.y = 0f;
                if (rawSteer.sqrMagnitude > maxSteerSpeed * maxSteerSpeed)
                {
                    rawSteer = rawSteer.normalized * maxSteerSpeed;
                }

                float maxStepThisFrame = Mathf.Min(MaxHardDepenetrationStep, MaxHardDepenetrationSpeed * dt);
                if (hardPushSum.sqrMagnitude > maxStepThisFrame * maxStepThisFrame)
                {
                    hardPushSum = hardPushSum.normalized * maxStepThisFrame;
                }

                ref SteeringState state = ref _aspect.SteeringState.Get(entity);
                state.SmoothedSteering = Vector3.Lerp(state.SmoothedSteering, rawSteer, steerRespT);
                state.ForwardCongestion = Mathf.Lerp(state.ForwardCongestion, forwardDensity, Mathf.Clamp01(6f * dt));

                float speedCap = 1f;
                if (movingA)
                {
                    if (state.ForwardCongestion > 0.35f)
                    {
                        float slowT = Mathf.Clamp01((state.ForwardCongestion - 0.35f) / 2.2f);
                        speedCap = 1f - slowT * cfg.CrowdSlowdownMax;
                    }
                    else
                    {
                        speedCap = 1f + cfg.OpenSpaceSpeedBoost * 0.5f;
                    }
                }

                ref SteeringOutput output = ref _aspect.SteeringOutput.Get(entity);
                output.VelocityOffset = state.SmoothedSteering;
                output.HardDepenetration = hardPushSum;
                output.SpeedCapMultiplier = speedCap;
            }
        }

        private static float ComputeDominanceYield(float domA, float domB, float bias)
        {
            if (bias <= 0.001f)
            {
                return 0.5f;
            }

            float diff = Mathf.Clamp((domB - domA) / 80f, -1f, 1f);
            return Mathf.Clamp(0.5f + diff * 0.35f * bias, 0.15f, 0.85f);
        }

        private void GrowBuffers(int newCapacity)
        {
            Array.Resize(ref _entities, newCapacity);
            Array.Resize(ref _positions, newCapacity);
            Array.Resize(ref _forwards, newCapacity);
            Array.Resize(ref _velocities, newCapacity);
            Array.Resize(ref _radii, newCapacity);
            Array.Resize(ref _lengthsFront, newCapacity);
            Array.Resize(ref _lengthsBack, newCapacity);
            Array.Resize(ref _dominances, newCapacity);
            Array.Resize(ref _wanderSeeds, newCapacity);
            Array.Resize(ref _isMoving, newCapacity);
        }
    }
}
