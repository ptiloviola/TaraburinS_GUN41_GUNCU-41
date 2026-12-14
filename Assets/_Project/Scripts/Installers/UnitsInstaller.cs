using System;
using UnityEngine;
using WolfPack.Commands;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Installers
{
    public sealed class UnitsInstaller : MonoInstaller
    {
        [Header("Settings")]
        [SerializeField] private WolfUnitConfig _wolfUnitConfig;
        [SerializeField] private PackSpawnSettings _packSpawnSettings;
        [SerializeField] private WorldTargetsSettings _worldTargetsSettings;
        [SerializeField] private PackVfxSettings _packVfxSettings;

        [Header("Unit Prefabs & Containers")]
        [SerializeField] private WolfUnitFacade _wolfPrefab;
        [SerializeField] private Transform _wolfPoolContainer;
        [SerializeField] private OrderMarkerView _orderMarkerPrefab;
        [SerializeField] private Transform _markerPoolContainer;

        [Header("World Targets Prefabs & Containers")]
        [SerializeField] private AttackTargetView _attackTargetPrefab;
        [SerializeField] private ResourcePointView _resourcePointPrefab;
        [SerializeField] private Transform _targetsPoolContainer;

        [Header("VFX Prefabs & Containers")]
        [SerializeField] private ChunkBurstVfxView _chunkBurstVfxPrefab;
        [SerializeField] private GroundDecalView _groundDecalPrefab;
        [SerializeField] private Transform _vfxPoolContainer;

        [Header("Spawn Anchor")]
        [SerializeField] private Transform _spawnCenterTransform;

        public override void InstallBindings()
        {
            if (_wolfUnitConfig == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires {nameof(WolfUnitConfig)}.");
            if (_packSpawnSettings == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires {nameof(PackSpawnSettings)}.");
            if (_worldTargetsSettings == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires {nameof(WorldTargetsSettings)}.");
            if (_packVfxSettings == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires {nameof(PackVfxSettings)}.");
            if (_wolfPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Wolf Prefab.");
            if (_wolfPoolContainer == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Wolf Pool Container.");
            if (_orderMarkerPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Order Marker Prefab.");
            if (_markerPoolContainer == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Marker Pool Container.");
            if (_attackTargetPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Attack Target Prefab.");
            if (_resourcePointPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Resource Point Prefab.");
            if (_targetsPoolContainer == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Targets Pool Container.");
            if (_chunkBurstVfxPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Chunk Burst VFX Prefab.");
            if (_groundDecalPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Ground Decal Prefab.");
            if (_vfxPoolContainer == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires VFX Pool Container.");

            Vector3 spawnCenter = _spawnCenterTransform != null ? _spawnCenterTransform.position : Vector3.zero;

            Container.Bind<WolfUnitConfig>().FromInstance(_wolfUnitConfig).AsSingle();
            Container.Bind<PackSpawnSettings>().FromInstance(_packSpawnSettings).AsSingle();
            Container.Bind<WorldTargetsSettings>().FromInstance(_worldTargetsSettings).AsSingle();
            Container.Bind<PackVfxSettings>().FromInstance(_packVfxSettings).AsSingle();

            Container.Bind<ComponentPool<WolfUnitFacade>>()
                .AsSingle()
                .WithArguments(_wolfPrefab, _wolfPoolContainer);

            Container.Bind<ComponentPool<OrderMarkerView>>()
                .AsSingle()
                .WithArguments(_orderMarkerPrefab, _markerPoolContainer);

            Container.Bind<ComponentPool<AttackTargetView>>()
                .AsSingle()
                .WithArguments(_attackTargetPrefab, _targetsPoolContainer);

            Container.Bind<ComponentPool<ResourcePointView>>()
                .AsSingle()
                .WithArguments(_resourcePointPrefab, _targetsPoolContainer);

            Container.Bind<ComponentPool<ChunkBurstVfxView>>()
                .AsSingle()
                .WithArguments(_chunkBurstVfxPrefab, _vfxPoolContainer);

            Container.Bind<ComponentPool<GroundDecalView>>()
                .AsSingle()
                .WithArguments(_groundDecalPrefab, _vfxPoolContainer);

            Container.Bind<GroundDecalService>().AsSingle();
            Container.BindInterfacesAndSelfTo<PackVfxService>().AsSingle();
            Container.Bind<PackRivalryDuelService>().AsSingle();

            Container.BindInterfacesAndSelfTo<WolfSpawnerService>()
                .AsSingle()
                .WithArguments(spawnCenter);

            Container.Bind<PackFeedingCoordinator>().AsSingle();
            Container.BindInterfacesAndSelfTo<OrderMarkerService>().AsSingle();
            Container.BindInterfacesAndSelfTo<WorldTargetsSpawnerService>().AsSingle();
            Container.BindInterfacesAndSelfTo<SelectionService>().AsSingle();
            Container.Bind<PackOrderDispatcher>().AsSingle();
            Container.BindInterfacesAndSelfTo<UnitCommandService>().AsSingle();
            Container.BindInterfacesAndSelfTo<HoverContextPreviewService>().AsSingle();
            Container.BindInterfacesTo<ControlGroupsService>().AsSingle();
            Container.BindInterfacesTo<OopMotionDiagnosticsSource>().AsSingle();
            Container.BindInterfacesAndSelfTo<WolfMotionDiagnosticsRecorder>().AsSingle();
            Container.BindInterfacesAndSelfTo<PackBenchmarkRunnerService>().AsSingle();
        }
    }
}
