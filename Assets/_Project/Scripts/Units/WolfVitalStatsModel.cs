using UnityEngine;

namespace WolfPack.Units
{
    public sealed class WolfVitalStatsModel
    {
        private float _currentHealth = 100f;
        private float _satiety = 40f;
        private float _duelCooldownTimer;
        private float _trappedHowlCooldown;

        public float CurrentHealth => _currentHealth;
        public float Satiety => _satiety;
        public bool IsDead => _currentHealth <= 0f;
        public bool IsDuelCooldownReady => _duelCooldownTimer <= 0f;
        public bool IsTrappedHowlReady => _trappedHowlCooldown <= 0f;

        public static float GetMaxHealth(in WolfBalanceData balance)
        {
            return balance.MaxHealth > 1f ? balance.MaxHealth : 100f;
        }

        public static string GetRankTitle(float dominance, bool isAlpha)
        {
            if (isAlpha || dominance >= 80f) return "Альфа";
            if (dominance >= 45f) return "Бета";
            return "Омега";
        }

        public float ComputeCombatPowerMultiplier(in WolfTraits traits, in WolfBalanceData balance)
        {
            float rankBonus = traits.NormalizedDominance * Mathf.Max(0f, balance.RankDamageBonusMax);
            float satietyBonus = Mathf.Clamp01(_satiety / 100f) * Mathf.Max(0f, balance.SatietyDamageBonusMax);
            return 0.75f + rankBonus + satietyBonus;
        }

        public bool IsDesperatelyHungry(in WolfBalanceData balance)
        {
            return _satiety <= balance.DesperateHungerThreshold;
        }

        public bool IsFullSatiety(in WolfBalanceData balance)
        {
            float threshold = balance.SatietyFullThreshold > 10f ? balance.SatietyFullThreshold : 95f;
            return _satiety >= threshold;
        }

        public static WolfTraits CreateInitialTraits(in WolfBalanceData balance, System.Random rng)
        {
            float alphaThreshold = balance.AlphaRankThreshold > 50f ? balance.AlphaRankThreshold : 80f;
            bool isAlpha = rng.NextDouble() < balance.AlphaChance;
            float dominance = isAlpha
                ? NextRange(rng, alphaThreshold + 2f, 96f)
                : NextRange(rng, 20f, alphaThreshold - 6f);

            float perlinSeed = NextRange(rng, 0f, 500f);
            float spread = balance.IndividualSpeedSpread;
            float speedMultiplier = 1f + NextRange(rng, -spread, spread);
            if (isAlpha)
            {
                speedMultiplier = Mathf.Max(speedMultiplier, 1.03f);
            }

            float normDom = dominance / 100f;
            float reactionDelay = (1f - normDom) * balance.MaxReactionDelay;
            return new WolfTraits(dominance, perlinSeed, speedMultiplier, reactionDelay, isAlpha);
        }

        public static float ComputeEffectiveSpeedMultiplier(in WolfTraits traits, in WolfBalanceData balance)
        {
            float rankSpeedRange = Mathf.Clamp(balance.RankSpeedBonusMax, 0f, 0.8f);
            float rankSpeedFactor = Mathf.Lerp(1f - rankSpeedRange * 0.35f, 1f + rankSpeedRange * 0.65f, traits.NormalizedDominance);
            return traits.BaseSpeedMultiplier * rankSpeedFactor;
        }

        public static float ComputeVisualScale(in WolfTraits traits, in WolfBalanceData balance)
        {
            return traits.IsAlpha ? 1f + balance.AlphaVisualScaleBonus : 1f;
        }

        public void ResetForSpawn(in WolfBalanceData balance, System.Random rng)
        {
            _duelCooldownTimer = NextRange(rng, 4.5f, 9.0f);
            _trappedHowlCooldown = 0f;
            _currentHealth = GetMaxHealth(in balance);
            _satiety = NextRange(rng, 45f, 80f);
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
            _currentHealth = Mathf.Min(_currentHealth, GetMaxHealth(in balance));
        }

        public void AddSatiety(float rawAmount, float normalizedDominance)
        {
            if (rawAmount <= 0f)
            {
                return;
            }

            // Slightly slower fill for higher ranks, while still letting all wolves fill up and yield their spot
            float rankFillScale = Mathf.Lerp(1.15f, 0.80f, normalizedDominance);
            _satiety = Mathf.Clamp(_satiety + rawAmount * rankFillScale, 0f, 100f);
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

            float maxHealth = GetMaxHealth(in balance);
            if (_satiety >= 65f && _currentHealth < maxHealth && balance.HealthRegenWhenSatiatedPerSec > 0f)
            {
                _currentHealth = Mathf.Min(maxHealth, _currentHealth + balance.HealthRegenWhenSatiatedPerSec * deltaTime);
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
