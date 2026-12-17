using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Executes melee combat ring surround, outer-ring WaitingForOpening queue, strike wind-up/cooldown,
    /// DamageEvent emission, Dominance/Satiety progression, and post-kill VictoryHowl (Stage 2).
    /// 1-to-1 feel with OOP WolfAttackState &amp; WolfHowlState in pure zero-GC ECS.
    /// </summary>
    public sealed class CombatExecutionEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float ContactMarginMeters = 0.90f;
        private const float SlotArrivalDistSqr = 0.72f * 0.72f;
        private const float FacingTurnSpeedDegPerSec = 360f;
        private const float OpeningProbeInterval = 0.55f;
        private const float ApproachingRepathInterval = 0.55f;
        private const float StrikingYieldResistance = 0.78f;
        private const float WaitingYieldResistance = 0.28f;
        private const float AlphaBaseYieldResistance = 0.35f;
        private const float WalkOrderSpeedMult = 1.25f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldCache _flowFieldCache;

        private readonly List<ProtoEntity> _stopMoveScratch = new List<ProtoEntity>(128);
        private readonly List<ProtoEntity> _startMoveScratch = new List<ProtoEntity>(128);
        private readonly List<ProtoEntity> _finishCombatScratch = new List<ProtoEntity>(128);
        private readonly List<ProtoEntity> _toRestScratch = new List<ProtoEntity>(64);
        private readonly List<ProtoEntity> _finishHowlScratch = new List<ProtoEntity>(64);
        private readonly bool[] _sourceTileMask;
        private ProtoWorld _world;

        public CombatExecutionEcsSystem(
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
            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            System.Random rng = _worldState.Rng;

            // 1. Tick active victory howls (0 iterations when nobody is howling!)
            if (_aspect.HowlState.Len() > 0)
            {
                _finishHowlScratch.Clear();
                foreach (ProtoEntity entity in _aspect.HowlingWolves)
                {
                    ref HowlState howl = ref _aspect.HowlState.Get(entity);
                    howl.RemainingTimer -= dt;
                    if (howl.RemainingTimer <= 0f)
                    {
                        _finishHowlScratch.Add(entity);
                    }
                }

                for (int i = 0; i < _finishHowlScratch.Count; i++)
                {
                    ProtoEntity entity = _finishHowlScratch[i];
                    if (_aspect.HowlState.Has(entity)) _aspect.HowlState.Del(entity);
                    SetAmbientAnim(entity, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, balance.MaxAttackLungeDistance);
                }
            }

            if (_aspect.AttackTargetRef.Len() == 0)
            {
                return;
            }

            _stopMoveScratch.Clear();
            _startMoveScratch.Clear();
            _finishCombatScratch.Clear();
            _toRestScratch.Clear();

            foreach (ProtoEntity wolf in _aspect.AttackingWolves)
            {
                if (_aspect.DuelState.Has(wolf))
                {
                    continue;
                }

                ref AttackTargetRef atk = ref _aspect.AttackTargetRef.Get(wolf);

                // Check if target enemy is still alive using generational ProtoPackedEntity (0 exceptions, ABA-safe!)
                if (!atk.TargetEntity.TryUnpack(_world, out ProtoEntity enemyEntity)
                    || !_aspect.EnemyTag.Has(enemyEntity)
                    || _aspect.DeadEnemyState.Has(enemyEntity)
                    || !_aspect.EnemyHealth.Has(enemyEntity)
                    || _aspect.EnemyHealth.Get(enemyEntity).Current <= 0f)
                {
                    _finishCombatScratch.Add(wolf);
                    continue;
                }

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                Vector3 enemyPos = _aspect.Position.Get(enemyEntity).Value;
                float ringRadius = _aspect.InteractionRing.Get(enemyEntity).Radius;

                Vector3 toEnemy = enemyPos - wolfPos;
                toEnemy.y = 0f;
                float maxContactDist = ringRadius + ContactMarginMeters;
                bool inContactRange = toEnemy.sqrMagnitude <= maxContactDist * maxContactDist;
                bool isMoving = _aspect.MovingTag.Has(wolf);

                if (atk.Phase == AttackTargetRef.PhaseApproaching)
                {
                    Vector3 toSlot = atk.AssignedSlot - wolfPos;
                    toSlot.y = 0f;
                    bool reachedSlot = !isMoving || toSlot.sqrMagnitude <= SlotArrivalDistSqr;
                    float currentSpeed = _aspect.Velocity.Get(wolf).SignedForwardGroundSpeed;

                    if (inContactRange && (reachedSlot || currentSpeed < 0.25f))
                    {
                        BeginWindUp(wolf, ref atk, in balance, rng);
                        if (isMoving) _stopMoveScratch.Add(wolf);
                        continue;
                    }

                    if (reachedSlot && !inContactRange)
                    {
                        EnterWaitingForOpening(wolf, ref atk, in balance, rng);
                        if (isMoving) _stopMoveScratch.Add(wolf);
                        continue;
                    }

                    atk.RepathTimer -= dt;
                    if (atk.RepathTimer <= 0f)
                    {
                        atk.RepathTimer = ApproachingRepathInterval * NextRange(rng, 0.70f, 1.25f);
                        // Track moving hunters dynamically so chasing wolves pursue them continuously!
                        Vector3 slotToEnemy = enemyPos - atk.AssignedSlot;
                        slotToEnemy.y = 0f;
                        if (slotToEnemy.sqrMagnitude > (ringRadius + 1.2f) * (ringRadius + 1.2f))
                        {
                            Vector3 fromEnemy = toEnemy.sqrMagnitude > 0.01f ? -toEnemy.normalized : Vector3.forward;
                            atk.AssignedSlot = NavMeshQueryHelper.SampleNavMeshOrFallback(enemyPos + fromEnemy * ringRadius, enemyPos);
                        }

                        ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                        intent.Destination = atk.AssignedSlot;
                        intent.GroupTargetCenter = enemyPos;
                        intent.ClosestDistToGoal = float.MaxValue;
                    }

                    continue;
                }

                if (atk.Phase == AttackTargetRef.PhaseWaitingForOpening)
                {
                    RotateHeadingTowards(wolf, toEnemy, dt);
                    if (inContactRange)
                    {
                        BeginWindUp(wolf, ref atk, in balance, rng);
                        continue;
                    }

                    atk.RepathTimer -= dt;
                    if (atk.RepathTimer <= 0f)
                    {
                        // Actively probe the contact ring for a newly opened gap!
                        atk.RepathTimer = OpeningProbeInterval * NextRange(rng, 0.70f, 1.45f);
                        Vector3 dirFromEnemy = toEnemy.sqrMagnitude > 0.01f ? -toEnemy.normalized : Vector3.forward;
                        float jitterDeg = NextRange(rng, -38f, 38f);
                        Vector3 probeDir = Quaternion.Euler(0f, jitterDeg, 0f) * dirFromEnemy;
                        Vector3 desiredSlot = NavMeshQueryHelper.SampleNavMeshOrFallback(enemyPos + probeDir * ringRadius, enemyPos);

                        atk.AssignedSlot = desiredSlot;
                        atk.Phase = AttackTargetRef.PhaseApproaching;

                        ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
                        identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

                        ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                        intent.Destination = desiredSlot;
                        intent.GroupTargetCenter = enemyPos;
                        intent.DesiredSpeed = Mathf.Max(1.0f, balance.PatrolWalkSpeed) * 1.35f * identity.SpeedMultiplier;
                        intent.ClosestDistToGoal = float.MaxValue;

                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, balance.MaxAttackLungeDistance);
                        _startMoveScratch.Add(wolf);
                    }

                    continue;
                }

                // WindUp or Striking — if pushed out of melee reach, step back into WaitingForOpening instead of hitting air
                if (!inContactRange)
                {
                    EnterWaitingForOpening(wolf, ref atk, in balance, rng);
                    continue;
                }

                if (isMoving)
                {
                    _stopMoveScratch.Add(wolf);
                }

                RotateHeadingTowards(wolf, toEnemy, dt);
                atk.PhaseTimer -= dt;
                if (atk.PhaseTimer > 0f)
                {
                    continue;
                }

                if (atk.Phase == AttackTargetRef.PhaseWindUp)
                {
                    atk.Phase = AttackTargetRef.PhaseStriking;
                    PlayNextStrike(wolf, ref atk, in balance, rng);
                    continue;
                }

                // Strike impact! Emit single-frame DamageEvent -> DamageAndDeathEcsSystem applies HP + blood VFX
                ref WolfIdentity attackerId = ref _aspect.WolfIdentity.Get(wolf);
                ref WolfVitals vitals = ref _aspect.WolfVitals.Get(wolf);

                float powerMult = 1f
                    + Mathf.Clamp01(attackerId.Dominance / 100f) * balance.RankDamageBonusMax
                    + Mathf.Clamp01(vitals.Satiety / 100f) * balance.SatietyDamageBonusMax;
                float damage = Mathf.Max(1f, balance.AttackDamagePerHit * powerMult);

                Vector3 bitePoint = Vector3.Lerp(wolfPos, enemyPos, 0.58f) + Vector3.up * 0.72f;
                Vector3 sprayDir = (toEnemy.sqrMagnitude > 0.01f ? -toEnemy.normalized : Vector3.up) + Vector3.up * 0.70f;

                _aspect.DamageEvent.NewEntity(out ProtoEntity evEntity);
                ref DamageEvent ev = ref _aspect.DamageEvent.Get(evEntity);
                ev.Attacker = _world.PackEntity(wolf);
                ev.Target = atk.TargetEntity;
                ev.Amount = damage;
                ev.HitPoint = bitePoint;
                ev.SprayDirection = sprayDir;

                attackerId.Dominance = Mathf.Min(100f, attackerId.Dominance + balance.DominancePerAttackHit);
                if (attackerId.Dominance >= balance.AlphaRankThreshold)
                {
                    attackerId.IsAlpha = true;
                }

                vitals.Satiety = Mathf.Min(100f, vitals.Satiety + balance.SatietyPerAttackHit);

                // Satiated wolf peels off to rest, freeing its ring slot for hungry packmates!
                if (vitals.Satiety >= balance.SatietyFullThreshold)
                {
                    _toRestScratch.Add(wolf);
                    continue;
                }

                PlayNextStrike(wolf, ref atk, in balance, rng);
            }

            // Apply structural changes strictly outside iteration
            for (int i = 0; i < _stopMoveScratch.Count; i++)
            {
                ProtoEntity wolf = _stopMoveScratch[i];
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
            }

            for (int i = 0; i < _startMoveScratch.Count; i++)
            {
                _aspect.MovingTag.GetOrAdd(_startMoveScratch[i]);
            }

            for (int i = 0; i < _toRestScratch.Count; i++)
            {
                TransitionWolfToRest(_toRestScratch[i], in balance, rng);
            }

            for (int i = 0; i < _finishCombatScratch.Count; i++)
            {
                FinishCombatAfterKill(_finishCombatScratch[i], in balance, rng);
            }
        }

        private void BeginWindUp(ProtoEntity wolf, ref AttackTargetRef atk, in WolfBalanceData balance, System.Random rng)
        {
            atk.Phase = AttackTargetRef.PhaseWindUp;
            atk.PhaseTimer = Mathf.Max(0.15f, balance.AttackStartDuration * NextRange(rng, 0.75f, 1.30f));

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.YieldResistance = StrikingYieldResistance;
            identity.PersonalSpaceScale = 0.85f;

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.AttackStart, balance.DefaultCrossFadeDuration, true, false, true, balance.MaxAttackLungeDistance);
        }

        private void EnterWaitingForOpening(ProtoEntity wolf, ref AttackTargetRef atk, in WolfBalanceData balance, System.Random rng)
        {
            atk.Phase = AttackTargetRef.PhaseWaitingForOpening;
            atk.RepathTimer = OpeningProbeInterval * NextRange(rng, 0.70f, 1.45f);

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.YieldResistance = WaitingYieldResistance;
            identity.PersonalSpaceScale = 1.0f;

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.Notice, balance.DefaultCrossFadeDuration, false, false, false, balance.MaxAttackLungeDistance);
        }

        private void PlayNextStrike(ProtoEntity wolf, ref AttackTargetRef atk, in WolfBalanceData balance, System.Random rng)
        {
            int hash = atk.UseLongNext
                ? GameConstants.AnimatorStates.AttackLong
                : GameConstants.AnimatorStates.AttackShort;
            atk.UseLongNext = !atk.UseLongNext;
            atk.PhaseTimer = Mathf.Max(0.25f, balance.AttackCycleDuration * NextRange(rng, 0.82f, 1.22f));

            SetAmbientAnim(wolf, hash, balance.DefaultCrossFadeDuration, true, false, true, balance.MaxAttackLungeDistance);
        }

        private void TransitionWolfToRest(ProtoEntity wolf, in WolfBalanceData balance, System.Random rng)
        {
            Vector3 retreatFrom = _aspect.Position.Get(wolf).Value;
            bool hasRetreatFrom = false;
            if (_aspect.AttackTargetRef.Has(wolf))
            {
                ProtoPackedEntity packedTarget = _aspect.AttackTargetRef.Get(wolf).TargetEntity;
                if (packedTarget.TryUnpack(_world, out ProtoEntity targetEnt) && _aspect.Position.Has(targetEnt))
                {
                    retreatFrom = _aspect.Position.Get(targetEnt).Value;
                    hasRetreatFrom = true;
                }

                _aspect.AttackTargetRef.Del(wolf);
            }
            if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
            if (_aspect.AttackMoveOrder.Has(wolf)) _aspect.AttackMoveOrder.Del(wolf);
            if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.PersonalSpaceScale = 1.0f;
            identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, balance.MaxAttackLungeDistance);

            ref RestState rest = ref _aspect.RestState.GetOrAdd(wolf);
            rest.Phase = RestState.PhaseInitializing;
            rest.PhaseTimer = 0f;
            rest.RestTimer = NextRange(rng, Mathf.Max(2f, balance.RestDurationMin), Mathf.Max(4f, balance.RestDurationMax));
            rest.IsLyingDown = false;
            rest.RetreatPoint = _aspect.Position.Get(wolf).Value;
            rest.RetreatFromPos = retreatFrom;
            rest.HasRetreatFromPos = hasRetreatFrom;
        }

        private void FinishCombatAfterKill(ProtoEntity wolf, in WolfBalanceData balance, System.Random rng)
        {
            if (_aspect.AttackTargetRef.Has(wolf)) _aspect.AttackTargetRef.Del(wolf);
            if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.PersonalSpaceScale = 1.0f;
            identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

            // If wolf was executing Attack-Move, smoothly resume march to its original Attack-Move destination!
            if (_aspect.AttackMoveOrder.Has(wolf))
            {
                ref AttackMoveOrder amOrder = ref _aspect.AttackMoveOrder.Get(wolf);
                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                Vector3 toDest = amOrder.Destination - wolfPos;
                toDest.y = 0f;

                if (toDest.sqrMagnitude > 2.25f)
                {
                    Array.Clear(_sourceTileMask, 0, _sourceTileMask.Length);
                    _flowFieldCache.Map.WorldToCellClamped(wolfPos, out int cx, out int cz);
                    _sourceTileMask[_flowFieldCache.Map.CellToTileIndex(cx, cz)] = true;
                    int fieldId = _flowFieldCache.AcquireOrGetField(amOrder.Destination, _sourceTileMask);

                    float baseSpeed = amOrder.IsSprint
                        ? balance.SprintRunSpeed
                        : balance.PatrolWalkSpeed * WalkOrderSpeedMult;

                    ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                    intent.Destination = amOrder.Destination;
                    intent.GroupTargetCenter = amOrder.Destination;
                    intent.DesiredSpeed = baseSpeed * identity.SpeedMultiplier;
                    intent.FlowFieldId = fieldId;
                    intent.IsSprint = amOrder.IsSprint;
                    intent.ClosestDistToGoal = float.MaxValue;

                    SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, balance.MaxAttackLungeDistance);
                    _aspect.MoveOrderTag.GetOrAdd(wolf);
                    _aspect.MovingTag.GetOrAdd(wolf);
                    return;
                }

                _aspect.AttackMoveOrder.Del(wolf);
            }

            if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);

            // Victory Howl celebration!
            if (rng.NextDouble() < balance.VictoryHowlChance)
            {
                ref HowlState howl = ref _aspect.HowlState.GetOrAdd(wolf);
                howl.RemainingTimer = Mathf.Max(0.8f, balance.VictoryHowlDuration * NextRange(rng, 0.85f, 1.25f));
                SetAmbientAnim(wolf, GameConstants.AnimatorStates.Howling, balance.DefaultCrossFadeDuration, true, false, false, balance.MaxAttackLungeDistance);
                return;
            }

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, balance.MaxAttackLungeDistance);
        }

        private void RotateHeadingTowards(ProtoEntity wolf, Vector3 toTarget, float dt)
        {
            if (toTarget.sqrMagnitude < 0.0004f)
            {
                return;
            }

            ref Heading heading = ref _aspect.Heading.Get(wolf);
            float targetYaw = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
            heading.YawDeg = Mathf.MoveTowardsAngle(heading.YawDeg, targetYaw, FacingTurnSpeedDegPerSec * dt);
            float rad = heading.YawDeg * Mathf.Deg2Rad;
            heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private void SetAmbientAnim(
            ProtoEntity entity,
            int stateHash,
            float fadeDuration,
            bool forceRestart,
            bool isLyingPose,
            bool clampHorizontal,
            float maxOffset)
        {
            ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(entity);
            amb.StateHash = stateHash;
            amb.CrossFadeDuration = fadeDuration;
            amb.ForceRestart = forceRestart;
            amb.IsLyingPose = isLyingPose;
            amb.ClampHorizontalMotion = clampHorizontal;
            amb.MaxHorizontalOffset = maxOffset;
            amb.Revision++;
        }

        private static float NextRange(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * Mathf.Max(0f, max - min);
        }
    }
}
