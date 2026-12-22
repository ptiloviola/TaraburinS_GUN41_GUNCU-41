using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Spawns the Wolf Lair base entity and all 3 resource types (Burger-Mushrooms, White Sheep, Grey Sheep)
    /// from their ComponentPools (P0.2, 0 GC in steady state).
    /// Also ticks Burger-Mushroom sprout growth and billboards active resource health bars in LateRun.
    /// </summary>
    public sealed class FoodSpawnEcsSystem : IProtoInitSystem, IProtoRunSystem, IProtoDestroySystem
    {
        private const int MaxRandomPlacementAttempts = 24;
        private const float MinDistFromSpawnCenterSqr = 81f; // 9 m clearance around pack spawn
        private static readonly Action<InteractableTargetBase> NoOpDepletedCallback = _ => { };

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly Camera _sceneCamera;
        private readonly List<ProtoEntity> _destroyScratch = new List<ProtoEntity>(64);

        private ProtoWorld _world;

        public FoodSpawnEcsSystem(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            Camera sceneCamera)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();

            // 1. Create Base (Wolf Lair) ECS entity
            _aspect.LairTag.NewEntity(out ProtoEntity lairEntity);
            ref Position lairPos = ref _aspect.Position.Add(lairEntity);
            lairPos.Value = _worldState.LairPosition;
            ref LairStorage storage = ref _aspect.LairStorage.Add(lairEntity);
            storage = default;

            // 2. Prewarm & spawn initial 3 resource types (Burgers, White Sheep, Grey Sheep)
            ref readonly WorldTargetsBalanceData cfg = ref _balanceService.WorldTargets;
            int prewarm = Mathf.Max(6, cfg.TargetPrewarmCount);
            _worldState.ResourcePointPool.Prewarm(prewarm);
            _worldState.WhiteSheepPool.Prewarm(prewarm);
            _worldState.GreySheepPool.Prewarm(prewarm);

            for (int i = 0; i < 3; i++) SpawnResource(ResourceType.Burger);
            for (int i = 0; i < 3; i++) SpawnResource(ResourceType.WhiteSheep);
            for (int i = 0; i < 3; i++) SpawnResource(ResourceType.GreySheep);

            _worldState.ActiveFoods = _aspect.FoodTag.Len();
        }

        public void Run()
        {
            bool changed = false;

            int burgers = _inputBuffer.ConsumeSpawnFoodCount();
            for (int i = 0; i < burgers; i++)
            {
                SpawnResource(ResourceType.Burger);
                changed = true;
            }

            int whiteSheep = _inputBuffer.ConsumeSpawnWhiteSheepCount();
            for (int i = 0; i < whiteSheep; i++)
            {
                SpawnResource(ResourceType.WhiteSheep);
                changed = true;
            }

            int greySheep = _inputBuffer.ConsumeSpawnGreySheepCount();
            for (int i = 0; i < greySheep; i++)
            {
                SpawnResource(ResourceType.GreySheep);
                changed = true;
            }

            if (changed)
            {
                _worldState.ActiveFoods = _aspect.FoodTag.Len();
            }

            // Tick sprout-from-ground growth animation & safe ground drop for Burger-Mushrooms
            float dt = Time.deltaTime;
            if (dt > 0.0001f && _aspect.FoodTag.Len() > 0)
            {
                foreach (ProtoEntity entity in _aspect.ActiveFoods)
                {
                    ResourcePointView view = _aspect.FoodViewRef.Get(entity).View;
                    if (view is BurgerMushroomView burger)
                    {
                        if (burger.IsCarried)
                        {
                            if (!IsBurgerStillCarried(entity))
                            {
                                Vector3 dropPos = _aspect.Position.Get(entity).Value;
                                if (NavMesh.SamplePosition(dropPos, out NavMeshHit hit, 3.0f, NavMesh.AllAreas))
                                {
                                    dropPos = hit.position;
                                }

                                _aspect.Position.Get(entity).Value = dropPos;
                                burger.DropOnGround(dropPos);
                            }
                        }
                        else if (!burger.IsFullyGrown)
                        {
                            burger.TickGrowth(dt);
                        }
                    }
                }
            }
        }

        public void LateRun()
        {
            Quaternion camRot = _sceneCamera.transform.rotation;

            if (_worldState.LairCounterView != null)
            {
                _worldState.LairCounterView.SetCounts(_worldState.LairBurgers, _worldState.LairWhiteSheep, _worldState.LairGreySheep);
                _worldState.LairCounterView.SyncBillboard(camRot);
            }

            if (_aspect.FoodTag.Len() == 0)
            {
                return;
            }

            foreach (ProtoEntity entity in _aspect.ActiveFoods)
            {
                ResourcePointView view = _aspect.FoodViewRef.Get(entity).View;
                if (view != null)
                {
                    view.SyncHealthBarBillboard(camRot);
                }
            }
        }

        public void Destroy()
        {
            if (_world == null || !_world.IsAlive())
            {
                return;
            }

            _destroyScratch.Clear();
            foreach (ProtoEntity entity in _aspect.ActiveFoods)
            {
                _destroyScratch.Add(entity);
            }

            for (int i = 0; i < _destroyScratch.Count; i++)
            {
                ProtoEntity entity = _destroyScratch[i];
                if (_aspect.FoodViewRef.Has(entity))
                {
                    ref FoodViewRef viewRef = ref _aspect.FoodViewRef.Get(entity);
                    ResourceType type = _aspect.FoodAmount.Has(entity)
                        ? _aspect.FoodAmount.Get(entity).ResourceType
                        : ResourceType.Burger;
                    _worldState.DespawnResourceView(viewRef.View, type);
                    viewRef.View = null;
                }

                _world.DelEntity(entity);
            }

            _destroyScratch.Clear();
            _worldState.ActiveFoods = 0;
        }

        private void SpawnResource(ResourceType type)
        {
            ref readonly WorldTargetsBalanceData cfg = ref _balanceService.WorldTargets;
            Vector3 spawnPos = FindValidRandomNavMeshPosition(cfg.SpawnAreaHalfExtents);
            float maxFood = type == ResourceType.Burger
                ? Mathf.Max(40f, cfg.ResourcePointMaxHealth)
                : Mathf.Max(60f, cfg.ResourcePointMaxHealth * 0.45f);
            float radius = type == ResourceType.Burger
                ? Mathf.Max(1.2f, cfg.ResourcePointInteractionRadius)
                : 1.85f;

            float yawDeg = (float)(_worldState.Rng.NextDouble() * 360.0);
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);

            ResourcePointView view;
            if (type == ResourceType.WhiteSheep)
            {
                view = _worldState.WhiteSheepPool.Spawn(spawnPos, rot);
            }
            else if (type == ResourceType.GreySheep)
            {
                view = _worldState.GreySheepPool.Spawn(spawnPos, rot);
            }
            else
            {
                view = _worldState.ResourcePointPool.Spawn(spawnPos, rot);
            }

            view.Initialize(_sceneCamera, maxFood, radius, NoOpDepletedCallback);

            _aspect.FoodTag.NewEntity(out ProtoEntity entity);

            ref Position pos = ref _aspect.Position.Add(entity);
            pos.Value = spawnPos;

            ref FoodAmount food = ref _aspect.FoodAmount.Add(entity);
            food.Max = maxFood;
            food.Current = maxFood;
            food.SurfaceColor = type == ResourceType.Burger
                ? new Color(0.88f, 0.64f, 0.24f, 1f)
                : new Color(0.76f, 0.08f, 0.08f, 1f);
            food.ResourceType = type;
            food.IsCarriableWhole = true;
            // Data-driven carry profile: Burgers (3 kg) -> MouthCarry; Sheep (45 kg) -> HeavyDrag
            food.CarryMassKg = type == ResourceType.Burger ? 3.0f : 45.0f;
            food.CarryRadiusMeters = type == ResourceType.Burger ? 0.55f : 1.20f;

            ref InteractionRing ring = ref _aspect.InteractionRing.Add(entity);
            ring.Radius = radius;

            ref FoodViewRef viewRef = ref _aspect.FoodViewRef.Add(entity);
            viewRef.View = view;

            if (type == ResourceType.WhiteSheep || type == ResourceType.GreySheep)
            {
                ref Heading heading = ref _aspect.Heading.Add(entity);
                float rad = yawDeg * Mathf.Deg2Rad;
                heading.YawDeg = yawDeg;
                heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));

                ref SheepAiState sheepAi = ref _aspect.SheepAiState.Add(entity);
                sheepAi.Mode = SheepAiState.ModeIdle;
                sheepAi.MoveTarget = spawnPos;
                sheepAi.StateTimer = 1.2f + (float)_worldState.Rng.NextDouble() * 3.0f;
                sheepAi.AnimHash = SheepEcsView.AnimIdle;
                sheepAi.AnimRevision = 1;
            }
        }

        private bool IsBurgerStillCarried(ProtoEntity burgerEntity)
        {
            foreach (ProtoEntity wolf in _aspect.WorkersHarvesting)
            {
                ref HarvestingResourceState harv = ref _aspect.HarvestingResourceState.Get(wolf);
                if (harv.GripAttached
                    && harv.DesiredType == ResourceType.Burger
                    && harv.TargetResource.TryUnpack(_world, out ProtoEntity carried)
                    && carried == burgerEntity)
                {
                    return true;
                }
            }

            foreach (ProtoEntity wolf in _aspect.WorkersReturningToBase)
            {
                ref ReturningToBaseState ret = ref _aspect.ReturningToBaseState.Get(wolf);
                if (ret.HasCarriedSheep
                    && ret.CarriedType == ResourceType.Burger
                    && ret.CarriedSheepEntity.TryUnpack(_world, out ProtoEntity carried)
                    && carried == burgerEntity)
                {
                    return true;
                }
            }

            foreach (ProtoEntity wolf in _aspect.WorkersDepositing)
            {
                ref DepositingResourceState dep = ref _aspect.DepositingResourceState.Get(wolf);
                if (dep.HasCarriedSheep
                    && dep.CarriedType == ResourceType.Burger
                    && dep.CarriedSheepEntity.TryUnpack(_world, out ProtoEntity carried)
                    && carried == burgerEntity)
                {
                    return true;
                }
            }

            return false;
        }

        private Vector3 FindValidRandomNavMeshPosition(Vector2 halfExtents)
        {
            System.Random rng = _worldState.Rng;
            Vector3 spawnCenter = _worldState.SpawnCenter;

            for (int i = 0; i < MaxRandomPlacementAttempts; i++)
            {
                float x = ((float)rng.NextDouble() * 2f - 1f) * halfExtents.x;
                float z = ((float)rng.NextDouble() * 2f - 1f) * halfExtents.y;
                Vector3 candidate = new Vector3(x, 0f, z);

                Vector3 fromSpawn = candidate - spawnCenter;
                fromSpawn.y = 0f;
                if (fromSpawn.sqrMagnitude < MinDistFromSpawnCenterSqr)
                {
                    continue;
                }

                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 3.5f, NavMesh.AllAreas))
                {
                    return hit.position;
                }
            }

            return NavMesh.SamplePosition(spawnCenter + new Vector3(-14f, 0f, 14f), out NavMeshHit fallback, 6f, NavMesh.AllAreas)
                ? fallback.position
                : Vector3.zero;
        }
    }
}
