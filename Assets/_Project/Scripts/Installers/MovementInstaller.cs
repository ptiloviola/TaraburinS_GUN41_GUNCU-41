using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Movement;
using Zenject;

namespace WolfPack.Installers
{
    public sealed class MovementInstaller : MonoInstaller
    {
        [SerializeField] private GroupMovementConfig _movementConfig;
        [SerializeField] private MovingGroupManager _movingGroupManager;

        public override void InstallBindings()
        {
            if (_movementConfig == null)
            {
                throw new InvalidOperationException($"{nameof(MovementInstaller)} requires a {nameof(GroupMovementConfig)}.");
            }

            if (_movingGroupManager == null)
            {
                throw new InvalidOperationException($"{nameof(MovementInstaller)} requires a {nameof(MovingGroupManager)}.");
            }

            Container.Bind<GroupMovementConfig>().FromInstance(_movementConfig).AsSingle();
            Container.Bind<MovingGroupManager>().FromInstance(_movingGroupManager).AsSingle();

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
