using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Strict TZ 4-stage worker resource gathering cycle in pure zero-GC ECS (P0.2):
    /// 1. MovingToResourceState  -> wolf runs to target Burger-Mushroom or White/Grey Sheep.
    /// 2. HarvestingResourceState -> harvests a Burger chunk OR flips a Sheep upside-down onto the wolf's back!
    /// 3. ReturningToBaseState   -> wolf walks SLOWLY (no sprint while carrying!) back to the Wolf Lair.
    /// 4. DepositingResourceState -> deposits into LairStorage (+HUD), despawns carried sheep,
    ///                               and automatically loops to the nearest resource of the same type!
    /// </summary>
    public sealed class ResourceGatherCycleEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float CarryWalkSpeed = 1.95f;
        private const float LairDepositRadiusMeters = 4.6f;
        private const float BurgerHarvestDuration = 0.55f;
        private const float SheepGrabDuration = 0.35f;
        private const float DepositDuration = 0.25f;
        private const float BurgerChunkAmount = 65f;
        private const float RepathInterval = 0.45f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldCache _flowFieldCache;
        private readonly PackVfxService _vfxService;

        private readonly List<ProtoEntity> _selectedScratch = new List<ProtoEntity>(256);
        private readonly List<ProtoEntity> _transitionScratch = new List<ProtoEntity>(128);
        private readonly List<ProtoEntity> _cancelScratch = new List<ProtoEntity>(128);
        private readonly bool[] _sourceTileMask;

        private ProtoWorld _world;

        public ResourceGatherCycleEcsSystem(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldCache flowFieldCache,
            PackVfxService vfxService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
            _sourceTileMask = new bool[_flowFieldCache.Map.TotalTiles];
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            // 0. Handle new Gather Order from Context Menu ("Нести в Логово" / "Утащить в Логово")
            if (_inputBuffer.TryConsumeGatherOrder(out EcsGatherOrderRequest req))
            {
                AssignGatherOrder(req);
            }

            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;

            TickMovingToResource(dt, in wolfBalance);
            TickHarvesting(dt, in wolfBalance);
            TickReturningToBase();
            TickDepositing(dt, in wolfBalance);
        }

        private void AssignGatherOrder(in EcsGatherOrderRequest req)
        {
            if (req.TargetView == null || req.TargetView.IsDepleted)
            {
                return;
            }

            if (!TryFindResourceEntity(req.TargetView, out ProtoEntity resourceEntity))
            {
                return;
            }

            _selectedScratch.Clear();
            foreach (ProtoEntity wolf in _aspect.SelectedWolves)
            {
                if (!_aspect.DeadWolfState.Has(wolf))
                {
                    _selectedScratch.Add(wolf);
                }
            }

            if (_selectedScratch.Count == 0)
            {
                return;
            }

            Vector3 resPos = _aspect.Position.Get(resourceEntity).Value;
            bool isWholeCarry = _aspect.FoodAmount.Get(resourceEntity).IsCarriableWhole;
            ProtoPackedEntity packedTarget = _world.PackEntity(resourceEntity);
            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;

            if (isWholeCarry)
            {
                // Whole-carry sheep: assign ONLY the closest selected wolf so the whole pack doesn't dogpile one sheep!
                ProtoEntity closestWolf = _selectedScratch[0];
                float bestSqr = float.PositiveInfinity;
                for (int i = 0; i < _selectedScratch.Count; i++)
                {
                    ProtoEntity candidate = _selectedScratch[i];
                    Vector3 d = _aspect.Position.Get(candidate).Value - resPos;
                    d.y = 0f;
                    if (d.sqrMagnitude < bestSqr)
                    {
                        bestSqr = d.sqrMagnitude;
                        closestWolf = candidate;
                    }
                }

                ClearOtherStates(closestWolf);
                StartMovingToResource(closestWolf, packedTarget, req.ResourceType, resPos, in wolfBalance);
            }
            else
            {
                // Multi-chunk resource (Burger-Mushroom): up to 3 closest wolves can harvest chunks in parallel
                for (int i = 0; i < _selectedScratch.Count; i++)
                {
                    ProtoEntity wolf = _selectedScratch[i];
                    ClearOtherStates(wolf);
                    StartMovingToResource(wolf, packedTarget, req.ResourceType, resPos, in wolfBalance);
                }
            }

            _selectedScratch.Clear();
        }

        private void TickMovingToResource(float dt, in WolfBalanceData balance)
        {
            if (_aspect.MovingToResourceState.Len() == 0) return;

            _transitionScratch.Clear();
            _cancelScratch.Clear();

            foreach (ProtoEntity wolf in _aspect.WorkersMovingToResource)
            {
                ref MovingToResourceState st = ref _aspect.MovingToResourceState.Get(wolf);
                if (!IsResourceAvailable(st.TargetResource, out ProtoEntity resEntity))
                {
                    // If someone else already grabbed this sheep or depleted the target, peacefully return to Idle!
                    _cancelScratch.Add(wolf);
                    continue;
                }

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                Vector3 resPos = _aspect.Position.Get(resEntity).Value;
                float reach = _aspect.InteractionRing.Get(resEntity).Radius + 1.15f;

                Vector3 toRes = resPos - wolfPos;
                toRes.y = 0f;
                bool stoppedNear = !_aspect.MovingTag.Has(wolf) && toRes.sqrMagnitude <= (reach + 0.85f) * (reach + 0.85f);
                if (toRes.sqrMagnitude <= reach * reach || stoppedNear)
                {
                    _transitionScratch.Add(wolf);
                    continue;
                }

                st.RepathTimer -= dt;
                if (st.RepathTimer <= 0f)
                {
                    st.RepathTimer = RepathInterval;
                    ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                    intent.Destination = resPos;
                    intent.GroupTargetCenter = resPos;
                    intent.ClosestDistToGoal = float.MaxValue;
                }
            }

            for (int i = 0; i < _cancelScratch.Count; i++)
            {
                ProtoEntity wolf = _cancelScratch[i];
                if (_aspect.MovingToResourceState.Has(wolf)) _aspect.MovingToResourceState.Del(wolf);
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
                if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
            }

            for (int i = 0; i < _transitionScratch.Count; i++)
            {
                ProtoEntity wolf = _transitionScratch[i];
                MovingToResourceState prev = _aspect.MovingToResourceState.Get(wolf);
                _aspect.MovingToResourceState.Del(wolf);
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);

                ref HarvestingResourceState harv = ref _aspect.HarvestingResourceState.Add(wolf);
                harv.TargetResource = prev.TargetResource;
                harv.DesiredType = prev.DesiredType;
                harv.HarvestTimer = prev.DesiredType == ResourceType.Burger ? BurgerHarvestDuration : SheepGrabDuration;

                SetAmbientAnim(wolf, GameConstants.AnimatorStates.EatStart, balance.DefaultCrossFadeDuration, true);
            }
        }

        private void TickHarvesting(float dt, in WolfBalanceData balance)
        {
            if (_aspect.HarvestingResourceState.Len() == 0) return;

            _transitionScratch.Clear();
            _cancelScratch.Clear();

            foreach (ProtoEntity wolf in _aspect.WorkersHarvesting)
            {
                ref HarvestingResourceState harv = ref _aspect.HarvestingResourceState.Get(wolf);
                if (!IsResourceAvailable(harv.TargetResource, out ProtoEntity resEntity))
                {
                    _cancelScratch.Add(wolf);
                    continue;
                }

                harv.HarvestTimer -= dt;
                if (harv.HarvestTimer <= 0f)
                {
                    _transitionScratch.Add(wolf);
                }
            }

            for (int i = 0; i < _cancelScratch.Count; i++)
            {
                ProtoEntity wolf = _cancelScratch[i];
                _aspect.HarvestingResourceState.Del(wolf);
                if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
            }

            for (int i = 0; i < _transitionScratch.Count; i++)
            {
                ProtoEntity wolf = _transitionScratch[i];
                HarvestingResourceState harv = _aspect.HarvestingResourceState.Get(wolf);
                _aspect.HarvestingResourceState.Del(wolf);

                if (!IsResourceAvailable(harv.TargetResource, out ProtoEntity resEntity))
                {
                    if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
                    continue;
                }

                ref FoodAmount food = ref _aspect.FoodAmount.Get(resEntity);
                bool carriedWhole = false;
                ProtoPackedEntity carriedPacked = default;

                if (food.IsCarriableWhole && _aspect.SheepAiState.Has(resEntity))
                {
                    // Flip sheep upside-down onto this wolf's back!
                    ref SheepAiState sheepAi = ref _aspect.SheepAiState.Get(resEntity);
                    sheepAi.Mode = SheepAiState.ModeCarried;
                    sheepAi.CarrierWolf = _world.PackEntity(wolf);
                    carriedWhole = true;
                    carriedPacked = harv.TargetResource;
                }
                else
                {
                    // Grab Burger-Mushroom in the wolf's mouth + colorful burger crumbs VFX!
                    Vector3 resPos = _aspect.Position.Get(resEntity).Value;
                    ResourcePointView view = _aspect.FoodViewRef.Get(resEntity).View;
                    if (view is BurgerMushroomView burger)
                    {
                        _vfxService.SpawnFoodFlakesBurst(resPos + Vector3.up * 0.45f, Vector3.up, burger.NextBurgerCrumbColor(), 0.9f);
                        Vector3 wPos = _aspect.Position.Get(wolf).Value;
                        float wYaw = _aspect.Heading.Get(wolf).YawDeg;
                        burger.SyncCarriedInWolfMouth(wPos, Quaternion.Euler(0f, wYaw, 0f));
                        carriedWhole = true;
                        carriedPacked = harv.TargetResource;
                    }
                    else
                    {
                        food.Current = Mathf.Max(0f, food.Current - BurgerChunkAmount);
                        if (view != null) view.ApplyInteraction(BurgerChunkAmount);
                        _vfxService.SpawnFoodFlakesBurst(resPos + Vector3.up * 0.45f, Vector3.up, food.SurfaceColor, 1.1f);
                        if (food.Current <= 0f)
                        {
                            _worldState.DespawnResourceView(view, food.ResourceType);
                            _aspect.FoodViewRef.Get(resEntity).View = null;
                            _world.DelEntity(resEntity);
                            _worldState.ActiveFoods = _aspect.FoodTag.Len();
                        }
                    }
                }

                // Transition to Stage 3: ReturningToBaseState (slow walk carrying load to Wolf Lair!)
                ref ReturningToBaseState ret = ref _aspect.ReturningToBaseState.Add(wolf);
                ret.CarriedType = harv.DesiredType;
                ret.CarriedSheepEntity = carriedPacked;
                ret.HasCarriedSheep = carriedWhole;

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                Vector3 lairPos = _worldState.LairPosition;
                int fieldId = AcquireField(wolfPos, lairPos);

                ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                intent.Destination = lairPos;
                intent.GroupTargetCenter = lairPos;
                intent.StoppingDistance = LairDepositRadiusMeters * 0.75f;
                // Carrying a sheep/load forces slow deliberate walk (no sprinting!)
                intent.DesiredSpeed = CarryWalkSpeed * _aspect.WolfIdentity.Get(wolf).SpeedMultiplier;
                intent.FlowFieldId = fieldId;
                intent.IsSprint = false;
                intent.ClosestDistToGoal = float.MaxValue;

                SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false);
                _aspect.MoveOrderTag.GetOrAdd(wolf);
                _aspect.MovingTag.GetOrAdd(wolf);
            }
        }

        private void TickReturningToBase()
        {
            if (_aspect.ReturningToBaseState.Len() == 0) return;

            _transitionScratch.Clear();
            Vector3 lairPos = _worldState.LairPosition;
            float depositDistSqr = LairDepositRadiusMeters * LairDepositRadiusMeters;

            foreach (ProtoEntity wolf in _aspect.WorkersReturningToBase)
            {
                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                ref ReturningToBaseState ret = ref _aspect.ReturningToBaseState.Get(wolf);

                // Keep carried Burger-Mushroom synced right in the wolf's mouth!
                if (ret.HasCarriedSheep
                    && ret.CarriedType == ResourceType.Burger
                    && ret.CarriedSheepEntity.TryUnpack(_world, out ProtoEntity burgerEnt)
                    && _aspect.FoodTag.Has(burgerEnt)
                    && _aspect.FoodViewRef.Has(burgerEnt)
                    && _aspect.FoodViewRef.Get(burgerEnt).View is BurgerMushroomView burgerView)
                {
                    float yaw = _aspect.Heading.Get(wolf).YawDeg;
                    _aspect.Position.Get(burgerEnt).Value = wolfPos;
                    burgerView.SyncCarriedInWolfMouth(wolfPos, Quaternion.Euler(0f, yaw, 0f));
                }

                Vector3 toLair = lairPos - wolfPos;
                toLair.y = 0f;

                if (toLair.sqrMagnitude <= depositDistSqr || !_aspect.MovingTag.Has(wolf))
                {
                    _transitionScratch.Add(wolf);
                }
            }

            for (int i = 0; i < _transitionScratch.Count; i++)
            {
                ProtoEntity wolf = _transitionScratch[i];
                ReturningToBaseState ret = _aspect.ReturningToBaseState.Get(wolf);
                _aspect.ReturningToBaseState.Del(wolf);
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);

                ref DepositingResourceState dep = ref _aspect.DepositingResourceState.Add(wolf);
                dep.CarriedType = ret.CarriedType;
                dep.CarriedSheepEntity = ret.CarriedSheepEntity;
                dep.HasCarriedSheep = ret.HasCarriedSheep;
                dep.DepositTimer = DepositDuration;
            }
        }

        private void TickDepositing(float dt, in WolfBalanceData balance)
        {
            if (_aspect.DepositingResourceState.Len() == 0) return;

            _transitionScratch.Clear();
            foreach (ProtoEntity wolf in _aspect.WorkersDepositing)
            {
                ref DepositingResourceState dep = ref _aspect.DepositingResourceState.Get(wolf);
                dep.DepositTimer -= dt;
                if (dep.DepositTimer <= 0f)
                {
                    _transitionScratch.Add(wolf);
                }
            }

            for (int i = 0; i < _transitionScratch.Count; i++)
            {
                ProtoEntity wolf = _transitionScratch[i];
                DepositingResourceState dep = _aspect.DepositingResourceState.Get(wolf);
                _aspect.DepositingResourceState.Del(wolf);

                // Credit LairStorage + WorldState HUD counters
                DepositIntoLair(dep.CarriedType);

                // Despawn delivered sheep cleanly back to pool
                if (dep.HasCarriedSheep
                    && dep.CarriedSheepEntity.TryUnpack(_world, out ProtoEntity sheepEnt)
                    && _aspect.FoodTag.Has(sheepEnt))
                {
                    if (_aspect.FoodViewRef.Has(sheepEnt))
                    {
                        ref FoodViewRef viewRef = ref _aspect.FoodViewRef.Get(sheepEnt);
                        _worldState.DespawnResourceView(viewRef.View, dep.CarriedType);
                        viewRef.View = null;
                    }

                    _world.DelEntity(sheepEnt);
                    _worldState.ActiveFoods = _aspect.FoodTag.Len();
                }

                // Automatically repeat gather cycle until player cancels or no resources of this type remain!
                if (TryFindNearestResourceOfType(_aspect.Position.Get(wolf).Value, dep.CarriedType, out ProtoEntity nextRes))
                {
                    StartMovingToResource(wolf, _world.PackEntity(nextRes), dep.CarriedType, _aspect.Position.Get(nextRes).Value, in balance);
                }
                else
                {
                    if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
                }
            }
        }

        private void DepositIntoLair(ResourceType type)
        {
            foreach (ProtoEntity lair in _aspect.Lairs)
            {
                ref LairStorage storage = ref _aspect.LairStorage.Get(lair);
                if (type == ResourceType.Burger) storage.Burgers++;
                else if (type == ResourceType.WhiteSheep) storage.WhiteSheep++;
                else storage.GreySheep++;

                _worldState.LairBurgers = storage.Burgers;
                _worldState.LairWhiteSheep = storage.WhiteSheep;
                _worldState.LairGreySheep = storage.GreySheep;
                return;
            }
        }

        private void StartMovingToResource(
            ProtoEntity wolf,
            ProtoPackedEntity targetPacked,
            ResourceType type,
            Vector3 targetPos,
            in WolfBalanceData balance)
        {
            Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
            int fieldId = AcquireField(wolfPos, targetPos);

            ref WolfIdentity id = ref _aspect.WolfIdentity.Get(wolf);
            ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
            intent.Destination = targetPos;
            intent.GroupTargetCenter = targetPos;
            intent.StoppingDistance = 1.4f;
            intent.DesiredSpeed = balance.SprintRunSpeed * id.SpeedMultiplier;
            intent.FlowFieldId = fieldId;
            intent.IsSprint = true;
            intent.ClosestDistToGoal = float.MaxValue;

            ref MovingToResourceState mov = ref _aspect.MovingToResourceState.GetOrAdd(wolf);
            mov.TargetResource = targetPacked;
            mov.DesiredType = type;
            mov.RepathTimer = RepathInterval;

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false);
            _aspect.MoveOrderTag.GetOrAdd(wolf);
            _aspect.MovingTag.GetOrAdd(wolf);
        }

        private bool IsResourceAvailable(ProtoPackedEntity packed, out ProtoEntity entity)
        {
            if (!packed.TryUnpack(_world, out entity) || !_aspect.FoodTag.Has(entity))
            {
                return false;
            }

            if (_aspect.FoodAmount.Get(entity).Current <= 0f)
            {
                return false;
            }

            if (_aspect.SheepAiState.Has(entity))
            {
                byte mode = _aspect.SheepAiState.Get(entity).Mode;
                if (mode == SheepAiState.ModeCarried || mode == SheepAiState.ModeDead)
                {
                    return false;
                }
            }

            if (_aspect.FoodViewRef.Has(entity)
                && _aspect.FoodViewRef.Get(entity).View is BurgerMushroomView burger
                && burger.IsCarried)
            {
                return false;
            }

            return true;
        }

        private bool TryFindNearestResourceOfType(Vector3 fromPos, ResourceType type, out ProtoEntity bestEntity)
        {
            bestEntity = default;
            float bestSqr = float.PositiveInfinity;
            bool found = false;

            foreach (ProtoEntity entity in _aspect.ActiveFoods)
            {
                ref FoodAmount food = ref _aspect.FoodAmount.Get(entity);
                if (food.ResourceType != type || food.Current <= 0f)
                {
                    continue;
                }

                if (_aspect.SheepAiState.Has(entity))
                {
                    byte mode = _aspect.SheepAiState.Get(entity).Mode;
                    if (mode == SheepAiState.ModeCarried || mode == SheepAiState.ModeDead)
                    {
                        continue;
                    }
                }

                if (_aspect.FoodViewRef.Has(entity)
                    && _aspect.FoodViewRef.Get(entity).View is BurgerMushroomView burger
                    && burger.IsCarried)
                {
                    continue;
                }

                Vector3 d = _aspect.Position.Get(entity).Value - fromPos;
                d.y = 0f;
                if (d.sqrMagnitude < bestSqr)
                {
                    bestSqr = d.sqrMagnitude;
                    bestEntity = entity;
                    found = true;
                }
            }

            return found;
        }

        private bool TryFindResourceEntity(ResourcePointView view, out ProtoEntity resEntity)
        {
            foreach (ProtoEntity entity in _aspect.ActiveFoods)
            {
                if (_aspect.FoodViewRef.Get(entity).View == view && _aspect.FoodAmount.Get(entity).Current > 0f)
                {
                    resEntity = entity;
                    return true;
                }
            }

            resEntity = default;
            return false;
        }

        private int AcquireField(Vector3 fromPos, Vector3 goalPos)
        {
            Array.Clear(_sourceTileMask, 0, _sourceTileMask.Length);
            FlowFieldWorldMap map = _flowFieldCache.Map;
            map.WorldToCellClamped(fromPos, out int cx, out int cz);
            _sourceTileMask[map.CellToTileIndex(cx, cz)] = true;
            return _flowFieldCache.AcquireOrGetField(goalPos, _sourceTileMask);
        }

        private void ClearOtherStates(ProtoEntity wolf)
        {
            if (_aspect.IdleState.Has(wolf)) _aspect.IdleState.Del(wolf);
            if (_aspect.WanderState.Has(wolf)) _aspect.WanderState.Del(wolf);
            if (_aspect.RestState.Has(wolf)) _aspect.RestState.Del(wolf);
            if (_aspect.AttackTargetRef.Has(wolf)) _aspect.AttackTargetRef.Del(wolf);
            if (_aspect.EatTargetRef.Has(wolf)) _aspect.EatTargetRef.Del(wolf);
            if (_aspect.EatCorpseRef.Has(wolf)) _aspect.EatCorpseRef.Del(wolf);
            if (_aspect.AttackMoveOrder.Has(wolf)) _aspect.AttackMoveOrder.Del(wolf);
            if (_aspect.DuelState.Has(wolf)) _aspect.DuelState.Del(wolf);
            if (_aspect.HowlState.Has(wolf)) _aspect.HowlState.Del(wolf);
            if (_aspect.MovingToResourceState.Has(wolf)) _aspect.MovingToResourceState.Del(wolf);
            if (_aspect.HarvestingResourceState.Has(wolf)) _aspect.HarvestingResourceState.Del(wolf);
            if (_aspect.ReturningToBaseState.Has(wolf)) _aspect.ReturningToBaseState.Del(wolf);
            if (_aspect.DepositingResourceState.Has(wolf)) _aspect.DepositingResourceState.Del(wolf);
            if (_aspect.PatrolRouteState.Has(wolf)) _aspect.PatrolRouteState.Del(wolf);
        }

        private void SetAmbientAnim(ProtoEntity entity, int stateHash, float fade, bool forceRestart)
        {
            ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(entity);
            amb.StateHash = stateHash;
            amb.CrossFadeDuration = fade;
            amb.ForceRestart = forceRestart;
            amb.IsLyingPose = false;
            amb.ClampHorizontalMotion = false;
            amb.Revision++;
        }
    }
}
