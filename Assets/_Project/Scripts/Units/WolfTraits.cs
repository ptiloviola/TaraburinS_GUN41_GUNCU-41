using UnityEngine;

namespace WolfPack.Units
{
    public readonly struct WolfTraits
    {
        public float Dominance { get; }
        public float NormalizedDominance { get; }
        public float PerlinSeed { get; }
        public float BaseSpeedMultiplier { get; }
        public float ReactionDelay { get; }
        public bool IsAlpha { get; }

        public WolfTraits(
            float dominance,
            float perlinSeed,
            float baseSpeedMultiplier,
            float reactionDelay,
            bool isAlpha)
        {
            Dominance = Mathf.Clamp(dominance, 10f, 100f);
            NormalizedDominance = Dominance / 100f;
            PerlinSeed = perlinSeed;
            BaseSpeedMultiplier = baseSpeedMultiplier;
            ReactionDelay = reactionDelay;
            IsAlpha = isAlpha;
        }

        public WolfTraits WithDominance(float newDominance, float maxReactionDelay, float alphaThreshold)
        {
            float clamped = Mathf.Clamp(newDominance, 10f, 100f);
            float norm = clamped / 100f;
            float newDelay = (1f - norm) * maxReactionDelay;
            bool alpha = clamped >= alphaThreshold;
            return new WolfTraits(clamped, PerlinSeed, BaseSpeedMultiplier, newDelay, alpha);
        }
    }
}
