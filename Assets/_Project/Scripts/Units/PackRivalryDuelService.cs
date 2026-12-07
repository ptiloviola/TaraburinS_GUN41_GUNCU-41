using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Balance;

namespace WolfPack.Units
{
    public sealed class PackRivalryDuelService
    {
        private const int DuelRngSeed = 4201;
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

        private readonly RuntimeBalanceService _balanceService;
        private readonly System.Random _rng = new System.Random(DuelRngSeed);
        private float _duelCheckTimer = InitialDuelCheckDelaySeconds;
        private int _duelScanCursor;

        public PackRivalryDuelService(RuntimeBalanceService balanceService)
        {
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void Tick(IReadOnlyList<WolfUnitFacade> activeWolves, float deltaTime)
        {
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            if (balance.DuelChancePerCheck <= MinDuelChanceThreshold)
            {
                return;
            }

            float baseInterval = balance.DuelCheckInterval > MinDuelIntervalSeconds
                ? balance.DuelCheckInterval
                : DefaultDuelIntervalSeconds;

            _duelCheckTimer -= deltaTime;
            if (_duelCheckTimer > 0f)
            {
                return;
            }

            // Evaluate at most ONE eligible rival pair per interval so DuelChancePerCheck scales predictably
            float jitter = CheckIntervalJitterMin + (float)_rng.NextDouble() * CheckIntervalJitterRange;
            _duelCheckTimer = baseInterval * jitter;

            int count = activeWolves.Count;
            if (count < 2)
            {
                return;
            }

            float maxDiff = Mathf.Max(1f, balance.RivalryMaxRankDiff);
            float triggerDistSqr = balance.DuelTriggerDistance * balance.DuelTriggerDistance;
            int startIdx = _duelScanCursor % count;
            _duelScanCursor = (startIdx + 1) % count;

            for (int stepA = 0; stepA < count; stepA++)
            {
                int i = (startIdx + stepA) % count;
                WolfUnitFacade wolfA = activeWolves[i];
                if (wolfA == null || !wolfA.CanParticipateInDuel)
                {
                    continue;
                }

                for (int stepB = stepA + 1; stepB < count; stepB++)
                {
                    int j = (startIdx + stepB) % count;
                    WolfUnitFacade wolfB = activeWolves[j];
                    if (wolfB == null || !wolfB.CanParticipateInDuel)
                    {
                        continue;
                    }

                    bool eitherStarving = wolfA.IsDesperatelyHungry || wolfB.IsDesperatelyHungry;
                    float effectiveMaxDiff = eitherStarving ? maxDiff * StarvingRankDiffMultiplier : maxDiff;
                    float rankDiff = Mathf.Abs(wolfA.Dominance - wolfB.Dominance);
                    if (rankDiff > effectiveMaxDiff)
                    {
                        continue;
                    }

                    Vector3 delta = wolfA.Position - wolfB.Position;
                    delta.y = 0f;
                    if (delta.sqrMagnitude > triggerDistSqr)
                    {
                        continue;
                    }

                    _duelScanCursor = (j + 1) % count;
                    TrySparkDuel(wolfA, wolfB, rankDiff, effectiveMaxDiff, baseInterval, in balance);
                    return;
                }
            }
        }

        private void TrySparkDuel(
            WolfUnitFacade wolfA,
            WolfUnitFacade wolfB,
            float rankDiff,
            float effectiveMaxDiff,
            float baseInterval,
            in WolfBalanceData balance)
        {
            float closeness = 1f - (rankDiff / effectiveMaxDiff);
            float avgHunger = 1f - Mathf.Clamp01((wolfA.Satiety + wolfB.Satiety) * SatietyPairAverageScale);
            float hungerBoost = Mathf.Lerp(1f, Mathf.Max(1f, balance.HungerAggressionMultiplier), avgHunger);
            float chance = balance.DuelChancePerCheck * (BaseClosenessWeight + RankClosenessWeight * closeness) * hungerBoost;

            if (_rng.NextDouble() >= chance)
            {
                return;
            }

            float powerA = wolfA.CombatPowerMultiplier;
            float powerB = wolfB.CombatPowerMultiplier;
            float powerShareA = powerA / Mathf.Max(0.01f, powerA + powerB);
            float winChanceA = Mathf.Lerp(NeutralWinChance, powerShareA, Mathf.Clamp01(balance.DuelPowerInfluence));
            bool aWins = _rng.NextDouble() < winChanceA;
            wolfA.StartDuel(wolfB, aWins);
            wolfB.StartDuel(wolfA, !aWins);

            _duelCheckTimer = baseInterval * (PostDuelCooldownMinMultiplier + (float)_rng.NextDouble() * PostDuelCooldownJitterMultiplier);
        }
    }
}
