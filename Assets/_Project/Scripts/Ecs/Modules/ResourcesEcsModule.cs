using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units.Vfx;

namespace WolfPack.Ecs
{
    /// <summary>
    /// EcsProto feature module: Wolf Lair base, 3 resource types (Burgers, White &amp; Grey Sheep),
    /// sheep wandering, 4-stage gather cycle, feeding &amp; corpse eating.
    /// </summary>
    public sealed class ResourcesEcsModule : IProtoModule
    {
        private readonly FoodSpawnEcsSystem _foodSpawnSystem;
        private readonly SheepWanderEcsSystem _sheepWanderSystem;
        private readonly ResourceGatherCycleEcsSystem _resourceGatherSystem;
        private readonly EatExecutionEcsSystem _eatExecutionSystem;
        private readonly CorpseEatEcsSystem _corpseEatSystem;

        public ResourcesEcsModule(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldCache flowFieldCache,
            PackVfxService vfxService,
            Camera sceneCamera)
        {
            _foodSpawnSystem = new FoodSpawnEcsSystem(aspect, inputBuffer, worldState, balanceService, sceneCamera);
            _sheepWanderSystem = new SheepWanderEcsSystem(aspect, worldState, flowFieldCache.Map);
            _resourceGatherSystem = new ResourceGatherCycleEcsSystem(aspect, inputBuffer, worldState, balanceService, flowFieldCache, vfxService);
            _eatExecutionSystem = new EatExecutionEcsSystem(aspect, worldState, balanceService, vfxService);
            _corpseEatSystem = new CorpseEatEcsSystem(aspect, inputBuffer, worldState, balanceService, flowFieldCache, vfxService);
        }

        public void Init(IProtoSystems systems)
        {
            systems
                .AddSystem(_foodSpawnSystem)
                .AddSystem(_sheepWanderSystem)
                .AddSystem(_resourceGatherSystem)
                .AddSystem(_eatExecutionSystem)
                .AddSystem(_corpseEatSystem);
        }

        public IProtoAspect[] Aspects() => null;
        public Type[] Dependencies() => new[] { typeof(SquadEcsModule) };

        public void Run()
        {
            _foodSpawnSystem.Run();
            _sheepWanderSystem.Run();
            _resourceGatherSystem.Run();
            _eatExecutionSystem.Run();
            _corpseEatSystem.Run();
        }

        public void LateRun()
        {
            _resourceGatherSystem.LateRun();
            _foodSpawnSystem.LateRun();
        }
    }
}
