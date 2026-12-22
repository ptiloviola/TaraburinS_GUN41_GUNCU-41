using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Pure zero-GC ECS Feeding system with 1-to-1 OOP WolfEatState &amp; PackFeedingCoordinator parity:
    /// - Closest wolves surround the food in contact ring (Eat_St -> Eat loop) with colored food chunk VFX.
    /// - Outer wolves wait patiently in WaitingForOpening, probing least-crowded ring openings.
    /// - Nearby eating wolves periodically snarl (Ex_Roar / Notice) at each other.
    /// - Satiated wolves immediately hand off their vacated slot to the nearest waiting packmate,
    ///   then retreat away from the food to RestState (curl up &amp; sleep while crowd parts around them!).
    /// </summary>
    public sealed class EatExecutionEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float ContactMarginMeters = 0.85f;
        private const float SlotArrivalDistSqr = 0.72f * 0.72f;
        private const float FacingTurnSpeedDegPerSec = 360f;
        private const float ApproachingRepathInterval = 0.55f;
        private const float OpeningProbeInterval = 0.55f;
        private const float EatingYieldResistance = 0.80f;
        private const float WaitingYieldResistance = 0.28f;
        private const float AlphaBaseYieldResistance = 0.35f;
        private const int FoodSlotRingSampleCount = 10;
        private const float FoodSlotNavMeshSampleRadius = 1.8f;
        private const float OpenSpaceScoreWeight = 2.4f;
        private const float TravelDistanceScoreWeight = 0.45f;

        private struct VacatedSlotEvent
        {
            public ProtoPackedEntity FoodEntity;
            public Vector3 VacatedPos;
            public ProtoEntity LeavingWolf;
        }

        private struct SatiatedRetreatItem
        {
            public ProtoEntity Wolf;
            public Vector3 FoodPos;
        }

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PackVfxService _vfxService;

        private readonly List<ProtoEntity> _stopMoveScratch = new List<ProtoEntity>(128);
        private readonly List<ProtoEntity> _startMoveScratch = new List<ProtoEntity>(128);
        private readonly List<ProtoEntity> _finishEatScratch = new List<ProtoEntity>(128);
        private readonly List<SatiatedRetreatItem> _toRestScratch = new List<SatiatedRetreatItem>(64);
        private readonly List<VacatedSlotEvent> _vacatedSlotsScratch = new List<VacatedSlotEvent>(32);
        private readonly List<ProtoEntity> _depletedFoodsScratch = new List<ProtoEntity>(16);
        private readonly List<ProtoEntity> _killedSheepScratch = new List<ProtoEntity>(16);

        private ProtoWorld _world;

        public EatExecutionEcsSystem(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            PackVfxService vfxService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            if (_aspect.EatTargetRef.Len() == 0)
            {
                return;
            }

            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            System.Random rng = _worldState.Rng;

            _stopMoveScratch.Clear();
            _startMoveScratch.Clear();
            _finishEatScratch.Clear();
            _toRestScratch.Clear();
            _vacatedSlotsScratch.Clear();
            _depletedFoodsScratch.Clear();
            _killedSheepScratch.Clear();

            foreach (ProtoEntity wolf in _aspect.EatingWolves)
            {
                if (_aspect.DuelState.Has(wolf))
                {
                    continue;
                }

                ref EatTargetRef eat = ref _aspect.EatTargetRef.Get(wolf);

                // Safe generational unpack (zero exceptions if food was just depleted & destroyed!)
                if (!eat.TargetEntity.TryUnpack(_world, out ProtoEntity foodEntity)
                    || !_aspect.FoodTag.Has(foodEntity)
                    || !_aspect.FoodAmount.Has(foodEntity)
                    || _aspect.FoodAmount.Get(foodEntity).Current <= 0f)
                {
                    _finishEatScratch.Add(wolf);
                    continue;
                }

                if (eat.SnarlCooldownTimer > 0f)
                {
                    eat.SnarlCooldownTimer -= dt;
                }

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                Vector3 foodPos = _aspect.Position.Get(foodEntity).Value;
                float ringRadius = _aspect.InteractionRing.Get(foodEntity).Radius;

                Vector3 toFood = foodPos - wolfPos;
                toFood.y = 0f;
                bool isLivingSheep = _aspect.SheepAiState.Has(foodEntity)
                    && _aspect.SheepAiState.Get(foodEntity).Mode != SheepAiState.ModeDead;
                float maxContactDist = ringRadius + (isLivingSheep ? 1.25f : ContactMarginMeters);
                bool inContactRange = toFood.sqrMagnitude <= maxContactDist * maxContactDist;
                bool isMoving = _aspect.MovingTag.Has(wolf);

                // Hunting a living sheep ("Убить"): sprint & pounce to catch it, then kill it into an edible corpse!
                if (isLivingSheep)
                {
                    bool isPouncingSheep = _aspect.LocomotionManeuverState.Has(wolf)
                        && _aspect.LocomotionManeuverState.Get(wolf).Mode == LocomotionManeuverState.ModePounceLunge;

                    if (isPouncingSheep)
                    {
                        float pounceElapsed = _aspect.LocomotionManeuverState.Get(wolf).Elapsed;
                        if (inContactRange && pounceElapsed >= 0.45f)
                        {
                            ref SheepAiState sheepAi = ref _aspect.SheepAiState.Get(foodEntity);
                            sheepAi.Mode = SheepAiState.ModeDead;
                            sheepAi.CarrierWolf = default;
                            _vfxService.SpawnDeathBloodPool(foodPos);
                            _vfxService.SpawnBloodFleshBurst(foodPos + Vector3.up * 0.45f, Vector3.up, 1.65f);
                            if (_aspect.FoodViewRef.Has(foodEntity) && _aspect.FoodViewRef.Get(foodEntity).View is SheepEcsView sheepView)
                            {
                                sheepView.SetDeadVisuals();
                            }

                            _killedSheepScratch.Add(foodEntity);
                            _finishEatScratch.Add(wolf);
                            if (isMoving) _stopMoveScratch.Add(wolf);
                        }

                        continue;
                    }

                    if (inContactRange)
                    {
                        ref SheepAiState sheepAi = ref _aspect.SheepAiState.Get(foodEntity);
                        sheepAi.Mode = SheepAiState.ModeDead;
                        sheepAi.CarrierWolf = default;
                        _vfxService.SpawnDeathBloodPool(foodPos);
                        _vfxService.SpawnBloodFleshBurst(foodPos + Vector3.up * 0.45f, Vector3.up, 1.55f);
                        if (_aspect.FoodViewRef.Has(foodEntity) && _aspect.FoodViewRef.Get(foodEntity).View is SheepEcsView sheepView)
                        {
                            sheepView.SetDeadVisuals();
                        }

                        RotateHeadingTowards(wolf, toFood, 1.0f);
                        int killBiteHash = rng.Next(2) == 0
                            ? GameConstants.AnimatorStates.T2BiteShakeWide
                            : GameConstants.AnimatorStates.T2BiteShakeNarrow;
                        SetAmbientAnim(wolf, killBiteHash, 0.08f, true, false, true, 0.26f);
                        _killedSheepScratch.Add(foodEntity);
                        _finishEatScratch.Add(wolf);
                        if (isMoving) _stopMoveScratch.Add(wolf);
                        continue;
                    }

                    // Phase 2: Pounce leap onto fleeing sheep when cleanly aligned within [1.35..3.60 m] beyond contact ring!
                    if (_aspect.LocomotionManeuverState.Has(wolf))
                    {
                        ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(wolf);
                        if (maneuver.Mode == LocomotionManeuverState.ModeNone && maneuver.PounceCooldown <= 0f)
                        {
                            float distToSheep = toFood.magnitude;
                            if (distToSheep >= ringRadius + 1.35f && distToSheep <= ringRadius + 3.60f)
                            {
                                Vector3 dirToSheep = toFood / distToSheep;
                                if (Vector3.Dot(_aspect.Heading.Get(wolf).Forward, dirToSheep) >= 0.82f)
                                {
                                    float leapDist = Mathf.Clamp(distToSheep - ringRadius * 0.75f, 1.05f, 3.05f);
                                    if (!NavMesh.Raycast(wolfPos, wolfPos + dirToSheep * leapDist, out _, NavMesh.AllAreas))
                                    {
                                        maneuver.Mode = LocomotionManeuverState.ModePounceLunge;
                                        maneuver.Elapsed = 0f;
                                        maneuver.Duration = 0.933f;
                                        maneuver.HopDir = dirToSheep;
                                        maneuver.EntrySpeed = leapDist;
                                        maneuver.Revision++;
                                        continue;
                                    }
                                }
                            }
                        }
                    }

                    eat.RepathTimer -= dt;
                    if (eat.RepathTimer <= 0f || !isMoving)
                    {
                        eat.RepathTimer = 0.18f;
                        ref WolfIdentity hunterId = ref _aspect.WolfIdentity.Get(wolf);
                        ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                        intent.Destination = foodPos;
                        intent.GroupTargetCenter = foodPos;
                        intent.DesiredSpeed = balance.SprintRunSpeed * hunterId.SpeedMultiplier;
                        intent.IsSprint = true;
                        intent.ClosestDistToGoal = float.MaxValue;
                        if (!isMoving) _startMoveScratch.Add(wolf);
                    }

                    continue;
                }

                if (eat.Phase == EatTargetRef.PhaseApproaching)
                {
                    Vector3 toSlot = eat.AssignedSlot - wolfPos;
                    toSlot.y = 0f;
                    bool reachedSlot = !isMoving || toSlot.sqrMagnitude <= SlotArrivalDistSqr;
                    float currentSpeed = _aspect.Velocity.Get(wolf).SignedForwardGroundSpeed;

                    if (inContactRange && (reachedSlot || currentSpeed < 0.25f))
                    {
                        BeginEatingStart(wolf, ref eat, in balance, rng);
                        if (isMoving) _stopMoveScratch.Add(wolf);
                        continue;
                    }

                    if (reachedSlot && !inContactRange)
                    {
                        EnterWaitingForOpening(wolf, ref eat, in balance, rng);
                        if (isMoving) _stopMoveScratch.Add(wolf);
                        continue;
                    }

                    eat.RepathTimer -= dt;
                    if (eat.RepathTimer <= 0f)
                    {
                        eat.RepathTimer = ApproachingRepathInterval * NextRange(rng, 0.75f, 1.35f);
                        ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);

                        // If chasing a wandering sheep that moved away, refresh the assigned ring slot around its live position
                        if (_aspect.SheepAiState.Has(foodEntity))
                        {
                            Vector3 movedDelta = foodPos - intent.GroupTargetCenter;
                            movedDelta.y = 0f;
                            if (movedDelta.sqrMagnitude > 0.85f * 0.85f)
                            {
                                Vector3 dirFromFood = toFood.sqrMagnitude > 0.01f ? -toFood.normalized : Vector3.forward;
                                eat.AssignedSlot = NavMeshQueryHelper.SampleNavMeshOrFallback(foodPos + dirFromFood * ringRadius, foodPos);
                            }
                        }

                        intent.Destination = eat.AssignedSlot;
                        intent.GroupTargetCenter = foodPos;
                    }

                    continue;
                }

                if (eat.Phase == EatTargetRef.PhaseWaitingForOpening)
                {
                    RotateHeadingTowards(wolf, toFood, dt);
                    if (inContactRange)
                    {
                        BeginEatingStart(wolf, ref eat, in balance, rng);
                        continue;
                    }

                    eat.RepathTimer -= dt;
                    if (eat.RepathTimer <= 0f)
                    {
                        eat.RepathTimer = OpeningProbeInterval * NextRange(rng, 0.75f, 1.45f);
                        if (!TryFindLeastCrowdedFoodSlot(wolf, foodPos, ringRadius, rng, out Vector3 desiredSlot))
                        {
                            Vector3 dirFromFood = toFood.sqrMagnitude > 0.01f ? -toFood.normalized : Vector3.forward;
                            float jitterDeg = NextRange(rng, -40f, 40f);
                            Vector3 probeDir = Quaternion.Euler(0f, jitterDeg, 0f) * dirFromFood;
                            desiredSlot = NavMeshQueryHelper.SampleNavMeshOrFallback(foodPos + probeDir * ringRadius, foodPos);
                        }

                        eat.AssignedSlot = desiredSlot;
                        eat.Phase = EatTargetRef.PhaseApproaching;

                        ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
                        identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

                        ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                        intent.Destination = desiredSlot;
                        intent.GroupTargetCenter = foodPos;
                        intent.DesiredSpeed = Mathf.Max(1.0f, balance.PatrolWalkSpeed) * 1.35f * identity.SpeedMultiplier;
                        intent.ClosestDistToGoal = float.MaxValue;

                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, 0.05f);
                        _startMoveScratch.Add(wolf);
                    }

                    continue;
                }

                if (eat.Phase == EatTargetRef.PhaseSnarling)
                {
                    if (isMoving) _stopMoveScratch.Add(wolf);
                    Vector3 toAggressor = eat.SnarlLookPos - wolfPos;
                    toAggressor.y = 0f;
                    RotateHeadingTowards(wolf, toAggressor, dt * 1.25f);

                    eat.PhaseTimer -= dt;
                    if (eat.PhaseTimer <= 0f)
                    {
                        eat.Phase = EatTargetRef.PhaseEatingLoop;
                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.EatLoop, balance.DefaultCrossFadeDuration, false, false, true, 0.05f);
                    }

                    continue;
                }

                // Starting or EatingLoop: if pushed out of feeding reach, step back into WaitingForOpening
                if (!inContactRange)
                {
                    EnterWaitingForOpening(wolf, ref eat, in balance, rng);
                    continue;
                }

                if (isMoving) _stopMoveScratch.Add(wolf);
                RotateHeadingTowards(wolf, toFood, dt);

                if (eat.Phase == EatTargetRef.PhaseStarting)
                {
                    eat.PhaseTimer -= dt;
                    if (eat.PhaseTimer <= 0f)
                    {
                        eat.Phase = EatTargetRef.PhaseEatingLoop;
                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.EatLoop, balance.DefaultCrossFadeDuration, false, false, true, 0.05f);
                    }

                    continue;
                }

                // PhaseEatingLoop: consume resource, gain satiety & dominance, emit colored food chunks!
                ref FoodAmount food = ref _aspect.FoodAmount.Get(foodEntity);

                // If wolves start eating a living sheep, kill it immediately (Death pose + blood pool)
                if (_aspect.SheepAiState.Has(foodEntity))
                {
                    ref SheepAiState sheepAi = ref _aspect.SheepAiState.Get(foodEntity);
                    if (sheepAi.Mode != SheepAiState.ModeDead)
                    {
                        sheepAi.Mode = SheepAiState.ModeDead;
                        sheepAi.CarrierWolf = default;
                        _vfxService.SpawnDeathBloodPool(foodPos);
                        _vfxService.SpawnBloodFleshBurst(foodPos + Vector3.up * 0.45f, Vector3.up, 1.45f);
                        if (_aspect.FoodViewRef.Has(foodEntity) && _aspect.FoodViewRef.Get(foodEntity).View is SheepEcsView sheepView)
                        {
                            sheepView.SetDeadVisuals();
                        }
                    }
                }

                bool wasAvailable = food.Current > 0f;
                float biteAmount = Mathf.Max(0.5f, balance.EatAmountPerSecond) * dt;
                food.Current = Mathf.Max(0f, food.Current - biteAmount);

                ResourcePointView foodView = _aspect.FoodViewRef.Has(foodEntity)
                    ? _aspect.FoodViewRef.Get(foodEntity).View
                    : null;
                if (foodView != null)
                {
                    foodView.ApplyInteraction(biteAmount);
                }

                ref WolfIdentity eaterId = ref _aspect.WolfIdentity.Get(wolf);
                eaterId.Dominance = Mathf.Min(100f, eaterId.Dominance + balance.DominancePerEatSecond * dt);
                if (eaterId.Dominance >= balance.AlphaRankThreshold)
                {
                    eaterId.IsAlpha = true;
                }

                ref WolfVitals vitals = ref _aspect.WolfVitals.Get(wolf);
                vitals.Satiety = Mathf.Min(100f, vitals.Satiety + balance.SatietyPerEatSecond * dt);

                eat.EatFlakeTimer -= dt;
                if (eat.EatFlakeTimer <= 0f)
                {
                    eat.EatFlakeTimer = NextRange(rng, 0.26f, 0.54f);
                    Vector3 chewPoint = Vector3.Lerp(wolfPos, foodPos, 0.62f) + Vector3.up * 0.42f;
                    Vector3 away = wolfPos - foodPos;
                    away.y = 0f;
                    Vector3 flakeSpray = (away.sqrMagnitude > 0.001f ? away.normalized : Vector3.forward) * 0.6f + Vector3.up * 0.9f;

                    if (foodView is BurgerMushroomView burgerView)
                    {
                        _vfxService.SpawnFoodFlakesBurst(chewPoint, flakeSpray, burgerView.NextBurgerCrumbColor(), 0.95f);
                    }
                    else if (food.ResourceType == ResourceType.WhiteSheep || food.ResourceType == ResourceType.GreySheep)
                    {
                        _vfxService.SpawnBloodFleshBurst(chewPoint, flakeSpray, 0.72f);
                        _vfxService.SpawnFoodFlakesBurst(chewPoint, flakeSpray, food.SurfaceColor, 0.60f);
                    }
                    else
                    {
                        _vfxService.SpawnFoodFlakesBurst(chewPoint, flakeSpray, food.SurfaceColor, 0.95f);
                    }
                }

                if (wasAvailable && food.Current <= 0f)
                {
                    _vfxService.SpawnFoodFlakesBurst(foodPos + Vector3.up * 0.5f, Vector3.up, food.SurfaceColor, 1.6f);
                    eaterId.Dominance = Mathf.Min(100f, eaterId.Dominance + balance.DominancePerLastBiteBonus);
                    if (eaterId.Dominance >= balance.AlphaRankThreshold)
                    {
                        eaterId.IsAlpha = true;
                    }

                    _depletedFoodsScratch.Add(foodEntity);
                    _finishEatScratch.Add(wolf);
                    continue;
                }

                // Satiated! Immediately hand off vacated slot to nearest waiter & retreat away to sleep!
                if (vitals.Satiety >= balance.SatietyFullThreshold)
                {
                    _vacatedSlotsScratch.Add(new VacatedSlotEvent
                    {
                        FoodEntity = eat.TargetEntity,
                        VacatedPos = wolfPos,
                        LeavingWolf = wolf
                    });
                    _toRestScratch.Add(new SatiatedRetreatItem
                    {
                        Wolf = wolf,
                        FoodPos = foodPos
                    });
                    continue;
                }

                // Periodic feeding-ring snarl (Ex_Roar / Notice) at nearby eating neighbors (OOP WolfEatState parity)
                if (eat.SnarlCooldownTimer <= 0f)
                {
                    eat.SnarlCheckTimer -= dt;
                    if (eat.SnarlCheckTimer <= 0f)
                    {
                        eat.SnarlCheckTimer = Mathf.Max(0.3f, balance.SnarlCheckInterval) * NextRange(rng, 0.65f, 1.55f);
                        float dominanceFactor = Mathf.Lerp(0.6f, 1.55f, Mathf.Clamp01(eaterId.Dominance / 100f));
                        if (rng.NextDouble() < balance.SnarlChancePerCheck * dominanceFactor
                            && TryFindNearbyEatingNeighbor(wolf, wolfPos, balance.SnarlTriggerDistance, out ProtoEntity neighbor))
                        {
                            Vector3 neighborPos = _aspect.Position.Get(neighbor).Value;
                            eat.Phase = EatTargetRef.PhaseSnarling;
                            eat.PhaseTimer = Mathf.Max(0.3f, balance.SnarlDuration) * NextRange(rng, 0.80f, 1.20f);
                            eat.SnarlCooldownTimer = Mathf.Max(1.0f, balance.SnarlCooldown) * NextRange(rng, 0.80f, 1.35f);
                            eat.SnarlLookPos = neighborPos;
                            SetAmbientAnim(wolf, GameConstants.AnimatorStates.ExRoar, balance.DefaultCrossFadeDuration, true, false, true, 0.05f);

                            ref EatTargetRef neighborEat = ref _aspect.EatTargetRef.Get(neighbor);
                            if (neighborEat.Phase == EatTargetRef.PhaseEatingLoop && neighborEat.SnarlCooldownTimer <= 0f)
                            {
                                float neighborDom = _aspect.WolfIdentity.Get(neighbor).Dominance;
                                bool roarBack = neighborDom >= eaterId.Dominance || rng.NextDouble() < 0.25;
                                neighborEat.Phase = EatTargetRef.PhaseSnarling;
                                neighborEat.PhaseTimer = Mathf.Max(0.3f, balance.SnarlDuration) * NextRange(rng, 0.75f, 1.15f);
                                neighborEat.SnarlCooldownTimer = Mathf.Max(1.0f, balance.SnarlCooldown) * NextRange(rng, 0.80f, 1.30f);
                                neighborEat.SnarlLookPos = wolfPos;
                                int reactHash = roarBack ? GameConstants.AnimatorStates.ExRoar : GameConstants.AnimatorStates.Notice;
                                SetAmbientAnim(neighbor, reactHash, balance.DefaultCrossFadeDuration, true, false, true, 0.05f);
                            }
                        }
                    }
                }
            }

            // 1. Hand off vacated slots to nearest waiting packmates BEFORE removing EatTargetRef
            for (int i = 0; i < _vacatedSlotsScratch.Count; i++)
            {
                VacatedSlotEvent ev = _vacatedSlotsScratch[i];
                NotifyFeedingSlotVacated(ev.FoodEntity, ev.VacatedPos, ev.LeavingWolf, in balance, rng);
            }

            // 2. Apply structural MoveTag / RestState / FinishEat changes outside iteration
            for (int i = 0; i < _stopMoveScratch.Count; i++)
            {
                ProtoEntity wolf = _stopMoveScratch[i];
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
            }

            for (int i = 0; i < _startMoveScratch.Count; i++)
            {
                _aspect.MovingTag.GetOrAdd(_startMoveScratch[i]);
            }

            for (int i = 0; i < _toRestScratch.Count; i++)
            {
                SatiatedRetreatItem item = _toRestScratch[i];
                TransitionWolfToRest(item.Wolf, item.FoodPos, in balance, rng);
            }

            for (int i = 0; i < _finishEatScratch.Count; i++)
            {
                FinishEating(in balance, _finishEatScratch[i]);
            }

            // Convert freshly killed sheep into edible corpses (RMB -> "Съесть труп")!
            for (int i = 0; i < _killedSheepScratch.Count; i++)
            {
                ProtoEntity sheepEnt = _killedSheepScratch[i];
                if (!_aspect.FoodTag.Has(sheepEnt))
                {
                    continue;
                }

                _aspect.FoodTag.Del(sheepEnt);
                ref CorpseMeat meat = ref _aspect.CorpseMeat.GetOrAdd(sheepEnt);
                meat.Current = 90f;
                meat.Max = 90f;
                meat.IsWolfCorpse = false;
            }

            if (_killedSheepScratch.Count > 0)
            {
                _worldState.ActiveFoods = _aspect.FoodTag.Len();
            }

            // 3. Despawn depleted food entities cleanly
            for (int i = 0; i < _depletedFoodsScratch.Count; i++)
            {
                ProtoEntity foodEnt = _depletedFoodsScratch[i];
                if (!_aspect.FoodTag.Has(foodEnt))
                {
                    continue;
                }

                ResourceType resType = _aspect.FoodAmount.Has(foodEnt)
                    ? _aspect.FoodAmount.Get(foodEnt).ResourceType
                    : ResourceType.Burger;

                if (_aspect.FoodViewRef.Has(foodEnt))
                {
                    ref FoodViewRef viewRef = ref _aspect.FoodViewRef.Get(foodEnt);
                    if (viewRef.View != null)
                    {
                        _worldState.DespawnResourceView(viewRef.View, resType);
                        viewRef.View = null;
                    }
                }

                _world.DelEntity(foodEnt);
            }

            if (_depletedFoodsScratch.Count > 0)
            {
                _worldState.ActiveFoods = _aspect.FoodTag.Len();
            }
        }

        private void BeginEatingStart(ProtoEntity wolf, ref EatTargetRef eat, in WolfBalanceData balance, System.Random rng)
        {
            eat.Phase = EatTargetRef.PhaseStarting;
            eat.PhaseTimer = Mathf.Max(0.20f, balance.EatStartDuration * NextRange(rng, 0.75f, 1.30f));

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.YieldResistance = EatingYieldResistance;
            identity.PersonalSpaceScale = 0.85f;

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.EatStart, balance.DefaultCrossFadeDuration, true, false, true, 0.05f);
        }

        private void EnterWaitingForOpening(ProtoEntity wolf, ref EatTargetRef eat, in WolfBalanceData balance, System.Random rng)
        {
            eat.Phase = EatTargetRef.PhaseWaitingForOpening;
            eat.RepathTimer = OpeningProbeInterval * NextRange(rng, 0.70f, 1.40f);

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.YieldResistance = WaitingYieldResistance;
            identity.PersonalSpaceScale = 1.0f;

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, 0.05f);
        }

        private void NotifyFeedingSlotVacated(
            ProtoPackedEntity foodPacked,
            Vector3 vacatedSlotPos,
            ProtoEntity leavingWolf,
            in WolfBalanceData balance,
            System.Random rng)
        {
            if (!foodPacked.TryUnpack(_world, out ProtoEntity foodEntity)
                || !_aspect.FoodTag.Has(foodEntity)
                || _aspect.FoodAmount.Get(foodEntity).Current <= 0f)
            {
                return;
            }

            Vector3 foodPos = _aspect.Position.Get(foodEntity).Value;
            bool foundWaiter = false;
            ProtoEntity bestWaiter = default;
            float bestDistSqr = float.PositiveInfinity;

            foreach (ProtoEntity candidate in _aspect.EatingWolves)
            {
                if (candidate == leavingWolf)
                {
                    continue;
                }

                ref EatTargetRef candEat = ref _aspect.EatTargetRef.Get(candidate);
                if (candEat.TargetEntity.Id != foodPacked.Id || candEat.TargetEntity.Gen != foodPacked.Gen)
                {
                    continue;
                }

                if (candEat.Phase != EatTargetRef.PhaseWaitingForOpening && candEat.Phase != EatTargetRef.PhaseApproaching)
                {
                    continue;
                }

                Vector3 delta = _aspect.Position.Get(candidate).Value - vacatedSlotPos;
                delta.y = 0f;
                float dSqr = delta.sqrMagnitude;
                if (dSqr < bestDistSqr)
                {
                    bestDistSqr = dSqr;
                    bestWaiter = candidate;
                    foundWaiter = true;
                }
            }

            if (!foundWaiter)
            {
                return;
            }

            ref EatTargetRef waiterEat = ref _aspect.EatTargetRef.Get(bestWaiter);
            Vector3 sampledSlot = NavMeshQueryHelper.SampleNavMeshOrFallback(vacatedSlotPos, foodPos);
            waiterEat.AssignedSlot = sampledSlot;
            waiterEat.Phase = EatTargetRef.PhaseApproaching;
            waiterEat.RepathTimer = ApproachingRepathInterval * NextRange(rng, 0.65f, 1.25f);

            ref WolfIdentity id = ref _aspect.WolfIdentity.Get(bestWaiter);
            id.YieldResistance = id.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

            ref MoveIntent intent = ref _aspect.MoveIntent.Get(bestWaiter);
            intent.Destination = sampledSlot;
            intent.GroupTargetCenter = foodPos;
            intent.DesiredSpeed = Mathf.Max(1.0f, balance.PatrolWalkSpeed) * 1.50f * id.SpeedMultiplier;
            intent.ClosestDistToGoal = float.MaxValue;

            SetAmbientAnim(bestWaiter, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, 0.05f);
            _startMoveScratch.Add(bestWaiter);
        }

        private bool TryFindLeastCrowdedFoodSlot(
            ProtoEntity requester,
            Vector3 foodCenter,
            float ringRadius,
            System.Random rng,
            out Vector3 bestSlot)
        {
            bestSlot = Vector3.zero;
            Vector3 reqPos = _aspect.Position.Get(requester).Value;
            float baseAngleOffset = (float)(rng.NextDouble() * Math.PI * 2.0);
            float bestScore = float.NegativeInfinity;
            bool found = false;

            for (int s = 0; s < FoodSlotRingSampleCount; s++)
            {
                float angle = baseAngleOffset + (Mathf.PI * 2f * s) / FoodSlotRingSampleCount;
                Vector3 candidate = foodCenter + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ringRadius;
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, FoodSlotNavMeshSampleRadius, NavMesh.AllAreas))
                {
                    continue;
                }

                float minNeighborDistSqr = 999f;
                foreach (ProtoEntity other in _aspect.EatingWolves)
                {
                    if (other == requester)
                    {
                        continue;
                    }

                    byte phase = _aspect.EatTargetRef.Get(other).Phase;
                    if (phase != EatTargetRef.PhaseEatingLoop && phase != EatTargetRef.PhaseStarting && phase != EatTargetRef.PhaseSnarling)
                    {
                        continue;
                    }

                    Vector3 d = _aspect.Position.Get(other).Value - hit.position;
                    d.y = 0f;
                    if (d.sqrMagnitude < minNeighborDistSqr)
                    {
                        minNeighborDistSqr = d.sqrMagnitude;
                    }
                }

                Vector3 toReq = hit.position - reqPos;
                toReq.y = 0f;
                float score = Mathf.Sqrt(minNeighborDistSqr) * OpenSpaceScoreWeight - toReq.magnitude * TravelDistanceScoreWeight;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestSlot = hit.position;
                    found = true;
                }
            }

            return found;
        }

        private bool TryFindNearbyEatingNeighbor(
            ProtoEntity requester,
            Vector3 reqPos,
            float maxDistance,
            out ProtoEntity neighbor)
        {
            float maxDistSqr = maxDistance * maxDistance;
            foreach (ProtoEntity other in _aspect.EatingWolves)
            {
                if (other == requester)
                {
                    continue;
                }

                if (_aspect.EatTargetRef.Get(other).Phase != EatTargetRef.PhaseEatingLoop)
                {
                    continue;
                }

                Vector3 d = _aspect.Position.Get(other).Value - reqPos;
                d.y = 0f;
                if (d.sqrMagnitude <= maxDistSqr)
                {
                    neighbor = other;
                    return true;
                }
            }

            neighbor = default;
            return false;
        }

        private void TransitionWolfToRest(ProtoEntity wolf, Vector3 foodPos, in WolfBalanceData balance, System.Random rng)
        {
            if (_aspect.EatTargetRef.Has(wolf)) _aspect.EatTargetRef.Del(wolf);
            if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
            if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.PersonalSpaceScale = 1.0f;
            identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, 0.05f);

            ref RestState rest = ref _aspect.RestState.GetOrAdd(wolf);
            rest.Phase = RestState.PhaseInitializing;
            rest.PhaseTimer = 0f;
            rest.RestTimer = NextRange(rng, Mathf.Max(2f, balance.RestDurationMin), Mathf.Max(4f, balance.RestDurationMax));
            rest.IsLyingDown = false;
            rest.RetreatPoint = _aspect.Position.Get(wolf).Value;
            rest.RetreatFromPos = foodPos;
            rest.HasRetreatFromPos = true;
        }

        private void FinishEating(in WolfBalanceData balance, ProtoEntity wolf)
        {
            if (_aspect.EatTargetRef.Has(wolf)) _aspect.EatTargetRef.Del(wolf);
            if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
            if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.PersonalSpaceScale = 1.0f;
            identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, 0.05f);
        }

        private void RotateHeadingTowards(ProtoEntity wolf, Vector3 toTarget, float dt)
        {
            if (toTarget.sqrMagnitude < 0.0004f)
            {
                return;
            }

            ref Heading heading = ref _aspect.Heading.Get(wolf);
            float targetYaw = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
            heading.YawDeg = Mathf.MoveTowardsAngle(heading.YawDeg, targetYaw, FacingTurnSpeedDegPerSec * dt);
            float rad = heading.YawDeg * Mathf.Deg2Rad;
            heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private void SetAmbientAnim(
            ProtoEntity entity,
            int stateHash,
            float fadeDuration,
            bool forceRestart,
            bool isLyingPose,
            bool clampHorizontal,
            float maxOffset)
        {
            ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(entity);
            amb.StateHash = stateHash;
            amb.CrossFadeDuration = fadeDuration;
            amb.ForceRestart = forceRestart;
            amb.IsLyingPose = isLyingPose;
            amb.ClampHorizontalMotion = clampHorizontal;
            amb.MaxHorizontalOffset = maxOffset;
            amb.Revision++;
        }

        private static float NextRange(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * Mathf.Max(0f, max - min);
        }
    }
}
