using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Infrastructure.Telemetry;
using Zenject;

namespace WolfPack.Units.Vfx
{
    public sealed class PackVfxService : IInitializable, ITickable
    {
        private const int PrewarmBurstCount = 48;
        private const int TickingBurstsInitialCapacity = 64;

        private const float MinBurstMultiplier = 0.2f;
        private const float MaxBurstMultiplier = 3.0f;
        private const float MinSprayForceMultiplier = 0.3f;
        private const float MaxSprayForceMultiplier = 3.0f;
        private const float MinSpraySpreadAngle = 15f;
        private const float MaxSpraySpreadAngle = 90f;
        private const float MinChunkSizeMultiplier = 0.4f;
        private const float MaxChunkSizeMultiplier = 3.0f;
        private const float MinChunkLifetimeSeconds = 1.5f;
        private const float MaxChunkLifetimeSeconds = 30f;
        private const float MinStainDensity = 0.2f;
        private const float MaxStainDensity = 3.0f;
        private const float MinStainScatterRadius = 0.3f;
        private const float MaxStainScatterRadius = 4.0f;
        private const float MinStainLifetimeSeconds = 10f;
        private const float MaxStainLifetimeSeconds = 600f;
        private const float MinSmearStrength = 0.01f;
        private const float MaxSmearStrength = 2.0f;
        private const float DefaultObstacleSmearScale = 1.85f;
        private const float MinObstacleSmearScale = 0.5f;
        private const float MaxObstacleSmearScale = 4.0f;
        private const float DirectionEpsilonSqr = 0.001f;

        private static readonly Color BloodVivid = new Color(0.84f, 0.06f, 0.06f, 1f);
        private static readonly Color BloodDeepCrimson = new Color(0.42f, 0.015f, 0.025f, 1f);
        private static readonly Color FleshDark = new Color(0.28f, 0.015f, 0.022f, 1f);

        private readonly ComponentPool<ChunkBurstVfxView> _burstPool;
        private readonly GroundDecalService _groundDecalService;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PerformanceTelemetryService _telemetryService;
        private readonly Action<ChunkBurstVfxView> _returnBurstHandler;
        private readonly List<ChunkBurstVfxView> _tickingBursts = new List<ChunkBurstVfxView>(TickingBurstsInitialCapacity);
        private readonly System.Random _rng = new System.Random(1337);

        public PackVfxService(
            ComponentPool<ChunkBurstVfxView> burstPool,
            GroundDecalService groundDecalService,
            RuntimeBalanceService balanceService,
            PerformanceTelemetryService telemetryService)
        {
            _burstPool = burstPool ?? throw new ArgumentNullException(nameof(burstPool));
            _groundDecalService = groundDecalService ?? throw new ArgumentNullException(nameof(groundDecalService));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _returnBurstHandler = ReturnBurstToPool;
        }

        public void Initialize()
        {
            _burstPool.Prewarm(PrewarmBurstCount);
            _groundDecalService.Prewarm();
        }

        public void Tick()
        {
            float dt = Time.deltaTime;
            long tVfx = PerformanceTelemetryService.BeginSample();

            _groundDecalService.Tick(dt);

            for (int i = _tickingBursts.Count - 1; i >= 0; i--)
            {
                ChunkBurstVfxView burst = _tickingBursts[i];
                if (burst == null || !burst.TickBurst(dt))
                {
                    int last = _tickingBursts.Count - 1;
                    _tickingBursts[i] = _tickingBursts[last];
                    _tickingBursts.RemoveAt(last);
                }
            }

            _telemetryService.RecordVfxDecalsMs(PerformanceTelemetryService.EndSampleMs(tVfx));
            _telemetryService.RecordDecalCount(_groundDecalService.ActiveDecalCount);
        }

        public void SpawnBloodFleshBurst(Vector3 worldPosition, Vector3 sprayDirection, float intensity = 1f)
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            float clamped = Mathf.Clamp(intensity, 0.45f, 2.5f);
            float burstMult = Mathf.Clamp(vfxCfg.BurstIntensityMultiplier, MinBurstMultiplier, MaxBurstMultiplier);
            float forceMult = Mathf.Clamp(vfxCfg.SprayForceMultiplier, MinSprayForceMultiplier, MaxSprayForceMultiplier);
            float spreadAngle = Mathf.Clamp(vfxCfg.SpraySpreadAngle, MinSpraySpreadAngle, MaxSpraySpreadAngle);
            float chunkSize = Mathf.Clamp(vfxCfg.ChunkSizeMultiplier, MinChunkSizeMultiplier, MaxChunkSizeMultiplier);
            float chunkLife = Mathf.Clamp(vfxCfg.ChunkGroundLifetimeSeconds, MinChunkLifetimeSeconds, MaxChunkLifetimeSeconds);

            int chunks = Mathf.Clamp(Mathf.RoundToInt(14f * clamped * burstMult), 3, 72);
            int droplets = Mathf.Clamp(Mathf.RoundToInt(18f * clamped * burstMult), 4, 88);

            Color primaryBlood = Color.Lerp(BloodVivid, BloodDeepCrimson, Mathf.Clamp01(vfxCfg.BloodColorDepth * 0.55f));
            Color darkFlesh = Color.Lerp(BloodDeepCrimson, FleshDark, Mathf.Clamp01(vfxCfg.BloodColorDepth));
            primaryBlood.a = 1f;
            darkFlesh.a = 1f;

            SpawnBurst(
                worldPosition,
                primaryBlood,
                darkFlesh,
                sprayDirection,
                chunks,
                droplets,
                forceMult * (0.90f + 0.18f * clamped),
                spreadAngle,
                chunkSize,
                chunkLife);

            float baseStainCount = clamped >= 1.5f ? 3f : (clamped >= 1.0f ? 2f : 1.25f);
            int stainCount = Mathf.Clamp(
                Mathf.RoundToInt(baseStainCount * Mathf.Clamp(vfxCfg.StainDensityMultiplier, MinStainDensity, MaxStainDensity)),
                1,
                6);
            float scatterRadius = Mathf.Clamp(vfxCfg.StainScatterRadius, MinStainScatterRadius, MaxStainScatterRadius);
            float puddleBaseScale = Mathf.Clamp(vfxCfg.BloodPuddleScale, 0.5f, 5.0f);
            float lifetime = GetStainLifetime(in vfxCfg);

            Vector3 flatSpray = NormalizeHorizontalOrZero(sprayDirection);
            for (int i = 0; i < stainCount; i++)
            {
                Vector3 scatter = flatSpray * NextRange(0.25f, scatterRadius * 0.85f) + RandomHorizontalOffset(scatterRadius * 0.72f);
                Color stainShade = BuildBloodDecalColor(in vfxCfg, isDeathPool: false);
                float targetScale = puddleBaseScale * NextRange(0.68f, 1.28f) * Mathf.Lerp(0.82f, 1.25f, clamped * 0.5f);
                _groundDecalService.SpawnDecal(
                    worldPosition + scatter,
                    stainShade,
                    startScale: targetScale * 0.32f,
                    targetScale: targetScale,
                    growDuration: NextRange(0.85f, 1.95f),
                    lifetimeSeconds: lifetime,
                    allowCorpseSpot: false);
            }
        }

        public void SpawnDeathBloodPool(Vector3 corpseWorldPosition)
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            float poolLifetime = GetStainLifetime(in vfxCfg) * 2.2f;
            float poolScale = Mathf.Clamp(vfxCfg.DeathPoolScale, 1.0f, 8.0f);
            float spreadDuration = Mathf.Clamp(vfxCfg.DeathPoolSpreadSeconds, 1.0f, 15.0f);

            Color coreColor = BuildBloodDecalColor(in vfxCfg, isDeathPool: true);
            _groundDecalService.SpawnDecal(
                corpseWorldPosition + RandomHorizontalOffset(0.14f),
                coreColor,
                startScale: 0.38f,
                targetScale: poolScale * NextRange(0.95f, 1.15f),
                growDuration: spreadDuration * NextRange(0.90f, 1.10f),
                lifetimeSeconds: poolLifetime,
                allowCorpseSpot: true,
                isProtectedDeathPool: true,
                startDelay: 0.60f);

            Color secondLayerColor = Color.Lerp(coreColor, BloodDeepCrimson, 0.32f);
            secondLayerColor.a = Mathf.Clamp(vfxCfg.StainOpacity * 0.94f, 0.25f, 1f);
            _groundDecalService.SpawnDecal(
                corpseWorldPosition + RandomHorizontalOffset(poolScale * 0.14f),
                secondLayerColor,
                startScale: 0.30f,
                targetScale: poolScale * NextRange(0.76f, 0.96f),
                growDuration: spreadDuration * NextRange(1.15f, 1.40f),
                lifetimeSeconds: poolLifetime,
                allowCorpseSpot: true,
                isProtectedDeathPool: true,
                startDelay: 1.15f);

            Color thirdLayerColor = Color.Lerp(coreColor, FleshDark, 0.35f);
            thirdLayerColor.a = Mathf.Clamp(vfxCfg.StainOpacity * 0.88f, 0.25f, 1f);
            _groundDecalService.SpawnDecal(
                corpseWorldPosition + RandomHorizontalOffset(poolScale * 0.22f),
                thirdLayerColor,
                startScale: 0.26f,
                targetScale: poolScale * NextRange(0.58f, 0.78f),
                growDuration: spreadDuration * NextRange(1.25f, 1.55f),
                lifetimeSeconds: poolLifetime,
                allowCorpseSpot: true,
                isProtectedDeathPool: true,
                startDelay: 1.75f);
        }

        public void SpawnFoodFlakesBurst(Vector3 worldPosition, Vector3 sprayDirection, Color foodMaterialColor, float intensity = 1f)
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            float clamped = Mathf.Clamp(intensity, 0.4f, 2.0f);
            float burstMult = Mathf.Clamp(vfxCfg.BurstIntensityMultiplier, MinBurstMultiplier, MaxBurstMultiplier);
            float forceMult = Mathf.Clamp(vfxCfg.SprayForceMultiplier, MinSprayForceMultiplier, MaxSprayForceMultiplier);
            float spreadAngle = Mathf.Clamp(vfxCfg.SpraySpreadAngle, MinSpraySpreadAngle, MaxSpraySpreadAngle);
            float chunkSize = Mathf.Clamp(vfxCfg.ChunkSizeMultiplier, MinChunkSizeMultiplier, MaxChunkSizeMultiplier);
            float chunkLife = Mathf.Clamp(vfxCfg.ChunkGroundLifetimeSeconds, MinChunkLifetimeSeconds, MaxChunkLifetimeSeconds);

            int chunks = Mathf.Clamp(Mathf.RoundToInt(10f * clamped * burstMult), 2, 54);
            int crumbs = Mathf.Clamp(Mathf.RoundToInt(12f * clamped * burstMult), 3, 64);

            Color lightShade = Color.Lerp(foodMaterialColor, Color.white, 0.14f);
            Color darkShade = Color.Lerp(foodMaterialColor, Color.black, 0.30f);
            lightShade.a = 1f;
            darkShade.a = 1f;

            SpawnBurst(
                worldPosition,
                lightShade,
                darkShade,
                sprayDirection,
                chunks,
                crumbs,
                forceMult * 0.90f,
                spreadAngle,
                chunkSize,
                chunkLife);

            float density = Mathf.Clamp(vfxCfg.StainDensityMultiplier, MinStainDensity, MaxStainDensity);
            if (_rng.NextDouble() < Mathf.Clamp01(0.65f * density) || clamped >= 1.2f)
            {
                int count = Mathf.Clamp(Mathf.RoundToInt((clamped >= 1.3f ? 2f : 1f) * density), 1, 4);
                float foodScale = Mathf.Clamp(vfxCfg.FoodStainScale, 0.4f, 4.0f);
                float scatterRadius = Mathf.Clamp(vfxCfg.StainScatterRadius, MinStainScatterRadius, MaxStainScatterRadius);
                float lifetime = GetStainLifetime(in vfxCfg);

                for (int i = 0; i < count; i++)
                {
                    Color stain = Color.Lerp(foodMaterialColor, Color.black, NextRange(0.10f, 0.32f));
                    stain.a = Mathf.Clamp(vfxCfg.StainOpacity * NextRange(0.82f, 0.98f), 0.2f, 1f);
                    float targetScale = foodScale * NextRange(0.65f, 1.25f);
                    _groundDecalService.SpawnDecal(
                        worldPosition + RandomHorizontalOffset(scatterRadius * 0.75f),
                        stain,
                        startScale: targetScale * 0.35f,
                        targetScale: targetScale,
                        growDuration: NextRange(0.65f, 1.45f),
                        lifetimeSeconds: lifetime,
                        allowCorpseSpot: false);
                }
            }
        }

        /// <summary>
        /// Light airborne snow dust puff for T4_Dig_Snow: zero ground decals, zero large cubes,
        /// only a handful of tiny crisp white flakes that vanish quickly in mid-air.
        /// </summary>
        public void SpawnSnowDustPuff(Vector3 worldPosition, Vector3 sprayDirection, float intensity = 1f)
        {
            float clamped = Mathf.Clamp(intensity, 0.2f, 1.5f);
            int tinyFlakes = Mathf.Clamp(Mathf.RoundToInt(4f * clamped), 2, 7);
            Color pureSnow = new Color(0.96f, 0.98f, 1.0f, 1f);
            Color softIce = new Color(0.84f, 0.91f, 0.99f, 1f);

            SpawnBurst(
                worldPosition,
                pureSnow,
                softIce,
                sprayDirection,
                chunks: 0,
                droplets: tinyFlakes,
                forceMultiplier: 0.42f * clamped,
                spreadAngle: 24f,
                chunkSize: 0.26f,
                chunkLifetime: 0.42f);
        }

        public bool TryPickUpSmearPaint(
            Transform boxTransform,
            Vector3 boxHalfExtents,
            out Color pickedColor)
        {
            return _groundDecalService.TryPickUpSmearPaintWithPosition(boxTransform, boxHalfExtents, out pickedColor, out _);
        }

        public bool HasAnySmearSourceInRange(Vector3 center, float radius)
        {
            return _groundDecalService.HasAnySmearSourceInRange(center, radius);
        }

        public bool TryPickUpSmearPaintAtPoint(
            Vector3 worldPoint,
            float pickupRadius,
            out Color pickedColor)
        {
            return _groundDecalService.TryPickUpSmearPaintAtPoint(worldPoint, pickupRadius, out pickedColor);
        }

        public bool TryPickUpSmearPaintWithPosition(
            Transform boxTransform,
            Vector3 boxHalfExtents,
            out Color pickedColor,
            out Vector3 pickedWorldPos)
        {
            return _groundDecalService.TryPickUpSmearPaintWithPosition(boxTransform, boxHalfExtents, out pickedColor, out pickedWorldPos);
        }

        public Color GetCurrentBloodColor()
        {
            return BuildBloodDecalColor(in _balanceService.Vfx, isDeathPool: true);
        }

        public void SpawnSmearTrailDecal(Vector3 worldPos, Vector3 travelDirection, Color paintColor, float charge01)
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            float strength = Mathf.Clamp(vfxCfg.ObstacleSmearStrength, 0f, MaxSmearStrength);
            if (strength <= MinSmearStrength || charge01 <= 0.03f)
            {
                return;
            }

            Vector3 flatDir = NormalizeHorizontalOrForward(travelDirection);
            float baseScale = ResolveObstacleSmearScale(in vfxCfg);
            float scale = baseScale * Mathf.Lerp(0.60f, 1.08f, charge01) * NextRange(0.90f, 1.12f);

            Color smearColor = paintColor;
            float targetAlpha = Mathf.Clamp01(paintColor.a * charge01 * strength * 0.78f);
            if (targetAlpha < 0.04f)
            {
                return;
            }

            smearColor.a = targetAlpha;
            float yawDeg = Mathf.Atan2(flatDir.x, flatDir.z) * Mathf.Rad2Deg + NextRange(-7f, 7f);

            _groundDecalService.SpawnDecal(
                worldPos,
                smearColor,
                startScale: scale * 0.88f,
                targetScale: scale,
                growDuration: 0.28f,
                lifetimeSeconds: GetStainLifetime(in vfxCfg) * 0.85f,
                allowCorpseSpot: true,
                isProtectedDeathPool: false,
                startDelay: 0f,
                explicitYawDeg: yawDeg,
                explicitAspectRatio: NextRange(0.62f, 0.74f),
                isSmearSource: false);
        }

        public void SpawnCentrifugalDropletDecal(
            Vector3 worldPos,
            Vector3 flingDirection,
            Color paintColor,
            float charge01,
            float centrifugal01,
            float sizeMultiplier = 1f)
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            float strength = Mathf.Clamp(vfxCfg.ObstacleSmearStrength, 0f, MaxSmearStrength);
            if (strength <= MinSmearStrength || charge01 <= 0.04f)
            {
                return;
            }

            Vector3 flatDir = NormalizeHorizontalOrForward(flingDirection);
            float baseScale = ResolveObstacleSmearScale(in vfxCfg);
            float scale = baseScale * Mathf.Lerp(0.24f, 0.64f, charge01 * (0.40f + 0.60f * centrifugal01)) * Mathf.Clamp(sizeMultiplier, 0.45f, 1.55f);

            Color dropColor = Color.Lerp(BloodDeepCrimson, paintColor, 0.65f);
            dropColor.a = Mathf.Clamp(Mathf.Lerp(0.28f, 0.92f, charge01) * Mathf.Clamp01(strength), 0.16f, 0.95f);

            float yawDeg = Mathf.Atan2(flatDir.x, flatDir.z) * Mathf.Rad2Deg + NextRange(-24f, 24f);
            float aspect = _rng.NextDouble() < 0.48
                ? NextRange(0.76f, 1.08f)
                : NextRange(0.56f, 0.78f);

            _groundDecalService.SpawnDecal(
                worldPos,
                dropColor,
                startScale: scale * 0.70f,
                targetScale: scale,
                growDuration: NextRange(0.12f, 0.26f),
                lifetimeSeconds: GetStainLifetime(in vfxCfg) * NextRange(0.65f, 0.90f),
                allowCorpseSpot: true,
                isProtectedDeathPool: false,
                startDelay: NextRange(0.03f, 0.11f),
                explicitYawDeg: yawDeg,
                explicitAspectRatio: aspect,
                isSmearSource: false);
        }

        public void SpawnCentrifugalBloodSpray(
            Vector3 worldPosition,
            Vector3 sprayDirection,
            Color paintColor,
            float intensity,
            float centrifugal01,
            bool includeChunks = false)
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            float strength = Mathf.Clamp(vfxCfg.ObstacleSmearStrength, 0f, MaxSmearStrength);
            if (strength <= MinSmearStrength)
            {
                return;
            }

            float burstMult = Mathf.Clamp(vfxCfg.BurstIntensityMultiplier, MinBurstMultiplier, MaxBurstMultiplier);
            float forceMult = Mathf.Clamp(vfxCfg.SprayForceMultiplier, MinSprayForceMultiplier, MaxSprayForceMultiplier);
            float chunkSize = Mathf.Clamp(vfxCfg.ChunkSizeMultiplier, MinChunkSizeMultiplier, MaxChunkSizeMultiplier);
            float rawChunkLife = Mathf.Clamp(vfxCfg.ChunkGroundLifetimeSeconds, MinChunkLifetimeSeconds, MaxChunkLifetimeSeconds) * 0.65f;
            float dropletOnlyLife = Mathf.Min(rawChunkLife, 1.6f);

            // Only emit solid 3D chunks when grinding a corpse; settled puddle smears fling fine short-lived droplets only
            int chunks = includeChunks
                ? Mathf.Clamp(Mathf.RoundToInt(4f * intensity * burstMult * strength), 1, 14)
                : 0;
            int droplets = Mathf.Clamp(Mathf.RoundToInt((includeChunks ? 9f : 6f) * intensity * burstMult * strength), 2, 24);

            Color primary = paintColor;
            primary.a = 1f;
            Color secondary = Color.Lerp(primary, BloodDeepCrimson, 0.45f);
            secondary.a = 1f;

            SpawnBurst(
                worldPosition,
                primary,
                secondary,
                sprayDirection,
                chunks,
                droplets,
                forceMult * Mathf.Lerp(0.75f, 1.95f, centrifugal01),
                Mathf.Lerp(26f, 16f, centrifugal01),
                chunkSize * (includeChunks ? 0.72f : 0.52f),
                includeChunks ? rawChunkLife : dropletOnlyLife);
        }

        public void ClearAllDecals()
        {
            _groundDecalService.ClearAllDecals();
        }

        private void SpawnBurst(
            Vector3 worldPosition,
            Color primaryColor,
            Color secondaryColor,
            Vector3 sprayDirection,
            int chunks,
            int droplets,
            float forceMultiplier,
            float spreadAngle,
            float chunkSize,
            float chunkLifetime)
        {
            ChunkBurstVfxView vfx = _burstPool.Spawn(worldPosition, Quaternion.identity);
            _tickingBursts.Add(vfx);
            vfx.Play(
                primaryColor,
                secondaryColor,
                sprayDirection,
                chunks,
                droplets,
                forceMultiplier,
                spreadAngle,
                chunkSize,
                chunkLifetime,
                _returnBurstHandler);
        }

        private Color BuildBloodDecalColor(in PackVfxBalanceData vfxCfg, bool isDeathPool)
        {
            float depth = Mathf.Clamp(vfxCfg.BloodColorDepth, 0.2f, 1.0f);
            float mix = isDeathPool ? Mathf.Clamp01(depth * 0.92f + 0.08f) : Mathf.Clamp01(depth * NextRange(0.72f, 0.96f));
            Color c = Color.Lerp(BloodVivid, FleshDark, mix);
            float baseOpacity = Mathf.Clamp(vfxCfg.StainOpacity, 0.2f, 1.0f);
            c.a = isDeathPool ? baseOpacity : baseOpacity * NextRange(0.86f, 1.0f);
            return c;
        }

        private static float ResolveObstacleSmearScale(in PackVfxBalanceData vfxCfg)
        {
            float raw = vfxCfg.ObstacleSmearScale > 0.2f ? vfxCfg.ObstacleSmearScale : DefaultObstacleSmearScale;
            return Mathf.Clamp(raw, MinObstacleSmearScale, MaxObstacleSmearScale);
        }

        private static float GetStainLifetime(in PackVfxBalanceData vfxCfg)
        {
            return Mathf.Clamp(vfxCfg.StainLifetimeSeconds, MinStainLifetimeSeconds, MaxStainLifetimeSeconds);
        }

        private static Vector3 NormalizeHorizontalOrZero(Vector3 direction)
        {
            direction.y = 0f;
            return direction.sqrMagnitude > 0.01f ? direction.normalized : Vector3.zero;
        }

        private static Vector3 NormalizeHorizontalOrForward(Vector3 direction)
        {
            direction.y = 0f;
            return direction.sqrMagnitude < DirectionEpsilonSqr ? Vector3.forward : direction.normalized;
        }

        private Vector3 RandomHorizontalOffset(float maxRadius)
        {
            float angle = NextRange(0f, Mathf.PI * 2f);
            float dist = Mathf.Sqrt(NextRange(0f, 1f)) * maxRadius;
            return new Vector3(Mathf.Cos(angle) * dist, 0f, Mathf.Sin(angle) * dist);
        }

        private float NextRange(float min, float max)
        {
            return min + (float)_rng.NextDouble() * (max - min);
        }

        private void ReturnBurstToPool(ChunkBurstVfxView instance)
        {
            if (instance != null)
            {
                _burstPool.Despawn(instance);
            }
        }
    }
}
