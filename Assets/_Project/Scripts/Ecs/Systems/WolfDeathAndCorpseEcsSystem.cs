using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Handles dying wolves (Dead animation -> freeze as 0.00 ms static CorpseTag obstacle OR return to pool)
    /// matching OOP WolfDeadState &amp; KeepCorpsesAsObstaclesByDefault (Stage 3.5, 0 GC).
    /// </summary>
    public sealed class WolfDeathAndCorpseEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly List<ProtoEntity> _finishedDeathScratch = new List<ProtoEntity>(32);

        private ProtoWorld _world;

        public WolfDeathAndCorpseEcsSystem(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            if (_aspect.DeadWolfState.Len() == 0)
            {
                return;
            }

            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            _finishedDeathScratch.Clear();

            foreach (ProtoEntity entity in _aspect.DyingWolves)
            {
                ref DeadWolfState dead = ref _aspect.DeadWolfState.Get(entity);
                if (dead.IsCorpseFrozen)
                {
                    continue;
                }

                dead.DespawnTimer -= dt;
                if (dead.DespawnTimer <= 0f)
                {
                    dead.IsCorpseFrozen = true;
                    _finishedDeathScratch.Add(entity);
                }
            }

            if (_finishedDeathScratch.Count == 0)
            {
                return;
            }

            bool keepCorpses = _balanceService.Wolf.KeepCorpsesAsObstaclesByDefault;

            for (int i = 0; i < _finishedDeathScratch.Count; i++)
            {
                ProtoEntity entity = _finishedDeathScratch[i];
                WolfEcsView view = _aspect.WolfViewRef.Has(entity) ? _aspect.WolfViewRef.Get(entity).View : null;

                if (keepCorpses)
                {
                    if (view != null)
                    {
                        view.FreezeAsCorpse();
                    }

                    // Strip active living wolf components so corpses cost 0 iterations in steering/locomotion/view sync!
                    if (_aspect.SelectedTag.Has(entity)) _aspect.SelectedTag.Del(entity);
                    if (_aspect.MovingTag.Has(entity)) _aspect.MovingTag.Del(entity);
                    if (_aspect.MoveOrderTag.Has(entity)) _aspect.MoveOrderTag.Del(entity);
                    if (_aspect.IdleState.Has(entity)) _aspect.IdleState.Del(entity);
                    if (_aspect.WanderState.Has(entity)) _aspect.WanderState.Del(entity);
                    if (_aspect.RestState.Has(entity)) _aspect.RestState.Del(entity);
                    if (_aspect.HowlState.Has(entity)) _aspect.HowlState.Del(entity);
                    if (_aspect.AttackTargetRef.Has(entity)) _aspect.AttackTargetRef.Del(entity);
                    if (_aspect.EatTargetRef.Has(entity)) _aspect.EatTargetRef.Del(entity);
                    if (_aspect.AttackMoveOrder.Has(entity)) _aspect.AttackMoveOrder.Del(entity);
                    if (_aspect.DuelState.Has(entity)) _aspect.DuelState.Del(entity);
                    if (_aspect.MovingToResourceState.Has(entity)) _aspect.MovingToResourceState.Del(entity);
                    if (_aspect.HarvestingResourceState.Has(entity)) _aspect.HarvestingResourceState.Del(entity);
                    if (_aspect.ReturningToBaseState.Has(entity)) _aspect.ReturningToBaseState.Del(entity);
                    if (_aspect.DepositingResourceState.Has(entity)) _aspect.DepositingResourceState.Del(entity);
                    if (_aspect.EatCorpseRef.Has(entity)) _aspect.EatCorpseRef.Del(entity);
                    if (_aspect.PatrolRouteState.Has(entity)) _aspect.PatrolRouteState.Del(entity);
                    if (_aspect.WolfTag.Has(entity)) _aspect.WolfTag.Del(entity);
                    if (_aspect.DeadWolfState.Has(entity)) _aspect.DeadWolfState.Del(entity);

                    _aspect.CorpseTag.GetOrAdd(entity);
                    ref CorpseMeat meat = ref _aspect.CorpseMeat.GetOrAdd(entity);
                    meat.Current = 80f;
                    meat.Max = 80f;
                    meat.IsWolfCorpse = true;
                }
                else
                {
                    if (view != null)
                    {
                        _worldState.WolfViewPool.Despawn(view);
                        _aspect.WolfViewRef.Get(entity).View = null;
                    }

                    _world.DelEntity(entity);
                }
            }

            _worldState.ActiveWolves = _aspect.WolfTag.Len();
            _worldState.SelectedWolves = _aspect.SelectedTag.Len();
        }
    }
}
