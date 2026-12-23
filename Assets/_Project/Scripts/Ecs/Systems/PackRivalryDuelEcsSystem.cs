using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.Vfx;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Social pack rivalry duels in pure zero-GC ECS (Stage 3.5, 1-to-1 OOP PackRivalryDuelService + WolfDuelState parity).
    /// - Matchmaking is O(N) via SpatialHashGrid (vs OOP O(N^2)) and strictly driven by social rank closeness + hunger!
    /// - 4-phase face-to-face choreography (Standoff -> Lunge -> Grapple -> Resolve) with exact snout clearance
    ///   (2 * BodyLengthFront + DuelSnoutDistance) so wolf meshes never overlap, plus directional blood bursts!
    /// - Losing a fatal duel triggers DeadWolfState + 3-layer death blood pool + kill rank bonus for the victor.
    /// </summary>
    public sealed class PackRivalryDuelEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float InitialDuelCheckDelaySeconds = 0.6f;
        private const float MinDuelChanceThreshold = 0.0001f;
        private const float MinDuelIntervalSeconds = 0.1f;
        private const float DefaultDuelIntervalSeconds = 1.0f;
        private const float CheckIntervalJitterMin = 0.75f;
        private const float CheckIntervalJitterRange = 0.50f;
        private const float StarvingRankDiffMultiplier = 1.6f;
        private const float SatietyPairAverageScale = 0.005f;
        private const float BaseClosenessWeight = 0.35f;
        private const float RankClosenessWeight = 0.65f;
        private const float NeutralWinChance = 0.5f;
        private const float PostDuelCooldownMinMultiplier = 2.6f;
        private const float PostDuelCooldownJitterMultiplier = 2.2f;

        private const float FacingTurnSpeedDegPerSec = 520f;
        private const float MaxDuelEligibleGroundSpeed = 1.15f;
        private const float DuelMaxLungeDistance = 0.08f;
        private const float DuelPhase2WaistClearance = 0.26f;
        private const float DuelDeathWaistClearance = 0.28f;
        private const float DuelSpacingPushSpeed = 5.6f;
        private const float LungeForwardSpeed = 0.85f;
        private const float KnockbackSpeed = 1.65f;
        private const float DuelingYieldResistance = 0.96f;
        private const float AlphaBaseYieldResistance = 0.35f;

        private struct CandidateEntry
        {
            public ProtoEntity Entity;
            public Vector3 Position;
            public float Dominance;
            public float Satiety;
        }

        private struct PendingDeath
        {
            public ProtoEntity DeadWolf;
            public ProtoPackedEntity Killer;
            public Vector3 Position;
        }

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PackVfxService _vfxService;
        private readonly SpatialHashGrid _spatialGrid = new SpatialHashGrid();

        private readonly List<CandidateEntry> _candidates = new List<CandidateEntry>(512);
        private readonly List<int> _neighborIndices = new List<int>(32);
        private readonly List<ProtoEntity> _finishDuelScratch = new List<ProtoEntity>(32);
        private readonly List<PendingDeath> _deathsScratch = new List<PendingDeath>(16);

        private ProtoWorld _world;
        private float _duelCheckTimer = InitialDuelCheckDelaySeconds;
        private int _duelScanCursor;

        public PackRivalryDuelEcsSystem(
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
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            ref readonly CrowdSteeringBalanceData steerCfg = ref _balanceService.Steering;
            System.Random rng = _worldState.Rng;

            // 1. Tick active duels (0 CPU cost when nobody is dueling!)
            if (_aspect.DuelState.Len() > 0)
            {
                TickActiveDuels(dt, in balance, in steerCfg, rng);
            }

            // 2. Periodically scan for ONE eligible rival pair via O(N) SpatialHashGrid
            if (balance.DuelChancePerCheck <= MinDuelChanceThreshold)
            {
                return;
            }

            _duelCheckTimer -= dt;
            if (_duelCheckTimer > 0f)
            {
                return;
            }

            float baseInterval = balance.DuelCheckInterval > MinDuelIntervalSeconds
                ? balance.DuelCheckInterval
                : DefaultDuelIntervalSeconds;
            _duelCheckTimer = baseInterval * (CheckIntervalJitterMin + (float)rng.NextDouble() * CheckIntervalJitterRange);

            TryFindAndSparkDuel(baseInterval, in balance, rng);
        }

        private void TryFindAndSparkDuel(float baseInterval, in WolfBalanceData balance, System.Random rng)
        {
            _candidates.Clear();
            foreach (ProtoEntity entity in _aspect.DuelCandidateWolves)
            {
                ref WolfVitals vitals = ref _aspect.WolfVitals.Get(entity);
                if (vitals.DuelCooldown > 0f || vitals.Health <= 0f)
                {
                    continue;
                }

                // Never interrupt brisk walking or sprinting
                if (_aspect.MovingTag.Has(entity) && _aspect.Velocity.Get(entity).RealWorldSpeed > MaxDuelEligibleGroundSpeed)
                {
                    continue;
                }

                bool hasEat = _aspect.EatTargetRef.Has(entity);
                bool hasAtk = _aspect.AttackTargetRef.Has(entity);

                // Never interrupt an explicit ground MoveOrder march
                if (_aspect.MoveOrderTag.Has(entity) && !hasEat && !hasAtk)
                {
                    continue;
                }

                // In food/combat queues: allow duels while waiting in outer queue or stalled behind crowd,
                // never interrupt wolves already actively eating or striking at the inner ring!
                if (hasEat)
                {
                    byte eatPhase = _aspect.EatTargetRef.Get(entity).Phase;
                    if (eatPhase != EatTargetRef.PhaseWaitingForOpening && eatPhase != EatTargetRef.PhaseApproaching)
                    {
                        continue;
                    }
                }

                if (hasAtk)
                {
                    byte atkPhase = _aspect.AttackTargetRef.Get(entity).Phase;
                    if (atkPhase != AttackTargetRef.PhaseWaitingForOpening && atkPhase != AttackTargetRef.PhaseApproaching)
                    {
                        continue;
                    }
                }

                _candidates.Add(new CandidateEntry
                {
                    Entity = entity,
                    Position = _aspect.Position.Get(entity).Value,
                    Dominance = _aspect.WolfIdentity.Get(entity).Dominance,
                    Satiety = vitals.Satiety
                });
            }

            int count = _candidates.Count;
            if (count < 2)
            {
                return;
            }

            float triggerDist = Mathf.Max(0.8f, balance.DuelTriggerDistance);
            float triggerDistSqr = triggerDist * triggerDist;
            float maxDiff = Mathf.Max(1f, balance.RivalryMaxRankDiff);

            _spatialGrid.SetCellSize(Mathf.Max(2.0f, triggerDist));
            _spatialGrid.Clear();
            for (int i = 0; i < count; i++)
            {
                _spatialGrid.Insert(i, _candidates[i].Position);
            }

            int startIdx = _duelScanCursor % count;
            _duelScanCursor = (startIdx + 1) % count;

            for (int step = 0; step < count; step++)
            {
                int idxA = (startIdx + step) % count;
                CandidateEntry a = _candidates[idxA];
                _spatialGrid.QueryNeighbors(a.Position, triggerDist, _neighborIndices);

                for (int n = 0; n < _neighborIndices.Count; n++)
                {
                    int idxB = _neighborIndices[n];
                    if (idxB <= idxA)
                    {
                        continue;
                    }

                    CandidateEntry b = _candidates[idxB];
                    bool eitherStarving = a.Satiety <= balance.DesperateHungerThreshold
                                          || b.Satiety <= balance.DesperateHungerThreshold;
                    float effectiveMaxDiff = eitherStarving ? maxDiff * StarvingRankDiffMultiplier : maxDiff;
                    float rankDiff = Mathf.Abs(a.Dominance - b.Dominance);
                    if (rankDiff > effectiveMaxDiff)
                    {
                        continue;
                    }

                    Vector3 delta = a.Position - b.Position;
                    delta.y = 0f;
                    if (delta.sqrMagnitude > triggerDistSqr)
                    {
                        continue;
                    }

                    _duelScanCursor = (idxB + 1) % count;
                    TrySparkDuelPair(a, b, rankDiff, effectiveMaxDiff, baseInterval, in balance, rng);
                    return;
                }
            }
        }

        private void TrySparkDuelPair(
            CandidateEntry a,
            CandidateEntry b,
            float rankDiff,
            float effectiveMaxDiff,
            float baseInterval,
            in WolfBalanceData balance,
            System.Random rng)
        {
            float closeness = 1f - (rankDiff / effectiveMaxDiff);
            float avgHunger = 1f - Mathf.Clamp01((a.Satiety + b.Satiety) * SatietyPairAverageScale);
            float hungerBoost = Mathf.Lerp(1f, Mathf.Max(1f, balance.HungerAggressionMultiplier), avgHunger);
            float chance = balance.DuelChancePerCheck * (BaseClosenessWeight + RankClosenessWeight * closeness) * hungerBoost;

            if (rng.NextDouble() >= chance)
            {
                return;
            }

            float powerA = ComputeCombatPower(a.Dominance, a.Satiety, in balance);
            float powerB = ComputeCombatPower(b.Dominance, b.Satiety, in balance);
            float powerShareA = powerA / Mathf.Max(0.01f, powerA + powerB);
            float winChanceA = Mathf.Lerp(NeutralWinChance, powerShareA, Mathf.Clamp01(balance.DuelPowerInfluence));
            bool aWins = rng.NextDouble() < winChanceA;

            ProtoPackedEntity packedA = _world.PackEntity(a.Entity);
            ProtoPackedEntity packedB = _world.PackEntity(b.Entity);

            BeginDuelForWolf(a.Entity, packedB, aWins, in balance, rng);
            BeginDuelForWolf(b.Entity, packedA, !aWins, in balance, rng);

            _duelCheckTimer = baseInterval * (PostDuelCooldownMinMultiplier + (float)rng.NextDouble() * PostDuelCooldownJitterMultiplier);
        }

        private void BeginDuelForWolf(
            ProtoEntity wolf,
            ProtoPackedEntity opponentPacked,
            bool isWinner,
            in WolfBalanceData balance,
            System.Random rng)
        {
            if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
            if (_aspect.IdleState.Has(wolf)) _aspect.IdleState.Del(wolf);
            if (_aspect.WanderState.Has(wolf)) _aspect.WanderState.Del(wolf);
            if (_aspect.ObstacleDodgeTag.Has(wolf)) _aspect.ObstacleDodgeTag.Del(wolf);

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
            identity.YieldResistance = DuelingYieldResistance;
            identity.PersonalSpaceScale = 1.0f;

            ref WolfVitals vitals = ref _aspect.WolfVitals.Get(wolf);
            vitals.DuelCooldown = Mathf.Max(1.0f, balance.DuelCooldown) * NextRange(rng, 0.85f, 1.35f);

            ref DuelState duel = ref _aspect.DuelState.GetOrAdd(wolf);
            duel.Opponent = opponentPacked;
            duel.Phase = DuelState.PhaseStandoff;
            duel.PhaseTimer = Mathf.Max(0.25f, balance.DuelDuration * NextRange(rng, 0.22f, 0.34f));
            duel.SideSign = isWinner ? 1f : -1f;
            duel.IsWinner = isWinner;

            int introHash = rng.Next(2) == 0
                ? GameConstants.AnimatorStates.AttackStart
                : GameConstants.AnimatorStates.ExRoar;
            SetAmbientAnim(wolf, introHash, 0.12f, true, false, true, DuelMaxLungeDistance);
        }

        private void TickActiveDuels(
            float dt,
            in WolfBalanceData balance,
            in CrowdSteeringBalanceData steerCfg,
            System.Random rng)
        {
            _finishDuelScratch.Clear();
            _deathsScratch.Clear();

            float snoutLength = Mathf.Max(0.45f, steerCfg.BodyLengthFront);
            float baseDuelDist = snoutLength * 2f + Mathf.Max(0.25f, balance.DuelSnoutDistance);

            foreach (ProtoEntity wolf in _aspect.DuelingWolves)
            {
                ref DuelState duel = ref _aspect.DuelState.Get(wolf);

                if (!duel.Opponent.TryUnpack(_world, out ProtoEntity opponent)
                    || !_aspect.WolfTag.Has(opponent)
                    || _aspect.DeadWolfState.Has(opponent))
                {
                    _finishDuelScratch.Add(wolf);
                    continue;
                }

                ref Position selfPosComp = ref _aspect.Position.Get(wolf);
                Vector3 selfPos = selfPosComp.Value;
                Vector3 opponentPos = _aspect.Position.Get(opponent).Value;

                Vector3 toOpponent = opponentPos - selfPos;
                toOpponent.y = 0f;
                float dist = toOpponent.magnitude;
                Vector3 dirToOpponent = dist > 0.01f ? toOpponent / dist : _aspect.Heading.Get(wolf).Forward;
                Vector3 tangent = Vector3.Cross(Vector3.up, dirToOpponent) * duel.SideSign;

                // Always face snout-to-snout quickly and smoothly
                RotateHeadingTowards(wolf, dirToOpponent, dt);

                // Grounded snout-to-snout spacing so meshes NEVER clip into each other!
                if (duel.Phase == DuelState.PhaseStandoff)
                {
                    if (dist < baseDuelDist)
                    {
                        float step = Mathf.Min((baseDuelDist - dist) * 0.65f, DuelSpacingPushSpeed * dt);
                        ApplyGroundedOffset(ref selfPosComp, -dirToOpponent * step);
                    }
                }
                else if (duel.Phase == DuelState.PhaseLunge)
                {
                    float clinchDist = Mathf.Max(snoutLength * 1.90f, baseDuelDist * 0.86f);
                    if (dist > clinchDist)
                    {
                        ApplyGroundedOffset(ref selfPosComp, dirToOpponent * (LungeForwardSpeed * dt));
                    }
                    else if (dist < clinchDist - 0.12f)
                    {
                        float pushBack = Mathf.Min((clinchDist - dist) * 0.55f, DuelSpacingPushSpeed * dt);
                        ApplyGroundedOffset(ref selfPosComp, -dirToOpponent * pushBack);
                    }
                }
                else if (duel.Phase == DuelState.PhaseGrapple)
                {
                    if (!duel.IsWinner && dist < baseDuelDist)
                    {
                        ApplyGroundedOffset(ref selfPosComp, -dirToOpponent * (0.95f * dt));
                    }
                }
                else if (duel.Phase == DuelState.PhaseResolve)
                {
                    if (!duel.IsWinner && dist < baseDuelDist + 0.65f)
                    {
                        ApplyGroundedOffset(ref selfPosComp, -dirToOpponent * (KnockbackSpeed * dt));
                    }
                }

                duel.PhaseTimer -= dt;
                if (duel.PhaseTimer > 0f)
                {
                    continue;
                }

                if (duel.Phase == DuelState.PhaseStandoff)
                {
                    duel.Phase = DuelState.PhaseLunge;

                    // Phase 2: Dramatic rearing clash (55%) or aggressive lunge
                    bool useRearUp = rng.NextDouble() < 0.55;
                    int lungeHash;
                    float lungeOffset;
                    if (useRearUp)
                    {
                        lungeHash = GameConstants.AnimatorStates.T2RearUpAttack;
                        duel.PhaseTimer = Mathf.Max(1.32f, balance.DuelDuration * NextRange(rng, 0.34f, 0.44f));
                        lungeOffset = DuelPhase2WaistClearance;
                    }
                    else
                    {
                        int lungeRoll = rng.Next(2);
                        lungeHash = lungeRoll == 0
                            ? GameConstants.AnimatorStates.MoveAttackGear3
                            : GameConstants.AnimatorStates.AttackLong;
                        duel.PhaseTimer = Mathf.Max(0.75f, balance.DuelDuration * NextRange(rng, 0.24f, 0.34f));
                        lungeOffset = DuelMaxLungeDistance;
                    }

                    SetAmbientAnim(wolf, lungeHash, 0.09f, true, false, true, lungeOffset);

                    Vector3 clashMid = (selfPosComp.Value + opponentPos) * 0.5f + Vector3.up * 0.72f;
                    Vector3 clashSpray = tangent + Vector3.up * 0.85f;
                    _vfxService.SpawnBloodFleshBurst(clashMid, clashSpray, 1.05f);
                    continue;
                }

                if (duel.Phase == DuelState.PhaseLunge)
                {
                    duel.Phase = DuelState.PhaseGrapple;

                    // Phase 2: Winner latches & shakes (T2_BiteShake_Wide/Narrow), loser recoils (T3_Stagger_BulletHit / Damage)
                    int grappleHash;
                    float grappleOffset;
                    if (duel.IsWinner)
                    {
                        bool alphaOrHungry = _aspect.WolfIdentity.Get(wolf).IsAlpha
                                             || _aspect.WolfVitals.Get(wolf).Satiety < 55f;
                        grappleHash = (alphaOrHungry && rng.NextDouble() < 0.65) || rng.Next(2) == 0
                            ? GameConstants.AnimatorStates.T2BiteShakeWide
                            : GameConstants.AnimatorStates.T2BiteShakeNarrow;
                        duel.PhaseTimer = Mathf.Max(1.10f, balance.DuelDuration * NextRange(rng, 0.30f, 0.40f));
                        grappleOffset = DuelPhase2WaistClearance;
                    }
                    else
                    {
                        bool useStagger = rng.NextDouble() < 0.65;
                        grappleHash = useStagger
                            ? GameConstants.AnimatorStates.T3StaggerBulletHit
                            : GameConstants.AnimatorStates.Damage;
                        duel.PhaseTimer = Mathf.Max(0.85f, balance.DuelDuration * NextRange(rng, 0.28f, 0.38f));
                        grappleOffset = useStagger ? 0.22f : DuelMaxLungeDistance;
                    }

                    SetAmbientAnim(wolf, grappleHash, 0.08f, true, false, true, grappleOffset);

                    Vector3 hitPoint = Vector3.Lerp(selfPosComp.Value, opponentPos, 0.35f) + Vector3.up * 0.68f;
                    Vector3 hitSpray = (-dirToOpponent) + Vector3.up * 0.82f;
                    _vfxService.SpawnBloodFleshBurst(hitPoint, hitSpray, duel.IsWinner ? 0.95f : 1.55f);
                    continue;
                }

                if (duel.Phase == DuelState.PhaseGrapple)
                {
                    duel.Phase = DuelState.PhaseResolve;
                    duel.PhaseTimer = Mathf.Max(0.22f, balance.DuelDuration * NextRange(rng, 0.22f, 0.34f));

                    ref WolfIdentity selfId = ref _aspect.WolfIdentity.Get(wolf);
                    ref WolfVitals selfVitals = ref _aspect.WolfVitals.Get(wolf);
                    ref WolfIdentity oppId = ref _aspect.WolfIdentity.Get(opponent);
                    ref WolfVitals oppVitals = ref _aspect.WolfVitals.Get(opponent);
                    float oppPower = ComputeCombatPower(oppId.Dominance, oppVitals.Satiety, in balance);

                    if (duel.IsWinner)
                    {
                        selfId.Dominance = Mathf.Min(100f, selfId.Dominance + balance.DominancePerDuelWin);
                        selfId.IsAlpha = selfId.Dominance >= balance.AlphaRankThreshold;
                        selfVitals.Health = Mathf.Max(0f, selfVitals.Health - balance.DuelWinnerDamage * oppPower);

                        if (selfVitals.Health <= 0f)
                        {
                            _deathsScratch.Add(new PendingDeath
                            {
                                DeadWolf = wolf,
                                Killer = duel.Opponent,
                                Position = selfPosComp.Value
                            });
                            continue;
                        }

                        // Phase 4: Winner asserts dominance with T3_Alpha_Intimidate (1.433s)
                        duel.PhaseTimer = Mathf.Max(1.433f, duel.PhaseTimer);
                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.T3AlphaIntimidate, 0.11f, true, false, true, DuelPhase2WaistClearance);
                    }
                    else
                    {
                        selfId.Dominance = Mathf.Max(0f, selfId.Dominance - balance.DominancePerDuelLoss);
                        selfId.IsAlpha = selfId.Dominance >= balance.AlphaRankThreshold;
                        selfVitals.Health = Mathf.Max(0f, selfVitals.Health - balance.DuelLoserDamage * oppPower);

                        if (selfVitals.Health <= 0f)
                        {
                            _deathsScratch.Add(new PendingDeath
                            {
                                DeadWolf = wolf,
                                Killer = duel.Opponent,
                                Position = selfPosComp.Value
                            });
                            continue;
                        }

                        // Phase 4: Surviving loser submits with T3_Submissive_Cower (1.30s);
                        // if badly beaten or heavily outranked, continues into T3_Submissive_Cower_Tremble (4.60s) after duel!
                        duel.PhaseTimer = Mathf.Max(1.30f, duel.PhaseTimer);
                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.T3SubmissiveCower, 0.11f, true, false, true, DuelPhase2WaistClearance);
                    }

                    continue;
                }

                // Resolve finished -> return to Idle
                _finishDuelScratch.Add(wolf);
            }

            // Apply fatal duel transitions outside iteration
            for (int i = 0; i < _deathsScratch.Count; i++)
            {
                PendingDeath death = _deathsScratch[i];
                if (_aspect.DuelState.Has(death.DeadWolf)) _aspect.DuelState.Del(death.DeadWolf);
                if (_aspect.EatTargetRef.Has(death.DeadWolf)) _aspect.EatTargetRef.Del(death.DeadWolf);
                if (_aspect.AttackTargetRef.Has(death.DeadWolf)) _aspect.AttackTargetRef.Del(death.DeadWolf);
                if (_aspect.MoveOrderTag.Has(death.DeadWolf)) _aspect.MoveOrderTag.Del(death.DeadWolf);
                if (_aspect.MovingTag.Has(death.DeadWolf)) _aspect.MovingTag.Del(death.DeadWolf);
                if (_aspect.SelectedTag.Has(death.DeadWolf)) _aspect.SelectedTag.Del(death.DeadWolf);

                if (death.Killer.TryUnpack(_world, out ProtoEntity killer) && _aspect.WolfIdentity.Has(killer))
                {
                    ref WolfIdentity killerId = ref _aspect.WolfIdentity.Get(killer);
                    killerId.Dominance = Mathf.Min(100f, killerId.Dominance + balance.DominancePerDuelKillBonus);
                    killerId.IsAlpha = killerId.Dominance >= balance.AlphaRankThreshold;
                }

                _vfxService.SpawnBloodFleshBurst(death.Position + Vector3.up * 0.65f, Vector3.up, 1.85f);
                _vfxService.SpawnDeathBloodPool(death.Position);

                if (_aspect.LocomotionManeuverState.Has(death.DeadWolf))
                {
                    _aspect.LocomotionManeuverState.Get(death.DeadWolf).Mode = LocomotionManeuverState.ModeNone;
                }

                ref DeadWolfState deadState = ref _aspect.DeadWolfState.GetOrAdd(death.DeadWolf);
                deadState.DespawnTimer = Mathf.Max(1.25f, balance.DeathAnimationDuration > 0.2f ? balance.DeathAnimationDuration : 2.0f);
                deadState.IsCorpseFrozen = false;

                // Phase 2: Alternate right-side duel death (T2_Death_Side_B, Waist=0.213m) with classic Dead for corpse variety
                bool useSideB = rng.NextDouble() < 0.65;
                int deathHash = useSideB ? GameConstants.AnimatorStates.T2DeathSideB : GameConstants.AnimatorStates.Dead;
                SetAmbientAnim(death.DeadWolf, deathHash, 0.09f, true, true, true, useSideB ? DuelDeathWaistClearance : 0.0f);
            }

            // Finish surviving duels cleanly
            for (int i = 0; i < _finishDuelScratch.Count; i++)
            {
                ProtoEntity wolf = _finishDuelScratch[i];
                if (_aspect.DeadWolfState.Has(wolf))
                {
                    continue;
                }

                bool startPostDuelTremble = false;
                ProtoPackedEntity duelOpponent = default;
                if (_aspect.DuelState.Has(wolf))
                {
                    DuelState finishedDuel = _aspect.DuelState.Get(wolf);
                    duelOpponent = finishedDuel.Opponent;
                    if (!finishedDuel.IsWinner)
                    {
                        ref WolfVitals loserVitals = ref _aspect.WolfVitals.Get(wolf);
                        bool lowHp = loserVitals.MaxHealth > 1f && (loserVitals.Health / loserVitals.MaxHealth) < 0.48f;
                        bool hugeRankGap = duelOpponent.TryUnpack(_world, out ProtoEntity winnerEnt)
                                           && _aspect.WolfIdentity.Has(winnerEnt)
                                           && (_aspect.WolfIdentity.Get(winnerEnt).Dominance - _aspect.WolfIdentity.Get(wolf).Dominance)
                                              >= (balance.SocialTrembleRankDiff > 5f ? balance.SocialTrembleRankDiff : 40f);
                        startPostDuelTremble = lowHp || hugeRankGap;
                    }
                    _aspect.DuelState.Del(wolf);
                }

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);
                identity.PersonalSpaceScale = 1.0f;
                identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

                if (startPostDuelTremble)
                {
                    // Seamless idle -> idle continuation: beaten wolf trembles (T3_Submissive_Cower_Tremble, 4.60s)
                    // while the winner walks off freely!
                    ref SocialActionState tremble = ref _aspect.SocialActionState.GetOrAdd(wolf);
                    tremble.Kind = SocialActionState.KindCowerTremble;
                    tremble.Partner = duelOpponent;
                    tremble.HasPartner = true;
                    tremble.AnimHash = GameConstants.AnimatorStates.T3SubmissiveCowerTremble;
                    tremble.Elapsed = 0f;
                    tremble.RemainingTimer = 4.60f;
                    SetAmbientAnim(wolf, GameConstants.AnimatorStates.T3SubmissiveCowerTremble, 0.14f, true, false, true, DuelPhase2WaistClearance);
                }
                else
                {
                    SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false, false, balance.MaxAttackLungeDistance);
                }
            }
        }

        private static float ComputeCombatPower(float dominance, float satiety, in WolfBalanceData balance)
        {
            return 1f
                + Mathf.Clamp01(dominance / 100f) * balance.RankDamageBonusMax
                + Mathf.Clamp01(satiety / 100f) * balance.SatietyDamageBonusMax;
        }

        private void RotateHeadingTowards(ProtoEntity wolf, Vector3 dir, float dt)
        {
            if (dir.sqrMagnitude < 0.0004f)
            {
                return;
            }

            ref Heading heading = ref _aspect.Heading.Get(wolf);
            float targetYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            heading.YawDeg = Mathf.MoveTowardsAngle(heading.YawDeg, targetYaw, FacingTurnSpeedDegPerSec * dt);
            float rad = heading.YawDeg * Mathf.Deg2Rad;
            heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private static void ApplyGroundedOffset(ref Position pos, Vector3 offset)
        {
            offset.y = 0f;
            if (offset.sqrMagnitude < 0.000001f)
            {
                return;
            }

            Vector3 next = pos.Value + offset;
            if (!NavMesh.Raycast(pos.Value, next, out _, NavMesh.AllAreas)
                && NavMesh.SamplePosition(next, out NavMeshHit hit, 1.8f, NavMesh.AllAreas))
            {
                pos.Value = hit.position;
            }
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
