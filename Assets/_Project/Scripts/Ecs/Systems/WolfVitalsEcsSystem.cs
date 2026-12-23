using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Ticks natural pack vitals every frame (0 GC):
    /// - Hunger decay (Satiety decreases over time so wolves get hungry again after resting).
    /// - Dominance decay (accelerates when hungry, paused during active eating/combat).
    /// - Satiated HP regeneration &amp; dynamic Alpha rank threshold update.
    /// </summary>
    public sealed class WolfVitalsEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;

        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;

        public WolfVitalsEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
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
            float hungerDecay = Mathf.Max(0f, balance.HungerDecayPerSecond) * dt;
            float baseDomDecay = Mathf.Max(0f, balance.DominanceDecayPerSecond);
            float hungryThresh = Mathf.Max(1f, balance.HungryDecaySatietyThreshold);
            float hungryMult = Mathf.Max(1f, balance.HungryDominanceDecayMultiplier);
            float regenRate = Mathf.Max(0f, balance.HealthRegenWhenSatiatedPerSec);

            foreach (ProtoEntity wolf in _aspect.WolvesWithVitals)
            {
                ref WolfVitals vitals = ref _aspect.WolfVitals.Get(wolf);
                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(wolf);

                if (vitals.DuelCooldown > 0f)
                {
                    vitals.DuelCooldown = Mathf.Max(0f, vitals.DuelCooldown - dt);
                }

                if (vitals.SocialCooldown > 0f)
                {
                    vitals.SocialCooldown = Mathf.Max(0f, vitals.SocialCooldown - dt);
                }

                bool isBusy = _aspect.EatTargetRef.Has(wolf) || _aspect.AttackTargetRef.Has(wolf) || _aspect.DuelState.Has(wolf);
                if (!isBusy && hungerDecay > 0f)
                {
                    vitals.Satiety = Mathf.Max(0f, vitals.Satiety - hungerDecay);
                }

                if (!isBusy && baseDomDecay > 0f && identity.Dominance > 0f)
                {
                    float decayMult = 1f;
                    if (vitals.Satiety < hungryThresh)
                    {
                        float hungerFactor = 1f - Mathf.Clamp01(vitals.Satiety / hungryThresh);
                        decayMult = Mathf.Lerp(1f, hungryMult, hungerFactor);
                    }

                    identity.Dominance = Mathf.Max(0f, identity.Dominance - baseDomDecay * decayMult * dt);
                }

                identity.IsAlpha = identity.Dominance >= balance.AlphaRankThreshold;

                if (regenRate > 0f && vitals.Health < vitals.MaxHealth && vitals.Satiety >= 55f)
                {
                    vitals.Health = Mathf.Min(vitals.MaxHealth, vitals.Health + regenRate * dt);
                }

                // Decay short hit flash & gradually dry/wash blood off the wolf's winter coat (0 GC)
                if (vitals.HitFlash > 0f)
                {
                    vitals.HitFlash = Mathf.Max(0f, vitals.HitFlash - 4.8f * dt);
                }

                if (vitals.CoatBloodAmount > 0f)
                {
                    vitals.CoatBloodFreshness = Mathf.Max(0f, vitals.CoatBloodFreshness - 0.045f * dt);
                    bool movingInSnow = _aspect.MovingTag.Has(wolf);
                    float washRate = (vitals.CoatBloodFreshness > 0.25f ? 0.008f : 0.016f) * (movingInSnow ? 1.55f : 1.0f);
                    vitals.CoatBloodAmount = Mathf.Max(0f, vitals.CoatBloodAmount - washRate * dt);
                }
            }
        }
    }
}
