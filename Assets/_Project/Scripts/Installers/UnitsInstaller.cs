using System;
using UnityEngine;
using WolfPack.Commands;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Installers
{
    public sealed class UnitsInstaller : MonoInstaller
    {
        [Header("Configs")]
        [SerializeField] private WolfUnitConfig _wolfUnitConfig;

        [Header("Unit Prefabs & Containers")]
        [SerializeField] private WolfUnitFacade _wolfPrefab;
        [SerializeField] private Transform _wolfPoolContainer;
        [SerializeField] private OrderMarkerView _orderMarkerPrefab;
        [SerializeField] private Transform _markerPoolContainer;

        [Header("World Targets Prefabs & Containers")]
        [SerializeField] private AttackTargetView _attackTargetPrefab;
        [SerializeField] private ResourcePointView _resourcePointPrefab;
        [SerializeField] private Transform _targetsPoolContainer;
        [SerializeField] private Vector2 _targetsSpawnHalfExtents = new Vector2(22f, 22f);
        [SerializeField] private int _initialAttackTargets = 2;
        [SerializeField] private int _initialResourcePoints = 2;

        [Header("Initial Pack Setup")]
        [SerializeField] private Transform _spawnCenterTransform;
        [SerializeField] private float _spawnSpreadRadius = 5f;
        [SerializeField] private int _initialPackSize = 8;
        [SerializeField] private int _prewarmCount = 15;

        public override void InstallBindings()
        {
            if (_wolfUnitConfig == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires {nameof(WolfUnitConfig)}.");
            if (_wolfPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Wolf Prefab.");
            if (_wolfPoolContainer == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Wolf Pool Container.");
            if (_orderMarkerPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Order Marker Prefab.");
            if (_markerPoolContainer == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Marker Pool Container.");
            if (_attackTargetPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Attack Target Prefab.");
            if (_resourcePointPrefab == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Resource Point Prefab.");
            if (_targetsPoolContainer == null) throw new InvalidOperationException($"{nameof(UnitsInstaller)} requires Targets Pool Container.");

            Vector3 spawnCenter = _spawnCenterTransform != null ? _spawnCenterTransform.position : Vector3.zero;

            Container.Bind<WolfUnitConfig>().FromInstance(_wolfUnitConfig).AsSingle();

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

            Container.BindInterfacesAndSelfTo<WolfSpawnerService>()
                .AsSingle()
                .WithArguments(spawnCenter, _spawnSpreadRadius, _initialPackSize, _prewarmCount);

            Container.BindInterfacesAndSelfTo<WorldTargetsSpawnerService>()
                .AsSingle()
                .WithArguments(_targetsSpawnHalfExtents, _initialAttackTargets, _initialResourcePoints);

            Container.BindInterfacesAndSelfTo<SelectionService>().AsSingle();
            Container.BindInterfacesAndSelfTo<UnitCommandService>().AsSingle();
        }
    }
}
