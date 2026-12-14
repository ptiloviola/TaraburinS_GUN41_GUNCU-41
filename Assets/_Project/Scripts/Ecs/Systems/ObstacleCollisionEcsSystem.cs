using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Movement;

namespace WolfPack.Ecs
{
    public sealed class ObstacleCollisionEcsSystem : IProtoRunSystem
    {
        private const float WolfObstacleRadius = 0.62f;
        private const float BroadPhaseMargin = 0.55f;
        private const float TurnstileHubExcludeRadius = 1.65f;
        private const float TurnstileTangentGuideFactor = 0.35f;
        private const float MaxPushStepPerFrame = 0.38f;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        private readonly WolfPackAspect _aspect;
        private readonly DynamicObstacleRegistry _obstacleRegistry;

        public ObstacleCollisionEcsSystem(
            WolfPackAspect aspect,
            DynamicObstacleRegistry obstacleRegistry)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
        }

        public void Run()
        {
            IReadOnlyList<MovingObstacle> blocks = _obstacleRegistry.MovingObstacles;
            IReadOnlyList<RotatingTurnstile> turnstiles = _obstacleRegistry.Turnstiles;

            if (blocks.Count == 0 && turnstiles.Count == 0)
            {
                return;
            }

            // 1. Sliding orange blocks (MovingObstacle)
            for (int k = 0; k < blocks.Count; k++)
            {
                MovingObstacle block = blocks[k];
                if (block == null || !block.isActiveAndEnabled)
                {
                    continue;
                }

                Transform obsTr = block.transform;
                Vector3 obsPos = obsTr.position;
                Vector3 obsVel = block.CurrentVelocity;
                obsVel.y = 0f;

                Vector3 lossy = obsTr.lossyScale;
                float halfDiag = Mathf.Sqrt(lossy.x * lossy.x + lossy.z * lossy.z) * 0.5f;
                float broadR = halfDiag + WolfObstacleRadius + BroadPhaseMargin;
                float broadRSqr = broadR * broadR;

                foreach (ProtoEntity entity in _aspect.AllWolves)
                {
                    ref Position pos = ref _aspect.Position.Get(entity);
                    float dx = pos.Value.x - obsPos.x;
                    float dz = pos.Value.z - obsPos.z;
                    if (dx * dx + dz * dz > broadRSqr)
                    {
                        continue;
                    }

                    if (!Geometry2D.PushPointOutOfOrientedBoxXZ(
                            obsTr,
                            UnitCubeHalfExtents,
                            pos.Value,
                            WolfObstacleRadius,
                            obsVel,
                            out Vector3 push))
                    {
                        continue;
                    }

                    ApplyCleanObstaclePush(entity, ref pos, push);
                }
            }

            // 2. Rotating blue turnstile blades (RotatingTurnstile)
            for (int t = 0; t < turnstiles.Count; t++)
            {
                RotatingTurnstile ts = turnstiles[t];
                if (ts == null || !ts.isActiveAndEnabled || ts.BladeTransforms == null)
                {
                    continue;
                }

                Vector3 hubPos = ts.RotorTransform.position;
                float cullR = ts.MaxBladeRadius + WolfObstacleRadius + BroadPhaseMargin;
                float cullRSqr = cullR * cullR;
                float spinDir = Mathf.Abs(ts.CurrentSpeedDegPerSec) > 0.001f ? Mathf.Sign(ts.CurrentSpeedDegPerSec) : 1f;
                Transform[] blades = ts.BladeTransforms;

                foreach (ProtoEntity entity in _aspect.AllWolves)
                {
                    ref Position pos = ref _aspect.Position.Get(entity);
                    float hdx = pos.Value.x - hubPos.x;
                    float hdz = pos.Value.z - hubPos.z;
                    float radSqr = hdx * hdx + hdz * hdz;
                    if (radSqr > cullRSqr)
                    {
                        continue;
                    }

                    // Keep wolves out of the central blade-cross hub so Blade_A and Blade_B never trap them!
                    if (radSqr < TurnstileHubExcludeRadius * TurnstileHubExcludeRadius)
                    {
                        float r = Mathf.Sqrt(radSqr);
                        Vector3 radialOut = r > 0.001f
                            ? new Vector3(hdx / r, 0f, hdz / r)
                            : Vector3.right;
                        float radialPushDist = (TurnstileHubExcludeRadius - r) + 0.08f;
                        ApplyCleanObstaclePush(entity, ref pos, radialOut * radialPushDist);
                        hdx = pos.Value.x - hubPos.x;
                        hdz = pos.Value.z - hubPos.z;
                        radSqr = hdx * hdx + hdz * hdz;
                    }

                    Vector3 radiusVec = new Vector3(hdx, 0f, hdz);
                    Vector3 tangentHint = radSqr > 0.001f
                        ? Vector3.Cross(Vector3.up * spinDir, radiusVec).normalized
                        : Vector3.zero;

                    for (int b = 0; b < blades.Length; b++)
                    {
                        Transform bladeTr = blades[b];
                        if (bladeTr == null || !bladeTr.gameObject.activeInHierarchy)
                        {
                            continue;
                        }

                        if (!Geometry2D.PushPointOutOfOrientedBoxXZ(
                                bladeTr,
                                UnitCubeHalfExtents,
                                pos.Value,
                                WolfObstacleRadius,
                                tangentHint,
                                out Vector3 push))
                        {
                            continue;
                        }

                        // Exact OOP RotatingTurnstile parity: clean OBB separation + gentle tangential guide
                        // (NO 6 m/s ice-rocket ExternalVelocity, NO 260 deg/s yaw tug-of-war against WolfLocomotion!)
                        Vector3 guidedPush = push + tangentHint * (push.magnitude * TurnstileTangentGuideFactor);
                        ApplyCleanObstaclePush(entity, ref pos, guidedPush);
                    }
                }
            }
        }

        private void ApplyCleanObstaclePush(ProtoEntity entity, ref Position pos, Vector3 push)
        {
            push.y = 0f;
            float magSqr = push.sqrMagnitude;
            if (magSqr < 0.000001f)
            {
                return;
            }

            if (magSqr > MaxPushStepPerFrame * MaxPushStepPerFrame)
            {
                push = push.normalized * MaxPushStepPerFrame;
            }

            Vector3 nextPos = pos.Value + push;
            if (NavMesh.SamplePosition(nextPos, out NavMeshHit hit, 2.2f, NavMesh.AllAreas))
            {
                pos.Value = hit.position;
            }
            else
            {
                pos.Value = nextPos;
            }

            // Gently trim forward speed only when pushing head-on into an obstacle; never fight heading.YawDeg directly!
            Vector3 pushDir = push.normalized;
            ref Velocity vel = ref _aspect.Velocity.Get(entity);
            ref Heading heading = ref _aspect.Heading.Get(entity);
            ref SteeringState steer = ref _aspect.SteeringState.Get(entity);
            steer.IsSprintGaitActive = false;
            steer.GaitHoldTimer = Mathf.Max(steer.GaitHoldTimer, 0.35f);

            if (Vector3.Dot(heading.Forward, pushDir) < -0.25f)
            {
                vel.ForwardSpeed = Mathf.Min(vel.ForwardSpeed, 1.8f);
            }
        }
    }
}
