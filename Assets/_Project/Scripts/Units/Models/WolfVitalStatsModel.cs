using UnityEngine;

namespace WolfPack.Units
{
    public sealed class WolfVitalStatsModel
    {
        private const float MaxSatiety = 100f;
        private const float MaxDominance = 100f;
        private const float BaseCombatPowerMultiplier = 0.75f;
        private const float BetaRankThreshold = 45f;
        private const float MinNormalSpawnDominance = 20f;
        private const float AlphaSpawnMarginAboveThreshold = 2f;
        private const float NormalSpawnMarginBelowThreshold = 6f;
        private const float MaxAlphaSpawnDominance = 96f;
        private const float MaxPerlinSeed = 500f;
        private const float MinAlphaSpeedMultiplier = 1.03f;
        private const float MaxRankSpeedBonusClamp = 0.80f;
        private const float RankSpeedPenaltyWeight = 0.35f;
        private const float RankSpeedBonusWeight = 0.65f;
        private const float InitialDuelCooldownMinSeconds = 4.5f;
        private const float InitialDuelCooldownMaxSeconds = 9.0f;
        private const float InitialSatietyMin = 45f;
        private const float InitialSatietyMax = 80f;
        private const float LowRankSatietyFillScale = 1.15f;
        private const float HighRankSatietyFillScale = 0.80f;
        private const float HealthRegenMinSatiety = 65f;

        private float _currentHealth;
        private float _satiety;
        private float _duelCooldownTimer;
        private float _trappedHowlCooldown;

        public float CurrentHealth => _currentHealth;
        public float Satiety => _satiety;
        public bool IsDead => _currentHealth <= 0f;
        public bool IsDuelCooldownReady => _duelCooldownTimer <= 0f;
        public bool IsTrappedHowlReady => _trappedHowlCooldown <= 0f;

        public static WolfRankTier GetRankTier(float dominance, bool isAlpha, float alphaRankThreshold)
        {
            if (isAlpha || dominance >= alphaRankThreshold) return WolfRankTier.Alpha;
            if (dominance >= BetaRankThreshold) return WolfRankTier.Beta;
            return WolfRankTier.Omega;
        }

        public float ComputeCombatPowerMultiplier(in WolfTraits traits, in WolfBalanceData balance)
        {
            float rankBonus = traits.NormalizedDominance * Mathf.Max(0f, balance.RankDamageBonusMax);
            float satietyBonus = Mathf.Clamp01(_satiety / MaxSatiety) * Mathf.Max(0f, balance.SatietyDamageBonusMax);
            return BaseCombatPowerMultiplier + rankBonus + satietyBonus;
        }

        public bool IsDesperatelyHungry(in WolfBalanceData balance)
        {
            return _satiety <= balance.DesperateHungerThreshold;
        }

        public bool IsFullSatiety(in WolfBalanceData balance)
        {
            return _satiety >= balance.SatietyFullThreshold;
        }

        public static WolfTraits CreateInitialTraits(in WolfBalanceData balance, System.Random rng)
        {
            float alphaThreshold = balance.AlphaRankThreshold;
            bool isAlpha = rng.NextDouble() < balance.AlphaChance;
            float dominance = isAlpha
                ? NextRange(rng, alphaThreshold + AlphaSpawnMarginAboveThreshold, MaxAlphaSpawnDominance)
                : NextRange(rng, MinNormalSpawnDominance, Mathf.Max(MinNormalSpawnDominance + 1f, alphaThreshold - NormalSpawnMarginBelowThreshold));

            float perlinSeed = NextRange(rng, 0f, MaxPerlinSeed);
            float spread = balance.IndividualSpeedSpread;
            float speedMultiplier = 1f + NextRange(rng, -spread, spread);
            if (isAlpha)
            {
                speedMultiplier = Mathf.Max(speedMultiplier, MinAlphaSpeedMultiplier);
            }

            float normDom = dominance / MaxDominance;
            float reactionDelay = (1f - normDom) * balance.MaxReactionDelay;
            return new WolfTraits(dominance, perlinSeed, speedMultiplier, reactionDelay, isAlpha);
        }

        public static float ComputeEffectiveSpeedMultiplier(in WolfTraits traits, in WolfBalanceData balance)
        {
            float rankSpeedRange = Mathf.Clamp(balance.RankSpeedBonusMax, 0f, MaxRankSpeedBonusClamp);
            float rankSpeedFactor = Mathf.Lerp(
                1f - rankSpeedRange * RankSpeedPenaltyWeight,
                1f + rankSpeedRange * RankSpeedBonusWeight,
                traits.NormalizedDominance);
            return traits.BaseSpeedMultiplier * rankSpeedFactor;
        }

        public static float ComputeVisualScale(in WolfTraits traits, in WolfBalanceData balance)
        {
            return traits.IsAlpha ? 1f + balance.AlphaVisualScaleBonus : 1f;
        }

        public void ResetForSpawn(in WolfBalanceData balance, System.Random rng)
        {
            _duelCooldownTimer = NextRange(rng, InitialDuelCooldownMinSeconds, InitialDuelCooldownMaxSeconds);
            _trappedHowlCooldown = 0f;
            _currentHealth = balance.MaxHealth;
            _satiety = NextRange(rng, InitialSatietyMin, InitialSatietyMax);
        }

        public void SetDuelCooldown(float durationSeconds)
        {
            _duelCooldownTimer = Mathf.Max(0f, durationSeconds);
        }

        public void SetTrappedHowlCooldown(float durationSeconds)
        {
            _trappedHowlCooldown = Mathf.Max(0f, durationSeconds);
        }

        public void ClearTrappedHowlCooldown()
        {
            _trappedHowlCooldown = 0f;
        }

        public void ClampHealthToMax(in WolfBalanceData balance)
        {
            _currentHealth = Mathf.Min(_currentHealth, balance.MaxHealth);
        }

        public void AddSatiety(float rawAmount, float normalizedDominance)
        {
            if (rawAmount <= 0f)
            {
                return;
            }

            float rankFillScale = Mathf.Lerp(LowRankSatietyFillScale, HighRankSatietyFillScale, normalizedDominance);
            _satiety = Mathf.Clamp(_satiety + rawAmount * rankFillScale, 0f, MaxSatiety);
        }

        public bool ApplyDamage(float amount, out bool justDied)
        {
            justDied = false;
            if (IsDead || amount <= 0f)
            {
                return false;
            }

            _currentHealth = Mathf.Max(0f, _currentHealth - amount);
            justDied = _currentHealth <= 0f;
            return true;
        }

        public void TickCooldowns(float deltaTime)
        {
            if (_duelCooldownTimer > 0f)
            {
                _duelCooldownTimer -= deltaTime;
            }

            if (_trappedHowlCooldown > 0f)
            {
                _trappedHowlCooldown -= deltaTime;
            }
        }

        public void TickVitals(
            float deltaTime,
            in WolfBalanceData balance,
            bool isCurrentlyEating,
            bool isActivelyAttacking,
            out bool healthChanged,
            out float dominanceDecayDelta)
        {
            healthChanged = false;
            dominanceDecayDelta = 0f;

            if (IsDead)
            {
                return;
            }

            if (!isCurrentlyEating)
            {
                _satiety = Mathf.Max(0f, _satiety - balance.HungerDecayPerSecond * deltaTime);
            }

            if (_satiety >= HealthRegenMinSatiety
                && _currentHealth < balance.MaxHealth
                && balance.HealthRegenWhenSatiatedPerSec > 0f)
            {
                _currentHealth = Mathf.Min(balance.MaxHealth, _currentHealth + balance.HealthRegenWhenSatiatedPerSec * deltaTime);
                healthChanged = true;
            }

            if (!isCurrentlyEating && !isActivelyAttacking && balance.DominanceDecayPerSecond > 0f)
            {
                float hungerMultiplier = 1f;
                float hungryThreshold = Mathf.Max(1f, balance.HungryDecaySatietyThreshold);
                if (_satiety < hungryThreshold)
                {
                    float hungerSeverity = 1f - (_satiety / hungryThreshold);
                    hungerMultiplier = Mathf.Lerp(1f, Mathf.Max(1f, balance.HungryDominanceDecayMultiplier), hungerSeverity);
                }

                dominanceDecayDelta = -balance.DominanceDecayPerSecond * hungerMultiplier * deltaTime;
            }
        }

        private static float NextRange(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * (max - min);
        }
    }
}
