using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// EcsProto feature module: Squad spawning/pooling, selection &amp; formation orders.
    /// </summary>
    public sealed class SquadEcsModule : IProtoModule
    {
        private readonly WolfSpawnDespawnEcsSystem _spawnSystem;
        private readonly SelectionEcsSystem _selectionSystem;
        private readonly FormationOrderEcsSystem _formationOrderSystem;

        public SquadEcsModule(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            PackSpawnSettings spawnSettings,
            FlowFieldCache flowFieldCache,
            Camera sceneCamera)
        {
            _spawnSystem = new WolfSpawnDespawnEcsSystem(aspect, inputBuffer, worldState, balanceService, spawnSettings);
            _selectionSystem = new SelectionEcsSystem(aspect, inputBuffer, worldState, sceneCamera);
            _formationOrderSystem = new FormationOrderEcsSystem(aspect, inputBuffer, worldState, balanceService, flowFieldCache);
        }

        public void Init(IProtoSystems systems)
        {
            systems
                .AddSystem(_spawnSystem)
                .AddSystem(_selectionSystem)
                .AddSystem(_formationOrderSystem);
        }

        public IProtoAspect[] Aspects() => null;
        public Type[] Dependencies() => null;

        public void Run()
        {
            _spawnSystem.Run();
            _selectionSystem.Run();
            _formationOrderSystem.Run();
        }
    }
}
