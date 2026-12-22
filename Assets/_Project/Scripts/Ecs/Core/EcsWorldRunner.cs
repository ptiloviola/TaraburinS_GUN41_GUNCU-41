using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.UI.Views;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using Zenject;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Thin Zenject lifecycle runner for the EcsProto world.
    /// Composes 7 strict feature-scoped IProtoModule modules (SRP) and records per-phase CPU telemetry.
    /// </summary>
    public sealed class EcsWorldRunner : IInitializable, ITickable, ILateTickable, IDisposable
    {
        private const int InitialWorldEntityCapacity = 600;

        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PackSpawnSettings _spawnSettings;
        private readonly PackVfxService _vfxService;
        private readonly PerformanceTelemetryService _telemetryService;
        private readonly FlowFieldCache _flowFieldCache;
        private readonly DynamicObstacleRegistry _obstacleRegistry;
        private readonly IInputService _inputService;
        private readonly FlowFieldDebugView _flowFieldDebugView;
        private readonly HowlWaveDebugView _howlWaveDebugView;
        private readonly Camera _sceneCamera;

        private WolfPackAspect _aspect;
        private ProtoWorld _world;
        private ProtoSystems _systems;

        private SquadEcsModule _squadModule;
        private CombatEcsModule _combatModule;
        private ResourcesEcsModule _resourcesModule;
        private PatrolEcsModule _patrolModule;
        private SocialEcsModule _socialModule;
        private MovementEcsModule _movementModule;
        private ViewSyncEcsModule _viewSyncModule;

        private bool _isInitialized;

        public EcsWorldRunner(
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            PackSpawnSettings spawnSettings,
            PackVfxService vfxService,
            PerformanceTelemetryService telemetryService,
            FlowFieldCache flowFieldCache,
            DynamicObstacleRegistry obstacleRegistry,
            IInputService inputService,
            FlowFieldDebugView flowFieldDebugView,
            Camera sceneCamera,
            [Inject(Optional = true)] HowlWaveDebugView howlWaveDebugView = null)
        {
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _spawnSettings = spawnSettings != null ? spawnSettings : throw new ArgumentNullException(nameof(spawnSettings));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _flowFieldDebugView = flowFieldDebugView;
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
            _howlWaveDebugView = howlWaveDebugView;
        }

        public void Initialize()
        {
            _aspect = new WolfPackAspect();
            _world = new ProtoWorld(_aspect, new ProtoWorld.Config { Entities = InitialWorldEntityCapacity });
            _worldState.ActiveAspect = _aspect;
            _systems = new ProtoSystems(_world);

            _squadModule = new SquadEcsModule(_aspect, _inputBuffer, _worldState, _balanceService, _spawnSettings, _flowFieldCache, _sceneCamera);
            _combatModule = new CombatEcsModule(_aspect, _inputBuffer, _worldState, _balanceService, _flowFieldCache, _vfxService, _inputService, _howlWaveDebugView, _sceneCamera);
            _resourcesModule = new ResourcesEcsModule(_aspect, _inputBuffer, _worldState, _balanceService, _flowFieldCache, _vfxService, _sceneCamera);
            _patrolModule = new PatrolEcsModule(_aspect, _inputBuffer, _worldState, _balanceService, _flowFieldCache);
            _socialModule = new SocialEcsModule(_aspect, _worldState, _balanceService, _obstacleRegistry, _vfxService);
            _movementModule = new MovementEcsModule(_aspect, _flowFieldCache, _obstacleRegistry, _balanceService, _vfxService, _inputService, _flowFieldDebugView);
            _viewSyncModule = new ViewSyncEcsModule(_aspect, _balanceService, _obstacleRegistry, _flowFieldCache.Map, _sceneCamera);

            _systems
                .AddModule(_squadModule)
                .AddModule(_combatModule)
                .AddModule(_resourcesModule)
                .AddModule(_patrolModule)
                .AddModule(_socialModule)
                .AddModule(_movementModule)
                .AddModule(_viewSyncModule)
                .Init();

            _isInitialized = true;
        }

        public void Tick()
        {
            if (!_isInitialized)
            {
                return;
            }

            // Phase 1: Feature Gameplay Modules (Squad, Combat, Patrol, Resources, Social)
            long tLogic = PerformanceTelemetryService.BeginSample();
            _squadModule.Run();
            _combatModule.RunOrdersAndSpawn();
            _patrolModule.Run();
            _resourcesModule.Run();
            _combatModule.RunCombatAndDeath();
            _socialModule.Run();
            _telemetryService.RecordWolfFsmMs(PerformanceTelemetryService.EndSampleMs(tLogic));

            // Phase 2: Tiled Flow Field + fresh global PathDirection for THIS frame (0 GC)
            long tFlow = PerformanceTelemetryService.BeginSample();
            _movementModule.RunPathfinding();
            float flowMs = PerformanceTelemetryService.EndSampleMs(tFlow);

            // Phase 3: Local Crowd Steering on top of fresh PathDirection
            long tSteer = PerformanceTelemetryService.BeginSample();
            _movementModule.RunCrowdSteering();
            _telemetryService.RecordCrowdSteeringMs(PerformanceTelemetryService.EndSampleMs(tSteer));

            // Phase 4: Non-Holonomic Locomotion, OBB Collision & Bloody Paw Trails
            long tLoco = PerformanceTelemetryService.BeginSample();
            _movementModule.RunLocomotionAndCollision();
            _telemetryService.RecordMoveAgentLateMs(flowMs + PerformanceTelemetryService.EndSampleMs(tLoco));

            // Phase 5: Humble View & Animator Push Sync
            long tView = PerformanceTelemetryService.BeginSample();
            _viewSyncModule.Run();
            _telemetryService.RecordAnimatorSyncMs(PerformanceTelemetryService.EndSampleMs(tView));

            _telemetryService.RecordEntityCounts(_worldState.ActiveWolves, _worldState.ActiveEnemies + _worldState.ActiveFoods);
        }

        public void LateTick()
        {
            if (!_isInitialized)
            {
                return;
            }

            long tLate = PerformanceTelemetryService.BeginSample();
            _viewSyncModule.LateRun();
            _combatModule.LateRun();
            _resourcesModule.LateRun();
            _telemetryService.RecordBillboardsMs(PerformanceTelemetryService.EndSampleMs(tLate));
        }

        public void Dispose()
        {
            if (!_isInitialized)
            {
                return;
            }

            _isInitialized = false;
            _worldState.ActiveAspect = null;
            _systems?.Destroy();
            _world?.Destroy();
            _systems = null;
            _world = null;
            _aspect = null;
        }
    }
}
