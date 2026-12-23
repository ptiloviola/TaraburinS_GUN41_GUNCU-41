using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Resolves single-frame DamageEvent, HunterShotEvent, and enemy Death animation lifecycle (Stage 2 + P0.1, 0 GC):
    /// - Wolf bites -> EnemyHealth damage, hunter hit flinch, blood bursts; at 0 HP starts DeadEnemyState (Death anim + pool).
    /// - Hunter shots -> WolfVitals damage, directional blood spray, physical knockback + stagger; at 0 HP starts DeadWolfState.
    /// - Ticks DyingEnemies so hunters play their full Death.fbx animation before cleanly returning to ComponentPool!
    /// </summary>
    public sealed class DamageAndDeathEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float HitBloodBurstIntensity = 1.15f;
        private const float KillBloodBurstIntensity = 1.90f;
        private const float ShotBloodBurstIntensity = 1.55f;
        private const float ShotStaggerSeconds = 0.633f; // Exact T3_Stagger_BulletHit manifest duration
        private const float HunterFlinchSeconds = 0.24f;
        private const float DeathFallWaistClearance = 0.28f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PackVfxService _vfxService;

        private readonly List<ProtoEntity> _eventCleanupScratch = new List<ProtoEntity>(256);
        private readonly List<ProtoEntity> _dyingEnemiesScratch = new List<ProtoEntity>(32);
        private readonly List<ProtoEntity> _despawnEnemiesScratch = new List<ProtoEntity>(32);
        private readonly List<ProtoEntity> _killedWolvesScratch = new List<ProtoEntity>(32);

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
            float rawDt = Time.deltaTime;
            float dt = rawDt > 0.0001f ? Mathf.Min(rawDt, MaxSimDeltaTime) : 0.016f;

            // 1. Tick dying enemies playing their Death.fbx animation before returning to pool
            if (_aspect.DeadEnemyState.Len() > 0)
            {
                _despawnEnemiesScratch.Clear();
                foreach (ProtoEntity enemy in _aspect.DyingEnemies)
                {
                    ref DeadEnemyState dead = ref _aspect.DeadEnemyState.Get(enemy);
                    dead.DespawnTimer -= dt;
                    if (dead.DespawnTimer <= 0f)
                    {
                        _despawnEnemiesScratch.Add(enemy);
                    }
                }

                bool keepCorpses = _balanceService.Wolf.KeepCorpsesAsObstaclesByDefault && !_worldState.AutoDespawnCorpsesToPool;
                for (int i = 0; i < _despawnEnemiesScratch.Count; i++)
                {
                    ProtoEntity enemy = _despawnEnemiesScratch[i];
                    AttackTargetView view = _aspect.EnemyViewRef.Has(enemy) ? _aspect.EnemyViewRef.Get(enemy).View : null;

                    if (keepCorpses && view is HunterEcsView hunterView)
                    {
                        hunterView.FreezeAsCorpse();
                        if (_aspect.EnemyTag.Has(enemy)) _aspect.EnemyTag.Del(enemy);
                        if (_aspect.HunterAiState.Has(enemy)) _aspect.HunterAiState.Del(enemy);
                        if (_aspect.DeadEnemyState.Has(enemy)) _aspect.DeadEnemyState.Del(enemy);
                        if (_aspect.EnemyHealth.Has(enemy)) _aspect.EnemyHealth.Del(enemy);
                        if (_aspect.InteractionRing.Has(enemy)) _aspect.InteractionRing.Del(enemy);
                        _aspect.HunterCorpseTag.GetOrAdd(enemy);
                        ref CorpseMeat meat = ref _aspect.CorpseMeat.GetOrAdd(enemy);
                        meat.Current = 100f;
                        meat.Max = 100f;
                        meat.IsWolfCorpse = false;
                        meat.DecayTimer = 8.0f;
                    }
                    else
                    {
                        if (view != null)
                        {
                            _worldState.AttackTargetPool.Despawn(view);
                            _aspect.EnemyViewRef.Get(enemy).View = null;
                        }

                        _world.DelEntity(enemy);
                    }
                }

                if (_despawnEnemiesScratch.Count > 0)
                {
                    _worldState.ActiveEnemies = _aspect.EnemyTag.Len() - _aspect.DeadEnemyState.Len();
                }
            }

            if (_aspect.DamageEvent.Len() == 0 && _aspect.HunterShotEvent.Len() == 0 && _aspect.DeathEvent.Len() == 0)
            {
                return;
            }

            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;
            ref readonly WorldTargetsBalanceData targetsCfg = ref _balanceService.WorldTargets;
            _eventCleanupScratch.Clear();
            _dyingEnemiesScratch.Clear();
            _killedWolvesScratch.Clear();

            // 2. Process wolf melee DamageEvents against enemies
            foreach (ProtoEntity evEntity in _aspect.DamageEvents)
            {
                _eventCleanupScratch.Add(evEntity);
                ref DamageEvent ev = ref _aspect.DamageEvent.Get(evEntity);

                if (!ev.Target.TryUnpack(_world, out ProtoEntity targetEntity)
                    || !_aspect.EnemyTag.Has(targetEntity)
                    || _aspect.DeadEnemyState.Has(targetEntity)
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

                        if (_aspect.WolfVitals.Has(attackerEntity))
                        {
                            ref WolfVitals killerVitals = ref _aspect.WolfVitals.Get(attackerEntity);
                            killerVitals.CoatBloodAmount = Mathf.Clamp01(killerVitals.CoatBloodAmount + 0.34f);
                            killerVitals.CoatBloodFreshness = 1f;
                        }
                    }

                    _dyingEnemiesScratch.Add(targetEntity);
                }
                else
                {
                    if (_aspect.HunterAiState.Has(targetEntity))
                    {
                        _aspect.HunterAiState.Get(targetEntity).DamageFlinchTimer = HunterFlinchSeconds;
                    }

                    if (ev.Attacker.TryUnpack(_world, out ProtoEntity biterEntity)
                        && _aspect.WolfVitals.Has(biterEntity))
                    {
                        ref WolfVitals biterVitals = ref _aspect.WolfVitals.Get(biterEntity);
                        biterVitals.CoatBloodAmount = Mathf.Clamp01(biterVitals.CoatBloodAmount + 0.16f);
                        biterVitals.CoatBloodFreshness = 1f;
                    }

                    _vfxService.SpawnBloodFleshBurst(ev.HitPoint, ev.SprayDirection, HitBloodBurstIntensity);
                }
            }

            // 3. Process HunterShotEvents against wolves (blood spray + physical knockback + possible wolf death!)
            foreach (ProtoEntity shotEnt in _aspect.HunterShotEvents)
            {
                _eventCleanupScratch.Add(shotEnt);
                ref HunterShotEvent ev = ref _aspect.HunterShotEvent.Get(shotEnt);

                if (!ev.TargetWolf.TryUnpack(_world, out ProtoEntity wolfEntity)
                    || !_aspect.WolfTag.Has(wolfEntity)
                    || _aspect.DeadWolfState.Has(wolfEntity)
                    || !_aspect.WolfVitals.Has(wolfEntity))
                {
                    continue;
                }

                ref WolfVitals vitals = ref _aspect.WolfVitals.Get(wolfEntity);
                if (vitals.Health <= 0f)
                {
                    continue;
                }

                vitals.Health = Mathf.Max(0f, vitals.Health - ev.Damage);
                vitals.CoatBloodAmount = Mathf.Clamp01(vitals.CoatBloodAmount + 0.36f);
                vitals.CoatBloodFreshness = 1f;
                vitals.HitFlash = 1f;

                // Dramatic blood burst flying out the exit side of the wolf!
                Vector3 sprayDir = ev.ShotDirection * 1.15f + Vector3.up * 0.55f;
                _vfxService.SpawnBloodFleshBurst(ev.ImpactPoint, sprayDir, ShotBloodBurstIntensity);

                // Physical bullet knockback via ExternalPhysics + Phase 2 T3_Stagger_BulletHit animation!
                if (_aspect.ExternalPhysics.Has(wolfEntity) && ev.Knockback > 0.01f)
                {
                    ref ExternalPhysics phys = ref _aspect.ExternalPhysics.Get(wolfEntity);
                    phys.ExternalVelocity += ev.ShotDirection * ev.Knockback;
                    phys.StaggerTimer = Mathf.Max(phys.StaggerTimer, ShotStaggerSeconds);
                }

                if (vitals.Health <= 0f)
                {
                    if (_aspect.LocomotionManeuverState.Has(wolfEntity))
                    {
                        _aspect.LocomotionManeuverState.Get(wolfEntity).Mode = LocomotionManeuverState.ModeNone;
                    }

                    Vector3 wolfPos = _aspect.Position.Get(wolfEntity).Value;
                    _vfxService.SpawnDeathBloodPool(wolfPos);
                    _killedWolvesScratch.Add(wolfEntity);
                }
                else if (_aspect.LocomotionManeuverState.Has(wolfEntity))
                {
                    ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(wolfEntity);
                    maneuver.Mode = LocomotionManeuverState.ModeBulletStagger;
                    maneuver.Elapsed = 0f;
                    maneuver.Duration = ShotStaggerSeconds;
                    maneuver.Revision++;
                }
            }

            foreach (ProtoEntity deathEv in _aspect.DeathEvents)
            {
                _eventCleanupScratch.Add(deathEv);
            }

            // 4. Transition killed hunters into DeadEnemyState (plays Death.fbx animation before pool return!)
            float enemyDeathDur = targetsCfg.HunterDeathDuration > 0.3f ? targetsCfg.HunterDeathDuration : 2.1f;
            for (int i = 0; i < _dyingEnemiesScratch.Count; i++)
            {
                ProtoEntity enemy = _dyingEnemiesScratch[i];
                if (!_aspect.EnemyTag.Has(enemy) || _aspect.DeadEnemyState.Has(enemy))
                {
                    continue;
                }

                ref DeadEnemyState dead = ref _aspect.DeadEnemyState.Add(enemy);
                dead.DespawnTimer = enemyDeathDur;

                if (_aspect.EnemyViewRef.Has(enemy))
                {
                    AttackTargetView view = _aspect.EnemyViewRef.Get(enemy).View;
                    if (view is HunterEcsView hunterView)
                    {
                        hunterView.SetDyingState();
                    }
                    else if (view != null)
                    {
                        // Non-animated fallback target: despawn promptly
                        dead.DespawnTimer = 0.05f;
                    }
                }
            }

            if (_dyingEnemiesScratch.Count > 0)
            {
                _worldState.ActiveEnemies = _aspect.EnemyTag.Len() - _aspect.DeadEnemyState.Len();
            }

            // 5. Transition shot-down wolves into DeadWolfState (plays Dead anim -> corpse/pool!)
            float wolfDeathDur = wolfBalance.DeathAnimationDuration > 0.2f ? wolfBalance.DeathAnimationDuration : 2.0f;
            for (int i = 0; i < _killedWolvesScratch.Count; i++)
            {
                ProtoEntity wolf = _killedWolvesScratch[i];
                if (!_aspect.WolfTag.Has(wolf) || _aspect.DeadWolfState.Has(wolf))
                {
                    continue;
                }

                if (_aspect.SelectedTag.Has(wolf)) _aspect.SelectedTag.Del(wolf);
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
                if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
                if (_aspect.AttackTargetRef.Has(wolf)) _aspect.AttackTargetRef.Del(wolf);
                if (_aspect.EatTargetRef.Has(wolf)) _aspect.EatTargetRef.Del(wolf);
                if (_aspect.AttackMoveOrder.Has(wolf)) _aspect.AttackMoveOrder.Del(wolf);
                if (_aspect.DuelState.Has(wolf)) _aspect.DuelState.Del(wolf);
        if (_aspect.SocialActionState.Has(wolf)) _aspect.SocialActionState.Del(wolf);
                if (_aspect.IdleState.Has(wolf)) _aspect.IdleState.Del(wolf);
                if (_aspect.WanderState.Has(wolf)) _aspect.WanderState.Del(wolf);
                if (_aspect.RestState.Has(wolf)) _aspect.RestState.Del(wolf);
                if (_aspect.MovingToResourceState.Has(wolf)) _aspect.MovingToResourceState.Del(wolf);
                if (_aspect.HarvestingResourceState.Has(wolf)) _aspect.HarvestingResourceState.Del(wolf);
                if (_aspect.ReturningToBaseState.Has(wolf)) _aspect.ReturningToBaseState.Del(wolf);
                if (_aspect.DepositingResourceState.Has(wolf)) _aspect.DepositingResourceState.Del(wolf);
                if (_aspect.EatCorpseRef.Has(wolf)) _aspect.EatCorpseRef.Del(wolf);
                if (_aspect.PatrolRouteState.Has(wolf)) _aspect.PatrolRouteState.Del(wolf);

                ref DeadWolfState dead = ref _aspect.DeadWolfState.GetOrAdd(wolf);
                dead.DespawnTimer = Mathf.Max(1.25f, wolfDeathDur);
                dead.IsCorpseFrozen = false;

                // Phase 2: Shot-down wolves play T2_Death_ShotKnockback (1.20s, left-side knockback collapse; Waist=0.218m)
                ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(wolf);
                amb.StateHash = GameConstants.AnimatorStates.T2DeathShotKnockback;
                amb.CrossFadeDuration = 0.08f;
                amb.ForceRestart = true;
                amb.IsLyingPose = true;
                amb.ClampHorizontalMotion = true;
                amb.MaxHorizontalOffset = DeathFallWaistClearance;
                amb.Revision++;
            }

            // 6. Destroy all one-frame event entities
            for (int i = 0; i < _eventCleanupScratch.Count; i++)
            {
                _world.DelEntity(_eventCleanupScratch[i]);
            }

            _dyingEnemiesScratch.Clear();
            _killedWolvesScratch.Clear();
            _eventCleanupScratch.Clear();
        }
    }
}
