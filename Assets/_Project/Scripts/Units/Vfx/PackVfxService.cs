using System;
using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Movement;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Units.Vfx
{
    public sealed class PackVfxService : IInitializable, ITickable
    {
        private const int PrewarmBurstCount = 48;
        private const int PrewarmDecalCount = 96;
        private const int MaxActiveDeathPoolDecals = 160;

        private static readonly Color BloodVivid = new Color(0.84f, 0.06f, 0.06f, 1f);
        private static readonly Color BloodDeepCrimson = new Color(0.42f, 0.015f, 0.025f, 1f);
        private static readonly Color FleshDark = new Color(0.28f, 0.015f, 0.022f, 1f);

        private readonly ComponentPool<ChunkBurstVfxView> _burstPool;
        private readonly ComponentPool<GroundDecalView> _decalPool;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PerformanceTelemetryService _telemetryService;
        private readonly Action<ChunkBurstVfxView> _returnBurstHandler;
        private readonly Action<GroundDecalView> _returnDecalHandler;
        private readonly Queue<GroundDecalView> _activeDecals = new Queue<GroundDecalView>(360);
        private readonly HashSet<GroundDecalView> _activeDecalSet = new HashSet<GroundDecalView>();
        private readonly Queue<GroundDecalView> _activeDeathPoolDecals = new Queue<GroundDecalView>(MaxActiveDeathPoolDecals);
        private readonly HashSet<GroundDecalView> _activeDeathPoolSet = new HashSet<GroundDecalView>();
        private readonly List<GroundDecalView> _tickingDecals = new List<GroundDecalView>(512);
        private readonly List<ChunkBurstVfxView> _tickingBursts = new List<ChunkBurstVfxView>(64);
        private readonly RaycastHit[] _groundRayBuffer = new RaycastHit[16];
        private readonly System.Random _rng = new System.Random(1337);

        private int _decalLayerCounter;

        public PackVfxService(
            ComponentPool<ChunkBurstVfxView> burstPool,
            ComponentPool<GroundDecalView> decalPool,
            RuntimeBalanceService balanceService,
            PerformanceTelemetryService telemetryService)
        {
            _burstPool = burstPool ?? throw new ArgumentNullException(nameof(burstPool));
            _decalPool = decalPool ?? throw new ArgumentNullException(nameof(decalPool));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _returnBurstHandler = ReturnBurstToPool;
            _returnDecalHandler = ReturnDecalToPool;
        }

        public void Initialize()
        {
            _burstPool.Prewarm(PrewarmBurstCount);
            _decalPool.Prewarm(PrewarmDecalCount);
        }

        public void Tick()
        {
            float dt = Time.deltaTime;
            long tVfx = PerformanceTelemetryService.BeginSample();

            for (int i = _tickingDecals.Count - 1; i >= 0; i--)
            {
                GroundDecalView d = _tickingDecals[i];
                if (d == null || !d.TickDecal(dt))
                {
                    int last = _tickingDecals.Count - 1;
                    _tickingDecals[i] = _tickingDecals[last];
                    _tickingDecals.RemoveAt(last);
                }
            }

            for (int i = _tickingBursts.Count - 1; i >= 0; i--)
            {
                ChunkBurstVfxView b = _tickingBursts[i];
                if (b == null || !b.TickBurst(dt))
                {
                    int last = _tickingBursts.Count - 1;
                    _tickingBursts[i] = _tickingBursts[last];
                    _tickingBursts.RemoveAt(last);
                }
            }

            _telemetryService.RecordVfxDecalsMs(PerformanceTelemetryService.EndSampleMs(tVfx));
            _telemetryService.RecordDecalCount(_activeDecalSet.Count + _activeDeathPoolSet.Count);
        }

        public void SpawnBloodFleshBurst(Vector3 worldPosition, Vector3 sprayDirection, float intensity = 1f)
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            float clamped = Mathf.Clamp(intensity, 0.45f, 2.5f);
            float burstMult = Mathf.Clamp(vfxCfg.BurstIntensityMultiplier, 0.2f, 3.0f);
            float forceMult = Mathf.Clamp(vfxCfg.SprayForceMultiplier, 0.3f, 3.0f);
            float spreadAngle = Mathf.Clamp(vfxCfg.SpraySpreadAngle, 15f, 90f);
            float chunkSize = Mathf.Clamp(vfxCfg.ChunkSizeMultiplier, 0.4f, 3.0f);
            float chunkLife = Mathf.Clamp(vfxCfg.ChunkGroundLifetimeSeconds, 1.5f, 30f);

            int chunks = Mathf.Clamp(Mathf.RoundToInt(14f * clamped * burstMult), 3, 72);
            int droplets = Mathf.Clamp(Mathf.RoundToInt(18f * clamped * burstMult), 4, 88);

            Color primaryBlood = Color.Lerp(BloodVivid, BloodDeepCrimson, Mathf.Clamp01(vfxCfg.BloodColorDepth * 0.55f));
            Color darkFlesh = Color.Lerp(BloodDeepCrimson, FleshDark, Mathf.Clamp01(vfxCfg.BloodColorDepth));
            primaryBlood.a = 1f;
            darkFlesh.a = 1f;

            ChunkBurstVfxView vfx = _burstPool.Spawn(worldPosition, Quaternion.identity);
            _tickingBursts.Add(vfx);
            vfx.Play(
                primaryBlood,
                darkFlesh,
                sprayDirection,
                chunks,
                droplets,
                forceMult * (0.90f + 0.18f * clamped),
                spreadAngle,
                chunkSize,
                chunkLife,
                _returnBurstHandler);

            // Stamp stylized blood puddles where the splatter lands
            float baseStainCount = clamped >= 1.5f ? 3f : (clamped >= 1.0f ? 2f : 1.25f);
            int stainCount = Mathf.Clamp(Mathf.RoundToInt(baseStainCount * Mathf.Clamp(vfxCfg.StainDensityMultiplier, 0.2f, 3.0f)), 1, 6);
            float scatterRadius = Mathf.Clamp(vfxCfg.StainScatterRadius, 0.3f, 4.0f);
            float puddleBaseScale = Mathf.Clamp(vfxCfg.BloodPuddleScale, 0.5f, 5.0f);
            float lifetime = GetStainLifetime(in vfxCfg);

            Vector3 flatSpray = sprayDirection;
            flatSpray.y = 0f;
            if (flatSpray.sqrMagnitude > 0.01f) flatSpray.Normalize();

            for (int i = 0; i < stainCount; i++)
            {
                Vector3 scatter = flatSpray * NextRange(0.25f, scatterRadius * 0.85f) + RandomHorizontalOffset(scatterRadius * 0.72f);
                Color stainShade = BuildBloodDecalColor(in vfxCfg, isDeathPool: false);
                float targetScale = puddleBaseScale * NextRange(0.68f, 1.28f) * Mathf.Lerp(0.82f, 1.25f, clamped * 0.5f);
                SpawnGroundDecal(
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

            // Wait ~0.65s for the wolf to collapse onto the snow, then visibly ooze a large deep-crimson
            // layered square pool out from beneath the body (protected from regular splatter eviction!)
            Color coreColor = BuildBloodDecalColor(in vfxCfg, isDeathPool: true);
            SpawnGroundDecal(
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
            SpawnGroundDecal(
                corpseWorldPosition + RandomHorizontalOffset(poolScale * 0.14f),
                secondLayerColor,
                startScale: 0.30f,
                targetScale: poolScale * NextRange(0.76f, 0.96f),
                growDuration: spreadDuration * NextRange(1.15f, 1.40f),
                lifetimeSeconds: poolLifetime,
                allowCorpseSpot: true,
                isProtectedDeathPool: true,
                startDelay: 1.15f);

            // Third subtle creeping lobe so the pool visibly keeps expanding outward in stages
            Color thirdLayerColor = Color.Lerp(coreColor, FleshDark, 0.35f);
            thirdLayerColor.a = Mathf.Clamp(vfxCfg.StainOpacity * 0.88f, 0.25f, 1f);
            SpawnGroundDecal(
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
            float burstMult = Mathf.Clamp(vfxCfg.BurstIntensityMultiplier, 0.2f, 3.0f);
            float forceMult = Mathf.Clamp(vfxCfg.SprayForceMultiplier, 0.3f, 3.0f);
            float spreadAngle = Mathf.Clamp(vfxCfg.SpraySpreadAngle, 15f, 90f);
            float chunkSize = Mathf.Clamp(vfxCfg.ChunkSizeMultiplier, 0.4f, 3.0f);
            float chunkLife = Mathf.Clamp(vfxCfg.ChunkGroundLifetimeSeconds, 1.5f, 30f);

            int chunks = Mathf.Clamp(Mathf.RoundToInt(10f * clamped * burstMult), 2, 54);
            int crumbs = Mathf.Clamp(Mathf.RoundToInt(12f * clamped * burstMult), 3, 64);

            Color lightShade = Color.Lerp(foodMaterialColor, Color.white, 0.14f);
            Color darkShade = Color.Lerp(foodMaterialColor, Color.black, 0.30f);
            lightShade.a = 1f;
            darkShade.a = 1f;

            ChunkBurstVfxView vfx = _burstPool.Spawn(worldPosition, Quaternion.identity);
            _tickingBursts.Add(vfx);
            vfx.Play(
                lightShade,
                darkShade,
                sprayDirection,
                chunks,
                crumbs,
                forceMult * 0.90f,
                spreadAngle,
                chunkSize,
                chunkLife,
                _returnBurstHandler);

            // Leave food-colored geometric splatters/crumbs on the ground around the feeding spot
            float density = Mathf.Clamp(vfxCfg.StainDensityMultiplier, 0.2f, 3.0f);
            if (_rng.NextDouble() < Mathf.Clamp01(0.65f * density) || clamped >= 1.2f)
            {
                int count = Mathf.Clamp(Mathf.RoundToInt((clamped >= 1.3f ? 2f : 1f) * density), 1, 4);
                float foodScale = Mathf.Clamp(vfxCfg.FoodStainScale, 0.4f, 4.0f);
                float scatterRadius = Mathf.Clamp(vfxCfg.StainScatterRadius, 0.3f, 4.0f);
                float lifetime = GetStainLifetime(in vfxCfg);

                for (int i = 0; i < count; i++)
                {
                    Color stain = Color.Lerp(foodMaterialColor, Color.black, NextRange(0.10f, 0.32f));
                    stain.a = Mathf.Clamp(vfxCfg.StainOpacity * NextRange(0.82f, 0.98f), 0.2f, 1f);
                    float targetScale = foodScale * NextRange(0.65f, 1.25f);
                    SpawnGroundDecal(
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

        public bool TryPickUpSmearPaint(
            Transform boxTransform,
            Vector3 boxHalfExtents,
            out Color pickedColor)
        {
            return TryPickUpSmearPaintWithPosition(boxTransform, boxHalfExtents, out pickedColor, out _);
        }

        public bool TryPickUpSmearPaintAtPoint(
            Vector3 worldPoint,
            float pickupRadius,
            out Color pickedColor)
        {
            pickedColor = default;
            if (_tickingDecals.Count == 0 || pickupRadius <= 0.05f)
            {
                return false;
            }

            for (int i = _tickingDecals.Count - 1; i >= 0; i--)
            {
                GroundDecalView decal = _tickingDecals[i];
                if (decal == null || !decal.IsActive || !decal.IsSmearSource)
                {
                    continue;
                }

                Vector3 delta = decal.transform.position - worldPoint;
                delta.y = 0f;
                float combined = pickupRadius + decal.CurrentRadius * 0.78f;
                if (delta.sqrMagnitude <= combined * combined)
                {
                    pickedColor = decal.BaseColor;
                    return true;
                }
            }

            return false;
        }

        public bool TryPickUpSmearPaintWithPosition(
            Transform boxTransform,
            Vector3 boxHalfExtents,
            out Color pickedColor,
            out Vector3 pickedWorldPos)
        {
            pickedColor = default;
            pickedWorldPos = Vector3.zero;
            if (boxTransform == null || _tickingDecals.Count == 0)
            {
                return false;
            }

            Vector3 lossy = boxTransform.lossyScale;
            float scaleX = Mathf.Max(0.05f, Mathf.Abs(lossy.x));
            float scaleZ = Mathf.Max(0.05f, Mathf.Abs(lossy.z));
            float invScaleX = 1f / scaleX;
            float invScaleZ = 1f / scaleZ;

            for (int i = _tickingDecals.Count - 1; i >= 0; i--)
            {
                GroundDecalView decal = _tickingDecals[i];
                if (decal == null || !decal.IsActive || !decal.IsSmearSource)
                {
                    continue;
                }

                Vector3 decalPos = decal.transform.position;
                Vector3 localPos = boxTransform.InverseTransformPoint(decalPos);
                float r = decal.CurrentRadius * 0.65f;
                if (Mathf.Abs(localPos.x) <= boxHalfExtents.x + r * invScaleX
                    && Mathf.Abs(localPos.z) <= boxHalfExtents.z + r * invScaleZ)
                {
                    pickedColor = decal.BaseColor;
                    pickedWorldPos = decalPos;
                    return true;
                }
            }

            return false;
        }

        public Color GetCurrentBloodColor()
        {
            return BuildBloodDecalColor(in _balanceService.Vfx, isDeathPool: true);
        }

        public void SpawnSmearTrailDecal(Vector3 worldPos, Vector3 travelDirection, Color paintColor, float charge01)
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            float strength = Mathf.Clamp(vfxCfg.ObstacleSmearStrength, 0f, 2f);
            if (strength <= 0.01f || charge01 <= 0.03f)
            {
                return;
            }

            Vector3 flatDir = travelDirection;
            flatDir.y = 0f;
            if (flatDir.sqrMagnitude < 0.001f)
            {
                flatDir = Vector3.forward;
            }
            else
            {
                flatDir.Normalize();
            }

            float baseScale = Mathf.Clamp(vfxCfg.ObstacleSmearScale > 0.2f ? vfxCfg.ObstacleSmearScale : 1.85f, 0.5f, 4.0f);
            float scale = baseScale * Mathf.Lerp(0.60f, 1.08f, charge01) * NextRange(0.90f, 1.12f);

            Color smearColor = paintColor;
            float targetAlpha = Mathf.Clamp01(paintColor.a * charge01 * strength * 0.78f);
            if (targetAlpha < 0.04f)
            {
                return;
            }

            smearColor.a = targetAlpha;
            float yawDeg = Mathf.Atan2(flatDir.x, flatDir.z) * Mathf.Rad2Deg + NextRange(-7f, 7f);

            SpawnGroundDecal(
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
            float strength = Mathf.Clamp(vfxCfg.ObstacleSmearStrength, 0f, 2f);
            if (strength <= 0.01f || charge01 <= 0.04f)
            {
                return;
            }

            Vector3 flatDir = flingDirection;
            flatDir.y = 0f;
            if (flatDir.sqrMagnitude < 0.001f)
            {
                flatDir = Vector3.forward;
            }
            else
            {
                flatDir.Normalize();
            }

            float baseScale = Mathf.Clamp(vfxCfg.ObstacleSmearScale > 0.2f ? vfxCfg.ObstacleSmearScale : 1.85f, 0.5f, 4.0f);
            float scale = baseScale * Mathf.Lerp(0.24f, 0.64f, charge01 * (0.40f + 0.60f * centrifugal01)) * Mathf.Clamp(sizeMultiplier, 0.45f, 1.55f);

            // Keep rich saturated crimson color instead of pale grey streaks at low charge
            Color dropColor = Color.Lerp(BloodDeepCrimson, paintColor, 0.65f);
            float targetAlpha = Mathf.Clamp(Mathf.Lerp(0.28f, 0.92f, charge01) * Mathf.Clamp01(strength), 0.16f, 0.95f);
            dropColor.a = targetAlpha;

            // Organic droplet scatter: mix compact splashes with slightly elongated tangent streaks (never thin uniform tick marks!)
            float yawDeg = Mathf.Atan2(flatDir.x, flatDir.z) * Mathf.Rad2Deg + NextRange(-24f, 24f);
            float aspect = _rng.NextDouble() < 0.48
                ? NextRange(0.76f, 1.08f)
                : NextRange(0.56f, 0.78f);

            SpawnGroundDecal(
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
            float centrifugal01)
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            float strength = Mathf.Clamp(vfxCfg.ObstacleSmearStrength, 0f, 2f);
            if (strength <= 0.01f)
            {
                return;
            }

            float burstMult = Mathf.Clamp(vfxCfg.BurstIntensityMultiplier, 0.2f, 3.0f);
            float forceMult = Mathf.Clamp(vfxCfg.SprayForceMultiplier, 0.3f, 3.0f);
            float chunkSize = Mathf.Clamp(vfxCfg.ChunkSizeMultiplier, 0.4f, 3.0f);
            float chunkLife = Mathf.Clamp(vfxCfg.ChunkGroundLifetimeSeconds, 1.5f, 30f) * 0.65f;

            int chunks = Mathf.Clamp(Mathf.RoundToInt(4f * intensity * burstMult * strength), 1, 14);
            int droplets = Mathf.Clamp(Mathf.RoundToInt(9f * intensity * burstMult * strength), 2, 24);

            Color primary = paintColor;
            primary.a = 1f;
            Color secondary = Color.Lerp(primary, BloodDeepCrimson, 0.45f);
            secondary.a = 1f;

            ChunkBurstVfxView vfx = _burstPool.Spawn(worldPosition, Quaternion.identity);
            _tickingBursts.Add(vfx);
            vfx.Play(
                primary,
                secondary,
                sprayDirection,
                chunks,
                droplets,
                forceMult * Mathf.Lerp(0.75f, 1.95f, centrifugal01),
                Mathf.Lerp(26f, 16f, centrifugal01),
                chunkSize * 0.72f,
                chunkLife,
                _returnBurstHandler);
        }

        public void ClearAllDecals()
        {
            while (_activeDecals.Count > 0)
            {
                GroundDecalView decal = _activeDecals.Dequeue();
                if (decal != null && _activeDecalSet.Remove(decal))
                {
                    _decalPool.Despawn(decal);
                }
            }

            _activeDecalSet.Clear();

            while (_activeDeathPoolDecals.Count > 0)
            {
                GroundDecalView poolDecal = _activeDeathPoolDecals.Dequeue();
                if (poolDecal != null && _activeDeathPoolSet.Remove(poolDecal))
                {
                    _decalPool.Despawn(poolDecal);
                }
            }

            _activeDeathPoolSet.Clear();
            _tickingDecals.Clear();
        }

        private void SpawnGroundDecal(
            Vector3 approximateWorldPos,
            Color color,
            float startScale,
            float targetScale,
            float growDuration,
            float lifetimeSeconds,
            bool allowCorpseSpot,
            bool isProtectedDeathPool = false,
            float startDelay = 0f,
            float? explicitYawDeg = null,
            float? explicitAspectRatio = null,
            bool isSmearSource = true)
        {
            if (!TrySampleGroundSurface(approximateWorldPos, allowCorpseSpot, out Vector3 surfacePos, out Vector3 surfaceNormal))
            {
                return;
            }

            // Pull slightly away from wall edges & clamp scale so puddles never bleed through solid walls
            float effectiveTargetScale = targetScale;
            if (!allowCorpseSpot && NavMesh.FindClosestEdge(surfacePos, out NavMeshHit edgeHit, NavMesh.AllAreas))
            {
                float maxSafeRadius = edgeHit.distance + 0.48f;
                float desiredRadius = targetScale * 0.44f;
                if (desiredRadius > maxSafeRadius)
                {
                    Vector3 inward = edgeHit.normal;
                    inward.y = 0f;
                    if (inward.sqrMagnitude > 0.001f)
                    {
                        float pull = Mathf.Min(desiredRadius - maxSafeRadius, 0.65f);
                        Vector3 shifted = surfacePos + inward.normalized * pull;
                        if (TrySampleGroundSurface(shifted, false, out Vector3 shiftedPos, out Vector3 shiftedNormal))
                        {
                            surfacePos = shiftedPos;
                            surfaceNormal = shiftedNormal;
                        }
                    }

                    effectiveTargetScale = Mathf.Max(0.55f, Mathf.Min(targetScale, (maxSafeRadius + 0.45f) * 2.1f));
                }
            }

            if (isProtectedDeathPool)
            {
                while (_activeDeathPoolSet.Count >= MaxActiveDeathPoolDecals && _activeDeathPoolDecals.Count > 0)
                {
                    GroundDecalView oldestPool = _activeDeathPoolDecals.Dequeue();
                    if (oldestPool != null && _activeDeathPoolSet.Remove(oldestPool))
                    {
                        _decalPool.Despawn(oldestPool);
                        break;
                    }
                }
            }
            else
            {
                int maxActive = Mathf.Clamp(_balanceService.Vfx.MaxActiveGroundDecals, 60, 600);
                while (_activeDecalSet.Count >= maxActive && _activeDecals.Count > 0)
                {
                    GroundDecalView oldest = _activeDecals.Dequeue();
                    if (oldest != null && _activeDecalSet.Remove(oldest))
                    {
                        _decalPool.Despawn(oldest);
                        break;
                    }
                }
            }

            // Monotonic micro-height offset prevents Z-fighting and keeps all smears cleanly above floor/turnstile pads
            float baseBias = isProtectedDeathPool ? 0.044f : 0.035f;
            float heightBias = baseBias + (_decalLayerCounter++ % 48) * 0.0008f;
            Vector3 spawnPos = surfacePos + surfaceNormal * heightBias;

            // Quad lies in XY by default -> rotate +90 around X to lay flat on XZ, then spin yaw, then align to hill normal
            float yaw = explicitYawDeg ?? NextRange(0f, 360f);
            float aspect = explicitAspectRatio ?? NextRange(0.88f, 1.14f);
            Quaternion alignToNormal = Quaternion.FromToRotation(Vector3.up, surfaceNormal);
            Quaternion rot = alignToNormal * Quaternion.Euler(90f, yaw, 0f);

            GroundDecalView decal = _decalPool.Spawn(spawnPos, rot);
            decal.Activate(
                color,
                Mathf.Min(startScale, effectiveTargetScale),
                effectiveTargetScale,
                aspect,
                growDuration,
                lifetimeSeconds,
                _returnDecalHandler,
                startDelay,
                isSmearSource);

            if (isProtectedDeathPool)
            {
                _activeDeathPoolDecals.Enqueue(decal);
                _activeDeathPoolSet.Add(decal);
            }
            else
            {
                _activeDecals.Enqueue(decal);
                _activeDecalSet.Add(decal);
            }

            _tickingDecals.Add(decal);
        }

        private bool TrySampleGroundSurface(
            Vector3 worldPos,
            bool allowCorpseSpot,
            out Vector3 surfacePoint,
            out Vector3 surfaceNormal)
        {
            Vector3 rayOrigin = new Vector3(worldPos.x, worldPos.y + 4.0f, worldPos.z);
            int hits = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, _groundRayBuffer, 12f);

            float bestY = float.NegativeInfinity;
            surfacePoint = new Vector3(worldPos.x, 0f, worldPos.z);
            surfaceNormal = Vector3.up;
            bool found = false;

            for (int i = 0; i < hits; i++)
            {
                RaycastHit hit = _groundRayBuffer[i];
                Collider col = hit.collider;
                if (col == null || col.isTrigger)
                {
                    continue;
                }

                // Always pass straight through wolves (even though they carry a disabled _corpseObstacle!) and world targets
                if (col.GetComponentInParent<WolfUnitFacade>() != null
                    || col.GetComponentInParent<InteractableTargetBase>() != null)
                {
                    continue;
                }

                // If the vertical ray hits any environmental wall, moving block, or turnstile part,
                // this XZ spot is occupied by an obstacle -> never place a decal on its roof or under its footprint!
                if (col.GetComponentInParent<NavMeshObstacle>() != null
                    || col.GetComponentInParent<NavMeshModifier>() != null
                    || col.GetComponentInParent<MovingObstacle>() != null
                    || col.GetComponentInParent<RotatingTurnstile>() != null)
                {
                    return false;
                }

                // Ignore steep slopes and elevated non-ground geometry
                if (hit.normal.y < 0.78f || hit.point.y > 1.35f)
                {
                    continue;
                }

                if (hit.point.y > bestY)
                {
                    bestY = hit.point.y;
                    surfacePoint = hit.point;
                    surfaceNormal = hit.normal;
                    found = true;
                }
            }

            if (!found)
            {
                return false;
            }

            // For corpses, allow spawning even if the NavMesh right under the fallen wolf is already being carved by nearby corpses
            if (allowCorpseSpot)
            {
                return true;
            }

            // Verify the exact XZ spot is on walkable NavMesh (not inside a carved obstacle or off-mesh)
            if (!NavMesh.SamplePosition(surfacePoint, out NavMeshHit navHit, 0.45f, NavMesh.AllAreas))
            {
                return false;
            }

            float dx = navHit.position.x - surfacePoint.x;
            float dz = navHit.position.z - surfacePoint.z;
            return (dx * dx + dz * dz) <= 0.25f * 0.25f;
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

        private static float GetStainLifetime(in PackVfxBalanceData vfxCfg)
        {
            return Mathf.Clamp(vfxCfg.StainLifetimeSeconds, 10f, 600f);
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

        private void ReturnDecalToPool(GroundDecalView instance)
        {
            if (instance != null && (_activeDecalSet.Remove(instance) || _activeDeathPoolSet.Remove(instance)))
            {
                _decalPool.Despawn(instance);
            }
        }
    }
}
