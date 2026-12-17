using System;
using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Movement;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units.Vfx
{
    public sealed class GroundDecalService
    {
        private const int PrewarmDecalCount = 96;
        private const int MaxActiveDeathPoolDecals = 160;
        private const int RegularDecalQueueCapacity = 360;
        private const int TickingDecalsInitialCapacity = 512;
        private const int GroundRayBufferSize = 16;
        private const int MinActiveRegularDecals = 60;
        private const int MaxActiveRegularDecals = 600;
        private const int HeightLayerModulo = 48;
        private const int RegularPuddleSmearPickups = 5;
        private const int DeathPoolSmearPickups = 12;

        private const float MinPickupRadius = 0.05f;
        private const float PointPickupDecalRadiusFactor = 0.78f;
        private const float BoxPickupDecalRadiusFactor = 0.65f;
        private const float MinBoxScale = 0.05f;

        private const float WallEdgeSafeMargin = 0.48f;
        private const float WallEdgeDesiredRadiusFactor = 0.44f;
        private const float WallEdgeNormalMinSqr = 0.001f;
        private const float WallEdgeMaxPull = 0.65f;
        private const float WallEdgeMinClampedScale = 0.55f;
        private const float WallEdgeScalePadding = 0.45f;
        private const float WallEdgeScaleMultiplier = 2.1f;

        private const float DeathPoolBaseHeightBias = 0.044f;
        private const float RegularBaseHeightBias = 0.035f;
        private const float HeightLayerStep = 0.0008f;
        private const float FullRotationDeg = 360f;
        private const float FlatQuadPitchDeg = 90f;
        private const float DefaultAspectMin = 0.88f;
        private const float DefaultAspectMax = 1.14f;

        private const float GroundRayOriginOffsetY = 4.0f;
        private const float GroundRayDistance = 12f;
        private const float MinWalkableNormalY = 0.78f;
        private const float MaxGroundPointY = 1.35f;
        private const float NavSampleRadius = 0.45f;
        private const float NavSampleMaxPlanarOffsetSqr = 0.25f * 0.25f;

        private readonly ComponentPool<GroundDecalView> _decalPool;
        private readonly RuntimeBalanceService _balanceService;
        private readonly Action<GroundDecalView> _returnDecalHandler;
        private readonly Queue<GroundDecalView> _activeDecals = new Queue<GroundDecalView>(RegularDecalQueueCapacity);
        private readonly HashSet<GroundDecalView> _activeDecalSet = new HashSet<GroundDecalView>();
        private readonly Queue<GroundDecalView> _activeDeathPoolDecals = new Queue<GroundDecalView>(MaxActiveDeathPoolDecals);
        private readonly HashSet<GroundDecalView> _activeDeathPoolSet = new HashSet<GroundDecalView>();
        private readonly List<GroundDecalView> _tickingDecals = new List<GroundDecalView>(TickingDecalsInitialCapacity);
        private readonly List<GroundDecalView> _smearSourceDecals = new List<GroundDecalView>(128);
        private readonly RaycastHit[] _groundRayBuffer = new RaycastHit[GroundRayBufferSize];
        private readonly System.Random _rng = new System.Random(2741);

        private int _decalLayerCounter;

        public int ActiveDecalCount => _activeDecalSet.Count + _activeDeathPoolSet.Count;

        public GroundDecalService(
            ComponentPool<GroundDecalView> decalPool,
            RuntimeBalanceService balanceService)
        {
            _decalPool = decalPool ?? throw new ArgumentNullException(nameof(decalPool));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _returnDecalHandler = ReturnDecalToPool;
        }

        public void Prewarm()
        {
            _decalPool.Prewarm(PrewarmDecalCount);
        }

        public void Tick(float deltaTime)
        {
            for (int i = _tickingDecals.Count - 1; i >= 0; i--)
            {
                GroundDecalView decal = _tickingDecals[i];
                if (decal == null || !decal.TickDecal(deltaTime))
                {
                    int last = _tickingDecals.Count - 1;
                    _tickingDecals[i] = _tickingDecals[last];
                    _tickingDecals.RemoveAt(last);
                }
            }
        }

        public bool HasAnySmearSourceInRange(Vector3 center, float radius)
        {
            if (_smearSourceDecals.Count == 0 || radius <= MinPickupRadius)
            {
                return false;
            }

            for (int i = _smearSourceDecals.Count - 1; i >= 0; i--)
            {
                GroundDecalView decal = _smearSourceDecals[i];
                if (decal == null || !decal.IsActive || !decal.IsSmearSource)
                {
                    RemoveSmearSourceAt(i);
                    continue;
                }

                Vector3 delta = decal.CachedWorldPosition - center;
                delta.y = 0f;
                float combined = radius + decal.CachedRadius * PointPickupDecalRadiusFactor;
                if (delta.sqrMagnitude <= combined * combined)
                {
                    return true;
                }
            }

            return false;
        }

        public bool TryPickUpSmearPaintAtPoint(
            Vector3 worldPoint,
            float pickupRadius,
            out Color pickedColor)
        {
            pickedColor = default;
            if (_smearSourceDecals.Count == 0 || pickupRadius <= MinPickupRadius)
            {
                return false;
            }

            for (int i = _smearSourceDecals.Count - 1; i >= 0; i--)
            {
                GroundDecalView decal = _smearSourceDecals[i];
                if (decal == null || !decal.IsActive || !decal.IsSmearSource)
                {
                    RemoveSmearSourceAt(i);
                    continue;
                }

                Vector3 delta = decal.CachedWorldPosition - worldPoint;
                delta.y = 0f;
                float combined = pickupRadius + decal.CachedRadius * PointPickupDecalRadiusFactor;
                if (delta.sqrMagnitude <= combined * combined)
                {
                    pickedColor = decal.BaseColor;
                    decal.ConsumeSmearPickup();
                    if (!decal.IsSmearSource)
                    {
                        RemoveSmearSourceAt(i);
                    }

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
            if (boxTransform == null || _smearSourceDecals.Count == 0)
            {
                return false;
            }

            Vector3 boxPos = boxTransform.position;
            Vector3 lossy = boxTransform.lossyScale;
            float scaleX = Mathf.Max(MinBoxScale, Mathf.Abs(lossy.x));
            float scaleZ = Mathf.Max(MinBoxScale, Mathf.Abs(lossy.z));
            float invScaleX = 1f / scaleX;
            float invScaleZ = 1f / scaleZ;
            float worldHalfX = boxHalfExtents.x * scaleX;
            float worldHalfZ = boxHalfExtents.z * scaleZ;
            float boxBoundingRadius = Mathf.Sqrt(worldHalfX * worldHalfX + worldHalfZ * worldHalfZ);

            for (int i = _smearSourceDecals.Count - 1; i >= 0; i--)
            {
                GroundDecalView decal = _smearSourceDecals[i];
                if (decal == null || !decal.IsActive || !decal.IsSmearSource)
                {
                    RemoveSmearSourceAt(i);
                    continue;
                }

                Vector3 decalPos = decal.CachedWorldPosition;
                float decalRadius = decal.CachedRadius * BoxPickupDecalRadiusFactor;

                // Cheap XZ broad-phase rejection BEFORE calling Transform.InverseTransformPoint
                float dx = decalPos.x - boxPos.x;
                float dz = decalPos.z - boxPos.z;
                float maxReach = boxBoundingRadius + decalRadius;
                if (dx * dx + dz * dz > maxReach * maxReach)
                {
                    continue;
                }

                Vector3 localPos = boxTransform.InverseTransformPoint(decalPos);
                if (Mathf.Abs(localPos.x) <= boxHalfExtents.x + decalRadius * invScaleX
                    && Mathf.Abs(localPos.z) <= boxHalfExtents.z + decalRadius * invScaleZ)
                {
                    pickedColor = decal.BaseColor;
                    pickedWorldPos = decalPos;
                    decal.ConsumeSmearPickup();
                    if (!decal.IsSmearSource)
                    {
                        RemoveSmearSourceAt(i);
                    }

                    return true;
                }
            }

            return false;
        }

        public void SpawnDecal(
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

            float effectiveTargetScale = targetScale;
            if (!allowCorpseSpot && NavMesh.FindClosestEdge(surfacePos, out NavMeshHit edgeHit, NavMesh.AllAreas))
            {
                float maxSafeRadius = edgeHit.distance + WallEdgeSafeMargin;
                float desiredRadius = targetScale * WallEdgeDesiredRadiusFactor;
                if (desiredRadius > maxSafeRadius)
                {
                    Vector3 inward = edgeHit.normal;
                    inward.y = 0f;
                    if (inward.sqrMagnitude > WallEdgeNormalMinSqr)
                    {
                        float pull = Mathf.Min(desiredRadius - maxSafeRadius, WallEdgeMaxPull);
                        Vector3 shifted = surfacePos + inward.normalized * pull;
                        if (TrySampleGroundSurface(shifted, false, out Vector3 shiftedPos, out Vector3 shiftedNormal))
                        {
                            surfacePos = shiftedPos;
                            surfaceNormal = shiftedNormal;
                        }
                    }

                    effectiveTargetScale = Mathf.Max(
                        WallEdgeMinClampedScale,
                        Mathf.Min(targetScale, (maxSafeRadius + WallEdgeScalePadding) * WallEdgeScaleMultiplier));
                }
            }

            EvictOldestIfNeeded(isProtectedDeathPool);

            // Monotonic micro-height offset prevents Z-fighting and keeps all smears cleanly above floor/turnstile pads
            float baseBias = isProtectedDeathPool ? DeathPoolBaseHeightBias : RegularBaseHeightBias;
            float heightBias = baseBias + (_decalLayerCounter++ % HeightLayerModulo) * HeightLayerStep;
            Vector3 spawnPos = surfacePos + surfaceNormal * heightBias;

            float yaw = explicitYawDeg ?? NextRange(0f, FullRotationDeg);
            float aspect = explicitAspectRatio ?? NextRange(DefaultAspectMin, DefaultAspectMax);
            Quaternion alignToNormal = Quaternion.FromToRotation(Vector3.up, surfaceNormal);
            Quaternion rot = alignToNormal * Quaternion.Euler(FlatQuadPitchDeg, yaw, 0f);

            int maxSmearPickups = isSmearSource
                ? (isProtectedDeathPool ? DeathPoolSmearPickups : RegularPuddleSmearPickups)
                : 0;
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
                isSmearSource,
                maxSmearPickups);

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
            if (isSmearSource)
            {
                _smearSourceDecals.Add(decal);
            }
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
            _smearSourceDecals.Clear();
        }

        private void EvictOldestIfNeeded(bool isProtectedDeathPool)
        {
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

                return;
            }

            int maxActive = Mathf.Clamp(_balanceService.Vfx.MaxActiveGroundDecals, MinActiveRegularDecals, MaxActiveRegularDecals);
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

        private bool TrySampleGroundSurface(
            Vector3 worldPos,
            bool allowCorpseSpot,
            out Vector3 surfacePoint,
            out Vector3 surfaceNormal)
        {
            Vector3 rayOrigin = new Vector3(worldPos.x, worldPos.y + GroundRayOriginOffsetY, worldPos.z);
            int hits = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, _groundRayBuffer, GroundRayDistance);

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

                // Always pass straight through wolves (OOP & ECS, even with corpse obstacle) and world targets
                if (col.GetComponentInParent<WolfUnitFacade>() != null
                    || col.GetComponentInParent<WolfEcsView>() != null
                    || col.GetComponentInParent<InteractableTargetBase>() != null)
                {
                    continue;
                }

                // Never place a decal on an obstacle roof or under an obstacle footprint
                if (col.GetComponentInParent<NavMeshObstacle>() != null
                    || col.GetComponentInParent<NavMeshModifier>() != null
                    || col.GetComponentInParent<MovingObstacle>() != null
                    || col.GetComponentInParent<RotatingTurnstile>() != null)
                {
                    return false;
                }

                if (hit.normal.y < MinWalkableNormalY || hit.point.y > MaxGroundPointY)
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

            if (allowCorpseSpot)
            {
                return true;
            }

            if (!NavMesh.SamplePosition(surfacePoint, out NavMeshHit navHit, NavSampleRadius, NavMesh.AllAreas))
            {
                return false;
            }

            float dx = navHit.position.x - surfacePoint.x;
            float dz = navHit.position.z - surfacePoint.z;
            return (dx * dx + dz * dz) <= NavSampleMaxPlanarOffsetSqr;
        }

        private float NextRange(float min, float max)
        {
            return min + (float)_rng.NextDouble() * (max - min);
        }

        private void RemoveSmearSourceAt(int index)
        {
            int last = _smearSourceDecals.Count - 1;
            _smearSourceDecals[index] = _smearSourceDecals[last];
            _smearSourceDecals.RemoveAt(last);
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
