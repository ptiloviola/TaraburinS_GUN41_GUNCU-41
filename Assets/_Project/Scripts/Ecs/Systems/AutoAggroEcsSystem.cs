using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// AutoAggro system for Attack-Move wolves and idle/wandering guard wolves (Stage 2).
    /// Runs at 0 ns when no enemies exist, throttled to 0.18s intervals, strictly 0 GC.
    /// </summary>
    public sealed class AutoAggroEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float ScanIntervalSeconds = 0.18f;
        private const float PassiveGuardRadiusScale = 0.72f;
        private const float AttackSlotStoppingDist = 0.40f;
        private const float WalkOrderSpeedMult = 1.25f;
        private const float AlphaBaseYieldResistance = 0.35f;

        private struct EnemySnapshot
        {
            public ProtoEntity Entity;
            public Vector3 Position;
            public float RingRadius;
        }

        private struct PendingEngage
        {
            public ProtoEntity Wolf;
            public ProtoEntity Enemy;
            public Vector3 EnemyPos;
            public float RingRadius;
            public bool IsSprint;
        }

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldCache _flowFieldCache;

        private readonly List<EnemySnapshot> _enemies = new List<EnemySnapshot>(64);
        private readonly List<PendingEngage> _engages = new List<PendingEngage>(128);
        private readonly bool[] _sourceTileMask;
        private ProtoWorld _world;

        public AutoAggroEcsSystem(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldCache flowFieldCache)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
            _sourceTileMask = new bool[_flowFieldCache.Map.TotalTiles];
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            if (_aspect.EnemyTag.Len() == 0)
            {
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0.0001f)
            {
                return;
            }

            _enemies.Clear();
            foreach (ProtoEntity enemy in _aspect.ActiveEnemies)
            {
                if (_aspect.EnemyHealth.Get(enemy).Current <= 0f)
                {
                    continue;
                }

                _enemies.Add(new EnemySnapshot
                {
                    Entity = enemy,
                    Position = _aspect.Position.Get(enemy).Value,
                    RingRadius = _aspect.InteractionRing.Get(enemy).Radius
                });
            }

            if (_enemies.Count == 0)
            {
                return;
            }

            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;
            float aggroRadius = Mathf.Max(4.0f, wolfBalance.AttackMoveAggroRadius);
            float attackMoveRadiusSqr = aggroRadius * aggroRadius;
            float passiveRadius = aggroRadius * PassiveGuardRadiusScale;
            float passiveRadiusSqr = passiveRadius * passiveRadius;

            _engages.Clear();

            // 1. Wolves currently executing Attack-Move (F) engage enemies within full AttackMoveAggroRadius
            foreach (ProtoEntity wolf in _aspect.AttackMoveWolves)
            {
                if (_aspect.AggroSensor.Has(wolf))
                {
                    ref AggroSensor sensor = ref _aspect.AggroSensor.Get(wolf);
                    sensor.ScanTimer -= dt;
                    if (sensor.ScanTimer > 0f)
                    {
                        continue;
                    }

                    sensor.ScanTimer = ScanIntervalSeconds;
                }

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                if (TryFindNearestEnemy(wolfPos, attackMoveRadiusSqr, out int bestIdx))
                {
                    EnemySnapshot target = _enemies[bestIdx];
                    bool isSprint = _aspect.AttackMoveOrder.Get(wolf).IsSprint;
                    _engages.Add(new PendingEngage
                    {
                        Wolf = wolf,
                        Enemy = target.Entity,
                        EnemyPos = target.Position,
                        RingRadius = target.RingRadius,
                        IsSprint = isSprint
                    });
                }
            }

            // 2. Free idling / wandering wolves automatically defend against nearby enemies (per-wolf AggroSensor timer!)
            foreach (ProtoEntity wolf in _aspect.AutoAggroIdleWolves)
            {
                // Skip if already queued by AttackMove loop
                if (_aspect.AttackMoveOrder.Has(wolf))
                {
                    continue;
                }

                if (_aspect.AggroSensor.Has(wolf))
                {
                    ref AggroSensor sensor = ref _aspect.AggroSensor.Get(wolf);
                    sensor.ScanTimer -= dt;
                    if (sensor.ScanTimer > 0f)
                    {
                        continue;
                    }

                    sensor.ScanTimer = ScanIntervalSeconds;
                }

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                if (TryFindNearestEnemy(wolfPos, passiveRadiusSqr, out int bestIdx))
                {
                    EnemySnapshot target = _enemies[bestIdx];
                    _engages.Add(new PendingEngage
                    {
                        Wolf = wolf,
                        Enemy = target.Entity,
                        EnemyPos = target.Position,
                        RingRadius = target.RingRadius,
                        IsSprint = true
                    });
                }
            }

            if (_engages.Count == 0)
            {
                return;
            }

            System.Random rng = _worldState.Rng;
            FlowFieldWorldMap map = _flowFieldCache.Map;
            int groupId = _worldState.NextGroupId++;

            for (int i = 0; i < _engages.Count; i++)
            {
                PendingEngage item = _engages[i];
                ProtoEntity wolf = item.Wolf;
                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;

                // Approach slot on the near side of the enemy's contact ring with subtle angular spread
                Vector3 fromEnemy = wolfPos - item.EnemyPos;
                fromEnemy.y = 0f;
                Vector3 approachDir = fromEnemy.sqrMagnitude > 0.01f
                    ? fromEnemy.normalized
                    : Vector3.forward;
                float angleJitter = ((float)rng.NextDouble() * 2f - 1f) * 32f;
                Vector3 slotDir = Quaternion.Euler(0f, angleJitter, 0f) * approachDir;
                Vector3 slotPos = NavMeshQueryHelper.SampleNavMeshOrFallback(
                    item.EnemyPos + slotDir * item.RingRadius,
                    item.EnemyPos);

                Array.Clear(_sourceTileMask, 0, _sourceTileMask.Length);
                map.WorldToCellClamped(wolfPos, out int cx, out int cz);
                _sourceTileMask[map.CellToTileIndex(cx, cz)] = true;
                int fieldId = _flowFieldCache.AcquireOrGetField(item.EnemyPos, _sourceTileMask);

                if (_aspect.IdleState.Has(wolf)) _aspect.IdleState.Del(wolf);
                if (_aspect.WanderState.Has(wolf)) _aspect.WanderState.Del(wolf);
                if (_aspect.ObstacleDodgeTag.Has(wolf)) _aspect.ObstacleDodgeTag.Del(wolf);

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
                identity.PersonalSpaceScale = 1.0f;
                identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

                float baseSpeed = item.IsSprint
                    ? wolfBalance.SprintRunSpeed
                    : wolfBalance.PatrolWalkSpeed * WalkOrderSpeedMult;

                ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                intent.Destination = slotPos;
                intent.GroupTargetCenter = item.EnemyPos;
                intent.StoppingDistance = AttackSlotStoppingDist;
                intent.DesiredSpeed = baseSpeed * identity.SpeedMultiplier;
                intent.FlowFieldId = fieldId;
                intent.GroupId = groupId;
                intent.IsSprint = item.IsSprint;
                intent.ClosestDistToGoal = float.MaxValue;

                ref SteeringState steer = ref _aspect.SteeringState.Get(wolf);
                steer.IsPivotingInPlace = false;
                steer.LockedPivotSign = 0f;
                steer.SmoothedPathDir = Vector3.zero;
                steer.EscapeTimer = 0f;
                steer.StuckProgressTimer = 0f;
                steer.LastProgressPos = wolfPos;

                ref AttackTargetRef atk = ref _aspect.AttackTargetRef.GetOrAdd(wolf);
                atk.TargetEntity = _world.PackEntity(item.Enemy);
                atk.AssignedSlot = slotPos;
                atk.Phase = AttackTargetRef.PhaseApproaching;
                atk.PhaseTimer = 0f;
                atk.RepathTimer = 0.45f + (float)rng.NextDouble() * 0.35f;
                atk.IsSprint = item.IsSprint;
                atk.UseLongNext = rng.Next(2) == 0;

                _aspect.MovingTag.GetOrAdd(wolf);
            }

            _engages.Clear();
        }

        private bool TryFindNearestEnemy(Vector3 wolfPos, float maxDistSqr, out int bestIndex)
        {
            bestIndex = -1;
            float bestSqr = maxDistSqr;
            int count = _enemies.Count;
            for (int i = 0; i < count; i++)
            {
                Vector3 delta = _enemies[i].Position - wolfPos;
                delta.y = 0f;
                float sqr = delta.sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    bestIndex = i;
                }
            }

            return bestIndex >= 0;
        }
    }
}
