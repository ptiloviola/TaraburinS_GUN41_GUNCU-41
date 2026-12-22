using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Computes organic pack order-reaction wave delays (Phase 1.5, 0 GC):
    /// - Solo wolf (count &lt;= 1): instant 0.00 s response for crisp micro-control.
    /// - Group order: Alphas and wolves closest to the order point react first (0.00..0.05 s),
    ///   while the rest of the pack catches the wave smoothly up to MaxReactionDelay (~0.25 s).
    /// </summary>
    internal static class OrderReactionWaveHelper
    {
        public static void ComputeDistanceRange(
            WolfPackAspect aspect,
            List<ProtoEntity> entities,
            Vector3 referencePoint,
            out float minDist,
            out float maxDist)
        {
            minDist = float.MaxValue;
            maxDist = 0f;

            int count = entities.Count;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = aspect.Position.Get(entities[i]).Value;
                float dx = p.x - referencePoint.x;
                float dz = p.z - referencePoint.z;
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                if (dist < minDist) minDist = dist;
                if (dist > maxDist) maxDist = dist;
            }

            if (minDist > maxDist)
            {
                minDist = 0f;
                maxDist = 0f;
            }
        }

        public static float ComputeDelay(
            in WolfIdentity identity,
            Vector3 wolfPos,
            Vector3 referencePoint,
            float minDist,
            float maxDist,
            int groupSize,
            in WolfBalanceData balance,
            System.Random rng,
            float durationScale = 1f)
        {
            if (groupSize <= 1 || durationScale <= 0.001f)
            {
                return 0f;
            }

            float maxDelay = Mathf.Clamp(balance.MaxReactionDelay, 0f, 0.60f) * durationScale;
            if (maxDelay <= 0.001f)
            {
                return 0f;
            }

            float alphaCap = Mathf.Clamp(balance.AlphaReactionDelayMax, 0f, maxDelay);
            float spatialWeight = Mathf.Clamp01(balance.ReactionWaveSpatialWeight);
            float rankPriority = Mathf.Clamp01(balance.ReactionRankPriority);

            float dx = wolfPos.x - referencePoint.x;
            float dz = wolfPos.z - referencePoint.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            float distSpan = maxDist - minDist;
            float spatialT = distSpan > 0.25f ? Mathf.Clamp01((dist - minDist) / distSpan) : 0f;

            float jitter01 = rng != null ? (float)rng.NextDouble() : 0.5f;
            float waveT = Mathf.Lerp(jitter01, spatialT, spatialWeight);
            // Small organic noise even at spatialWeight = 1 so side-by-side wolves never snap on the exact same tick
            waveT = Mathf.Clamp01(waveT + (jitter01 - 0.5f) * 0.14f);

            float dominanceNorm = Mathf.Clamp01(identity.Dominance / 100f);
            float rankFactor = 1f - dominanceNorm * rankPriority * 0.65f;
            float delay = maxDelay * waveT * rankFactor;

            if (identity.IsAlpha)
            {
                delay = Mathf.Min(delay, alphaCap * (0.25f + 0.75f * jitter01));
            }

            return Mathf.Clamp(delay, 0f, maxDelay);
        }
    }
}
