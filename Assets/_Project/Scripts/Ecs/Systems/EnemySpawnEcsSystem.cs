using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Spawns and pools enemy AttackTargetView entities in the ECS world (Stage 2, 0 GC in steady state).
    /// Also billboards active enemy health bars during LateRun.
    /// </summary>
    public sealed class EnemySpawnEcsSystem : IProtoInitSystem, IProtoRunSystem, IProtoDestroySystem
    {
        private const int MaxRandomPlacementAttempts = 24;
        private const float MinDistFromSpawnCenterSqr = 64f; // 8 m clearance around pack spawn
        private static readonly Action<InteractableTargetBase> NoOpDepletedCallback = _ => { };

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly Camera _sceneCamera;
        private readonly List<ProtoEntity> _destroyScratch = new List<ProtoEntity>(64);

        private ProtoWorld _world;

        public EnemySpawnEcsSystem(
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
            ref readonly WorldTargetsBalanceData cfg = ref _balanceService.WorldTargets;
            _worldState.AttackTargetPool.Prewarm(Mathf.Max(cfg.TargetPrewarmCount, cfg.InitialAttackTargets));

            for (int i = 0; i < cfg.InitialAttackTargets; i++)
            {
                SpawnRandomEnemy();
            }

            _worldState.ActiveEnemies = _aspect.EnemyTag.Len();
        }

        public void Run()
        {
            int toSpawn = _inputBuffer.ConsumeSpawnEnemyCount();
            if (toSpawn > 0)
            {
                for (int i = 0; i < toSpawn; i++)
                {
                    SpawnRandomEnemy();
                }

                _worldState.ActiveEnemies = _aspect.EnemyTag.Len();
            }
        }

        public void LateRun()
        {
            if (_aspect.EnemyTag.Len() == 0)
            {
                return;
            }

            Quaternion camRot = _sceneCamera.transform.rotation;
            foreach (ProtoEntity entity in _aspect.ActiveEnemies)
            {
                AttackTargetView view = _aspect.EnemyViewRef.Get(entity).View;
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
            foreach (ProtoEntity entity in _aspect.ActiveEnemies)
            {
                _destroyScratch.Add(entity);
            }

            for (int i = 0; i < _destroyScratch.Count; i++)
            {
                ProtoEntity entity = _destroyScratch[i];
                if (_aspect.EnemyViewRef.Has(entity))
                {
                    ref EnemyViewRef viewRef = ref _aspect.EnemyViewRef.Get(entity);
                    if (viewRef.View != null)
                    {
                        _worldState.AttackTargetPool.Despawn(viewRef.View);
                        viewRef.View = null;
                    }
                }

                _world.DelEntity(entity);
            }

            _destroyScratch.Clear();
            _worldState.ActiveEnemies = 0;
        }

        private void SpawnRandomEnemy()
        {
            ref readonly WorldTargetsBalanceData cfg = ref _balanceService.WorldTargets;
            Vector3 spawnPos = FindValidRandomNavMeshPosition(cfg.SpawnAreaHalfExtents);
            float maxHp = Mathf.Max(10f, cfg.AttackTargetMaxHealth);
            float radius = Mathf.Max(0.8f, cfg.AttackTargetInteractionRadius);

            AttackTargetView view = _worldState.AttackTargetPool.Spawn(spawnPos, Quaternion.identity);
            view.Initialize(_sceneCamera, maxHp, radius, NoOpDepletedCallback);

            _aspect.EnemyTag.NewEntity(out ProtoEntity entity);

            ref Position pos = ref _aspect.Position.Add(entity);
            pos.Value = spawnPos;

            ref EnemyHealth health = ref _aspect.EnemyHealth.Add(entity);
            health.Max = maxHp;
            health.Current = maxHp;

            ref InteractionRing ring = ref _aspect.InteractionRing.Add(entity);
            ring.Radius = radius;

            ref EnemyViewRef viewRef = ref _aspect.EnemyViewRef.Add(entity);
            viewRef.View = view;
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

            return NavMesh.SamplePosition(spawnCenter + new Vector3(12f, 0f, 12f), out NavMeshHit fallback, 6f, NavMesh.AllAreas)
                ? fallback.position
                : Vector3.zero;
        }
    }
}
