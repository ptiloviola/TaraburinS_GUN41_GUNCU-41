using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Movement;
using WolfPack.Units.Vfx;
using Zenject;

namespace WolfPack.Units
{
    public sealed class WolfSpawnerService : IInitializable, ITickable, ILateTickable
    {
        private const int PathfindingIterationsPerFrame = 1500;
        private const int SpawnRngSeed = 42;
        private const float MinSpawnSpacingMeters = 1.95f;
        private const float MinSpawnSpreadRadius = 3.5f;
        private const int SpawnRingCount = 4;
        private const float SpawnRingStepMeters = 3.8f;
        private const int SpawnAttemptsPerRing = 10;
        private const float SpawnNavMeshSampleRadius = 3.0f;
        private const float SpawnEdgePullClearance = 1.15f;

        private readonly ComponentPool<WolfUnitFacade> _wolfPool;
        private readonly PackSpawnSettings _spawnSettings;
        private readonly RuntimeBalanceService _balanceService;
        private readonly CrowdSteeringSystem _crowdSteeringSystem;
        private readonly PackRivalryDuelService _rivalryDuelService;
        private readonly PackVfxService _vfxService;
        private readonly PerformanceTelemetryService _telemetryService;
        private readonly Camera _sceneCamera;
        private readonly List<WolfUnitFacade> _activeWolves = new List<WolfUnitFacade>();
        private readonly List<WolfUnitFacade> _persistedCorpses = new List<WolfUnitFacade>();
        private readonly List<MoveAgent> _activeMoveAgentsBuffer = new List<MoveAgent>();
        private readonly List<WolfUnitFacade> _despawnBuffer = new List<WolfUnitFacade>();
        private readonly Vector3 _spawnCenter;
        private readonly System.Random _rng = new System.Random(SpawnRngSeed);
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
            PackSpawnSettings spawnSettings,
            RuntimeBalanceService balanceService,
            CrowdSteeringSystem crowdSteeringSystem,
            PackRivalryDuelService rivalryDuelService,
            PackVfxService vfxService,
            PerformanceTelemetryService telemetryService,
            Camera sceneCamera,
            Vector3 spawnCenter)
        {
            _wolfPool = wolfPool ?? throw new ArgumentNullException(nameof(wolfPool));
            _spawnSettings = spawnSettings != null ? spawnSettings : throw new ArgumentNullException(nameof(spawnSettings));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _crowdSteeringSystem = crowdSteeringSystem ?? throw new ArgumentNullException(nameof(crowdSteeringSystem));
            _rivalryDuelService = rivalryDuelService ?? throw new ArgumentNullException(nameof(rivalryDuelService));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
            _spawnCenter = spawnCenter;
        }

        public void Initialize()
        {
            NavMesh.pathfindingIterationsPerFrame = PathfindingIterationsPerFrame;
            _keepCorpsesAsObstacles = _balanceService.Wolf.KeepCorpsesAsObstaclesByDefault;
            PackSpawnBalanceData balance = _spawnSettings.Balance;
            _wolfPool.Prewarm(Mathf.Max(balance.InitialPackSize, balance.PrewarmCount));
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

            _rivalryDuelService.Tick(_activeWolves, dt);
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

        private Vector3 GetRandomSpawnPosition()
        {
            const float minSpacingSqr = MinSpawnSpacingMeters * MinSpawnSpacingMeters;
            float baseRadius = Mathf.Max(MinSpawnSpreadRadius, _spawnSettings.Balance.SpawnSpreadRadius);

            Vector3 bestCandidate = NavMeshQueryHelper.SampleNavMeshOrFallback(_spawnCenter, _spawnCenter);
            float bestMinNeighborDistSqr = -1f;

            for (int ring = 0; ring < SpawnRingCount; ring++)
            {
                float ringRadius = baseRadius + ring * SpawnRingStepMeters;
                for (int attempt = 0; attempt < SpawnAttemptsPerRing; attempt++)
                {
                    double angle = _rng.NextDouble() * Math.PI * 2.0;
                    float dist = (float)Math.Sqrt(_rng.NextDouble()) * ringRadius;
                    Vector3 desired = _spawnCenter + new Vector3(Mathf.Cos((float)angle) * dist, 0f, Mathf.Sin((float)angle) * dist);
                    if (!NavMesh.SamplePosition(desired, out NavMeshHit hit, SpawnNavMeshSampleRadius, NavMesh.AllAreas))
                    {
                        continue;
                    }

                    Vector3 candidate = NavMeshQueryHelper.PullAwayFromNavMeshEdge(hit.position, SpawnEdgePullClearance);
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
