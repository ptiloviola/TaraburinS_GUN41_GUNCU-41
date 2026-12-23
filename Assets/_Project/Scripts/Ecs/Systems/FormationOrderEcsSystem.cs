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
    public sealed class FormationOrderEcsSystem : IProtoRunSystem
    {
        private const float WedgeRankDepthScale = 0.9f;
        private const float WedgeRankWidthScale = 0.75f;
        private const float MinSpacing = 1.2f;
        private const float MinSwarmSlotSpacing = 2.10f;
        private const float GoldenAngleRadians = 2.39996323f;
        private const float SwarmSpiralRadiusScale = 0.78f;
        private const float MinCircleBaseRadius = 1.8f;
        private const float WallClampPullbackRatio = 0.85f;
        private const float SameDirectionContinueAngleDeg = 35f;
        private const float MinOrderVectorSqrMag = 0.01f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldCache _flowFieldCache;

        private readonly List<ProtoEntity> _orderedEntities = new List<ProtoEntity>(600);
        private readonly List<Vector3> _slotPositions = new List<Vector3>(600);
        private readonly bool[] _sourceTileMask;
        private readonly Comparison<ProtoEntity> _dominanceDescComparer;

        public FormationOrderEcsSystem(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldCache flowFieldCache)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
            _sourceTileMask = new bool[_flowFieldCache.Map.TotalTiles];
            _dominanceDescComparer = CompareByDominanceDesc;
        }

        public void Run()
        {
            if (_inputBuffer.TryConsumeCycleFormation())
            {
                int next = ((int)_worldState.CurrentFormation + 1) % EcsFormationLabels.FormationCount;
                _worldState.CurrentFormation = (EcsFormationType)next;
            }

            if (!_inputBuffer.TryConsumeMoveOrder(out EcsMoveOrderRequest request))
            {
                return;
            }

            _orderedEntities.Clear();
            if (request.ApplyToAllWolves)
            {
                foreach (ProtoEntity entity in _aspect.AllWolves)
                {
                    _orderedEntities.Add(entity);
                }
            }
            else
            {
                foreach (ProtoEntity entity in _aspect.SelectedWolves)
                {
                    _orderedEntities.Add(entity);
                }
            }

            int count = _orderedEntities.Count;
            if (count == 0)
            {
                return;
            }

            Vector3 sampledTarget = NavMeshQueryHelper.SampleNavMeshOrFallback(request.TargetWorldPosition, request.TargetWorldPosition);
            if (request.SpawnVisualMarker)
            {
                _worldState.SpawnOrderMarker(sampledTarget);
            }

            // Build occupied tile mask for Macro-A* corridor activation and acquire shared Flow Field ONCE for the entire group!
            Array.Clear(_sourceTileMask, 0, _sourceTileMask.Length);
            FlowFieldWorldMap map = _flowFieldCache.Map;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = _aspect.Position.Get(_orderedEntities[i]).Value;
                map.WorldToCellClamped(p, out int cx, out int cz);
                _sourceTileMask[map.CellToTileIndex(cx, cz)] = true;
            }

            int sharedFieldId = _flowFieldCache.AcquireOrGetField(sampledTarget, _sourceTileMask);

            ref readonly GroupMovementBalanceData groupBalance = ref _balanceService.Group;
            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;

            EcsFormationType formation = _worldState.CurrentFormation;
            if (formation == EcsFormationType.Wedge && count > 1)
            {
                _orderedEntities.Sort(_dominanceDescComparer);
            }

            Vector3 centroid = CalculateCentroid(_orderedEntities);
            Vector3 forward = request.HasCustomForward
                ? request.CustomForward
                : (sampledTarget - centroid);
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;

            ComputeFormationSlots(formation, _orderedEntities, centroid, sampledTarget, forward, in groupBalance, _slotPositions);

            int groupId = _worldState.NextGroupId++;
            // Exact OOP WolfMoveCommandState parity: single click = PatrolWalkSpeed * 1.25f, double click = SprintRunSpeed
            float baseSpeed = request.IsSprint ? wolfBalance.SprintRunSpeed : wolfBalance.PatrolWalkSpeed * 1.25f;
            OrderReactionWaveHelper.ComputeDistanceRange(_aspect, _orderedEntities, sampledTarget, out float waveMinDist, out float waveMaxDist);
            System.Random rng = _worldState.Rng;

            for (int i = 0; i < count; i++)
            {
                ProtoEntity entity = _orderedEntities[i];
                Vector3 slot = i < _slotPositions.Count ? _slotPositions[i] : sampledTarget;

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);

                bool wasAlreadyMoving = _aspect.MovingTag.Has(entity);
                Vector3 wolfPos = _aspect.Position.Get(entity).Value;

                bool keepTurnContinuity = false;
                if (wasAlreadyMoving)
                {
                    Vector3 prevToGoal = intent.Destination - wolfPos;
                    prevToGoal.y = 0f;
                    Vector3 nextToGoal = slot - wolfPos;
                    nextToGoal.y = 0f;
                    if (prevToGoal.sqrMagnitude > MinOrderVectorSqrMag
                        && nextToGoal.sqrMagnitude > MinOrderVectorSqrMag
                        && Vector3.Angle(prevToGoal, nextToGoal) < SameDirectionContinueAngleDeg)
                    {
                        keepTurnContinuity = true;
                    }
                }

                intent.Destination = slot;
                intent.GroupTargetCenter = sampledTarget;
                intent.StoppingDistance = Mathf.Max(0.35f, groupBalance.ArrivalThreshold);
                intent.DesiredSpeed = baseSpeed * identity.SpeedMultiplier;
                intent.FlowFieldId = sharedFieldId;
                intent.GroupId = groupId;
                intent.IsSprint = request.IsSprint;
                intent.ClosestDistToGoal = float.MaxValue;
                intent.ReactionDelay = OrderReactionWaveHelper.ComputeDelay(
                    in identity,
                    wolfPos,
                    sampledTarget,
                    waveMinDist,
                    waveMaxDist,
                    count,
                    in wolfBalance,
                    rng,
                    durationScale: keepTurnContinuity ? 0.35f : 1.0f);

                ref SteeringState steer = ref _aspect.SteeringState.Get(entity);
                steer.IsPivotingInPlace = false;
                steer.LockedTurnTimer = 0f;
                steer.LockedTurnTargetDir = Vector3.zero;
                steer.EscapeTimer = 0f;
                steer.StuckProgressTimer = 0f;
                steer.LastProgressPos = wolfPos;

                if (!keepTurnContinuity)
                {
                    // Preserve LockedPivotSign and SmoothedPathDir during same-direction double-click upgrades
                    // (Walk -> Sprint), but reset immediately on a genuinely new direction order!
                    steer.LockedPivotSign = 0f;
                    steer.SmoothedPathDir = Vector3.zero;
                }

                if (!wasAlreadyMoving)
                {
                    steer.GaitHoldTimer = 0f;
                }

                // Lying/sleeping wolf gets cleanly onto all four paws BEFORE horizontal movement starts (zero belly-sliding!)
                WolfLocomotionEcsSystem.TryBeginStandUpIfLying(_aspect, entity, isUrgentThreatOrSprint: request.IsSprint);

                // Pure ECS state transition: explicit ground order overrides Idle / Wander / Rest / Dodge / Combat / Howl
                if (_aspect.IdleState.Has(entity)) _aspect.IdleState.Del(entity);
                if (_aspect.WanderState.Has(entity)) _aspect.WanderState.Del(entity);
                if (_aspect.RestState.Has(entity)) _aspect.RestState.Del(entity);
                if (_aspect.ObstacleDodgeTag.Has(entity)) _aspect.ObstacleDodgeTag.Del(entity);
                if (_aspect.AttackTargetRef.Has(entity)) _aspect.AttackTargetRef.Del(entity);
                if (_aspect.EatTargetRef.Has(entity)) _aspect.EatTargetRef.Del(entity);
                if (_aspect.DuelState.Has(entity)) _aspect.DuelState.Del(entity);
                if (_aspect.AttackMoveOrder.Has(entity)) _aspect.AttackMoveOrder.Del(entity);
                if (_aspect.HowlState.Has(entity)) _aspect.HowlState.Del(entity);
                if (_aspect.SocialActionState.Has(entity)) _aspect.SocialActionState.Del(entity);
                if (_aspect.MovingToResourceState.Has(entity)) _aspect.MovingToResourceState.Del(entity);
                if (_aspect.HarvestingResourceState.Has(entity)) _aspect.HarvestingResourceState.Del(entity);
                if (_aspect.ReturningToBaseState.Has(entity)) _aspect.ReturningToBaseState.Del(entity);
                if (_aspect.DepositingResourceState.Has(entity)) _aspect.DepositingResourceState.Del(entity);
                if (_aspect.EatCorpseRef.Has(entity)) _aspect.EatCorpseRef.Del(entity);
                if (_aspect.PatrolRouteState.Has(entity)) _aspect.PatrolRouteState.Del(entity);

                if (_aspect.AmbientAnimState.Has(entity))
                {
                    ref AmbientAnimState amb = ref _aspect.AmbientAnimState.Get(entity);
                    amb.IsLyingPose = false;
                    amb.ClampHorizontalMotion = false;
                }

                identity.PersonalSpaceScale = 1.0f;
                identity.YieldResistance = identity.IsAlpha ? 0.35f : 0.0f;

                _aspect.MoveOrderTag.GetOrAdd(entity);
                _aspect.MovingTag.GetOrAdd(entity);
            }

            _orderedEntities.Clear();
        }

        private Vector3 CalculateCentroid(List<ProtoEntity> entities)
        {
            Vector3 sum = Vector3.zero;
            int count = entities.Count;
            for (int i = 0; i < count; i++)
            {
                sum += _aspect.Position.Get(entities[i]).Value;
            }

            return count > 0 ? sum / count : Vector3.zero;
        }

        private void ComputeFormationSlots(
            EcsFormationType formation,
            List<ProtoEntity> entities,
            Vector3 centroid,
            Vector3 target,
            Vector3 forward,
            in GroupMovementBalanceData balance,
            List<Vector3> results)
        {
            results.Clear();
            int count = entities.Count;
            float spacing = Mathf.Max(MinSpacing, balance.FormationUnitSpacing);
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

            switch (formation)
            {
                case EcsFormationType.Swarm:
                    if (count <= 1)
                    {
                        results.Add(target);
                    }
                    else
                    {
                        // Organic Fibonacci golden-angle spiral clamped strictly to the same NavMesh room as target
                        // (prevents slots bleeding across maze walls and plugging upstream corridors!)
                        float swarmSpacing = Mathf.Max(MinSwarmSlotSpacing, spacing);
                        for (int i = 0; i < count; i++)
                        {
                            if (i == 0)
                            {
                                results.Add(target);
                                continue;
                            }

                            float radius = swarmSpacing * SwarmSpiralRadiusScale * Mathf.Sqrt(i);
                            float theta = i * GoldenAngleRadians;
                            Vector3 candidate = target + new Vector3(Mathf.Cos(theta) * radius, 0f, Mathf.Sin(theta) * radius);
                            results.Add(SampleSameRoomSlot(target, candidate));
                        }
                    }
                    break;

                case EcsFormationType.Platoon:
                    float maxRadius = Mathf.Max(1f, balance.MaxPlatoonOffsetRadius);
                    float maxRadiusSqr = maxRadius * maxRadius;
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 offset = _aspect.Position.Get(entities[i]).Value - centroid;
                        offset.y = 0f;
                        if (offset.sqrMagnitude > maxRadiusSqr)
                        {
                            offset = offset.normalized * maxRadius;
                        }

                        results.Add(SampleSameRoomSlot(target, target + offset));
                    }
                    break;

                case EcsFormationType.Wedge:
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 localOffset;
                        if (i == 0)
                        {
                            localOffset = Vector3.zero;
                        }
                        else
                        {
                            int rank = (i + 1) / 2;
                            float side = (i % 2 == 1) ? -1f : 1f;
                            localOffset = -forward * (rank * spacing * WedgeRankDepthScale)
                                        + right * (side * rank * spacing * WedgeRankWidthScale);
                        }

                        results.Add(SampleSameRoomSlot(target, target + localOffset));
                    }
                    break;

                case EcsFormationType.Line:
                    float halfSpan = (count - 1) * 0.5f;
                    for (int i = 0; i < count; i++)
                    {
                        float lateral = (i - halfSpan) * spacing;
                        results.Add(SampleSameRoomSlot(target, target + right * lateral));
                    }
                    break;

                case EcsFormationType.Circle:
                    FormationMath.CalculateRingSlotsAroundTarget(
                        target,
                        count,
                        Mathf.Max(MinCircleBaseRadius, balance.CircleFormationBaseRadius),
                        Mathf.Max(1.4f, spacing),
                        results,
                        centroid);
                    for (int i = 0; i < results.Count; i++)
                    {
                        results[i] = SampleSameRoomSlot(target, results[i]);
                    }
                    break;
            }
        }

        private static Vector3 SampleSameRoomSlot(Vector3 roomOrigin, Vector3 desiredPos)
        {
            Vector3 clamped = desiredPos;
            if (NavMesh.Raycast(roomOrigin, desiredPos, out NavMeshHit wallHit, NavMesh.AllAreas))
            {
                clamped = Vector3.Lerp(roomOrigin, wallHit.position, WallClampPullbackRatio);
            }

            return NavMeshQueryHelper.SampleNavMeshOrFallback(clamped, roomOrigin);
        }

        private int CompareByDominanceDesc(ProtoEntity a, ProtoEntity b)
        {
            float domA = _aspect.WolfIdentity.Get(a).Dominance;
            float domB = _aspect.WolfIdentity.Get(b).Dominance;
            return domB.CompareTo(domA);
        }
    }
}
