using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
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
        private const float MinCircleBaseRadius = 1.8f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;

        private readonly List<ProtoEntity> _orderedEntities = new List<ProtoEntity>(600);
        private readonly List<Vector3> _slotPositions = new List<Vector3>(600);
        private readonly Comparison<ProtoEntity> _dominanceDescComparer;

        public FormationOrderEcsSystem(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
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
            float baseSpeed = request.IsSprint ? wolfBalance.SprintRunSpeed : wolfBalance.PatrolWalkSpeed;

            for (int i = 0; i < count; i++)
            {
                ProtoEntity entity = _orderedEntities[i];
                Vector3 slot = i < _slotPositions.Count ? _slotPositions[i] : sampledTarget;

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                intent.Destination = slot;
                intent.StoppingDistance = Mathf.Max(0.35f, groupBalance.ArrivalThreshold);
                intent.DesiredSpeed = baseSpeed * identity.SpeedMultiplier;
                intent.IsSprint = request.IsSprint;
                intent.NeedsRepath = true;
                intent.RepathCooldown = 0f;
                intent.GroupId = groupId;

                ref PathBuffer pathBuf = ref _aspect.PathBuffer.Get(entity);
                pathBuf.HasValidPath = false;
                pathBuf.PathIncomplete = false;
                pathBuf.CornerCount = 0;
                pathBuf.CurrentCornerIndex = 0;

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
                    for (int i = 0; i < count; i++)
                    {
                        results.Add(target);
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

                        results.Add(NavMeshQueryHelper.SampleNavMeshOrFallback(target + offset, target));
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

                        results.Add(NavMeshQueryHelper.SampleNavMeshOrFallback(target + localOffset, target));
                    }
                    break;

                case EcsFormationType.Line:
                    float halfSpan = (count - 1) * 0.5f;
                    for (int i = 0; i < count; i++)
                    {
                        float lateral = (i - halfSpan) * spacing;
                        results.Add(NavMeshQueryHelper.SampleNavMeshOrFallback(target + right * lateral, target));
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
                    break;
            }
        }

        private int CompareByDominanceDesc(ProtoEntity a, ProtoEntity b)
        {
            float domA = _aspect.WolfIdentity.Get(a).Dominance;
            float domB = _aspect.WolfIdentity.Get(b).Dominance;
            return domB.CompareTo(domA);
        }
    }
}
