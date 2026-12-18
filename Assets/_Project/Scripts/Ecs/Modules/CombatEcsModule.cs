using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Input;
using WolfPack.UI.Views;
using WolfPack.Units.Vfx;

namespace WolfPack.Ecs
{
    /// <summary>
    /// EcsProto feature module: Hunter enemies, combat orders, pack howl auto-aggro,
    /// melee &amp; ranged execution, damage events &amp; corpse lifecycle.
    /// </summary>
    public sealed class CombatEcsModule : IProtoModule
    {
        private readonly EnemySpawnEcsSystem _enemySpawnSystem;
        private readonly CombatOrderEcsSystem _combatOrderSystem;
        private readonly AutoAggroEcsSystem _autoAggroSystem;
        private readonly CombatExecutionEcsSystem _combatExecutionSystem;
        private readonly HunterAiAndCombatEcsSystem _hunterAiSystem;
        private readonly DamageAndDeathEcsSystem _damageAndDeathSystem;
        private readonly WolfDeathAndCorpseEcsSystem _deathAndCorpseSystem;

        public CombatEcsModule(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldCache flowFieldCache,
            PackVfxService vfxService,
            IInputService inputService,
            HowlWaveDebugView howlDebugView,
            Camera sceneCamera)
        {
            _enemySpawnSystem = new EnemySpawnEcsSystem(aspect, inputBuffer, worldState, balanceService, sceneCamera);
            _combatOrderSystem = new CombatOrderEcsSystem(aspect, inputBuffer, worldState, balanceService, flowFieldCache);
            _autoAggroSystem = new AutoAggroEcsSystem(aspect, worldState, balanceService, flowFieldCache, inputService, howlDebugView);
            _combatExecutionSystem = new CombatExecutionEcsSystem(aspect, worldState, balanceService, flowFieldCache);
            _hunterAiSystem = new HunterAiAndCombatEcsSystem(aspect, worldState, balanceService, flowFieldCache.Map);
            _damageAndDeathSystem = new DamageAndDeathEcsSystem(aspect, worldState, balanceService, vfxService);
            _deathAndCorpseSystem = new WolfDeathAndCorpseEcsSystem(aspect, worldState, balanceService);
        }

        public void Init(IProtoSystems systems)
        {
            systems
                .AddSystem(_enemySpawnSystem)
                .AddSystem(_combatOrderSystem)
                .AddSystem(_autoAggroSystem)
                .AddSystem(_combatExecutionSystem)
                .AddSystem(_hunterAiSystem)
                .AddSystem(_damageAndDeathSystem)
                .AddSystem(_deathAndCorpseSystem);
        }

        public IProtoAspect[] Aspects() => null;
        public Type[] Dependencies() => new[] { typeof(SquadEcsModule) };

        public void RunOrdersAndSpawn()
        {
            _enemySpawnSystem.Run();
            _combatOrderSystem.Run();
        }

        public void RunCombatAndDeath()
        {
            _autoAggroSystem.Run();
            _combatExecutionSystem.Run();
            _hunterAiSystem.Run();
            _damageAndDeathSystem.Run();
            _deathAndCorpseSystem.Run();
        }

        public void LateRun()
        {
            _enemySpawnSystem.LateRun();
        }
    }
}
