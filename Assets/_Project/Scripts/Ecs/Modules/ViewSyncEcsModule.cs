using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;

namespace WolfPack.Ecs
{
    /// <summary>
    /// EcsProto feature module: Procedural Head Look-At, Humble View transform, animator,
    /// selection ring, patrol flag, health bar &amp; rank indicator synchronization.
    /// </summary>
    public sealed class ViewSyncEcsModule : IProtoModule
    {
        private readonly WolfLookAtEcsSystem _lookAtSystem;
        private readonly WolfViewSyncEcsSystem _viewSyncSystem;

        public ViewSyncEcsModule(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService,
            DynamicObstacleRegistry obstacleRegistry,
            Camera sceneCamera)
        {
            _lookAtSystem = new WolfLookAtEcsSystem(aspect, balanceService, obstacleRegistry, sceneCamera);
            _viewSyncSystem = new WolfViewSyncEcsSystem(aspect, balanceService, sceneCamera);
        }

        public void Init(IProtoSystems systems)
        {
            systems
                .AddSystem(_lookAtSystem)
                .AddSystem(_viewSyncSystem);
        }

        public IProtoAspect[] Aspects() => null;
        public Type[] Dependencies() => new[] { typeof(MovementEcsModule) };

        public void Run()
        {
            _lookAtSystem.Run();
            _viewSyncSystem.Run();
        }

        public void LateRun()
        {
            _viewSyncSystem.LateRun();
        }
    }
}
