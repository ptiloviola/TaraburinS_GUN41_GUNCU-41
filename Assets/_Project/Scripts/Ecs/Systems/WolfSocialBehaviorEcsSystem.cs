using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Phase 4 non-lethal social hierarchy, play-bow &amp; pack chorus howl director (0 GC, O(N) spatial lookup).
    /// All frequencies, durations &amp; trigger thresholds are data-driven from WolfBalanceData (SO + F1 overlay):
    /// - Hierarchy intimidation: T3_Alpha_Intimidate (1.433s) vs T3_Submissive_Cower (1.30s) / T3_Submissive_Cower_Tremble (4.60s)
    /// - Friendly peer invitation: T4_PlayBow (1.40s) between calm, satiated peers
    /// - Staggered pack chorus howl: T4_Howl_Chorus_B (2.467s) catching onto victory/patrol/ambient Alpha howls with 0.35..1.10s cascade delay
    /// Every action is instantly cancellable by any player order or combat threat.
    /// </summary>
    public sealed class WolfSocialBehaviorEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float InitialSocialCheckDelaySeconds = 1.4f;
        private const float MinPairDistanceMeters = 1.25f;
        private const float FacingTurnSpeedDegPerSec = 380f;
        private const float IntimidateDurationSeconds = 1.433f;
        private const float CowerDurationSeconds = 1.300f;
        private const float CowerTrembleDurationSeconds = 4.600f;
        private const float PlayBowDurationSeconds = 1.400f;
        private const float ChorusHowlDurationSeconds = 2.467f;
        private const float ChorusDelayMinSeconds = 0.32f;
        private const float ChorusDelayMaxSeconds = 1.08f;
        private const float SocialWaistClearance = 0.20f;

        private struct CandidateEntry
        {
            public ProtoEntity Entity;
            public Vector3 Position;
            public float Dominance;
            public float Satiety;
            public float DarkStress;
            public bool IsAlpha;
        }

        private struct ChorusStarter
        {
            public ProtoEntity Entity;
            public Vector3 Origin;
        }

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly SpatialHashGrid _spatialGrid = new SpatialHashGrid();

        private readonly List<CandidateEntry> _candidates = new List<CandidateEntry>(256);
        private readonly List<int> _neighborIndices = new List<int>(32);
        private readonly List<ProtoEntity> _finishScratch = new List<ProtoEntity>(64);
        private readonly List<ChorusStarter> _chorusStarters = new List<ChorusStarter>(8);
        private readonly List<ProtoEntity> _chorusTargets = new List<ProtoEntity>(16);

        private ProtoWorld _world;
        private float _socialCheckTimer = InitialSocialCheckDelaySeconds;
        private int _scanCursor;

        public WolfSocialBehaviorEcsSystem(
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
            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            System.Random rng = _worldState.Rng;

            // 1. Tick active social actions & staggered chorus howls (0 iterations when none active!)
            if (_aspect.SocialActionState.Len() > 0)
            {
                TickActiveSocialActions(dt, in balance);
            }

            // 2. Catch any newly started howl (victory / patrol alert / ambient Alpha) and trigger pack chorus wave!
            if (_aspect.HowlState.Len() > 0 && balance.ChorusHowlChance > 0.001f && balance.ChorusHowlMaxResponders > 0)
            {
                TickChorusHowlPropagation(in balance, rng);
            }

            // 3. Periodically evaluate ONE non-lethal social scene (Intimidate/Cower, PlayBow, or ambient Alpha howl)
            _socialCheckTimer -= dt;
            if (_socialCheckTimer > 0f)
            {
                return;
            }

            float interval = balance.SocialCheckInterval > 0.25f ? balance.SocialCheckInterval : 1.6f;
            _socialCheckTimer = interval * (0.75f + (float)rng.NextDouble() * 0.50f);

            TrySparkSocialScene(in balance, rng);
        }

        private void TickActiveSocialActions(float dt, in WolfBalanceData balance)
        {
            _finishScratch.Clear();

            foreach (ProtoEntity wolf in _aspect.ActiveSocialWolves)
            {
                ref SocialActionState social = ref _aspect.SocialActionState.Get(wolf);

                // Cancel immediately if any threat or movement arrived
                if (_aspect.MovingTag.Has(wolf) || _aspect.MoveOrderTag.Has(wolf) || _aspect.DeadWolfState.Has(wolf))
                {
                    _finishScratch.Add(wolf);
                    continue;
                }

                // Face partner smoothly for paired hierarchy / play-bow scenes
                if (social.HasPartner
                    && social.Partner.TryUnpack(_world, out ProtoEntity partner)
                    && _aspect.WolfTag.Has(partner)
                    && !_aspect.DeadWolfState.Has(partner))
                {
                    Vector3 toPartner = _aspect.Position.Get(partner).Value - _aspect.Position.Get(wolf).Value;
                    toPartner.y = 0f;
                    if (toPartner.sqrMagnitude > 0.01f)
                    {
                        RotateHeadingTowards(wolf, toPartner.normalized, dt);
                    }
                }

                social.Elapsed += dt;
                social.RemainingTimer -= dt;

                if (social.Kind == SocialActionState.KindChorusHowlDelay)
                {
                    if (social.RemainingTimer <= 0f)
                    {
                        social.Kind = SocialActionState.KindChorusHowl;
                        social.AnimHash = GameConstants.AnimatorStates.T4HowlChorusB;
                        social.RemainingTimer = ChorusHowlDurationSeconds;
                        social.Elapsed = 0f;
                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.T4HowlChorusB, 0.14f, true, SocialWaistClearance);
                    }

                    continue;
                }

                if (social.RemainingTimer <= 0f)
                {
                    _finishScratch.Add(wolf);
                }
            }

            for (int i = 0; i < _finishScratch.Count; i++)
            {
                ProtoEntity wolf = _finishScratch[i];
                if (_aspect.SocialActionState.Has(wolf))
                {
                    _aspect.SocialActionState.Del(wolf);
                }

                if (!_aspect.DeadWolfState.Has(wolf) && !_aspect.MovingTag.Has(wolf))
                {
                    SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, balance.MaxAttackLungeDistance);
                }
            }
        }

        private void TickChorusHowlPropagation(in WolfBalanceData balance, System.Random rng)
        {
            _chorusStarters.Clear();
            foreach (ProtoEntity howler in _aspect.HowlingWolves)
            {
                ref HowlState howl = ref _aspect.HowlState.Get(howler);
                if (howl.HasTriggeredChorus)
                {
                    continue;
                }

                howl.HasTriggeredChorus = true;
                if (rng.NextDouble() <= Mathf.Clamp01(balance.ChorusHowlChance))
                {
                    _chorusStarters.Add(new ChorusStarter
                    {
                        Entity = howler,
                        Origin = _aspect.Position.Get(howler).Value
                    });
                }
            }

            if (_chorusStarters.Count == 0)
            {
                return;
            }

            float radius = balance.ChorusHowlRadius > 1f ? balance.ChorusHowlRadius : 15.0f;
            float radiusSqr = radius * radius;
            int maxResponders = Mathf.Clamp(balance.ChorusHowlMaxResponders, 1, 12);
            float socialCd = balance.SocialCooldown > 0.5f ? balance.SocialCooldown : 7.0f;

            for (int s = 0; s < _chorusStarters.Count; s++)
            {
                ChorusStarter starter = _chorusStarters[s];
                _chorusTargets.Clear();

                foreach (ProtoEntity candidate in _aspect.SocialCandidateWolves)
                {
                    if (candidate == starter.Entity)
                    {
                        continue;
                    }

                    if (!IsStandingCalmIdle(candidate))
                    {
                        continue;
                    }

                    Vector3 delta = _aspect.Position.Get(candidate).Value - starter.Origin;
                    delta.y = 0f;
                    if (delta.sqrMagnitude > radiusSqr)
                    {
                        continue;
                    }

                    _chorusTargets.Add(candidate);
                    if (_chorusTargets.Count >= maxResponders * 3)
                    {
                        break;
                    }
                }

                int chosenCount = 0;
                for (int i = 0; i < _chorusTargets.Count && chosenCount < maxResponders; i++)
                {
                    // Pick with mild randomness so the same closest 3 wolves aren't always the only singers
                    int swapIdx = i + rng.Next(_chorusTargets.Count - i);
                    ProtoEntity responder = _chorusTargets[swapIdx];
                    _chorusTargets[swapIdx] = _chorusTargets[i];

                    if (_aspect.IdleState.Has(responder)) _aspect.IdleState.Del(responder);

                    ref SocialActionState social = ref _aspect.SocialActionState.GetOrAdd(responder);
                    social.Kind = SocialActionState.KindChorusHowlDelay;
                    social.HasPartner = false;
                    social.Partner = default;
                    social.AnimHash = GameConstants.AnimatorStates.T4HowlChorusB;
                    social.Elapsed = 0f;
                    social.RemainingTimer = ChorusDelayMinSeconds + (float)rng.NextDouble() * (ChorusDelayMaxSeconds - ChorusDelayMinSeconds);

                    ref WolfVitals vitals = ref _aspect.WolfVitals.Get(responder);
                    vitals.SocialCooldown = Mathf.Max(vitals.SocialCooldown, socialCd * 0.85f);
                    chosenCount++;
                }
            }
        }

        private void TrySparkSocialScene(in WolfBalanceData balance, System.Random rng)
        {
            float intimidateChance = Mathf.Clamp01(balance.SocialIntimidateChance);
            float playBowChance = Mathf.Clamp01(balance.SocialPlayBowChance);
            float ambientHowlChance = Mathf.Clamp01(balance.AmbientAlphaHowlChance);
            if (intimidateChance <= 0.001f && playBowChance <= 0.001f && ambientHowlChance <= 0.001f)
            {
                return;
            }

            _candidates.Clear();
            foreach (ProtoEntity entity in _aspect.SocialCandidateWolves)
            {
                ref WolfVitals vitals = ref _aspect.WolfVitals.Get(entity);
                if (vitals.SocialCooldown > 0f || vitals.Health <= 0f)
                {
                    continue;
                }

                if (!IsStandingCalmIdle(entity))
                {
                    continue;
                }

                ref WolfIdentity id = ref _aspect.WolfIdentity.Get(entity);
                _candidates.Add(new CandidateEntry
                {
                    Entity = entity,
                    Position = _aspect.Position.Get(entity).Value,
                    Dominance = id.Dominance,
                    Satiety = vitals.Satiety,
                    DarkStress = vitals.DarkStress,
                    IsAlpha = id.IsAlpha
                });
            }

            int count = _candidates.Count;
            if (count == 0)
            {
                return;
            }

            float socialCd = balance.SocialCooldown > 0.5f ? balance.SocialCooldown : 7.0f;

            // Optional rare ambient solo howl by an idle Alpha (naturally sparks a T4_Howl_Chorus_B wave next tick!)
            if (ambientHowlChance > 0.001f && _aspect.HowlState.Len() == 0 && rng.NextDouble() < ambientHowlChance)
            {
                int startIdx = rng.Next(count);
                for (int k = 0; k < count; k++)
                {
                    CandidateEntry c = _candidates[(startIdx + k) % count];
                    if (!c.IsAlpha)
                    {
                        continue;
                    }

                    if (_aspect.IdleState.Has(c.Entity)) _aspect.IdleState.Del(c.Entity);
                    ref HowlState howl = ref _aspect.HowlState.GetOrAdd(c.Entity);
                    howl.RemainingTimer = Mathf.Max(1.4f, balance.VictoryHowlDuration);
                    howl.HasTriggeredChorus = false;
                    _aspect.WolfVitals.Get(c.Entity).SocialCooldown = socialCd * 1.6f;
                    SetAmbientAnim(c.Entity, GameConstants.AnimatorStates.Howling, 0.14f, true, balance.MaxAttackLungeDistance);
                    return;
                }
            }

            if (count < 2 || (intimidateChance <= 0.001f && playBowChance <= 0.001f))
            {
                return;
            }

            float maxDist = balance.SocialTriggerDistance > 1.3f ? balance.SocialTriggerDistance : 3.8f;
            float maxDistSqr = maxDist * maxDist;
            float minDistSqr = MinPairDistanceMeters * MinPairDistanceMeters;
            float rankDiffThreshold = balance.SocialRankDiffThreshold > 1f ? balance.SocialRankDiffThreshold : 22f;
            float trembleDiffThreshold = balance.SocialTrembleRankDiff > 5f ? balance.SocialTrembleRankDiff : 40f;

            _spatialGrid.SetCellSize(Mathf.Max(2.0f, maxDist));
            _spatialGrid.Clear();
            for (int i = 0; i < count; i++)
            {
                _spatialGrid.Insert(i, _candidates[i].Position);
            }

            int start = _scanCursor % count;
            _scanCursor = (_scanCursor + 1) % count;

            for (int step = 0; step < count; step++)
            {
                int idxA = (start + step) % count;
                CandidateEntry a = _candidates[idxA];

                _neighborIndices.Clear();
                _spatialGrid.QueryNeighbors(a.Position, maxDist, _neighborIndices);

                for (int n = 0; n < _neighborIndices.Count; n++)
                {
                    int idxB = _neighborIndices[n];
                    if (idxB <= idxA)
                    {
                        continue;
                    }

                    CandidateEntry b = _candidates[idxB];
                    Vector3 d = b.Position - a.Position;
                    d.y = 0f;
                    float distSqr = d.sqrMagnitude;
                    if (distSqr > maxDistSqr || distSqr < minDistSqr)
                    {
                        continue;
                    }

                    float rankDiff = Mathf.Abs(a.Dominance - b.Dominance);

                    // Scene A: Hierarchy intimidation (Alpha/senior -> junior wolf cowers or trembles!)
                    if (rankDiff >= rankDiffThreshold && intimidateChance > 0.001f && rng.NextDouble() < intimidateChance)
                    {
                        CandidateEntry dominant = a.Dominance >= b.Dominance ? a : b;
                        CandidateEntry junior = a.Dominance >= b.Dominance ? b : a;
                        bool useTremble = rankDiff >= trembleDiffThreshold || junior.DarkStress > 0.35f;

                        StartPairedSocialScene(
                            dominant.Entity,
                            junior.Entity,
                            SocialActionState.KindIntimidate,
                            GameConstants.AnimatorStates.T3AlphaIntimidate,
                            IntimidateDurationSeconds,
                            useTremble ? SocialActionState.KindCowerTremble : SocialActionState.KindCower,
                            useTremble ? GameConstants.AnimatorStates.T3SubmissiveCowerTremble : GameConstants.AnimatorStates.T3SubmissiveCower,
                            useTremble ? CowerTrembleDurationSeconds : CowerDurationSeconds,
                            socialCd,
                            rng);
                        return;
                    }

                    // Scene B: Friendly PlayBow between calm, satiated peers!
                    if (rankDiff < rankDiffThreshold
                        && a.Satiety >= 45f
                        && b.Satiety >= 45f
                        && playBowChance > 0.001f
                        && rng.NextDouble() < playBowChance)
                    {
                        StartPairedSocialScene(
                            a.Entity,
                            b.Entity,
                            SocialActionState.KindPlayBow,
                            GameConstants.AnimatorStates.T4PlayBow,
                            PlayBowDurationSeconds,
                            SocialActionState.KindPlayBow,
                            GameConstants.AnimatorStates.T4PlayBow,
                            PlayBowDurationSeconds,
                            socialCd,
                            rng);
                        return;
                    }
                }
            }
        }

        private void StartPairedSocialScene(
            ProtoEntity first,
            ProtoEntity second,
            byte firstKind,
            int firstAnimHash,
            float firstDuration,
            byte secondKind,
            int secondAnimHash,
            float secondDuration,
            float baseCooldown,
            System.Random rng)
        {
            if (_aspect.IdleState.Has(first)) _aspect.IdleState.Del(first);
            if (_aspect.IdleState.Has(second)) _aspect.IdleState.Del(second);

            ProtoPackedEntity packedFirst = _world.PackEntity(first);
            ProtoPackedEntity packedSecond = _world.PackEntity(second);

            ref SocialActionState s1 = ref _aspect.SocialActionState.GetOrAdd(first);
            s1.Kind = firstKind;
            s1.Partner = packedSecond;
            s1.HasPartner = true;
            s1.AnimHash = firstAnimHash;
            s1.Elapsed = 0f;
            s1.RemainingTimer = firstDuration;

            ref SocialActionState s2 = ref _aspect.SocialActionState.GetOrAdd(second);
            s2.Kind = secondKind;
            s2.Partner = packedFirst;
            s2.HasPartner = true;
            s2.AnimHash = secondAnimHash;
            s2.Elapsed = 0f;
            s2.RemainingTimer = secondDuration;

            float cd1 = baseCooldown * (0.80f + (float)rng.NextDouble() * 0.45f);
            float cd2 = baseCooldown * (0.80f + (float)rng.NextDouble() * 0.45f);
            _aspect.WolfVitals.Get(first).SocialCooldown = cd1;
            _aspect.WolfVitals.Get(second).SocialCooldown = cd2;

            SetAmbientAnim(first, firstAnimHash, 0.12f, true, SocialWaistClearance);
            SetAmbientAnim(second, secondAnimHash, 0.12f, true, SocialWaistClearance);
        }

        private bool IsStandingCalmIdle(ProtoEntity entity)
        {
            if (_aspect.IdleState.Has(entity))
            {
                byte phase = _aspect.IdleState.Get(entity).AnimPhase;
                if (phase == IdleState.PhaseLieDownStart
                    || phase == IdleState.PhaseLieDownLoop
                    || phase == IdleState.PhaseLieDownEnd
                    || phase == IdleState.PhaseAlertStance
                    || phase == IdleState.PhaseDigSnow
                    || phase == IdleState.PhaseShakeSnow)
                {
                    return false;
                }
            }

            if (_aspect.WolfLookState.Has(entity) && _aspect.WolfLookState.Get(entity).WantsAlertStance)
            {
                return false;
            }

            if (_aspect.AmbientAnimState.Has(entity) && _aspect.AmbientAnimState.Get(entity).IsLyingPose)
            {
                return false;
            }

            return true;
        }

        private void RotateHeadingTowards(ProtoEntity wolf, Vector3 desiredForward, float dt)
        {
            ref Heading heading = ref _aspect.Heading.Get(wolf);
            float targetYaw = Mathf.Atan2(desiredForward.x, desiredForward.z) * Mathf.Rad2Deg;
            heading.YawDeg = Mathf.MoveTowardsAngle(heading.YawDeg, targetYaw, FacingTurnSpeedDegPerSec * dt);
            float rad = heading.YawDeg * Mathf.Deg2Rad;
            heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private void SetAmbientAnim(ProtoEntity entity, int stateHash, float fadeDuration, bool forceRestart, float maxHorizontalOffset)
        {
            ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(entity);
            amb.StateHash = stateHash;
            amb.CrossFadeDuration = fadeDuration;
            amb.StartTimeOffsetSeconds = 0f;
            amb.ForceRestart = forceRestart;
            amb.IsLyingPose = false;
            amb.ClampHorizontalMotion = true;
            amb.MaxHorizontalOffset = maxHorizontalOffset;
            amb.Revision++;
        }
    }
}
