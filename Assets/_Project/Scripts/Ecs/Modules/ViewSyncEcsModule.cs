using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure.Balance;

namespace WolfPack.Ecs
{
    /// <summary>
    /// EcsProto feature module: Humble View transform, animator, selection ring,
    /// patrol flag, health bar &amp; rank indicator synchronization.
    /// </summary>
    public sealed class ViewSyncEcsModule : IProtoModule
    {
        private readonly WolfViewSyncEcsSystem _viewSyncSystem;

        public ViewSyncEcsModule(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService,
            Camera sceneCamera)
        {
            _viewSyncSystem = new WolfViewSyncEcsSystem(aspect, balanceService, sceneCamera);
        }

        public void Init(IProtoSystems systems)
        {
            systems.AddSystem(_viewSyncSystem);
        }

        public IProtoAspect[] Aspects() => null;
        public Type[] Dependencies() => new[] { typeof(MovementEcsModule) };

        public void Run()
        {
            _viewSyncSystem.Run();
        }

        public void LateRun()
        {
            _viewSyncSystem.LateRun();
        }
    }
}
