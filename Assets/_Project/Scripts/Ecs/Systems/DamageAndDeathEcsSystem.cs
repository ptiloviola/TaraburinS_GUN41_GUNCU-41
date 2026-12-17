using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Resolves single-frame DamageEvent and DeathEvent entities (Stage 2, 0 GC).
    /// Applies damage to EnemyHealth, updates HP bars, triggers PackVfxService blood bursts &amp; 3-layer death pools
    /// (which moving blocks, rotating turnstiles, and wolf paws automatically smear across the snow!),
    /// returns killed AttackTargetView back to ComponentPool, and clears all one-frame events.
    /// </summary>
    public sealed class DamageAndDeathEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float HitBloodBurstIntensity = 1.15f;
        private const float KillBloodBurstIntensity = 1.90f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PackVfxService _vfxService;

        private readonly List<ProtoEntity> _eventCleanupScratch = new List<ProtoEntity>(256);
        private readonly List<ProtoEntity> _killedEnemiesScratch = new List<ProtoEntity>(32);

        private ProtoWorld _world;

        public DamageAndDeathEcsSystem(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            PackVfxService vfxService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            if (_aspect.DamageEvent.Len() == 0 && _aspect.DeathEvent.Len() == 0)
            {
                return;
            }

            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;
            _eventCleanupScratch.Clear();
            _killedEnemiesScratch.Clear();

            foreach (ProtoEntity evEntity in _aspect.DamageEvents)
            {
                _eventCleanupScratch.Add(evEntity);
                ref DamageEvent ev = ref _aspect.DamageEvent.Get(evEntity);

                if (!ev.Target.TryUnpack(_world, out ProtoEntity targetEntity)
                    || !_aspect.EnemyTag.Has(targetEntity)
                    || !_aspect.EnemyHealth.Has(targetEntity))
                {
                    continue;
                }

                ref EnemyHealth health = ref _aspect.EnemyHealth.Get(targetEntity);
                if (health.Current <= 0f)
                {
                    continue;
                }

                health.Current = Mathf.Max(0f, health.Current - ev.Amount);

                if (_aspect.EnemyViewRef.Has(targetEntity))
                {
                    AttackTargetView view = _aspect.EnemyViewRef.Get(targetEntity).View;
                    if (view != null)
                    {
                        view.ApplyInteraction(ev.Amount);
                    }
                }

                if (health.Current <= 0f)
                {
                    Vector3 enemyPos = _aspect.Position.Get(targetEntity).Value;
                    _vfxService.SpawnBloodFleshBurst(enemyPos + Vector3.up * 0.8f, Vector3.up, KillBloodBurstIntensity);
                    _vfxService.SpawnDeathBloodPool(enemyPos);

                    if (ev.Attacker.TryUnpack(_world, out ProtoEntity attackerEntity)
                        && _aspect.WolfIdentity.Has(attackerEntity))
                    {
                        ref WolfIdentity killerId = ref _aspect.WolfIdentity.Get(attackerEntity);
                        killerId.Dominance = Mathf.Min(100f, killerId.Dominance + wolfBalance.DominancePerKillBonus);
                        if (killerId.Dominance >= wolfBalance.AlphaRankThreshold)
                        {
                            killerId.IsAlpha = true;
                        }
                    }

                    _killedEnemiesScratch.Add(targetEntity);
                }
                else
                {
                    _vfxService.SpawnBloodFleshBurst(ev.HitPoint, ev.SprayDirection, HitBloodBurstIntensity);
                }
            }

            foreach (ProtoEntity deathEv in _aspect.DeathEvents)
            {
                _eventCleanupScratch.Add(deathEv);
            }

            // Despawn killed enemies cleanly outside iteration (zero double-despawn risk)
            for (int i = 0; i < _killedEnemiesScratch.Count; i++)
            {
                ProtoEntity enemy = _killedEnemiesScratch[i];
                if (!_aspect.EnemyTag.Has(enemy))
                {
                    continue;
                }

                if (_aspect.EnemyViewRef.Has(enemy))
                {
                    ref EnemyViewRef viewRef = ref _aspect.EnemyViewRef.Get(enemy);
                    if (viewRef.View != null)
                    {
                        _worldState.AttackTargetPool.Despawn(viewRef.View);
                        viewRef.View = null;
                    }
                }

                _world.DelEntity(enemy);
            }

            if (_killedEnemiesScratch.Count > 0)
            {
                _worldState.ActiveEnemies = _aspect.EnemyTag.Len();
            }

            // Destroy all one-frame event entities
            for (int i = 0; i < _eventCleanupScratch.Count; i++)
            {
                _world.DelEntity(_eventCleanupScratch[i]);
            }

            _killedEnemiesScratch.Clear();
            _eventCleanupScratch.Clear();
        }
    }
}
