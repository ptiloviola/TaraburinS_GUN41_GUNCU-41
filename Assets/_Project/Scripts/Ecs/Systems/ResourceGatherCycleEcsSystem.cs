using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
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
    /// Strict TZ 4-stage worker resource gathering cycle in pure zero-GC ECS (P0.2 + Phase 3 CarryStrategy):
    /// 1. MovingToResourceState   -> wolf runs to target Burger-Mushroom or White/Grey Sheep.
    /// 2. HarvestingResourceState -> resolves CarryStrategy dynamically from (object mass/radius vs wolf scale):
    ///                               - MouthCarry: T2_Pickup_Grab_Mouth (1.30s, grip_set at 0.60s to live jaw bone!)
    ///                               - HeavyDrag:  T2_DragHeavy_Start (1.267s, grip_set at 0.70s, pull_begin at 0.80s)
    /// 3. ReturningToBaseState    -> MouthCarry walks forward (T2_Walk_CarryMouth) / HeavyDrag pulls backward
    ///                               (T2_DragHeavy_Loop) along FlowField back to the Wolf Lair!
    /// 4. DepositingResourceState -> plays T2_Drop_Deposit_Mouth (1.30s, release 0.933s) or T2_DragHeavy_End
    ///                               (1.10s, release 0.633s), credits LairStorage (+HUD), and loops cleanly!
    /// </summary>
    public sealed class ResourceGatherCycleEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float LairDepositRadiusMeters = 4.6f;
        private const float BurgerChunkAmount = 65f;
        private const float RepathInterval = 0.45f;
        private const float PickupFacingTurnRateDeg = 360f;
        private const float HeavyDragAnchorDistance = 1.26f;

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
        private uint _carryAnimRevision = 1;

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
            TickReturningToBase(dt);
            TickDepositing(dt, in wolfBalance);
        }

        /// <summary>
        /// Called in LateRun() right AFTER Animator evaluation so carried objects snap cleanly to live
        /// WolfEcsView.MouthWorldPosition (MouthCarry) or ground drag anchor (HeavyDrag) with 0-frame lag!
        /// </summary>
        public void LateRun()
        {
            // 1. Harvesting phase: attach burger to live jaws once GripAttached, keep sheep on ground flank
            if (_aspect.HarvestingResourceState.Len() > 0)
            {
                foreach (ProtoEntity wolf in _aspect.WorkersHarvesting)
                {
                    ref HarvestingResourceState harv = ref _aspect.HarvestingResourceState.Get(wolf);
                    if (!harv.TargetResource.TryUnpack(_world, out ProtoEntity resEnt) || !_aspect.FoodTag.Has(resEnt))
                    {
                        continue;
                    }

                    SyncCarriedItemVisual(wolf, resEnt, harv.CarryStrategy, harv.GripAttached, isDropped: false, Vector3.zero);
                }
            }

            // 2. Returning to Lair: live mouth carry or stick-slip ground heavy drag
            if (_aspect.ReturningToBaseState.Len() > 0)
            {
                float lateDt = Mathf.Min(Time.deltaTime, MaxSimDeltaTime);
                foreach (ProtoEntity wolf in _aspect.WorkersReturningToBase)
                {
                    ref ReturningToBaseState ret = ref _aspect.ReturningToBaseState.Get(wolf);
                    if (!ret.HasCarriedSheep || !ret.CarriedSheepEntity.TryUnpack(_world, out ProtoEntity resEnt) || !_aspect.FoodTag.Has(resEnt))
                    {
                        continue;
                    }

                    if (ret.CarryStrategy == CarryStrategyKind.HeavyDrag)
                    {
                        SyncHeavyDraggedItemWithStickSlip(wolf, resEnt, ref ret, lateDt);
                    }
                    else
                    {
                        SyncCarriedItemVisual(wolf, resEnt, ret.CarryStrategy, gripAttached: true, isDropped: false, Vector3.zero);
                    }
                }
            }

            // 3. Depositing at Lair: lower with mouth/jaws until GripReleased, then rest cleanly on DropGroundPos!
            if (_aspect.DepositingResourceState.Len() > 0)
            {
                foreach (ProtoEntity wolf in _aspect.WorkersDepositing)
                {
                    ref DepositingResourceState dep = ref _aspect.DepositingResourceState.Get(wolf);
                    if (!dep.HasCarriedSheep || !dep.CarriedSheepEntity.TryUnpack(_world, out ProtoEntity resEnt) || !_aspect.FoodTag.Has(resEnt))
                    {
                        continue;
                    }

                    SyncCarriedItemVisual(wolf, resEnt, dep.CarryStrategy, gripAttached: !dep.GripReleased, isDropped: dep.GripReleased, dep.DropGroundPos);
                }
            }
        }

        private void SyncCarriedItemVisual(
            ProtoEntity wolf,
            ProtoEntity resEnt,
            CarryStrategyKind strategy,
            bool gripAttached,
            bool isDropped,
            Vector3 dropPos)
        {
            if (!_aspect.FoodViewRef.Has(resEnt))
            {
                return;
            }

            ResourcePointView resView = _aspect.FoodViewRef.Get(resEnt).View;
            if (resView == null)
            {
                return;
            }

            Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
            ref Heading wolfHeading = ref _aspect.Heading.Get(wolf);
            float wolfScale = _aspect.BodyCapsule.Has(wolf) ? Mathf.Max(0.75f, _aspect.BodyCapsule.Get(wolf).VisualScale) : 1f;
            WolfEcsView wolfView = _aspect.WolfViewRef.Has(wolf) ? _aspect.WolfViewRef.Get(wolf).View : null;

            if (strategy == CarryStrategyKind.MouthCarry && resView is BurgerMushroomView burgerView)
            {
                if (isDropped)
                {
                    _aspect.Position.Get(resEnt).Value = dropPos;
                    burgerView.transform.SetPositionAndRotation(dropPos, Quaternion.Euler(0f, wolfHeading.YawDeg, 0f));
                }
                else if (gripAttached)
                {
                    _aspect.Position.Get(resEnt).Value = wolfPos;
                    if (wolfView != null)
                    {
                        burgerView.SyncCarriedAtMouthSocket(wolfView.MouthWorldPosition, wolfView.MouthWorldRotation);
                    }
                    else
                    {
                        burgerView.SyncCarriedInWolfMouth(wolfPos, Quaternion.Euler(0f, wolfHeading.YawDeg, 0f));
                    }
                }

                return;
            }

            if (strategy == CarryStrategyKind.HeavyDrag && resView is SheepEcsView sheepView)
            {
                if (isDropped)
                {
                    _aspect.Position.Get(resEnt).Value = dropPos;
                    sheepView.SyncDraggedOnGround(dropPos, wolfHeading.YawDeg);
                }
                else if (gripAttached)
                {
                    // Place carcass cleanly on the snow right in front of the wolf's pulling jaws!
                    Vector3 anchor = wolfPos + wolfHeading.Forward * (HeavyDragAnchorDistance * wolfScale);
                    anchor.y = wolfPos.y;
                    _aspect.Position.Get(resEnt).Value = anchor;
                    sheepView.SyncDraggedOnGround(anchor, wolfHeading.YawDeg);
                }
                else
                {
                    // During T2_DragHeavy_Start before grip_set: sheep lies on its flank where it was caught
                    Vector3 resPos = _aspect.Position.Get(resEnt).Value;
                    sheepView.SyncDraggedOnGround(resPos, wolfHeading.YawDeg);
                }
            }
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
                // Whole-carry item/carcass: assign ONLY the closest selected wolf so the pack doesn't dogpile one target!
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
                    _cancelScratch.Add(wolf);
                    continue;
                }

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                Vector3 resPos = _aspect.Position.Get(resEntity).Value;
                float reach = _aspect.InteractionRing.Get(resEntity).Radius + 1.05f;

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

                if (!IsResourceAvailable(prev.TargetResource, out ProtoEntity resEntity))
                {
                    if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
                    continue;
                }

                ref FoodAmount food = ref _aspect.FoodAmount.Get(resEntity);
                float wolfScale = _aspect.BodyCapsule.Has(wolf) ? Mathf.Max(0.75f, _aspect.BodyCapsule.Get(wolf).VisualScale) : 1f;
                float massKg = food.CarryMassKg > 0.01f
                    ? food.CarryMassKg
                    : (food.ResourceType == ResourceType.Burger ? 3.0f : 45.0f);
                float radiusM = food.CarryRadiusMeters > 0.01f
                    ? food.CarryRadiusMeters
                    : (food.ResourceType == ResourceType.Burger ? 0.55f : 1.20f);

                CarryStrategyKind strategy = CarryStrategyResolver.ResolveKind(massKg, radiusM, wolfScale);
                CarryProfile profile = CarryStrategyResolver.GetProfile(strategy);

                // Face resource immediately so Pickup_Grab_Mouth / DragHeavy_Start aligns cleanly
                Vector3 toRes = _aspect.Position.Get(resEntity).Value - _aspect.Position.Get(wolf).Value;
                toRes.y = 0f;
                if (toRes.sqrMagnitude > 0.001f)
                {
                    RotateHeadingTowards(wolf, toRes, 1.0f);
                }

                // Claim sheep immediately on pickup start so it stops wandering and drops onto its flank
                if (strategy == CarryStrategyKind.HeavyDrag && _aspect.SheepAiState.Has(resEntity))
                {
                    ref SheepAiState sheepAi = ref _aspect.SheepAiState.Get(resEntity);
                    sheepAi.Mode = SheepAiState.ModeCarried;
                    sheepAi.CarrierWolf = _world.PackEntity(wolf);
                }

                ref HarvestingResourceState harv = ref _aspect.HarvestingResourceState.Add(wolf);
                harv.TargetResource = prev.TargetResource;
                harv.DesiredType = prev.DesiredType;
                harv.CarryStrategy = strategy;
                harv.HarvestTimer = profile.PickupDuration;
                harv.Elapsed = 0f;
                harv.GripAttached = false;
                harv.AnimRevision = ++_carryAnimRevision;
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
                if (!IsResourceOwnedByOrAvailable(harv.TargetResource, wolf, out ProtoEntity resEntity))
                {
                    _cancelScratch.Add(wolf);
                    continue;
                }

                CarryProfile profile = CarryStrategyResolver.GetProfile(harv.CarryStrategy);
                harv.Elapsed += dt;
                harv.HarvestTimer -= dt;

                if (!harv.GripAttached)
                {
                    Vector3 toRes = _aspect.Position.Get(resEntity).Value - _aspect.Position.Get(wolf).Value;
                    toRes.y = 0f;
                    if (toRes.sqrMagnitude > 0.001f)
                    {
                        RotateHeadingTowards(wolf, toRes, dt);
                    }

                    if (harv.Elapsed >= profile.GripAttachTime)
                    {
                        harv.GripAttached = true;

                        if (harv.CarryStrategy == CarryStrategyKind.MouthCarry
                            && _aspect.FoodViewRef.Has(resEntity)
                            && _aspect.FoodViewRef.Get(resEntity).View is BurgerMushroomView burger)
                        {
                            Vector3 resPos = _aspect.Position.Get(resEntity).Value;
                            _vfxService.SpawnFoodFlakesBurst(resPos + Vector3.up * 0.45f, Vector3.up, burger.NextBurgerCrumbColor(), 0.85f);
                        }
                    }
                }
                else if (harv.CarryStrategy == CarryStrategyKind.HeavyDrag && harv.Elapsed >= profile.PickupPullStartTime)
                {
                    // Exact manifest pull_begin (0.80..1.267s): gentle initial backward pull step into DragHeavy_Loop!
                    float pullT = Mathf.Clamp01((harv.Elapsed - profile.PickupPullStartTime) / 0.40f);
                    float pullSpeed = Mathf.Lerp(0f, profile.NaturalCarrySpeed, pullT);
                    ApplySmallGroundedStep(wolf, -_aspect.Heading.Get(wolf).Forward * (pullSpeed * dt));
                }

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

                if (!IsResourceOwnedByOrAvailable(harv.TargetResource, wolf, out ProtoEntity resEntity))
                {
                    if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
                    continue;
                }

                ref FoodAmount food = ref _aspect.FoodAmount.Get(resEntity);
                CarryProfile profile = CarryStrategyResolver.GetProfile(harv.CarryStrategy);
                bool carriedWhole = false;
                ProtoPackedEntity carriedPacked = default;

                if (food.IsCarriableWhole)
                {
                    if (_aspect.SheepAiState.Has(resEntity))
                    {
                        ref SheepAiState sheepAi = ref _aspect.SheepAiState.Get(resEntity);
                        sheepAi.Mode = SheepAiState.ModeCarried;
                        sheepAi.CarrierWolf = _world.PackEntity(wolf);
                    }

                    carriedWhole = true;
                    carriedPacked = harv.TargetResource;
                }
                else
                {
                    Vector3 resPos = _aspect.Position.Get(resEntity).Value;
                    ResourcePointView view = _aspect.FoodViewRef.Get(resEntity).View;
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

                // Transition to Stage 3: ReturningToBaseState (MouthCarry forward / HeavyDrag backward!)
                ref ReturningToBaseState ret = ref _aspect.ReturningToBaseState.Add(wolf);
                ret.CarriedType = harv.DesiredType;
                ret.CarryStrategy = harv.CarryStrategy;
                ret.CarriedSheepEntity = carriedPacked;
                ret.HasCarriedSheep = carriedWhole;
                ret.AnimRevision = ++_carryAnimRevision;
                ret.DragCyclePhase = 0f;
                ret.DragAnimSpeed = harv.CarryStrategy == CarryStrategyKind.HeavyDrag ? 1.42f : 1.0f;
                ret.DragSwayDeg = 0f;
                ret.DraggedItemWorldPos = _aspect.Position.Get(resEntity).Value;
                ret.DraggedItemYawDeg = _aspect.Heading.Get(wolf).YawDeg;
                ret.DraggedItemPosInit = true;
                ret.DragPausePhase = ReturningToBaseState.DragPauseNone;
                ret.DragPauseTimer = 0f;
                ret.DragPauseElapsed = 0f;
                ref WolfIdentity dragSeedId = ref _aspect.WolfIdentity.Get(wolf);
                ret.DragDistanceUntilPause = 5.5f + ((dragSeedId.WanderSeed * 2.71f) % 3.2f);
                ret.DragSurveyYawDeg = _aspect.Heading.Get(wolf).YawDeg;
                ret.DragSurveyLookTarget = _worldState.LairPosition + Vector3.up * 1.15f;

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                Vector3 lairPos = _worldState.LairPosition;
                int fieldId = AcquireField(wolfPos, lairPos);

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                intent.Destination = lairPos;
                intent.GroupTargetCenter = lairPos;
                intent.StoppingDistance = LairDepositRadiusMeters * 0.78f;
                intent.DesiredSpeed = profile.DesiredCarrySpeed * identity.SpeedMultiplier;
                intent.FlowFieldId = fieldId;
                intent.IsSprint = false;
                intent.ClosestDistToGoal = float.MaxValue;

                SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false);
                _aspect.MoveOrderTag.GetOrAdd(wolf);
                _aspect.MovingTag.GetOrAdd(wolf);
            }
        }

        private void TickReturningToBase(float dt)
        {
            if (_aspect.ReturningToBaseState.Len() == 0) return;

            _transitionScratch.Clear();
            Vector3 lairPos = _worldState.LairPosition;
            float depositDistSqr = LairDepositRadiusMeters * LairDepositRadiusMeters;
            const float minDistFromLairToPauseSqr = 8.0f * 8.0f;

            foreach (ProtoEntity wolf in _aspect.WorkersReturningToBase)
            {
                ref ReturningToBaseState ret = ref _aspect.ReturningToBaseState.Get(wolf);
                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                Vector3 toLair = lairPos - wolfPos;
                toLair.y = 0f;

                if (ret.CarryStrategy == CarryStrategyKind.HeavyDrag)
                {
                    CarryProfile profile = CarryStrategyResolver.GetProfile(CarryStrategyKind.HeavyDrag);
                    if (ret.DragPausePhase == ReturningToBaseState.DragPauseNone)
                    {
                        if (toLair.sqrMagnitude <= depositDistSqr || !_aspect.MovingTag.Has(wolf))
                        {
                            _transitionScratch.Add(wolf);
                            continue;
                        }

                        if (toLair.sqrMagnitude > minDistFromLairToPauseSqr)
                        {
                            float spd = _aspect.Velocity.Get(wolf).RealWorldSpeed;
                            ret.DragDistanceUntilPause -= spd * dt;
                            if (ret.DragDistanceUntilPause <= 0f)
                            {
                                // Pause dragging: release carcass -> animated Pivot_180/90 to Lair -> survey w/ head pendulum -> Pivot back -> re-grab!
                                ret.DragPausePhase = ReturningToBaseState.DragPauseReleasing;
                                ret.DragPauseElapsed = 0f;
                                ret.DragPauseDuration = profile.DropDuration;
                                ret.DragPauseTimer = profile.DropDuration;
                                ret.AnimRevision = ++_carryAnimRevision;
                            }
                        }
                    }
                    else if (ret.DragPausePhase == ReturningToBaseState.DragPauseReleasing)
                    {
                        ret.DragPauseElapsed += dt;
                        ret.DragPauseTimer -= dt;
                        if (ret.DragPauseTimer <= 0f)
                        {
                            // Animated turn-in-place (T1_Pivot_180_L/R or T1_Pivot_90_L/R) straight toward the Lair!
                            Vector3 toLairDir = toLair.sqrMagnitude > 0.04f ? toLair.normalized : -_aspect.Heading.Get(wolf).Forward;
                            float lairYawDeg = Mathf.Atan2(toLairDir.x, toLairDir.z) * Mathf.Rad2Deg;

                            ref Heading wolfHeading = ref _aspect.Heading.Get(wolf);
                            float signedToLair = Mathf.DeltaAngle(wolfHeading.YawDeg, lairYawDeg);
                            float absToLair = Mathf.Abs(signedToLair);
                            float turnSign = (absToLair > 8f && absToLair < 172f)
                                ? Mathf.Sign(signedToLair)
                                : (((((int)wolf + (int)ret.AnimRevision) & 1) == 0) ? 1f : -1f);
                            float targetDelta = absToLair >= 172f ? (turnSign * 180f) : signedToLair;

                            bool usePivot180 = Mathf.Abs(targetDelta) >= 125f;
                            float pivotDur = usePivot180 ? 0.90f : 0.60f;
                            ret.DragPivotAnimHash = usePivot180
                                ? (turnSign >= 0f ? GameConstants.AnimatorStates.T1Pivot180R : GameConstants.AnimatorStates.T1Pivot180L)
                                : (turnSign >= 0f ? GameConstants.AnimatorStates.T1Pivot90R : GameConstants.AnimatorStates.T1Pivot90L);
                            ret.DragPivotStartYawDeg = wolfHeading.YawDeg;
                            ret.DragPivotDeltaYawDeg = targetDelta;
                            ret.DragSurveyTurnSign = turnSign;
                            ret.DragSurveyYawDeg = (wolfHeading.YawDeg + targetDelta + 360f) % 360f;
                            ret.DragSurveyLookTarget = lairPos + Vector3.up * 1.45f;

                            ret.DragPausePhase = ReturningToBaseState.DragPausePivotToLair;
                            ret.DragPauseElapsed = 0f;
                            ret.DragPauseDuration = pivotDur;
                            ret.DragPauseTimer = pivotDur;
                            ret.AnimRevision = ++_carryAnimRevision;
                        }
                    }
                    else if (ret.DragPausePhase == ReturningToBaseState.DragPausePivotToLair)
                    {
                        ret.DragPauseElapsed += dt;
                        ret.DragPauseTimer -= dt;
                        if (ret.DragPauseTimer <= 0f)
                        {
                            ref WolfIdentity id = ref _aspect.WolfIdentity.Get(wolf);
                            float surveyDur = 1.95f + ((id.WanderSeed * 1.37f + ret.AnimRevision * 0.43f) % 0.55f);
                            ret.DragPausePhase = ReturningToBaseState.DragPauseSurveying;
                            ret.DragPauseElapsed = 0f;
                            ret.DragPauseDuration = surveyDur;
                            ret.DragPauseTimer = surveyDur;
                            ret.AnimRevision = ++_carryAnimRevision;
                        }
                    }
                    else if (ret.DragPausePhase == ReturningToBaseState.DragPauseSurveying)
                    {
                        ret.DragPauseElapsed += dt;
                        ret.DragPauseTimer -= dt;
                        if (ret.DragPauseTimer <= 0f)
                        {
                            // Animated pivot-in-place back toward the lying sheep carcass!
                            ref Heading wolfHeading = ref _aspect.Heading.Get(wolf);
                            Vector3 toCarcass = ret.DraggedItemWorldPos - wolfPos;
                            toCarcass.y = 0f;
                            float carcassYaw = toCarcass.sqrMagnitude > 0.001f
                                ? Mathf.Atan2(toCarcass.x, toCarcass.z) * Mathf.Rad2Deg
                                : (wolfHeading.YawDeg + 180f) % 360f;
                            float signedBack = Mathf.DeltaAngle(wolfHeading.YawDeg, carcassYaw);
                            float absBack = Mathf.Abs(signedBack);
                            // Prefer reversing the original spin direction on 180-deg turns so it looks natural
                            float backSign = (absBack > 8f && absBack < 172f)
                                ? Mathf.Sign(signedBack)
                                : (ret.DragSurveyTurnSign != 0f ? -ret.DragSurveyTurnSign : 1f);
                            float backDelta = absBack >= 172f ? (backSign * 180f) : signedBack;

                            bool usePivot180 = Mathf.Abs(backDelta) >= 125f;
                            float pivotDur = usePivot180 ? 0.90f : 0.60f;
                            ret.DragPivotAnimHash = usePivot180
                                ? (backSign >= 0f ? GameConstants.AnimatorStates.T1Pivot180R : GameConstants.AnimatorStates.T1Pivot180L)
                                : (backSign >= 0f ? GameConstants.AnimatorStates.T1Pivot90R : GameConstants.AnimatorStates.T1Pivot90L);
                            ret.DragPivotStartYawDeg = wolfHeading.YawDeg;
                            ret.DragPivotDeltaYawDeg = backDelta;

                            ret.DragPausePhase = ReturningToBaseState.DragPausePivotToCarcass;
                            ret.DragPauseElapsed = 0f;
                            ret.DragPauseDuration = pivotDur;
                            ret.DragPauseTimer = pivotDur;
                            ret.AnimRevision = ++_carryAnimRevision;
                        }
                    }
                    else if (ret.DragPausePhase == ReturningToBaseState.DragPausePivotToCarcass)
                    {
                        ret.DragPauseElapsed += dt;
                        ret.DragPauseTimer -= dt;
                        if (ret.DragPauseTimer <= 0f)
                        {
                            ret.DragPausePhase = ReturningToBaseState.DragPauseRegrabbing;
                            ret.DragPauseElapsed = 0f;
                            ret.DragPauseDuration = profile.PickupDuration;
                            ret.DragPauseTimer = profile.PickupDuration;
                            ret.AnimRevision = ++_carryAnimRevision;
                        }
                    }
                    else if (ret.DragPausePhase == ReturningToBaseState.DragPauseRegrabbing)
                    {
                        ret.DragPauseElapsed += dt;
                        ret.DragPauseTimer -= dt;
                        if (ret.DragPauseTimer <= 0f)
                        {
                            ref WolfIdentity id = ref _aspect.WolfIdentity.Get(wolf);
                            ret.DragPausePhase = ReturningToBaseState.DragPauseNone;
                            ret.DragPauseElapsed = 0f;
                            ret.DragPauseTimer = 0f;
                            ret.DragCyclePhase = 0f;
                            ret.DragDistanceUntilPause = 6.2f + ((id.WanderSeed * 3.17f + ret.AnimRevision * 1.29f) % 3.4f);
                            ret.AnimRevision = ++_carryAnimRevision;
                        }
                    }

                    continue;
                }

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

                CarryProfile profile = CarryStrategyResolver.GetProfile(ret.CarryStrategy);
                ref DepositingResourceState dep = ref _aspect.DepositingResourceState.Add(wolf);
                dep.CarriedType = ret.CarriedType;
                dep.CarryStrategy = ret.CarryStrategy;
                dep.CarriedSheepEntity = ret.CarriedSheepEntity;
                dep.HasCarriedSheep = ret.HasCarriedSheep;
                dep.GripReleased = false;
                dep.DropGroundPos = _aspect.Position.Get(wolf).Value;
                dep.DepositTimer = profile.DropDuration;
                dep.Elapsed = 0f;
                dep.AnimRevision = ++_carryAnimRevision;
            }
        }

        private void TickDepositing(float dt, in WolfBalanceData balance)
        {
            if (_aspect.DepositingResourceState.Len() == 0) return;

            _transitionScratch.Clear();
            foreach (ProtoEntity wolf in _aspect.WorkersDepositing)
            {
                ref DepositingResourceState dep = ref _aspect.DepositingResourceState.Get(wolf);
                CarryProfile profile = CarryStrategyResolver.GetProfile(dep.CarryStrategy);

                dep.Elapsed += dt;
                dep.DepositTimer -= dt;

                // Manifest braking settle during first ~0.47..0.50s of Drop_Deposit_Mouth / DragHeavy_End
                if (dep.Elapsed < profile.DropBrakeEndTime)
                {
                    float brakeT = 1f - Mathf.Clamp01(dep.Elapsed / Mathf.Max(0.05f, profile.DropBrakeEndTime));
                    float stepSpeed = profile.NaturalCarrySpeed * brakeT * 0.55f;
                    Vector3 moveDir = profile.MoveBackward
                        ? -_aspect.Heading.Get(wolf).Forward
                        : _aspect.Heading.Get(wolf).Forward;
                    ApplySmallGroundedStep(wolf, moveDir * (stepSpeed * dt));
                }

                if (!dep.GripReleased && dep.Elapsed >= profile.GripReleaseTime)
                {
                    dep.GripReleased = true;
                    Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                    Vector3 fwd = _aspect.Heading.Get(wolf).Forward;
                    float offset = dep.CarryStrategy == CarryStrategyKind.HeavyDrag ? HeavyDragAnchorDistance : 1.15f;
                    Vector3 groundDrop = wolfPos + fwd * offset;
                    groundDrop.y = wolfPos.y;
                    dep.DropGroundPos = groundDrop;
                }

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

                // Despawn delivered resource cleanly back to pool
                if (dep.HasCarriedSheep
                    && dep.CarriedSheepEntity.TryUnpack(_world, out ProtoEntity itemEnt)
                    && _aspect.FoodTag.Has(itemEnt))
                {
                    if (_aspect.FoodViewRef.Has(itemEnt))
                    {
                        ref FoodViewRef viewRef = ref _aspect.FoodViewRef.Get(itemEnt);
                        _worldState.DespawnResourceView(viewRef.View, dep.CarriedType);
                        viewRef.View = null;
                    }

                    _world.DelEntity(itemEnt);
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
                    SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false);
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

        private bool IsResourceOwnedByOrAvailable(ProtoPackedEntity packed, ProtoEntity ownerWolf, out ProtoEntity entity)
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
                ref SheepAiState ai = ref _aspect.SheepAiState.Get(entity);
                if (ai.Mode == SheepAiState.ModeDead)
                {
                    return false;
                }

                if (ai.Mode == SheepAiState.ModeCarried)
                {
                    return ai.CarrierWolf.TryUnpack(_world, out ProtoEntity carrier) && carrier == ownerWolf;
                }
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

        private void RotateHeadingTowards(ProtoEntity wolf, Vector3 toTarget, float dt)
        {
            if (toTarget.sqrMagnitude < 0.0004f)
            {
                return;
            }

            ref Heading heading = ref _aspect.Heading.Get(wolf);
            float targetYaw = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
            heading.YawDeg = Mathf.MoveTowardsAngle(heading.YawDeg, targetYaw, PickupFacingTurnRateDeg * dt);
            float rad = heading.YawDeg * Mathf.Deg2Rad;
            heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private void SyncHeavyDraggedItemWithStickSlip(
            ProtoEntity wolf,
            ProtoEntity resEnt,
            ref ReturningToBaseState ret,
            float dt)
        {
            if (!_aspect.FoodViewRef.Has(resEnt))
            {
                return;
            }

            ResourcePointView resView = _aspect.FoodViewRef.Get(resEnt).View;
            if (!(resView is SheepEcsView sheepView))
            {
                return;
            }

            Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
            ref Heading wolfHeading = ref _aspect.Heading.Get(wolf);
            float wolfScale = _aspect.BodyCapsule.Has(wolf) ? Mathf.Max(0.75f, _aspect.BodyCapsule.Get(wolf).VisualScale) : 1f;

            Vector3 idealAnchor = wolfPos + wolfHeading.Forward * (HeavyDragAnchorDistance * wolfScale);
            idealAnchor.y = wolfPos.y;

            if (!ret.DraggedItemPosInit)
            {
                ret.DraggedItemWorldPos = idealAnchor;
                ret.DraggedItemYawDeg = wolfHeading.YawDeg;
                ret.DraggedItemPosInit = true;
            }
            else
            {
                // During rest/route-survey pause, leave the carcass resting motionless on the snow
                // while the wolf releases its jaws, stands up, looks toward the Lair, and reaches back down!
                CarryProfile dragProfile = CarryStrategyResolver.GetProfile(CarryStrategyKind.HeavyDrag);
                bool carcassRestingOnSnow =
                    (ret.DragPausePhase == ReturningToBaseState.DragPauseReleasing && ret.DragPauseElapsed >= dragProfile.GripReleaseTime)
                    || ret.DragPausePhase == ReturningToBaseState.DragPausePivotToLair
                    || ret.DragPausePhase == ReturningToBaseState.DragPauseSurveying
                    || ret.DragPausePhase == ReturningToBaseState.DragPausePivotToCarcass
                    || (ret.DragPausePhase == ReturningToBaseState.DragPauseRegrabbing && ret.DragPauseElapsed < dragProfile.GripAttachTime);

                if (!carcassRestingOnSnow)
                {
                    // Stick-slip snow friction: carcass resists tiny initial tension (<0.07m slack),
                    // then breaks free and slides smoothly behind the wolf's jaws without ever detaching (>0.22m)!
                    Vector3 delta = idealAnchor - ret.DraggedItemWorldPos;
                    delta.y = 0f;
                    float dist = delta.magnitude;
                    const float staticFrictionSlack = 0.07f;
                    const float maxTautStretch = 0.22f;

                    if (dist > staticFrictionSlack)
                    {
                        float pullRatio = Mathf.InverseLerp(staticFrictionSlack, maxTautStretch, dist);
                        float slideRate = Mathf.Lerp(4.5f, 18.0f, pullRatio);
                        float stepT = 1f - Mathf.Exp(-slideRate * Mathf.Max(0.001f, dt));
                        ret.DraggedItemWorldPos = Vector3.Lerp(ret.DraggedItemWorldPos, idealAnchor, stepT);

                        // Hard taut clamp so jaws stay visually locked to the sheep's wool on sharp heaves/turns
                        Vector3 afterDelta = ret.DraggedItemWorldPos - idealAnchor;
                        afterDelta.y = 0f;
                        float afterDist = afterDelta.magnitude;
                        if (afterDist > maxTautStretch)
                        {
                            ret.DraggedItemWorldPos = idealAnchor + afterDelta * (maxTautStretch / afterDist);
                        }
                    }
                    else if (dist > 0.001f)
                    {
                        // Tiny micro-creep when nearly stopped so carcass settles cleanly
                        ret.DraggedItemWorldPos = Vector3.Lerp(ret.DraggedItemWorldPos, idealAnchor, 1f - Mathf.Exp(-1.2f * Mathf.Max(0.001f, dt)));
                    }

                    ret.DraggedItemWorldPos.y = wolfPos.y;

                    // Soft lagged carcass yaw + slight sway opposite to wolf shoulder heave
                    float targetCarcassYaw = wolfHeading.YawDeg - ret.DragSwayDeg * 1.15f;
                    ret.DraggedItemYawDeg = Mathf.LerpAngle(ret.DraggedItemYawDeg, targetCarcassYaw, 1f - Mathf.Exp(-5.5f * Mathf.Max(0.001f, dt)));
                }
            }

            _aspect.Position.Get(resEnt).Value = ret.DraggedItemWorldPos;
            sheepView.SyncDraggedOnGround(ret.DraggedItemWorldPos, ret.DraggedItemYawDeg);
        }

        private void ApplySmallGroundedStep(ProtoEntity wolf, Vector3 step)
        {
            step.y = 0f;
            if (step.sqrMagnitude < 1e-10f)
            {
                return;
            }

            ref Position pos = ref _aspect.Position.Get(wolf);
            Vector3 next = pos.Value + step;
            if (!NavMesh.Raycast(pos.Value, next, out _, NavMesh.AllAreas)
                && NavMesh.SamplePosition(next, out NavMeshHit hit, 1.8f, NavMesh.AllAreas))
            {
                pos.Value = hit.position;
            }
        }

        private void ClearOtherStates(ProtoEntity wolf)
        {
            WolfLocomotionEcsSystem.TryBeginStandUpIfLying(_aspect, wolf);
            if (_aspect.IdleState.Has(wolf)) _aspect.IdleState.Del(wolf);
            if (_aspect.WanderState.Has(wolf)) _aspect.WanderState.Del(wolf);
            if (_aspect.RestState.Has(wolf)) _aspect.RestState.Del(wolf);
            if (_aspect.AttackTargetRef.Has(wolf)) _aspect.AttackTargetRef.Del(wolf);
            if (_aspect.EatTargetRef.Has(wolf)) _aspect.EatTargetRef.Del(wolf);
            if (_aspect.EatCorpseRef.Has(wolf)) _aspect.EatCorpseRef.Del(wolf);
            if (_aspect.AttackMoveOrder.Has(wolf)) _aspect.AttackMoveOrder.Del(wolf);
            if (_aspect.DuelState.Has(wolf)) _aspect.DuelState.Del(wolf);
            if (_aspect.HowlState.Has(wolf)) _aspect.HowlState.Del(wolf);
            if (_aspect.SocialActionState.Has(wolf)) _aspect.SocialActionState.Del(wolf);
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
