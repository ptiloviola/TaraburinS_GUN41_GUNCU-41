using System;
using Leopotam.EcsProto;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units.Vfx;

namespace WolfPack.Ecs
{
    /// <summary>
    /// EcsProto feature module: Wolf vitals (satiety/dominance/regen), pack rivalry duels,
    /// idle obstacle dodging, autonomous wandering &amp; satiated rest/sleep.
    /// </summary>
    public sealed class SocialEcsModule : IProtoModule
    {
        private readonly WolfVitalsEcsSystem _vitalsSystem;
        private readonly PackRivalryDuelEcsSystem _duelSystem;
        private readonly WolfSocialBehaviorEcsSystem _socialBehaviorSystem;
        private readonly IdleObstacleDodgeEcsSystem _idleObstacleDodgeSystem;
        private readonly WolfIdleWanderEcsSystem _idleWanderSystem;
        private readonly WolfRestEcsSystem _restSystem;

        public SocialEcsModule(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            DynamicObstacleRegistry obstacleRegistry,
            PackVfxService vfxService)
        {
            _vitalsSystem = new WolfVitalsEcsSystem(aspect, balanceService);
            _duelSystem = new PackRivalryDuelEcsSystem(aspect, worldState, balanceService, vfxService);
            _socialBehaviorSystem = new WolfSocialBehaviorEcsSystem(aspect, worldState, balanceService);
            _idleObstacleDodgeSystem = new IdleObstacleDodgeEcsSystem(aspect, obstacleRegistry, balanceService);
            _idleWanderSystem = new WolfIdleWanderEcsSystem(aspect, worldState, balanceService, vfxService);
            _restSystem = new WolfRestEcsSystem(aspect, worldState, balanceService, vfxService);
        }

        public void Init(IProtoSystems systems)
        {
            systems
                .AddSystem(_vitalsSystem)
                .AddSystem(_duelSystem)
                .AddSystem(_socialBehaviorSystem)
                .AddSystem(_idleObstacleDodgeSystem)
                .AddSystem(_idleWanderSystem)
                .AddSystem(_restSystem);
        }

        public IProtoAspect[] Aspects() => null;
        public Type[] Dependencies() => new[] { typeof(SquadEcsModule) };

        public void Run()
        {
            _vitalsSystem.Run();
            _duelSystem.Run();
            _socialBehaviorSystem.Run();
            _idleObstacleDodgeSystem.Run();
            _idleWanderSystem.Run();
            _restSystem.Run();
        }
    }
}
