using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Proactive obstacle dodging for stationary, idling, and sleeping wolves (Layer 4).
    /// Iterates strictly over stationary unordered wolves (It.Inc&lt;WolfTag, Position&gt;().Exc&lt;MoveOrderTag, MovingTag&gt;()).
    /// Detects approaching moving orange blocks and rotating blue turnstile blades, wakes the wolf cleanly
    /// by removing IdleState/RestState, and steps it aside onto a safe walkable NavMesh point.
    /// Zero GC allocations.
    /// </summary>
    public sealed class IdleObstacleDodgeEcsSystem : IProtoRunSystem
    {
        private const float BlockMinSpeedSqr = 0.09f; // 0.3 m/s
        private const float BlockLookaheadSeconds = 1.50f;
        private const float BlockBodyMarginMeters = 1.45f;
        private const float TurnstileMinSpinDegPerSec = 2.0f;
        private const float TurnstileDangerMarginMeters = 1.45f;
        private const float TurnstileExitExtraMeters = 2.0f;
        private const float DodgeDistanceMeters = 4.2f;
        private const float DodgeMinValidDistSqr = 0.64f;
        private const float DodgeSpeedMultiplier = 0.95f; // Pure Walk for tight ~0.5m turn radius instead of wide Trot arcs!
        private const float DodgeStoppingDistance = 0.45f;
        private const float AlphaBaseYieldResistance = 0.35f;

        private struct PendingDodge
        {
            public ProtoEntity Entity;
            public Vector3 TargetPosition;
        }

        private readonly WolfPackAspect _aspect;
        private readonly DynamicObstacleRegistry _obstacleRegistry;
        private readonly RuntimeBalanceService _balanceService;
        private readonly List<PendingDodge> _pendingDodges = new List<PendingDodge>(128);

        public IdleObstacleDodgeEcsSystem(
            WolfPackAspect aspect,
            DynamicObstacleRegistry obstacleRegistry,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void Run()
        {
            IReadOnlyList<MovingObstacle> blocks = _obstacleRegistry.MovingObstacles;
            IReadOnlyList<RotatingTurnstile> turnstiles = _obstacleRegistry.Turnstiles;
            if (blocks.Count == 0 && turnstiles.Count == 0)
            {
                return;
            }

            _pendingDodges.Clear();

            foreach (ProtoEntity entity in _aspect.StationaryUnorderedWolves)
            {
                Vector3 wolfPos = _aspect.Position.Get(entity).Value;

                if (TryFindBlockThreatDodge(wolfPos, blocks, out Vector3 blockDodgeTarget))
                {
                    _pendingDodges.Add(new PendingDodge { Entity = entity, TargetPosition = blockDodgeTarget });
                    continue;
                }

                if (TryFindTurnstileThreatDodge(wolfPos, turnstiles, out Vector3 tsDodgeTarget))
                {
                    _pendingDodges.Add(new PendingDodge { Entity = entity, TargetPosition = tsDodgeTarget });
                }
            }

            if (_pendingDodges.Count == 0)
            {
                return;
            }

            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;
            float baseWalkSpeed = Mathf.Max(1.0f, wolfBalance.PatrolWalkSpeed) * DodgeSpeedMultiplier;

            for (int i = 0; i < _pendingDodges.Count; i++)
            {
                PendingDodge item = _pendingDodges[i];
                ProtoEntity entity = item.Entity;

                // Pure ECS state transition: wake wolf from Idle / Rest and start local dodge walk
                if (_aspect.IdleState.Has(entity)) _aspect.IdleState.Del(entity);
                if (_aspect.RestState.Has(entity)) _aspect.RestState.Del(entity);
                if (_aspect.WanderState.Has(entity)) _aspect.WanderState.Del(entity);

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
                identity.PersonalSpaceScale = 1.0f;
                identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

                if (_aspect.AmbientAnimState.Has(entity))
                {
                    ref AmbientAnimState amb = ref _aspect.AmbientAnimState.Get(entity);
                    amb.IsLyingPose = false;
                }

                Vector3 wolfPos = _aspect.Position.Get(entity).Value;
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                intent.Destination = item.TargetPosition;
                intent.GroupTargetCenter = item.TargetPosition;
                intent.StoppingDistance = DodgeStoppingDistance;
                intent.DesiredSpeed = baseWalkSpeed * identity.SpeedMultiplier;
                intent.FlowFieldId = FlowFieldCache.InvalidFieldId;
                intent.IsSprint = false;
                intent.ClosestDistToGoal = float.MaxValue;

                ref SteeringState steer = ref _aspect.SteeringState.Get(entity);
                steer.IsPivotingInPlace = false;
                steer.LockedPivotSign = 0f;
                steer.SmoothedPathDir = Vector3.zero;
                steer.EscapeTimer = 0f;
                steer.StuckProgressTimer = 0f;
                steer.LastProgressPos = wolfPos;

                _aspect.ObstacleDodgeTag.GetOrAdd(entity);
                _aspect.MovingTag.GetOrAdd(entity);
            }

            _pendingDodges.Clear();
        }

        private bool TryFindBlockThreatDodge(
            Vector3 wolfPos,
            IReadOnlyList<MovingObstacle> blocks,
            out Vector3 dodgeTarget)
        {
            dodgeTarget = Vector3.zero;
            int count = blocks.Count;
            for (int k = 0; k < count; k++)
            {
                MovingObstacle block = blocks[k];
                if (block == null || !block.isActiveAndEnabled)
                {
                    continue;
                }

                Vector3 vel = block.CurrentVelocity;
                vel.y = 0f;
                float speedSqr = vel.sqrMagnitude;
                if (speedSqr < BlockMinSpeedSqr)
                {
                    continue;
                }

                Transform tr = block.transform;
                Vector3 obsPos = tr.position;
                Vector3 toWolf = wolfPos - obsPos;
                toWolf.y = 0f;

                float speed = Mathf.Sqrt(speedSqr);
                Vector3 velDir = vel / speed;
                float travelDist = speed * BlockLookaheadSeconds;

                Vector3 scale = tr.lossyScale;
                float blockHalfRadius = Mathf.Sqrt(scale.x * scale.x + scale.z * scale.z) * 0.5f;
                float broadR = blockHalfRadius + travelDist + BlockBodyMarginMeters;
                if (toWolf.sqrMagnitude > broadR * broadR)
                {
                    continue;
                }

                // Project wolf onto swept movement corridor of the block
                float along = Vector3.Dot(toWolf, velDir);
                if (along < -blockHalfRadius * 0.5f || along > travelDist + blockHalfRadius + BlockBodyMarginMeters)
                {
                    continue;
                }

                Vector3 perp = new Vector3(velDir.z, 0f, -velDir.x);
                float lateral = Vector3.Dot(toWolf, perp);
                float lateralDanger = blockHalfRadius + BlockBodyMarginMeters;
                if (Mathf.Abs(lateral) > lateralDanger)
                {
                    continue;
                }

                // Step cleanly perpendicular to the block's rail, preferring the side the wolf is already on
                float preferredSign = lateral >= 0f ? 1f : -1f;
                Vector3 primaryDir = perp * preferredSign;
                Vector3 secondaryDir = -primaryDir;

                if (TryPickClearDodgePoint(wolfPos, primaryDir, secondaryDir, DodgeDistanceMeters, out dodgeTarget))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryFindTurnstileThreatDodge(
            Vector3 wolfPos,
            IReadOnlyList<RotatingTurnstile> turnstiles,
            out Vector3 dodgeTarget)
        {
            dodgeTarget = Vector3.zero;
            int count = turnstiles.Count;
            for (int t = 0; t < count; t++)
            {
                RotatingTurnstile ts = turnstiles[t];
                if (ts == null || !ts.isActiveAndEnabled || ts.BladeTransforms == null)
                {
                    continue;
                }

                // Stopped turnstiles (0 deg/s) pose no sweeping threat to idling/sleeping wolves
                if (Mathf.Abs(ts.CurrentSpeedDegPerSec) < TurnstileMinSpinDegPerSec)
                {
                    continue;
                }

                Vector3 hubPos = ts.RotorTransform.position;
                Vector3 fromHub = wolfPos - hubPos;
                fromHub.y = 0f;
                float dangerR = ts.MaxBladeRadius + TurnstileDangerMarginMeters;
                float distSqr = fromHub.sqrMagnitude;
                if (distSqr > dangerR * dangerR)
                {
                    continue;
                }

                // Any stationary/sleeping wolf inside the swept disc of a spinning turnstile will be hit soon ->
                // step cleanly OUTSIDE the full swept radius immediately!
                float dist = Mathf.Sqrt(distSqr);
                Vector3 radialOut = dist > 0.05f ? fromHub / dist : Vector3.right;
                float spinDir = Mathf.Sign(ts.CurrentSpeedDegPerSec);
                Vector3 tangent = Vector3.Cross(Vector3.up * spinDir, radialOut).normalized;

                Vector3 primaryDir = (radialOut * 0.90f + tangent * 0.35f).normalized;
                Vector3 secondaryDir = (radialOut * 0.90f - tangent * 0.35f).normalized;
                float stepDist = Mathf.Max(DodgeDistanceMeters, (ts.MaxBladeRadius + TurnstileExitExtraMeters) - dist);

                if (TryPickClearDodgePoint(wolfPos, primaryDir, secondaryDir, stepDist, out dodgeTarget))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryPickClearDodgePoint(
            Vector3 origin,
            Vector3 primaryDir,
            Vector3 secondaryDir,
            float distance,
            out Vector3 target)
        {
            if (TrySampleWalkableStep(origin, primaryDir, distance, out target))
            {
                return true;
            }

            if (TrySampleWalkableStep(origin, secondaryDir, distance, out target))
            {
                return true;
            }

            return false;
        }

        private bool TrySampleWalkableStep(
            Vector3 origin,
            Vector3 dir,
            float distance,
            out Vector3 result)
        {
            Vector3 candidate = origin + dir * distance;
            if (NavMesh.Raycast(origin, candidate, out NavMeshHit wallHit, NavMesh.AllAreas))
            {
                candidate = Vector3.Lerp(origin, wallHit.position, 0.80f);
            }

            if (NavMesh.SamplePosition(candidate, out NavMeshHit navHit, 2.2f, NavMesh.AllAreas))
            {
                Vector3 chosen = PushDodgePointClearOfCorpses(navHit.position);
                Vector3 delta = chosen - origin;
                delta.y = 0f;
                if (delta.sqrMagnitude >= DodgeMinValidDistSqr)
                {
                    result = chosen;
                    return true;
                }
            }

            result = Vector3.zero;
            return false;
        }

        private Vector3 PushDodgePointClearOfCorpses(Vector3 candidate)
        {
            if (_aspect.CorpseMeat.Len() == 0)
            {
                return candidate;
            }

            const float minCorpseClearance = 1.65f;
            const float minClearSqr = minCorpseClearance * minCorpseClearance;
            Vector3 adjusted = candidate;

            foreach (ProtoEntity corpse in _aspect.EdibleCorpses)
            {
                Vector3 corpsePos = _aspect.Position.Get(corpse).Value;
                Vector3 away = adjusted - corpsePos;
                away.y = 0f;
                float dSqr = away.sqrMagnitude;
                if (dSqr < minClearSqr)
                {
                    Vector3 pushDir = dSqr > 0.0004f ? away / Mathf.Sqrt(dSqr) : Vector3.right;
                    Vector3 nudged = corpsePos + pushDir * (minCorpseClearance + 0.25f);
                    if (NavMesh.SamplePosition(nudged, out NavMeshHit hit, 1.8f, NavMesh.AllAreas))
                    {
                        adjusted = hit.position;
                    }
                }
            }

            return adjusted;
        }
    }
}
