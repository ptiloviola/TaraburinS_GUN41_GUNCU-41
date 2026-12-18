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
        private readonly Camera _sceneCamera;

        private WolfPackAspect _aspect;
        private ProtoWorld _world;
        private ProtoSystems _systems;

        private WolfSpawnDespawnEcsSystem _spawnSystem;
        private EnemySpawnEcsSystem _enemySpawnSystem;
        private FoodSpawnEcsSystem _foodSpawnSystem;
        private SelectionEcsSystem _selectionSystem;
        private FormationOrderEcsSystem _formationOrderSystem;
        private CombatOrderEcsSystem _combatOrderSystem;
        private PatrolEcsSystem _patrolSystem;
        private AutoAggroEcsSystem _autoAggroSystem;
        private CombatExecutionEcsSystem _combatExecutionSystem;
        private HunterAiAndCombatEcsSystem _hunterAiSystem;
        private SheepWanderEcsSystem _sheepWanderSystem;
        private ResourceGatherCycleEcsSystem _resourceGatherSystem;
        private EatExecutionEcsSystem _eatExecutionSystem;
        private CorpseEatEcsSystem _corpseEatSystem;
        private DamageAndDeathEcsSystem _damageAndDeathSystem;
        private WolfVitalsEcsSystem _vitalsSystem;
        private PackRivalryDuelEcsSystem _duelSystem;
        private WolfDeathAndCorpseEcsSystem _deathAndCorpseSystem;
        private IdleObstacleDodgeEcsSystem _idleObstacleDodgeSystem;
        private WolfIdleWanderEcsSystem _idleWanderSystem;
        private WolfRestEcsSystem _restSystem;
        private FlowFieldEcsSystem _flowFieldSystem;
        private PathDirectionEcsSystem _pathDirectionSystem;
        private CrowdSteeringEcsSystem _crowdSteeringSystem;
        private WolfLocomotionEcsSystem _locomotionSystem;
        private ObstacleCollisionEcsSystem _obstacleCollisionSystem;
        private WolfBloodSmearEcsSystem _bloodSmearSystem;
        private WolfViewSyncEcsSystem _viewSyncSystem;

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
            Camera sceneCamera)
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
        }

        public void Initialize()
        {
            _aspect = new WolfPackAspect();
            _world = new ProtoWorld(_aspect, new ProtoWorld.Config { Entities = InitialWorldEntityCapacity });
            _worldState.ActiveAspect = _aspect;
            _systems = new ProtoSystems(_world);

            _spawnSystem = new WolfSpawnDespawnEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService, _spawnSettings);
            _enemySpawnSystem = new EnemySpawnEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService, _sceneCamera);
            _foodSpawnSystem = new FoodSpawnEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService, _sceneCamera);
            _selectionSystem = new SelectionEcsSystem(_aspect, _inputBuffer, _worldState, _sceneCamera);
            _formationOrderSystem = new FormationOrderEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService, _flowFieldCache);
            _combatOrderSystem = new CombatOrderEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService, _flowFieldCache);
            _patrolSystem = new PatrolEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService, _flowFieldCache);
            _autoAggroSystem = new AutoAggroEcsSystem(_aspect, _worldState, _balanceService, _flowFieldCache);
            _combatExecutionSystem = new CombatExecutionEcsSystem(_aspect, _worldState, _balanceService, _flowFieldCache);
            _hunterAiSystem = new HunterAiAndCombatEcsSystem(_aspect, _worldState, _balanceService, _flowFieldCache.Map);
            _sheepWanderSystem = new SheepWanderEcsSystem(_aspect, _worldState, _flowFieldCache.Map);
            _resourceGatherSystem = new ResourceGatherCycleEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService, _flowFieldCache, _vfxService);
            _eatExecutionSystem = new EatExecutionEcsSystem(_aspect, _worldState, _balanceService, _vfxService);
            _corpseEatSystem = new CorpseEatEcsSystem(_aspect, _inputBuffer, _worldState, _balanceService, _flowFieldCache, _vfxService);
            _damageAndDeathSystem = new DamageAndDeathEcsSystem(_aspect, _worldState, _balanceService, _vfxService);
            _vitalsSystem = new WolfVitalsEcsSystem(_aspect, _balanceService);
            _duelSystem = new PackRivalryDuelEcsSystem(_aspect, _worldState, _balanceService, _vfxService);
            _deathAndCorpseSystem = new WolfDeathAndCorpseEcsSystem(_aspect, _worldState, _balanceService);
            _idleObstacleDodgeSystem = new IdleObstacleDodgeEcsSystem(_aspect, _obstacleRegistry, _balanceService);
            _idleWanderSystem = new WolfIdleWanderEcsSystem(_aspect, _worldState, _balanceService);
            _restSystem = new WolfRestEcsSystem(_aspect, _worldState, _balanceService);
            _flowFieldSystem = new FlowFieldEcsSystem(_aspect, _flowFieldCache, _obstacleRegistry, _inputService, _flowFieldDebugView);
            _pathDirectionSystem = new PathDirectionEcsSystem(_aspect, _flowFieldCache, _balanceService);
            _crowdSteeringSystem = new CrowdSteeringEcsSystem(_aspect, _balanceService, _obstacleRegistry);
            _locomotionSystem = new WolfLocomotionEcsSystem(_aspect, _balanceService, _flowFieldCache.Map);
            _obstacleCollisionSystem = new ObstacleCollisionEcsSystem(_aspect, _obstacleRegistry, _flowFieldCache.Map, _vfxService);
            _bloodSmearSystem = new WolfBloodSmearEcsSystem(_aspect, _vfxService, _balanceService);
            _viewSyncSystem = new WolfViewSyncEcsSystem(_aspect, _balanceService, _sceneCamera);

            _systems
                .AddSystem(_flowFieldSystem)
                .AddSystem(_spawnSystem)
                .AddSystem(_enemySpawnSystem)
                .AddSystem(_foodSpawnSystem)
                .AddSystem(_selectionSystem)
                .AddSystem(_formationOrderSystem)
                .AddSystem(_combatOrderSystem)
                .AddSystem(_patrolSystem)
                .AddSystem(_autoAggroSystem)
                .AddSystem(_combatExecutionSystem)
                .AddSystem(_hunterAiSystem)
                .AddSystem(_sheepWanderSystem)
                .AddSystem(_resourceGatherSystem)
                .AddSystem(_eatExecutionSystem)
                .AddSystem(_corpseEatSystem)
                .AddSystem(_damageAndDeathSystem)
                .AddSystem(_vitalsSystem)
                .AddSystem(_duelSystem)
                .AddSystem(_deathAndCorpseSystem)
                .AddSystem(_idleObstacleDodgeSystem)
                .AddSystem(_idleWanderSystem)
                .AddSystem(_restSystem)
                .AddSystem(_pathDirectionSystem)
                .AddSystem(_crowdSteeringSystem)
                .AddSystem(_locomotionSystem)
                .AddSystem(_obstacleCollisionSystem)
                .AddSystem(_bloodSmearSystem)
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

            // Phase 1: Spawn/Despawn, Selection, Orders, Combat, Eating, Vitals & Autonomous Behavior (Pure ECS)
            long tOrders = PerformanceTelemetryService.BeginSample();
            _spawnSystem.Run();
            _enemySpawnSystem.Run();
            _foodSpawnSystem.Run();
            _selectionSystem.Run();
            _formationOrderSystem.Run();
            _combatOrderSystem.Run();
            _patrolSystem.Run();
            _autoAggroSystem.Run();
            _combatExecutionSystem.Run();
            _hunterAiSystem.Run();
            _sheepWanderSystem.Run();
            _resourceGatherSystem.Run();
            _eatExecutionSystem.Run();
            _corpseEatSystem.Run();
            _damageAndDeathSystem.Run();
            _vitalsSystem.Run();
            _duelSystem.Run();
            _deathAndCorpseSystem.Run();
            _idleObstacleDodgeSystem.Run();
            _idleWanderSystem.Run();
            _restSystem.Run();
            _telemetryService.RecordWolfFsmMs(PerformanceTelemetryService.EndSampleMs(tOrders));

            // Phase 2: Tiled Flow Field + fresh global PathDirection for THIS frame (0 GC)
            long tFlow = PerformanceTelemetryService.BeginSample();
            _flowFieldSystem.Run();
            _pathDirectionSystem.Run();
            float flowMs = PerformanceTelemetryService.EndSampleMs(tFlow);

            // Phase 3: Local Crowd Steering on top of fresh PathDirection
            long tSteer = PerformanceTelemetryService.BeginSample();
            _crowdSteeringSystem.Run();
            _telemetryService.RecordCrowdSteeringMs(PerformanceTelemetryService.EndSampleMs(tSteer));

            // Phase 4: Non-Holonomic Locomotion, OBB Collision & Bloody Paw Trails
            long tLoco = PerformanceTelemetryService.BeginSample();
            _locomotionSystem.Run();
            _obstacleCollisionSystem.Run();
            _bloodSmearSystem.Run();
            _telemetryService.RecordMoveAgentLateMs(flowMs + PerformanceTelemetryService.EndSampleMs(tLoco));

            // Phase 5: View & Animator Push Sync
            long tView = PerformanceTelemetryService.BeginSample();
            _viewSyncSystem.Run();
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
            _viewSyncSystem.LateRun();
            _enemySpawnSystem.LateRun();
            _foodSpawnSystem.LateRun();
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
