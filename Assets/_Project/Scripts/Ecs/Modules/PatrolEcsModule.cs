using System;
using Leopotam.EcsProto;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;

namespace WolfPack.Ecs
{
    /// <summary>
    /// EcsProto feature module: 5-point movable perimeter patrol, alert howl &amp; combat return.
    /// </summary>
    public sealed class PatrolEcsModule : IProtoModule
    {
        private readonly PatrolEcsSystem _patrolSystem;

        public PatrolEcsModule(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldCache flowFieldCache)
        {
            _patrolSystem = new PatrolEcsSystem(aspect, inputBuffer, worldState, balanceService, flowFieldCache);
        }

        public void Init(IProtoSystems systems)
        {
            systems.AddSystem(_patrolSystem);
        }

        public IProtoAspect[] Aspects() => null;
        public Type[] Dependencies() => new[] { typeof(SquadEcsModule), typeof(CombatEcsModule) };

        public void Run()
        {
            _patrolSystem.Run();
        }
    }
}
