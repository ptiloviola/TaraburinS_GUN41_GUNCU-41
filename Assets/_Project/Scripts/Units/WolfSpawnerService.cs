using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Movement;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Units
{
    public sealed class WolfSpawnerService : IInitializable, ITickable, ILateTickable
    {
        private readonly ComponentPool<WolfUnitFacade> _wolfPool;
        private readonly ComponentPool<OrderMarkerView> _markerPool;
        private readonly PackSpawnSettings _spawnSettings;
        private readonly RuntimeBalanceService _balanceService;
        private readonly CrowdSteeringSystem _crowdSteeringSystem;
        private readonly PackVfxService _vfxService;
        private readonly PerformanceTelemetryService _telemetryService;
        private readonly Camera _sceneCamera;
        private readonly List<WolfUnitFacade> _activeWolves = new List<WolfUnitFacade>();
        private readonly List<WolfUnitFacade> _persistedCorpses = new List<WolfUnitFacade>();
        private readonly List<MoveAgent> _activeMoveAgentsBuffer = new List<MoveAgent>();
        private readonly List<WolfUnitFacade> _despawnBuffer = new List<WolfUnitFacade>();
        private readonly Vector3 _spawnCenter;
        private readonly System.Random _rng = new System.Random(42);
        private float _duelCheckTimer = 0.6f;
        private int _duelScanCursor;
        private float _lastLocomotionMs;
        private bool _keepCorpsesAsObstacles;

        public event Action<int, int> OnPoolStatsChanged;
        public event Action<WolfUnitFacade> OnWolfDespawned;
        public event Action<bool> OnCorpseModeChanged;

        public IReadOnlyList<WolfUnitFacade> ActiveWolves => _activeWolves;
        public IReadOnlyList<WolfUnitFacade> PersistedCorpses => _persistedCorpses;
        public int ActiveCount => _wolfPool.ActiveCount;
        public int PooledCount => _wolfPool.PooledCount;
        public bool KeepCorpsesAsObstacles => _keepCorpsesAsObstacles;

        public WolfSpawnerService(
            ComponentPool<WolfUnitFacade> wolfPool,
            ComponentPool<OrderMarkerView> markerPool,
            PackSpawnSettings spawnSettings,
            RuntimeBalanceService balanceService,
            CrowdSteeringSystem crowdSteeringSystem,
            PackVfxService vfxService,
            PerformanceTelemetryService telemetryService,
            Camera sceneCamera,
            Vector3 spawnCenter)
        {
            _wolfPool = wolfPool ?? throw new ArgumentNullException(nameof(wolfPool));
            _markerPool = markerPool ?? throw new ArgumentNullException(nameof(markerPool));
            _spawnSettings = spawnSettings != null ? spawnSettings : throw new ArgumentNullException(nameof(spawnSettings));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _crowdSteeringSystem = crowdSteeringSystem ?? throw new ArgumentNullException(nameof(crowdSteeringSystem));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
            _spawnCenter = spawnCenter;
        }

        public void Initialize()
        {
            // Default Unity pathfindingIterationsPerFrame (100) starves large wolf packs inside multi-corridor mazes
            NavMesh.pathfindingIterationsPerFrame = 1500;
            _keepCorpsesAsObstacles = _balanceService.Wolf.KeepCorpsesAsObstaclesByDefault;
            PackSpawnBalanceData balance = _spawnSettings.Balance;
            _wolfPool.Prewarm(Mathf.Max(balance.InitialPackSize, balance.PrewarmCount));
            _markerPool.Prewarm(balance.MarkerPrewarmCount);
            SpawnWolves(balance.InitialPackSize);
        }

        public void ToggleKeepCorpsesAsObstacles()
        {
            _keepCorpsesAsObstacles = !_keepCorpsesAsObstacles;
            if (!_keepCorpsesAsObstacles)
            {
                ClearPersistedCorpses();
            }

            OnCorpseModeChanged?.Invoke(_keepCorpsesAsObstacles);
        }

        public void NotifyWolfDied(WolfUnitFacade wolf)
        {
            if (wolf != null)
            {
                OnWolfDespawned?.Invoke(wolf);
            }
        }

        public void HandleWolfDeathFinished(WolfUnitFacade wolf)
        {
            if (wolf == null)
            {
                return;
            }

            if (_keepCorpsesAsObstacles)
            {
                if (_activeWolves.Remove(wolf))
                {
                    _persistedCorpses.Add(wolf);
                    wolf.ConvertToCorpseObstacle();
                    OnWolfDespawned?.Invoke(wolf);
                    NotifyPoolStatsChanged();
                }

                return;
            }

            DespawnSingleWolf(wolf);
        }

        public void ClearPersistedCorpses()
        {
            if (_persistedCorpses.Count == 0)
            {
                return;
            }

            for (int i = _persistedCorpses.Count - 1; i >= 0; i--)
            {
                WolfUnitFacade corpse = _persistedCorpses[i];
                _persistedCorpses.RemoveAt(i);
                if (corpse != null)
                {
                    _wolfPool.Despawn(corpse);
                }
            }

            NotifyPoolStatsChanged();
        }

        public void Tick()
        {
            float dt = Time.deltaTime;
            _activeMoveAgentsBuffer.Clear();

            long tFsm = PerformanceTelemetryService.BeginSample();
            for (int i = 0; i < _activeWolves.Count; i++)
            {
                WolfUnitFacade wolf = _activeWolves[i];
                wolf.Tick(dt);
                if (!wolf.IsDead)
                {
                    _activeMoveAgentsBuffer.Add(wolf.GroupAgent.MoveAgent);
                }
            }

            TickRivalryDuels(dt);
            _telemetryService.RecordWolfFsmMs(PerformanceTelemetryService.EndSampleMs(tFsm));

            long tSteer = PerformanceTelemetryService.BeginSample();
            _crowdSteeringSystem.Tick(_activeMoveAgentsBuffer, dt, Time.time);
            _telemetryService.RecordCrowdSteeringMs(PerformanceTelemetryService.EndSampleMs(tSteer));

            long tLoco = PerformanceTelemetryService.BeginSample();
            for (int i = 0; i < _activeWolves.Count; i++)
            {
                _activeWolves[i].TickLocomotion(dt);
            }

            _lastLocomotionMs = PerformanceTelemetryService.EndSampleMs(tLoco);
            _telemetryService.RecordEntityCounts(_activeWolves.Count, _persistedCorpses.Count);
        }

        public void LateTick()
        {
            float dt = Time.deltaTime;
            int count = _activeWolves.Count;

            long tMove = PerformanceTelemetryService.BeginSample();
            for (int i = 0; i < count; i++)
            {
                _activeWolves[i].TickMoveAgentLate(dt, _crowdSteeringSystem);
            }

            _telemetryService.RecordMoveAgentLateMs(_lastLocomotionMs + PerformanceTelemetryService.EndSampleMs(tMove));

            long tAnim = PerformanceTelemetryService.BeginSample();
            for (int i = 0; i < count; i++)
            {
                _activeWolves[i].TickAnimatorLate(dt);
            }

            _telemetryService.RecordAnimatorSyncMs(PerformanceTelemetryService.EndSampleMs(tAnim));

            long tBill = PerformanceTelemetryService.BeginSample();
            Quaternion camRot = _sceneCamera.transform.rotation;
            for (int i = 0; i < count; i++)
            {
                _activeWolves[i].SyncHealthBarBillboard(camRot);
            }

            _telemetryService.RecordBillboardsMs(PerformanceTelemetryService.EndSampleMs(tBill));
        }

        private void TickRivalryDuels(float deltaTime)
        {
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            if (balance.DuelChancePerCheck <= 0.0001f)
            {
                return;
            }

            float baseInterval = balance.DuelCheckInterval > 0.1f ? balance.DuelCheckInterval : 1.0f;
            _duelCheckTimer -= deltaTime;
            if (_duelCheckTimer > 0f)
            {
                return;
            }

            // Evaluate at most ONE eligible rival pair per interval so DuelChancePerCheck scales predictably
            // regardless of pack size (avoids N*(N-1)/2 probability explosion when 30 wolves stand close together)
            float jitter = 0.75f + (float)_rng.NextDouble() * 0.50f;
            _duelCheckTimer = baseInterval * jitter;

            int count = _activeWolves.Count;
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
                WolfUnitFacade wolfA = _activeWolves[i];
                if (!wolfA.CanParticipateInDuel)
                {
                    continue;
                }

                for (int stepB = stepA + 1; stepB < count; stepB++)
                {
                    int j = (startIdx + stepB) % count;
                    WolfUnitFacade wolfB = _activeWolves[j];
                    if (!wolfB.CanParticipateInDuel)
                    {
                        continue;
                    }

                    bool eitherStarving = wolfA.IsDesperatelyHungry || wolfB.IsDesperatelyHungry;
                    float effectiveMaxDiff = eitherStarving ? maxDiff * 1.6f : maxDiff;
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

                    // Roll ONCE for this eligible pair and advance cursor so 30 nearby pairs don't multiply chance 30x
                    _duelScanCursor = (j + 1) % count;
                    float closeness = 1f - (rankDiff / effectiveMaxDiff);
                    float avgHunger = 1f - Mathf.Clamp01((wolfA.Satiety + wolfB.Satiety) * 0.005f);
                    float hungerBoost = Mathf.Lerp(1f, Mathf.Max(1f, balance.HungerAggressionMultiplier), avgHunger);
                    float chance = balance.DuelChancePerCheck * (0.35f + 0.65f * closeness) * hungerBoost;
                    if (_rng.NextDouble() < chance)
                    {
                        float powerA = wolfA.CombatPowerMultiplier;
                        float powerB = wolfB.CombatPowerMultiplier;
                        float powerShareA = powerA / Mathf.Max(0.01f, powerA + powerB);
                        float winChanceA = Mathf.Lerp(0.5f, powerShareA, Mathf.Clamp01(balance.DuelPowerInfluence));
                        bool aWins = _rng.NextDouble() < winChanceA;
                        wolfA.StartDuel(wolfB, aWins);
                        wolfB.StartDuel(wolfA, !aWins);

                        // Breathing gap before the pack can spark another simultaneous duel
                        _duelCheckTimer = baseInterval * (2.6f + (float)_rng.NextDouble() * 2.2f);
                    }

                    return;
                }
            }
        }

        public void SpawnWolves(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 pos = GetRandomSpawnPosition();
                Quaternion rot = Quaternion.Euler(0f, (float)(_rng.NextDouble() * 360.0), 0f);
                WolfUnitFacade wolf = _wolfPool.Spawn(pos, rot);
                _activeWolves.Add(wolf);
            }

            NotifyPoolStatsChanged();
        }

        public void DespawnSingleWolf(WolfUnitFacade wolf)
        {
            if (wolf != null && _activeWolves.Remove(wolf))
            {
                _wolfPool.Despawn(wolf);
                OnWolfDespawned?.Invoke(wolf);
                NotifyPoolStatsChanged();
            }
        }

        public void DespawnWolves(IReadOnlyList<WolfUnitFacade> wolves)
        {
            if (wolves == null || wolves.Count == 0)
            {
                return;
            }

            // Copy to reusable buffer to avoid modifying caller's collection while notifying OnWolfDespawned
            _despawnBuffer.Clear();
            for (int i = 0; i < wolves.Count; i++)
            {
                _despawnBuffer.Add(wolves[i]);
            }

            for (int i = 0; i < _despawnBuffer.Count; i++)
            {
                WolfUnitFacade wolf = _despawnBuffer[i];
                if (wolf != null && _activeWolves.Remove(wolf))
                {
                    _wolfPool.Despawn(wolf);
                    OnWolfDespawned?.Invoke(wolf);
                }
            }

            _despawnBuffer.Clear();
            NotifyPoolStatsChanged();
        }

        public void ResetPack()
        {
            ClearPersistedCorpses();
            _vfxService.ClearAllDecals();

            for (int i = _activeWolves.Count - 1; i >= 0; i--)
            {
                WolfUnitFacade wolf = _activeWolves[i];
                _activeWolves.RemoveAt(i);
                _wolfPool.Despawn(wolf);
                OnWolfDespawned?.Invoke(wolf);
            }

            SpawnWolves(_spawnSettings.Balance.InitialPackSize);
        }

        public WolfUnitFacade FindNearbyEatingWolf(WolfUnitFacade requester, float maxDistance)
        {
            float maxDistSqr = maxDistance * maxDistance;
            Vector3 reqPos = requester.Position;

            for (int i = 0; i < _activeWolves.Count; i++)
            {
                WolfUnitFacade other = _activeWolves[i];
                if (other == null || other == requester || !other.IsCurrentlyEating)
                {
                    continue;
                }

                Vector3 delta = other.Position - reqPos;
                delta.y = 0f;
                if (delta.sqrMagnitude <= maxDistSqr)
                {
                    return other;
                }
            }

            return null;
        }

        public int CountNearbyActiveWolves(Vector3 worldPosition, float radius, WolfUnitFacade excludeWolf)
        {
            float radSqr = radius * radius;
            int count = 0;
            for (int i = 0; i < _activeWolves.Count; i++)
            {
                WolfUnitFacade other = _activeWolves[i];
                if (other == null || other == excludeWolf || other.IsDead)
                {
                    continue;
                }

                Vector3 delta = other.Position - worldPosition;
                delta.y = 0f;
                if (delta.sqrMagnitude <= radSqr)
                {
                    count++;
                }
            }

            return count;
        }

        public void NotifyFeedingSlotVacated(InteractableTargetBase foodTarget, Vector3 vacatedSlotPosition, WolfUnitFacade leavingWolf)
        {
            if (foodTarget == null || foodTarget.IsDepleted)
            {
                return;
            }

            WolfUnitFacade bestWaiter = null;
            float bestDistSqr = float.PositiveInfinity;

            for (int i = 0; i < _activeWolves.Count; i++)
            {
                WolfUnitFacade candidate = _activeWolves[i];
                if (candidate == null || candidate == leavingWolf || candidate.IsDead || !candidate.CanClaimVacatedFoodSlot(foodTarget))
                {
                    continue;
                }

                Vector3 delta = candidate.Position - vacatedSlotPosition;
                delta.y = 0f;
                float distSqr = delta.sqrMagnitude;
                if (distSqr < bestDistSqr)
                {
                    bestDistSqr = distSqr;
                    bestWaiter = candidate;
                }
            }

            if (bestWaiter != null)
            {
                bestWaiter.ClaimVacatedFoodSlot(vacatedSlotPosition);
            }
        }

        public bool TryFindLeastCrowdedFoodSlot(InteractableTargetBase foodTarget, WolfUnitFacade requester, out Vector3 bestSlot)
        {
            bestSlot = Vector3.zero;
            if (foodTarget == null || foodTarget.IsDepleted)
            {
                return false;
            }

            const int samples = 10;
            Vector3 center = foodTarget.Position;
            float ringRadius = foodTarget.InteractionRadius;
            float baseAngleOffset = (float)(_rng.NextDouble() * Math.PI * 2.0);
            float bestScore = float.NegativeInfinity;
            bool found = false;

            for (int s = 0; s < samples; s++)
            {
                float angle = baseAngleOffset + (Mathf.PI * 2f * s) / samples;
                Vector3 candidate = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ringRadius;
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 1.8f, NavMesh.AllAreas))
                {
                    continue;
                }

                float minNeighborDistSqr = 999f;
                for (int i = 0; i < _activeWolves.Count; i++)
                {
                    WolfUnitFacade other = _activeWolves[i];
                    if (other == null || other == requester || other.IsDead || !other.IsCurrentlyEating)
                    {
                        continue;
                    }

                    Vector3 d = other.Position - hit.position;
                    d.y = 0f;
                    if (d.sqrMagnitude < minNeighborDistSqr)
                    {
                        minNeighborDistSqr = d.sqrMagnitude;
                    }
                }

                // Prefer slots that are open (far from eating wolves) and close to requester
                Vector3 toReq = hit.position - requester.Position;
                toReq.y = 0f;
                float score = Mathf.Sqrt(minNeighborDistSqr) * 2.4f - toReq.magnitude * 0.45f;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestSlot = hit.position;
                    found = true;
                }
            }

            return found;
        }

        public void SpawnOrderMarker(Vector3 worldPosition)
        {
            Vector3 markerPos = worldPosition + Vector3.up * 0.08f;
            OrderMarkerView marker = _markerPool.Spawn(markerPos, Quaternion.identity);
            marker.Initialize(ReturnMarkerToPool);
        }

        private void ReturnMarkerToPool(OrderMarkerView marker)
        {
            _markerPool.Despawn(marker);
        }

        private Vector3 GetRandomSpawnPosition()
        {
            const float minSpacing = 1.95f;
            const float minSpacingSqr = minSpacing * minSpacing;
            float baseRadius = Mathf.Max(3.5f, _spawnSettings.Balance.SpawnSpreadRadius);

            Vector3 bestCandidate = Algorithms.SampleNavMeshOrFallback(_spawnCenter, _spawnCenter);
            float bestMinNeighborDistSqr = -1f;

            // Expand search rings when the center gets crowded so bulk +5 spawns never overlap
            // and never catapult wolves spinning across the map
            for (int ring = 0; ring < 4; ring++)
            {
                float ringRadius = baseRadius + ring * 3.8f;
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    double angle = _rng.NextDouble() * Math.PI * 2.0;
                    float dist = (float)Math.Sqrt(_rng.NextDouble()) * ringRadius;
                    Vector3 desired = _spawnCenter + new Vector3(Mathf.Cos((float)angle) * dist, 0f, Mathf.Sin((float)angle) * dist);
                    if (!NavMesh.SamplePosition(desired, out NavMeshHit hit, 3.0f, NavMesh.AllAreas))
                    {
                        continue;
                    }

                    Vector3 candidate = Algorithms.PullAwayFromNavMeshEdge(hit.position, 1.15f);
                    float nearestSqr = FindNearestWolfOrCorpseDistSqr(candidate);
                    if (nearestSqr >= minSpacingSqr)
                    {
                        return candidate;
                    }

                    if (nearestSqr > bestMinNeighborDistSqr)
                    {
                        bestMinNeighborDistSqr = nearestSqr;
                        bestCandidate = candidate;
                    }
                }
            }

            return bestCandidate;
        }

        private float FindNearestWolfOrCorpseDistSqr(Vector3 point)
        {
            float minSqr = float.PositiveInfinity;

            for (int i = 0; i < _activeWolves.Count; i++)
            {
                WolfUnitFacade w = _activeWolves[i];
                if (w == null) continue;
                Vector3 d = w.Position - point;
                d.y = 0f;
                if (d.sqrMagnitude < minSqr) minSqr = d.sqrMagnitude;
            }

            for (int i = 0; i < _persistedCorpses.Count; i++)
            {
                WolfUnitFacade c = _persistedCorpses[i];
                if (c == null) continue;
                Vector3 d = c.Position - point;
                d.y = 0f;
                if (d.sqrMagnitude < minSqr) minSqr = d.sqrMagnitude;
            }

            return minSqr;
        }

        private void NotifyPoolStatsChanged()
        {
            OnPoolStatsChanged?.Invoke(_wolfPool.ActiveCount, _wolfPool.PooledCount);
        }
    }
}
