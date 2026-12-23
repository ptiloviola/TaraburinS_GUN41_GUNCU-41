using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Handles explicit Attack orders (RMB on AttackTargetView) and Attack-Move orders (F + RMB/LMB) (Stage 2).
    /// Distributes surrounding ring slots around the enemy via FormationMath and shares a single Tiled Flow Field.
    /// Zero GC allocations.
    /// </summary>
    public sealed class CombatOrderEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MinRingSpacing = 1.0f;
        private const float AttackSlotStoppingDist = 0.40f;
        private const float WalkOrderSpeedMult = 1.25f;
        private const float AlphaBaseYieldResistance = 0.35f;
        private const float GoldenAngleRadians = 2.39996323f;
        private const float AttackMoveSpiralRadiusScale = 0.72f;
        private const float MinAttackMoveSpacing = 2.0f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldCache _flowFieldCache;

        private readonly List<ProtoEntity> _selectedScratch = new List<ProtoEntity>(600);
        private readonly List<Vector3> _slotScratch = new List<Vector3>(600);
        private readonly bool[] _sourceTileMask;
        private ProtoWorld _world;

        public CombatOrderEcsSystem(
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
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            if (_inputBuffer.TryConsumeAttackOrder(out EcsAttackOrderRequest attackReq))
            {
                ExecuteAttackOrder(attackReq);
            }

            if (_inputBuffer.TryConsumeEatOrder(out EcsEatOrderRequest eatReq))
            {
                ExecuteEatOrder(eatReq);
            }

            if (_inputBuffer.TryConsumeAttackMoveOrder(out EcsAttackMoveOrderRequest attackMoveReq))
            {
                ExecuteAttackMoveOrder(attackMoveReq);
            }
        }

        private void ExecuteAttackOrder(in EcsAttackOrderRequest req)
        {
            if (req.TargetView == null || req.TargetView.IsDepleted)
            {
                return;
            }

            if (!TryFindEnemyEntity(req.TargetView, out ProtoEntity enemyEntity))
            {
                return;
            }

            CollectSelectedAliveWolves();
            int count = _selectedScratch.Count;
            if (count == 0)
            {
                return;
            }

            Vector3 enemyPos = _aspect.Position.Get(enemyEntity).Value;
            float ringRadius = _aspect.InteractionRing.Get(enemyEntity).Radius;
            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;

            int sharedFieldId = AcquireSharedFlowField(enemyPos, count);
            Vector3 packCentroid = ComputeCentroid(count);
            float slotSpacing = Mathf.Max(MinRingSpacing, wolfBalance.RingSlotSpacing > 0.2f ? wolfBalance.RingSlotSpacing : 1.35f);

            FormationMath.CalculateRingSlotsAroundTarget(
                enemyPos,
                count,
                ringRadius,
                slotSpacing,
                _slotScratch,
                packCentroid);

            SortSelectedByDistanceTo(enemyPos);

            float baseSpeed = req.IsSprint
                ? wolfBalance.SprintRunSpeed
                : wolfBalance.PatrolWalkSpeed * WalkOrderSpeedMult;
            int groupId = _worldState.NextGroupId++;
            System.Random rng = _worldState.Rng;
            OrderReactionWaveHelper.ComputeDistanceRange(_aspect, _selectedScratch, enemyPos, out float waveMinDist, out float waveMaxDist);

            for (int i = 0; i < count; i++)
            {
                ProtoEntity wolf = _selectedScratch[i];
                Vector3 rawSlot = i < _slotScratch.Count ? _slotScratch[i] : enemyPos;
                Vector3 slot = NavMeshQueryHelper.SampleNavMeshOrFallback(rawSlot, enemyPos);
                float reactionDelay = OrderReactionWaveHelper.ComputeDelay(
                    in _aspect.WolfIdentity.Get(wolf),
                    _aspect.Position.Get(wolf).Value,
                    enemyPos,
                    waveMinDist,
                    waveMaxDist,
                    count,
                    in wolfBalance,
                    rng);
                AssignWolfToAttackEnemy(wolf, enemyEntity, enemyPos, slot, baseSpeed, req.IsSprint, sharedFieldId, groupId, rng, reactionDelay);
            }

            _selectedScratch.Clear();
        }

        private void ExecuteAttackMoveOrder(in EcsAttackMoveOrderRequest req)
        {
            CollectSelectedAliveWolves();
            int count = _selectedScratch.Count;
            if (count == 0)
            {
                return;
            }

            Vector3 targetPos = NavMeshQueryHelper.SampleNavMeshOrFallback(req.TargetWorldPosition, req.TargetWorldPosition);
            _worldState.SpawnOrderMarker(targetPos);

            int sharedFieldId = AcquireSharedFlowField(targetPos, count);
            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;
            ref readonly GroupMovementBalanceData groupBalance = ref _balanceService.Group;

            float baseSpeed = req.IsSprint
                ? wolfBalance.SprintRunSpeed
                : wolfBalance.PatrolWalkSpeed * WalkOrderSpeedMult;
            int groupId = _worldState.NextGroupId++;
            float spacing = Mathf.Max(MinAttackMoveSpacing, groupBalance.FormationUnitSpacing);
            System.Random rng = _worldState.Rng;
            OrderReactionWaveHelper.ComputeDistanceRange(_aspect, _selectedScratch, targetPos, out float waveMinDist, out float waveMaxDist);

            for (int i = 0; i < count; i++)
            {
                ProtoEntity wolf = _selectedScratch[i];
                Vector3 slot = targetPos;
                if (count > 1 && i > 0)
                {
                    float r = spacing * AttackMoveSpiralRadiusScale * Mathf.Sqrt(i);
                    float theta = i * GoldenAngleRadians;
                    Vector3 cand = targetPos + new Vector3(Mathf.Cos(theta) * r, 0f, Mathf.Sin(theta) * r);
                    slot = NavMeshQueryHelper.SampleNavMeshOrFallback(cand, targetPos);
                }

                ClearNonCombatBehaviors(wolf);
                if (_aspect.AttackTargetRef.Has(wolf)) _aspect.AttackTargetRef.Del(wolf);
                if (_aspect.EatTargetRef.Has(wolf)) _aspect.EatTargetRef.Del(wolf);

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
                identity.PersonalSpaceScale = 1.0f;
                identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                intent.Destination = slot;
                intent.GroupTargetCenter = targetPos;
                intent.StoppingDistance = Mathf.Max(0.35f, groupBalance.ArrivalThreshold);
                intent.DesiredSpeed = baseSpeed * identity.SpeedMultiplier;
                intent.FlowFieldId = sharedFieldId;
                intent.GroupId = groupId;
                intent.IsSprint = req.IsSprint;
                intent.ClosestDistToGoal = float.MaxValue;
                intent.ReactionDelay = OrderReactionWaveHelper.ComputeDelay(
                    in identity,
                    wolfPos,
                    targetPos,
                    waveMinDist,
                    waveMaxDist,
                    count,
                    in wolfBalance,
                    rng);

                ResetSteeringForNewOrder(wolf, wolfPos);

                ref AttackMoveOrder amOrder = ref _aspect.AttackMoveOrder.GetOrAdd(wolf);
                amOrder.Destination = slot;
                amOrder.IsSprint = req.IsSprint;

                _aspect.MoveOrderTag.GetOrAdd(wolf);
                _aspect.MovingTag.GetOrAdd(wolf);
            }

            _selectedScratch.Clear();
        }

        private void ExecuteEatOrder(in EcsEatOrderRequest req)
        {
            if (req.TargetView == null || req.TargetView.IsDepleted)
            {
                return;
            }

            if (!TryFindFoodEntity(req.TargetView, out ProtoEntity foodEntity))
            {
                return;
            }

            CollectSelectedAliveWolves();
            int count = _selectedScratch.Count;
            if (count == 0)
            {
                return;
            }

            Vector3 foodPos = _aspect.Position.Get(foodEntity).Value;
            float ringRadius = _aspect.InteractionRing.Get(foodEntity).Radius;
            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;

            int sharedFieldId = AcquireSharedFlowField(foodPos, count);
            Vector3 packCentroid = ComputeCentroid(count);
            float slotSpacing = Mathf.Max(MinRingSpacing, wolfBalance.RingSlotSpacing > 0.2f ? wolfBalance.RingSlotSpacing : 1.35f);

            FormationMath.CalculateRingSlotsAroundTarget(
                foodPos,
                count,
                ringRadius,
                slotSpacing,
                _slotScratch,
                packCentroid);

            // Sort selected wolves closest-first to foodPos so nearest wolves claim inner ring slots,
            // while farther wolves naturally queue on outer rings!
            SortSelectedByDistanceTo(foodPos);

            float baseSpeed = req.IsSprint
                ? wolfBalance.SprintRunSpeed
                : wolfBalance.PatrolWalkSpeed * WalkOrderSpeedMult;
            int groupId = _worldState.NextGroupId++;
            System.Random rng = _worldState.Rng;
            ProtoPackedEntity packedFood = _world.PackEntity(foodEntity);
            OrderReactionWaveHelper.ComputeDistanceRange(_aspect, _selectedScratch, foodPos, out float waveMinDist, out float waveMaxDist);

            for (int i = 0; i < count; i++)
            {
                ProtoEntity wolf = _selectedScratch[i];
                Vector3 rawSlot = i < _slotScratch.Count ? _slotScratch[i] : foodPos;
                Vector3 slot = NavMeshQueryHelper.SampleNavMeshOrFallback(rawSlot, foodPos);

                ClearNonCombatBehaviors(wolf);
                if (_aspect.AttackTargetRef.Has(wolf)) _aspect.AttackTargetRef.Del(wolf);
                if (_aspect.AttackMoveOrder.Has(wolf)) _aspect.AttackMoveOrder.Del(wolf);

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
                identity.PersonalSpaceScale = 1.0f;
                identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                intent.Destination = slot;
                intent.GroupTargetCenter = foodPos;
                intent.StoppingDistance = AttackSlotStoppingDist;
                intent.DesiredSpeed = baseSpeed * identity.SpeedMultiplier;
                intent.FlowFieldId = sharedFieldId;
                intent.GroupId = groupId;
                intent.IsSprint = req.IsSprint;
                intent.ClosestDistToGoal = float.MaxValue;
                intent.ReactionDelay = OrderReactionWaveHelper.ComputeDelay(
                    in identity,
                    wolfPos,
                    foodPos,
                    waveMinDist,
                    waveMaxDist,
                    count,
                    in wolfBalance,
                    rng);

                ResetSteeringForNewOrder(wolf, wolfPos);

                ref EatTargetRef eat = ref _aspect.EatTargetRef.GetOrAdd(wolf);
                eat.TargetEntity = packedFood;
                eat.AssignedSlot = slot;
                eat.Phase = EatTargetRef.PhaseApproaching;
                eat.PhaseTimer = 0f;
                eat.RepathTimer = 0.45f + (float)rng.NextDouble() * 0.35f;
                eat.EatFlakeTimer = 0.18f + (float)rng.NextDouble() * 0.27f;
                eat.SnarlCheckTimer = wolfBalance.SnarlCheckInterval * (0.55f + (float)rng.NextDouble() * 1.1f);
                eat.SnarlCooldownTimer = 0f;
                eat.IsSprint = req.IsSprint;

                _aspect.MoveOrderTag.GetOrAdd(wolf);
                _aspect.MovingTag.GetOrAdd(wolf);
            }

            _selectedScratch.Clear();
        }

        private void AssignWolfToAttackEnemy(
            ProtoEntity wolf,
            ProtoEntity enemyEntity,
            Vector3 enemyPos,
            Vector3 slotPos,
            float baseSpeed,
            bool isSprint,
            int sharedFieldId,
            int groupId,
            System.Random rng,
            float reactionDelay = 0f)
        {
            ClearNonCombatBehaviors(wolf);
            if (_aspect.AttackMoveOrder.Has(wolf)) _aspect.AttackMoveOrder.Del(wolf);
            if (_aspect.EatTargetRef.Has(wolf)) _aspect.EatTargetRef.Del(wolf);

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.PersonalSpaceScale = 1.0f;
            identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

            Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
            ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
            intent.Destination = slotPos;
            intent.GroupTargetCenter = enemyPos;
            intent.StoppingDistance = AttackSlotStoppingDist;
            intent.DesiredSpeed = baseSpeed * identity.SpeedMultiplier;
            intent.FlowFieldId = sharedFieldId;
            intent.GroupId = groupId;
            intent.IsSprint = isSprint;
            intent.ClosestDistToGoal = float.MaxValue;
            intent.ReactionDelay = reactionDelay;

            ResetSteeringForNewOrder(wolf, wolfPos);

            ref AttackTargetRef atk = ref _aspect.AttackTargetRef.GetOrAdd(wolf);
            atk.TargetEntity = _world.PackEntity(enemyEntity);
            atk.AssignedSlot = slotPos;
            atk.Phase = AttackTargetRef.PhaseApproaching;
            atk.PhaseTimer = 0f;
            atk.RepathTimer = 0.45f + (float)rng.NextDouble() * 0.35f;
            atk.IsSprint = isSprint;
            atk.UseLongNext = rng.Next(2) == 0;

            _aspect.MoveOrderTag.GetOrAdd(wolf);
            _aspect.MovingTag.GetOrAdd(wolf);
        }

        private void ClearNonCombatBehaviors(ProtoEntity wolf)
        {
            WolfLocomotionEcsSystem.TryBeginStandUpIfLying(_aspect, wolf, isUrgentThreatOrSprint: true);
            if (_aspect.IdleState.Has(wolf)) _aspect.IdleState.Del(wolf);
            if (_aspect.WanderState.Has(wolf)) _aspect.WanderState.Del(wolf);
            if (_aspect.RestState.Has(wolf)) _aspect.RestState.Del(wolf);
            if (_aspect.ObstacleDodgeTag.Has(wolf)) _aspect.ObstacleDodgeTag.Del(wolf);
            if (_aspect.HowlState.Has(wolf)) _aspect.HowlState.Del(wolf);
            if (_aspect.SocialActionState.Has(wolf)) _aspect.SocialActionState.Del(wolf);
            if (_aspect.DuelState.Has(wolf)) _aspect.DuelState.Del(wolf);
            if (_aspect.MovingToResourceState.Has(wolf)) _aspect.MovingToResourceState.Del(wolf);
            if (_aspect.HarvestingResourceState.Has(wolf)) _aspect.HarvestingResourceState.Del(wolf);
            if (_aspect.ReturningToBaseState.Has(wolf)) _aspect.ReturningToBaseState.Del(wolf);
            if (_aspect.DepositingResourceState.Has(wolf)) _aspect.DepositingResourceState.Del(wolf);
            if (_aspect.EatCorpseRef.Has(wolf)) _aspect.EatCorpseRef.Del(wolf);
            if (_aspect.PatrolRouteState.Has(wolf)) _aspect.PatrolRouteState.Del(wolf);

            if (_aspect.AmbientAnimState.Has(wolf))
            {
                ref AmbientAnimState amb = ref _aspect.AmbientAnimState.Get(wolf);
                amb.IsLyingPose = false;
                amb.ClampHorizontalMotion = false;
            }
        }

        private void ResetSteeringForNewOrder(ProtoEntity wolf, Vector3 wolfPos)
        {
            ref SteeringState steer = ref _aspect.SteeringState.Get(wolf);
            steer.IsPivotingInPlace = false;
            steer.LockedPivotSign = 0f;
            steer.SmoothedPathDir = Vector3.zero;
            steer.LockedTurnTimer = 0f;
            steer.EscapeTimer = 0f;
            steer.StuckProgressTimer = 0f;
            steer.LastProgressPos = wolfPos;
        }

        private bool TryFindEnemyEntity(AttackTargetView view, out ProtoEntity enemyEntity)
        {
            foreach (ProtoEntity entity in _aspect.ActiveEnemies)
            {
                if (_aspect.EnemyViewRef.Get(entity).View == view
                    && _aspect.EnemyHealth.Get(entity).Current > 0f)
                {
                    enemyEntity = entity;
                    return true;
                }
            }

            enemyEntity = default;
            return false;
        }

        private bool TryFindFoodEntity(ResourcePointView view, out ProtoEntity foodEntity)
        {
            foreach (ProtoEntity entity in _aspect.ActiveFoods)
            {
                if (_aspect.FoodViewRef.Get(entity).View == view
                    && _aspect.FoodAmount.Get(entity).Current > 0f)
                {
                    foodEntity = entity;
                    return true;
                }
            }

            foodEntity = default;
            return false;
        }

        private void SortSelectedByDistanceTo(Vector3 targetPos)
        {
            // Insertion sort on _selectedScratch (0 GC, fast for N <= 600) so closest wolves always get inner ring slots
            int count = _selectedScratch.Count;
            for (int i = 1; i < count; i++)
            {
                ProtoEntity key = _selectedScratch[i];
                Vector3 keyDelta = _aspect.Position.Get(key).Value - targetPos;
                keyDelta.y = 0f;
                float keyDistSqr = keyDelta.sqrMagnitude;
                int j = i - 1;
                while (j >= 0)
                {
                    Vector3 curDelta = _aspect.Position.Get(_selectedScratch[j]).Value - targetPos;
                    curDelta.y = 0f;
                    if (curDelta.sqrMagnitude <= keyDistSqr)
                    {
                        break;
                    }

                    _selectedScratch[j + 1] = _selectedScratch[j];
                    j--;
                }

                _selectedScratch[j + 1] = key;
            }
        }

        private void CollectSelectedAliveWolves()
        {
            _selectedScratch.Clear();
            foreach (ProtoEntity entity in _aspect.SelectedWolves)
            {
                if (!_aspect.DeadWolfState.Has(entity))
                {
                    _selectedScratch.Add(entity);
                }
            }
        }

        private int AcquireSharedFlowField(Vector3 goalWorldPos, int count)
        {
            Array.Clear(_sourceTileMask, 0, _sourceTileMask.Length);
            FlowFieldWorldMap map = _flowFieldCache.Map;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = _aspect.Position.Get(_selectedScratch[i]).Value;
                map.WorldToCellClamped(p, out int cx, out int cz);
                _sourceTileMask[map.CellToTileIndex(cx, cz)] = true;
            }

            return _flowFieldCache.AcquireOrGetField(goalWorldPos, _sourceTileMask);
        }

        private Vector3 ComputeCentroid(int count)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < count; i++)
            {
                sum += _aspect.Position.Get(_selectedScratch[i]).Value;
            }

            return count > 0 ? sum / count : Vector3.zero;
        }
    }
}
