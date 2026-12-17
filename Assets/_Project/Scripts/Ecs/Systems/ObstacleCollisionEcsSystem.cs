using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Movement;

namespace WolfPack.Ecs
{
    public sealed class ObstacleCollisionEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float DefaultBodyRadius = 0.46f;
        private const float DefaultLengthFront = 0.65f;
        private const float DefaultLengthBack = 0.55f;
        private const float CenterRadiusMargin = 0.16f;
        private const float SnoutRadiusMargin = 0.14f;
        private const float TailRadiusMargin = 0.12f;
        private const float WolfSpineBroadphaseRadius = 1.85f;
        private const float BroadPhaseMargin = 0.55f;
        private const int SpineResolveIterations = 2;
        private const float TurnstileHubExcludeRadius = 1.85f;
        private const float TurnstileTangentGuideFactor = 0.35f;
        private const float MaxPushStepPerFrame = 0.55f;
        private const float EscapeManeuverDuration = 0.45f;
        private const float EscapeManeuverDistance = 2.4f;
        private const float ReverseStepPushSpeedThreshold = 0.55f;
        private const float ReverseStepBackwardDotThreshold = -0.35f;
        private const float EnemyBodyRadius = 0.80f;
        private const float FoodBodyRadius = 0.86f;
        private const float TargetSnoutClearanceMargin = 0.34f;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        private readonly WolfPackAspect _aspect;
        private readonly DynamicObstacleRegistry _obstacleRegistry;
        private readonly FlowFieldWorldMap _worldMap;

        public ObstacleCollisionEcsSystem(
            WolfPackAspect aspect,
            DynamicObstacleRegistry obstacleRegistry,
            FlowFieldWorldMap worldMap)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
            _worldMap = worldMap ?? throw new ArgumentNullException(nameof(worldMap));
        }

        public void Run()
        {
            IReadOnlyList<MovingObstacle> blocks = _obstacleRegistry.MovingObstacles;
            IReadOnlyList<RotatingTurnstile> turnstiles = _obstacleRegistry.Turnstiles;
            bool hasTargets = _aspect.EnemyTag.Len() > 0 || _aspect.FoodTag.Len() > 0;

            if (blocks.Count == 0 && turnstiles.Count == 0 && !hasTargets)
            {
                return;
            }

            float rawDt = Time.deltaTime;
            float dt = rawDt > 0.0001f ? Mathf.Min(rawDt, MaxSimDeltaTime) : 0.016f;

            // 1. Sliding orange blocks (MovingObstacle) — 3-point spine collision (snout, center, tail)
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
                float broadR = halfDiag + WolfSpineBroadphaseRadius + BroadPhaseMargin;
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

                    ref Heading heading = ref _aspect.Heading.Get(entity);
                    ref BodyCapsule cap = ref _aspect.BodyCapsule.Get(entity);
                    float bodyR = cap.Radius > 0.05f ? cap.Radius : DefaultBodyRadius;
                    float lenFront = cap.LengthFront > 0.05f ? cap.LengthFront : DefaultLengthFront;
                    float lenBack = cap.LengthBack > 0.05f ? cap.LengthBack : DefaultLengthBack;

                    Vector3 startPos = pos.Value;
                    bool hitAny = false;

                    for (int iter = 0; iter < SpineResolveIterations; iter++)
                    {
                        if (!TryPushWolfSpineOutOfObbXZ(
                                obsTr,
                                pos.Value,
                                heading.Forward,
                                lenFront,
                                lenBack,
                                bodyR,
                                obsVel,
                                out Vector3 push))
                        {
                            break;
                        }

                        ApplyNavClampedPositionPush(ref pos, push);
                        hitAny = true;
                    }

                    if (hitAny)
                    {
                        ApplyObstacleImpactReaction(entity, pos.Value - startPos, dt);
                    }
                }
            }

            // 2. Rotating blue turnstile blades (RotatingTurnstile) — 3-point spine collision
            for (int t = 0; t < turnstiles.Count; t++)
            {
                RotatingTurnstile ts = turnstiles[t];
                if (ts == null || !ts.isActiveAndEnabled || ts.BladeTransforms == null)
                {
                    continue;
                }

                Vector3 hubPos = ts.RotorTransform.position;
                float cullR = ts.MaxBladeRadius + WolfSpineBroadphaseRadius + BroadPhaseMargin;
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

                    ref Heading heading = ref _aspect.Heading.Get(entity);
                    ref BodyCapsule cap = ref _aspect.BodyCapsule.Get(entity);
                    float bodyR = cap.Radius > 0.05f ? cap.Radius : DefaultBodyRadius;
                    float lenFront = cap.LengthFront > 0.05f ? cap.LengthFront : DefaultLengthFront;
                    float lenBack = cap.LengthBack > 0.05f ? cap.LengthBack : DefaultLengthBack;

                    Vector3 startPos = pos.Value;
                    bool hitAny = false;

                    // Keep wolves (including snouts) out of the central blade-cross hub so Blade_A & Blade_B never trap them
                    if (radSqr < TurnstileHubExcludeRadius * TurnstileHubExcludeRadius)
                    {
                        float r = Mathf.Sqrt(radSqr);
                        Vector3 radialOut = r > 0.001f
                            ? new Vector3(hdx / r, 0f, hdz / r)
                            : Vector3.right;
                        float radialPushDist = (TurnstileHubExcludeRadius - r) + 0.08f;
                        ApplyNavClampedPositionPush(ref pos, radialOut * radialPushDist);
                        hitAny = true;

                        hdx = pos.Value.x - hubPos.x;
                        hdz = pos.Value.z - hubPos.z;
                        radSqr = hdx * hdx + hdz * hdz;
                    }

                    Vector3 radiusVec = new Vector3(hdx, 0f, hdz);
                    Vector3 tangentHint = radSqr > 0.001f
                        ? Vector3.Cross(Vector3.up * spinDir, radiusVec).normalized
                        : Vector3.zero;

                    for (int iter = 0; iter < SpineResolveIterations; iter++)
                    {
                        bool iterHit = false;
                        for (int b = 0; b < blades.Length; b++)
                        {
                            Transform bladeTr = blades[b];
                            if (bladeTr == null || !bladeTr.gameObject.activeInHierarchy)
                            {
                                continue;
                            }

                            if (!TryPushWolfSpineOutOfObbXZ(
                                    bladeTr,
                                    pos.Value,
                                    heading.Forward,
                                    lenFront,
                                    lenBack,
                                    bodyR,
                                    tangentHint,
                                    out Vector3 push))
                            {
                                continue;
                            }

                            // Clean OBB separation + gentle tangential guide (exact OOP parity)
                            Vector3 guidedPush = push + tangentHint * (push.magnitude * TurnstileTangentGuideFactor);
                            ApplyNavClampedPositionPush(ref pos, guidedPush);
                            hitAny = true;
                            iterHit = true;
                        }

                        if (!iterHit)
                        {
                            break;
                        }
                    }

                    if (hitAny)
                    {
                        ApplyObstacleImpactReaction(entity, pos.Value - startPos, dt);
                    }
                }
            }

            // 3. Solid circular depenetration around active Enemies & Food targets (keeps wolf snouts outside bodies!)
            if (_aspect.EnemyTag.Len() > 0)
            {
                foreach (ProtoEntity enemy in _aspect.ActiveEnemies)
                {
                    Vector3 targetPos = _aspect.Position.Get(enemy).Value;
                    PushWolvesOutOfTargetCircle(targetPos, EnemyBodyRadius);
                }
            }

            if (_aspect.FoodTag.Len() > 0)
            {
                foreach (ProtoEntity food in _aspect.ActiveFoods)
                {
                    Vector3 targetPos = _aspect.Position.Get(food).Value;
                    PushWolvesOutOfTargetCircle(targetPos, FoodBodyRadius);
                }
            }
        }

        private void PushWolvesOutOfTargetCircle(Vector3 targetPos, float targetRadius)
        {
            float broadR = targetRadius + WolfSpineBroadphaseRadius + 0.35f;
            float broadRSqr = broadR * broadR;

            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                ref Position pos = ref _aspect.Position.Get(entity);
                float dx = pos.Value.x - targetPos.x;
                float dz = pos.Value.z - targetPos.z;
                if (dx * dx + dz * dz > broadRSqr)
                {
                    continue;
                }

                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref BodyCapsule cap = ref _aspect.BodyCapsule.Get(entity);
                float bodyR = cap.Radius > 0.05f ? cap.Radius : DefaultBodyRadius;
                float lenFront = cap.LengthFront > 0.05f ? cap.LengthFront : DefaultLengthFront;

                // Check both body center AND protruding snout point against target cylinder
                Vector3 bestPush = Vector3.zero;
                float bestPushSqr = 0f;

                float centerMinDist = targetRadius + bodyR + CenterRadiusMargin;
                float cDistSqr = dx * dx + dz * dz;
                if (cDistSqr < centerMinDist * centerMinDist)
                {
                    float cDist = Mathf.Sqrt(cDistSqr);
                    Vector3 dir = cDist > 0.001f ? new Vector3(dx / cDist, 0f, dz / cDist) : -heading.Forward;
                    Vector3 push = dir * (centerMinDist - cDist);
                    float pSqr = push.sqrMagnitude;
                    if (pSqr > bestPushSqr)
                    {
                        bestPushSqr = pSqr;
                        bestPush = push;
                    }
                }

                Vector3 snoutPos = pos.Value + heading.Forward * lenFront;
                float sdx = snoutPos.x - targetPos.x;
                float sdz = snoutPos.z - targetPos.z;
                float snoutMinDist = targetRadius + bodyR + TargetSnoutClearanceMargin;
                float sDistSqr = sdx * sdx + sdz * sdz;
                if (sDistSqr < snoutMinDist * snoutMinDist)
                {
                    float sDist = Mathf.Sqrt(sDistSqr);
                    Vector3 dir = sDist > 0.001f ? new Vector3(sdx / sDist, 0f, sdz / sDist) : -heading.Forward;
                    Vector3 push = dir * (snoutMinDist - sDist);
                    float pSqr = push.sqrMagnitude;
                    if (pSqr > bestPushSqr)
                    {
                        bestPushSqr = pSqr;
                        bestPush = push;
                    }
                }

                if (bestPushSqr > 0.000001f)
                {
                    ApplyNavClampedPositionPush(ref pos, bestPush);
                }
            }
        }

        private static bool TryPushWolfSpineOutOfObbXZ(
            Transform obbTr,
            Vector3 centerPos,
            Vector3 forward,
            float lenFront,
            float lenBack,
            float bodyRadius,
            Vector3 pushHint,
            out Vector3 deepestPush)
        {
            deepestPush = Vector3.zero;
            float bestSqr = 0f;

            // 1) Center capsule core
            if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                    obbTr,
                    UnitCubeHalfExtents,
                    centerPos,
                    bodyRadius + CenterRadiusMargin,
                    pushHint,
                    out Vector3 centerPush))
            {
                float sqr = centerPush.sqrMagnitude;
                if (sqr > bestSqr)
                {
                    bestSqr = sqr;
                    deepestPush = centerPush;
                }
            }

            // 2) Head / snout point — prevents noses & chests clipping through blocks and blades!
            Vector3 snoutPos = centerPos + forward * lenFront;
            if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                    obbTr,
                    UnitCubeHalfExtents,
                    snoutPos,
                    bodyRadius + SnoutRadiusMargin,
                    pushHint,
                    out Vector3 snoutPush))
            {
                float sqr = snoutPush.sqrMagnitude;
                if (sqr > bestSqr)
                {
                    bestSqr = sqr;
                    deepestPush = snoutPush;
                }
            }

            // 3) Hindquarters / tail point — prevents rear legs & tails clipping through rotating blades!
            Vector3 tailPos = centerPos - forward * lenBack;
            if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                    obbTr,
                    UnitCubeHalfExtents,
                    tailPos,
                    bodyRadius + TailRadiusMargin,
                    pushHint,
                    out Vector3 tailPush))
            {
                float sqr = tailPush.sqrMagnitude;
                if (sqr > bestSqr)
                {
                    bestSqr = sqr;
                    deepestPush = tailPush;
                }
            }

            return bestSqr > 0.000001f;
        }

        private void ApplyNavClampedPositionPush(ref Position pos, Vector3 push)
        {
            push.y = 0f;
            float magSqr = push.sqrMagnitude;
            if (magSqr < 0.000001f)
            {
                return;
            }

            if (magSqr > MaxPushStepPerFrame * MaxPushStepPerFrame)
            {
                push = push * (MaxPushStepPerFrame / Mathf.Sqrt(magSqr));
            }

            Vector3 nextPos = pos.Value + push;
            float topY = _worldMap.SampleExactWalkableTopY(nextPos, pos.Value.y);
            if (topY - pos.Value.y <= 0.65f)
            {
                nextPos.y = topY;
            }

            if (NavMesh.SamplePosition(nextPos, out NavMeshHit hit, 2.2f, NavMesh.AllAreas))
            {
                Vector3 resolved = hit.position;
                if (topY - pos.Value.y <= 0.65f && resolved.y < topY)
                {
                    resolved.y = topY;
                }

                pos.Value = resolved;
            }
            else
            {
                pos.Value = nextPos;
            }
        }

        private void ApplyObstacleImpactReaction(ProtoEntity entity, Vector3 actualPush, float dt)
        {
            actualPush.y = 0f;
            float actualDist = actualPush.magnitude;
            if (actualDist < 0.0005f)
            {
                return;
            }

            Vector3 pushDir = actualPush / actualDist;
            float pushSpeed = actualDist / dt;

            ref Position pos = ref _aspect.Position.Get(entity);
            ref Velocity vel = ref _aspect.Velocity.Get(entity);
            ref Heading heading = ref _aspect.Heading.Get(entity);
            ref SteeringState steer = ref _aspect.SteeringState.Get(entity);
            steer.IsSprintGaitActive = false;
            steer.GaitHoldTimer = Mathf.Max(steer.GaitHoldTimer, 0.35f);

            // Feed real impact push into animator metrics so wolves step backward/react with paws
            // ONLY on genuine head-on backward pushes (no moonwalking on light sideways grazes!)
            float fwdDotPush = Vector3.Dot(heading.Forward, pushDir);
            float signedPushSpeed = pushSpeed * fwdDotPush;
            vel.RealWorldSpeed = Mathf.Max(vel.RealWorldSpeed, Mathf.Min(pushSpeed, 4.0f));

            if (fwdDotPush < ReverseStepBackwardDotThreshold)
            {
                float backSpd = Mathf.Min(-signedPushSpeed, 3.8f);
                vel.SignedForwardGroundSpeed = Mathf.Min(vel.SignedForwardGroundSpeed, -backSpd);
                vel.BackwardPushSpeed = Mathf.Max(vel.BackwardPushSpeed, backSpd);
                if (backSpd > ReverseStepPushSpeedThreshold)
                {
                    float targetRev = Mathf.Clamp01((backSpd - ReverseStepPushSpeedThreshold) / 1.4f);
                    vel.ReverseStepIntensity = Mathf.Max(vel.ReverseStepIntensity, targetRev);
                }

                vel.ForwardSpeed = Mathf.Min(vel.ForwardSpeed, 1.4f);
            }

            // Trigger a goal-aligned tangential bypass maneuver ONLY when no escape maneuver is already running
            // (eliminates continuous 180-deg reverse-spinning loops around moving blocks/turnstiles!).
            if (_aspect.MovingTag.Has(entity) && steer.EscapeTimer <= 0f)
            {
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
                Vector3 goalDir = guidance.DesiredPathDir.sqrMagnitude > 0.04f
                    ? guidance.DesiredPathDir
                    : heading.Forward;

                Vector3 perpA = new Vector3(pushDir.z, 0f, -pushDir.x);
                Vector3 goalTangent = Vector3.Dot(perpA, goalDir) >= 0f ? perpA : -perpA;
                Vector3 evadeDir = (pushDir * 0.45f + goalTangent * 0.85f).normalized;

                Vector3 escapeTarget = pos.Value + evadeDir * EscapeManeuverDistance;
                if (NavMesh.Raycast(pos.Value, escapeTarget, out NavMeshHit wallHit, NavMesh.AllAreas))
                {
                    escapeTarget = Vector3.Lerp(pos.Value, wallHit.position, 0.75f);
                }

                if (NavMesh.SamplePosition(escapeTarget, out NavMeshHit navEscape, 2.5f, NavMesh.AllAreas))
                {
                    steer.EscapeWaypoint = navEscape.position;
                    steer.EscapeTimer = EscapeManeuverDuration;
                }
            }
        }
    }
}
