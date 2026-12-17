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
            int initialCount = Mathf.Min(cfg.InitialAttackTargets, 2); // Start with 1-2 hunters stepping out of the portal
            _worldState.AttackTargetPool.Prewarm(Mathf.Max(cfg.TargetPrewarmCount, initialCount));

            for (int i = 0; i < initialCount; i++)
            {
                SpawnHunterFromPortal(i);
            }

            _worldState.ActiveEnemies = _aspect.EnemyTag.Len() - _aspect.DeadEnemyState.Len();
        }

        public void Run()
        {
            int toSpawn = _inputBuffer.ConsumeSpawnEnemyCount();
            if (toSpawn > 0)
            {
                for (int i = 0; i < toSpawn; i++)
                {
                    SpawnHunterFromPortal(i);
                }

                _worldState.ActiveEnemies = _aspect.EnemyTag.Len() - _aspect.DeadEnemyState.Len();
            }
        }

        public void LateRun()
        {
            if (_aspect.EnemyTag.Len() == 0)
            {
                return;
            }

            float dt = Time.deltaTime;
            Quaternion camRot = _sceneCamera.transform.rotation;
            foreach (ProtoEntity entity in _aspect.ActiveEnemies)
            {
                AttackTargetView view = _aspect.EnemyViewRef.Get(entity).View;
                if (view != null)
                {
                    view.SyncHealthBarBillboard(camRot);
                    if (view is HunterEcsView hunterView)
                    {
                        hunterView.TickVfx(dt);
                    }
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

            foreach (ProtoEntity entity in _aspect.DyingEnemies)
            {
                _destroyScratch.Add(entity);
            }

            foreach (ProtoEntity entity in _aspect.HunterCorpses)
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

        private void SpawnHunterFromPortal(int offsetIndex)
        {
            ref readonly WorldTargetsBalanceData cfg = ref _balanceService.WorldTargets;
            Vector3[] portals = _worldState.HunterPortalPositions;
            int portalIdx = portals.Length > 1 ? _worldState.Rng.Next(portals.Length) : 0;
            Vector3 portalPos = portals[portalIdx];
            Vector3 toCenter = _worldState.SpawnCenter - portalPos;
            toCenter.y = 0f;
            Vector3 exitDir = toCenter.sqrMagnitude > 0.01f ? toCenter.normalized : Vector3.back;
            Vector3 side = Vector3.Cross(Vector3.up, exitDir);

            float lateralJitter = ((float)_worldState.Rng.NextDouble() * 2f - 1f) * 1.4f + (offsetIndex % 3 - 1) * 0.9f;
            Vector3 rawSpawn = portalPos + exitDir * (2.2f + (offsetIndex % 2) * 1.1f) + side * lateralJitter;
            Vector3 spawnPos = NavMesh.SamplePosition(rawSpawn, out NavMeshHit hit, 4.5f, NavMesh.AllAreas)
                ? hit.position
                : portalPos;

            float maxHp = Mathf.Max(20f, cfg.AttackTargetMaxHealth);
            float radius = Mathf.Max(1.0f, cfg.AttackTargetInteractionRadius);
            float yawDeg = Mathf.Atan2(exitDir.x, exitDir.z) * Mathf.Rad2Deg;

            AttackTargetView view = _worldState.AttackTargetPool.Spawn(spawnPos, Quaternion.Euler(0f, yawDeg, 0f));
            view.Initialize(_sceneCamera, maxHp, radius, NoOpDepletedCallback);
            if (view is HunterEcsView hunterView)
            {
                hunterView.WarpNav(spawnPos);
            }

            _aspect.EnemyTag.NewEntity(out ProtoEntity entity);

            ref TeamId team = ref _aspect.TeamId.Add(entity);
            team.Value = TeamId.TeamEnemy;

            ref Position pos = ref _aspect.Position.Add(entity);
            pos.Value = spawnPos;

            ref Heading heading = ref _aspect.Heading.Add(entity);
            heading.Forward = exitDir;
            heading.YawDeg = yawDeg;

            ref EnemyHealth health = ref _aspect.EnemyHealth.Add(entity);
            health.Max = maxHp;
            health.Current = maxHp;

            ref InteractionRing ring = ref _aspect.InteractionRing.Add(entity);
            ring.Radius = radius;

            ref HunterAiState ai = ref _aspect.HunterAiState.Add(entity);
            ai.PortalPosition = portalPos;
            ai.MoveTarget = _worldState.SpawnCenter;
            ai.FireCooldown = 0.65f + (float)_worldState.Rng.NextDouble() * 0.45f;
            ai.DamageFlinchTimer = 0f;
            ai.RepathTimer = 0f;
            ai.ShootAnimTimer = 0f;
            ai.AnimHash = HunterEcsView.AnimIdleGun;
            ai.AnimRevision = 1;
            ai.AnimForceRestart = false;
            ai.Mode = HunterAiState.ModeHunting;

            ref EnemyViewRef viewRef = ref _aspect.EnemyViewRef.Add(entity);
            viewRef.View = view;
        }
    }
}
