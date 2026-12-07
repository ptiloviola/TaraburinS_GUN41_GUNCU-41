using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using Zenject;

namespace WolfPack.Installers
{
    public sealed class MovementInstaller : MonoInstaller
    {
        [SerializeField] private GroupMovementConfig _movementConfig;
        [SerializeField] private CrowdSteeringSettings _steeringSettings;
        [SerializeField] private EnvironmentSettings _environmentSettings;
        [SerializeField] private MovingGroupManager _movingGroupManager;

        public override void InstallBindings()
        {
            if (_movementConfig == null) throw new InvalidOperationException($"{nameof(MovementInstaller)} requires a {nameof(GroupMovementConfig)}.");
            if (_steeringSettings == null) throw new InvalidOperationException($"{nameof(MovementInstaller)} requires a {nameof(CrowdSteeringSettings)}.");
            if (_environmentSettings == null) throw new InvalidOperationException($"{nameof(MovementInstaller)} requires an {nameof(EnvironmentSettings)}.");
            if (_movingGroupManager == null) throw new InvalidOperationException($"{nameof(MovementInstaller)} requires a {nameof(MovingGroupManager)}.");

            Container.Bind<GroupMovementConfig>().FromInstance(_movementConfig).AsSingle();
            Container.Bind<CrowdSteeringSettings>().FromInstance(_steeringSettings).AsSingle();
            Container.Bind<EnvironmentSettings>().FromInstance(_environmentSettings).AsSingle();
            Container.BindInterfacesAndSelfTo<RuntimeBalanceService>().AsSingle();
            Container.BindInterfacesAndSelfTo<MovingGroupManager>().FromInstance(_movingGroupManager).AsSingle();
            Container.Bind<CrowdSteeringSystem>().AsSingle();

            IReadOnlyList<IGroupMovementStrategy> strategies = new IGroupMovementStrategy[]
            {
                new SwarmMovementStrategy(),
                new PlatoonMovementStrategy(),
                new WedgeFormationStrategy(),
                new LineFormationStrategy(),
                new CircleFormationStrategy()
            };

            Container.Bind<IReadOnlyList<IGroupMovementStrategy>>().FromInstance(strategies).AsSingle();
            Container.Bind<ObjectsMover>().AsSingle();
        }
    }
}
