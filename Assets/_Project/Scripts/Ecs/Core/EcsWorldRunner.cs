using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Units;
using Zenject;

namespace WolfPack.Ecs
{
    public sealed class EcsWorldRunner : IInitializable, ITickable, ILateTickable, IDisposable
    {
        private const int InitialWorldEntityCapacity = 600;

        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PackSpawnSettings _spawnSettings;
        private readonly PerformanceTelemetryService _telemetryService;
        private readonly Camera _sceneCamera;

        private WolfPackAspect _aspect;
        private ProtoWorld _world;
        private ProtoSystems _systems;

        private WolfSpawnDespawnEcsSystem _spawnSystem;
        private SelectionEcsSystem _selectionSystem;
        private FormationOrderEcsSystem _formationOrderSystem;
        private PathfindingEcsSystem _pathfindingSystem;
        private CrowdSteeringEcsSystem _crowdSteeringSystem;
        private WolfLocomotionEcsSystem _locomotionSystem;
        private WolfViewSyncEcsSystem _viewSyncSystem;

        private bool _isInitialized;

        public EcsWorldRunner(
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            PackSpawnSettings spawnSettings,
            PerformanceTelemetryService telemetryService,
            Camera sceneCamera)
        {
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _spawnSettings = spawnSettings != null ? spawnSettings : throw new ArgumentNullException(nameof(spawnSettings));
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
        }

        public void Initialize()
        {
            _aspect = new WolfPackAspect();
            _world = new ProtoWorld(_aspect, new ProtoWorld.Config { Entities = InitialWorldEntityCapacity });
            _systems = new ProtoSystems(_world);

            _spawnSystem = new WolfSpawnDespawnEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService, _spawnSettings);
            _selectionSystem = new SelectionEcsSystem(_aspect, _inputBuffer, _worldState, _sceneCamera);
            _formationOrderSystem = new FormationOrderEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService);
            _pathfindingSystem = new PathfindingEcsSystem(_aspect, _balanceService);
            _crowdSteeringSystem = new CrowdSteeringEcsSystem(_aspect, _balanceService);
            _locomotionSystem = new WolfLocomotionEcsSystem(_aspect, _worldState, _balanceService);
            _viewSyncSystem = new WolfViewSyncEcsSystem(_aspect, _balanceService, _sceneCamera);

            _systems
                .AddSystem(_spawnSystem)
                .AddSystem(_selectionSystem)
                .AddSystem(_formationOrderSystem)
                .AddSystem(_pathfindingSystem)
                .AddSystem(_crowdSteeringSystem)
                .AddSystem(_locomotionSystem)
                .AddSystem(_viewSyncSystem)
                .Init();

            _isInitialized = true;
        }

        public void Tick()
        {
            if (!_isInitialized)
            {
                return;
            }

            // Phase 1: Input, Spawn/Despawn, Selection & Formation Orders
            long tOrders = PerformanceTelemetryService.BeginSample();
            _spawnSystem.Run();
            _selectionSystem.Run();
            _formationOrderSystem.Run();
            _telemetryService.RecordWolfFsmMs(PerformanceTelemetryService.EndSampleMs(tOrders));

            // Phase 2: Budgeted NavMesh Pathfinding (no NavMeshAgent!)
            long tPath = PerformanceTelemetryService.BeginSample();
            _pathfindingSystem.Run();
            float pathMs = PerformanceTelemetryService.EndSampleMs(tPath);

            // Phase 3: SpatialHashGrid Crowd Steering
            long tSteer = PerformanceTelemetryService.BeginSample();
            _crowdSteeringSystem.Run();
            _telemetryService.RecordCrowdSteeringMs(PerformanceTelemetryService.EndSampleMs(tSteer));

            // Phase 4: Non-Holonomic Locomotion & NavMesh Clamp
            long tLoco = PerformanceTelemetryService.BeginSample();
            _locomotionSystem.Run();
            _telemetryService.RecordMoveAgentLateMs(pathMs + PerformanceTelemetryService.EndSampleMs(tLoco));

            // Phase 5: View & Animator Push Sync
            long tView = PerformanceTelemetryService.BeginSample();
            _viewSyncSystem.Run();
            _telemetryService.RecordAnimatorSyncMs(PerformanceTelemetryService.EndSampleMs(tView));

            _telemetryService.RecordEntityCounts(_worldState.ActiveWolves, 0);
        }

        public void LateTick()
        {
            if (!_isInitialized)
            {
                return;
            }

            long tLate = PerformanceTelemetryService.BeginSample();
            _viewSyncSystem.LateRun();
            _telemetryService.RecordBillboardsMs(PerformanceTelemetryService.EndSampleMs(tLate));
        }

        public void Dispose()
        {
            if (!_isInitialized)
            {
                return;
            }

            _isInitialized = false;
            _systems?.Destroy();
            _world?.Destroy();
            _systems = null;
            _world = null;
            _aspect = null;
        }
    }
}
