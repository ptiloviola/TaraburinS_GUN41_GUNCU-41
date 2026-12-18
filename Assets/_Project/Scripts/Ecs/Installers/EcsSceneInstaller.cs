using System;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Movement;
using WolfPack.UI.Presenters;
using WolfPack.UI.Views;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Ecs
{
    public sealed class EcsSceneInstaller : MonoInstaller
    {
        [Header("Balance & Spawn Settings")]
        [SerializeField] private WolfUnitConfig _wolfUnitConfig;
        [SerializeField] private CrowdSteeringSettings _steeringSettings;
        [SerializeField] private GroupMovementConfig _movementConfig;
        [SerializeField] private EnvironmentSettings _environmentSettings;
        [SerializeField] private PackVfxSettings _packVfxSettings;
        [SerializeField] private PackSpawnSettings _packSpawnSettings;
        [SerializeField] private WorldTargetsSettings _worldTargetsSettings;

        [Header("ECS Prefabs & Pool Containers")]
        [SerializeField] private WolfEcsView _wolfEcsPrefab;
        [SerializeField] private Transform _wolfPoolContainer;
        [SerializeField] private OrderMarkerView _orderMarkerPrefab;
        [SerializeField] private Transform _markerPoolContainer;
        [SerializeField] private AttackTargetView _attackTargetPrefab;
        [SerializeField] private Transform _attackTargetPoolContainer;
        [SerializeField] private ResourcePointView _resourcePointPrefab;
        [SerializeField] private Transform _resourcePointPoolContainer;
        [SerializeField] private SheepEcsView _whiteSheepPrefab;
        [SerializeField] private Transform _whiteSheepPoolContainer;
        [SerializeField] private SheepEcsView _greySheepPrefab;
        [SerializeField] private Transform _greySheepPoolContainer;
        [SerializeField] private GroundDecalView _groundDecalPrefab;
        [SerializeField] private Transform _decalPoolContainer;
        [SerializeField] private ChunkBurstVfxView _chunkBurstVfxPrefab;
        [SerializeField] private Transform _vfxPoolContainer;
        [SerializeField] private Transform _spawnCenterTransform;
        [SerializeField] private Transform _lairTransform;
        [SerializeField] private LairCounterView _lairCounterView;
        [SerializeField] private Transform[] _hunterPortalTransforms;
        [SerializeField] private Transform[] _patrolWaypointTransforms;

        [Header("UI & Debug Views")]
        [SerializeField] private EcsHudView _ecsHudView;
        [SerializeField] private ContextActionMenuView _contextActionMenuView;
        [SerializeField] private SelectionBoxView _selectionBoxView;
        [SerializeField] private PerformanceOverlayView _performanceOverlayView;
        [SerializeField] private RuntimeBalanceWindowView _runtimeBalanceWindowView;
        [SerializeField] private FlowFieldDebugView _flowFieldDebugView;
        [SerializeField] private HowlWaveDebugView _howlWaveDebugView;

        public override void InstallBindings()
        {
            if (_wolfUnitConfig == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(WolfUnitConfig)}.");
            if (_steeringSettings == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(CrowdSteeringSettings)}.");
            if (_movementConfig == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(GroupMovementConfig)}.");
            if (_environmentSettings == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(EnvironmentSettings)}.");
            if (_packVfxSettings == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(PackVfxSettings)}.");
            if (_packSpawnSettings == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(PackSpawnSettings)}.");
            if (_worldTargetsSettings == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(WorldTargetsSettings)}.");
            if (_wolfEcsPrefab == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(WolfEcsView)} prefab.");
            if (_wolfPoolContainer == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires Wolf Pool Container.");
            if (_orderMarkerPrefab == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(OrderMarkerView)} prefab.");
            if (_markerPoolContainer == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires Marker Pool Container.");
            if (_attackTargetPrefab == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(AttackTargetView)} prefab.");
            if (_attackTargetPoolContainer == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires AttackTarget Pool Container.");
            if (_resourcePointPrefab == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(ResourcePointView)} prefab.");
            if (_resourcePointPoolContainer == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires ResourcePoint Pool Container.");
            if (_whiteSheepPrefab == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires White {nameof(SheepEcsView)} prefab.");
            if (_whiteSheepPoolContainer == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires White Sheep Pool Container.");
            if (_greySheepPrefab == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires Grey {nameof(SheepEcsView)} prefab.");
            if (_greySheepPoolContainer == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires Grey Sheep Pool Container.");
            if (_groundDecalPrefab == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(GroundDecalView)} prefab.");
            if (_decalPoolContainer == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires GroundDecal Pool Container.");
            if (_chunkBurstVfxPrefab == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(ChunkBurstVfxView)} prefab.");
            if (_vfxPoolContainer == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires ChunkBurstVfx Pool Container.");
            if (_ecsHudView == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(EcsHudView)}.");
            if (_selectionBoxView == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(SelectionBoxView)}.");
            if (_performanceOverlayView == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(PerformanceOverlayView)}.");
            if (_runtimeBalanceWindowView == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(RuntimeBalanceWindowView)}.");
            if (_flowFieldDebugView == null) throw new InvalidOperationException($"{nameof(EcsSceneInstaller)} requires {nameof(FlowFieldDebugView)}.");

            Vector3 spawnCenter = _spawnCenterTransform != null ? _spawnCenterTransform.position : Vector3.zero;
            Vector3 lairPosition = _lairTransform != null ? _lairTransform.position : new Vector3(0f, 0f, -44f);
            Vector3[] hunterPortalPositions;
            if (_hunterPortalTransforms != null && _hunterPortalTransforms.Length > 0)
            {
                hunterPortalPositions = new Vector3[_hunterPortalTransforms.Length];
                for (int i = 0; i < _hunterPortalTransforms.Length; i++)
                {
                    hunterPortalPositions[i] = _hunterPortalTransforms[i] != null
                        ? _hunterPortalTransforms[i].position
                        : new Vector3(36f, 0f, 44f);
                }
            }
            else
            {
                hunterPortalPositions = new[]
                {
                    new Vector3(-54f, 0f, 54f),
                    new Vector3(36f, 0f, 44f),
                    new Vector3(54f, 0f, -54f)
                };
            }

            Vector3[] patrolWaypoints = null;
            if (_patrolWaypointTransforms != null && _patrolWaypointTransforms.Length > 0)
            {
                patrolWaypoints = new Vector3[_patrolWaypointTransforms.Length];
                for (int i = 0; i < _patrolWaypointTransforms.Length; i++)
                {
                    patrolWaypoints[i] = _patrolWaypointTransforms[i] != null
                        ? _patrolWaypointTransforms[i].position
                        : Vector3.zero;
                }
            }

            // 1. Read-Only SO blueprints -> 3-Layer RuntimeBalanceService
            Container.Bind<WolfUnitConfig>().FromInstance(_wolfUnitConfig).AsSingle();
            Container.Bind<CrowdSteeringSettings>().FromInstance(_steeringSettings).AsSingle();
            Container.Bind<GroupMovementConfig>().FromInstance(_movementConfig).AsSingle();
            Container.Bind<EnvironmentSettings>().FromInstance(_environmentSettings).AsSingle();
            Container.Bind<PackVfxSettings>().FromInstance(_packVfxSettings).AsSingle();
            Container.Bind<PackSpawnSettings>().FromInstance(_packSpawnSettings).AsSingle();
            Container.Bind<WorldTargetsSettings>().FromInstance(_worldTargetsSettings).AsSingle();
            Container.BindInterfacesAndSelfTo<RuntimeBalanceService>().AsSingle();

            // 2. Pooling, VFX & Blood Smearing, Dynamic Obstacles & Tiled Flow Field Engine
            Container.Bind<DynamicObstacleRegistry>().AsSingle();
            Container.Bind<FlowFieldWorldMap>().AsSingle();
            Container.Bind<FlowFieldCache>().AsSingle();

            Container.Bind<ComponentPool<WolfEcsView>>()
                .AsSingle()
                .WithArguments(_wolfEcsPrefab, _wolfPoolContainer);

            Container.Bind<ComponentPool<OrderMarkerView>>()
                .AsSingle()
                .WithArguments(_orderMarkerPrefab, _markerPoolContainer);

            Container.Bind<ComponentPool<AttackTargetView>>()
                .AsSingle()
                .WithArguments(_attackTargetPrefab, _attackTargetPoolContainer);

            Container.Bind<ComponentPool<ResourcePointView>>()
                .AsSingle()
                .WithArguments(_resourcePointPrefab, _resourcePointPoolContainer);

            Container.Bind<ComponentPool<GroundDecalView>>()
                .AsSingle()
                .WithArguments(_groundDecalPrefab, _decalPoolContainer);

            Container.Bind<ComponentPool<ChunkBurstVfxView>>()
                .AsSingle()
                .WithArguments(_chunkBurstVfxPrefab, _vfxPoolContainer);

            Container.Bind<GroundDecalService>().AsSingle();
            // Automatically injects into scene MovingObstacle & RotatingTurnstile for 100% OOP-parity blood smearing!
            Container.BindInterfacesAndSelfTo<PackVfxService>().AsSingle();

            var whiteSheepPool = new ComponentPool<SheepEcsView>(Container, _whiteSheepPrefab, _whiteSheepPoolContainer);
            var greySheepPool = new ComponentPool<SheepEcsView>(Container, _greySheepPrefab, _greySheepPoolContainer);

            Container.Bind<EcsWorldState>()
                .FromMethod(ctx => new EcsWorldState(
                    ctx.Container.Resolve<ComponentPool<WolfEcsView>>(),
                    ctx.Container.Resolve<ComponentPool<OrderMarkerView>>(),
                    ctx.Container.Resolve<ComponentPool<AttackTargetView>>(),
                    ctx.Container.Resolve<ComponentPool<ResourcePointView>>(),
                    whiteSheepPool,
                    greySheepPool,
                    spawnCenter,
                    lairPosition,
                    hunterPortalPositions,
                    patrolWaypoints,
                    _lairCounterView))
                .AsSingle();

            // 3. UI & Debug Views (Strict Passive MVP)
            Container.Bind<EcsHudView>().FromInstance(_ecsHudView).AsSingle();
            if (_contextActionMenuView != null)
            {
                Container.Bind<ContextActionMenuView>().FromInstance(_contextActionMenuView).AsSingle();
            }
            Container.Bind<SelectionBoxView>().FromInstance(_selectionBoxView).AsSingle();
            Container.Bind<PerformanceOverlayView>().FromInstance(_performanceOverlayView).AsSingle();
            Container.Bind<RuntimeBalanceWindowView>().FromInstance(_runtimeBalanceWindowView).AsSingle();
            Container.Bind<FlowFieldDebugView>().FromInstance(_flowFieldDebugView).AsSingle();
            if (_howlWaveDebugView != null)
            {
                Container.Bind<HowlWaveDebugView>().FromInstance(_howlWaveDebugView).AsSingle();
            }

            // 4. Input Bridge, ECS Runner, F2/F3 Telemetry & Presenters
            Container.BindInterfacesAndSelfTo<EcsInputRequestBuffer>().AsSingle();
            Container.BindInterfacesAndSelfTo<EcsBenchmarkRunner>().AsSingle();
            Container.BindInterfacesAndSelfTo<EcsWorldRunner>().AsSingle();
            Container.BindInterfacesTo<EcsMotionDiagnosticsSource>().AsSingle();
            Container.BindInterfacesAndSelfTo<WolfMotionDiagnosticsRecorder>().AsSingle();
            Container.BindInterfacesTo<EcsHudPresenter>().AsSingle();
            Container.BindInterfacesTo<PerformanceOverlayPresenter>().AsSingle();
            Container.BindInterfacesTo<RuntimeBalanceWindowPresenter>().AsSingle();
        }
    }
}
