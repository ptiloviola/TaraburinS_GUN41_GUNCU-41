using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Movement;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Units
{
    public sealed class WolfSpawnerService : IInitializable, ITickable
    {
        private readonly ComponentPool<WolfUnitFacade> _wolfPool;
        private readonly ComponentPool<OrderMarkerView> _markerPool;
        private readonly PackSpawnSettings _spawnSettings;
        private readonly GroupMovementConfig _movementConfig;
        private readonly List<WolfUnitFacade> _activeWolves = new List<WolfUnitFacade>();
        private readonly List<MoveAgent> _activeMoveAgentsBuffer = new List<MoveAgent>();
        private readonly Vector3 _spawnCenter;
        private readonly System.Random _rng = new System.Random(42);
        private int _nextPriorityOffset;

        public event Action<int, int> OnPoolStatsChanged;
        public event Action<WolfUnitFacade> OnWolfDespawned;

        public IReadOnlyList<WolfUnitFacade> ActiveWolves => _activeWolves;
        public int ActiveCount => _wolfPool.ActiveCount;
        public int PooledCount => _wolfPool.PooledCount;

        public WolfSpawnerService(
            ComponentPool<WolfUnitFacade> wolfPool,
            ComponentPool<OrderMarkerView> markerPool,
            PackSpawnSettings spawnSettings,
            GroupMovementConfig movementConfig,
            Vector3 spawnCenter)
        {
            _wolfPool = wolfPool ?? throw new ArgumentNullException(nameof(wolfPool));
            _markerPool = markerPool ?? throw new ArgumentNullException(nameof(markerPool));
            _spawnSettings = spawnSettings != null ? spawnSettings : throw new ArgumentNullException(nameof(spawnSettings));
            _movementConfig = movementConfig != null ? movementConfig : throw new ArgumentNullException(nameof(movementConfig));
            _spawnCenter = spawnCenter;
        }

        public void Initialize()
        {
            PackSpawnBalanceData balance = _spawnSettings.Balance;
            _wolfPool.Prewarm(Mathf.Max(balance.InitialPackSize, balance.PrewarmCount));
            _markerPool.Prewarm(balance.MarkerPrewarmCount);
            SpawnWolves(balance.InitialPackSize);
        }

        public void Tick()
        {
            float dt = Time.deltaTime;
            _activeMoveAgentsBuffer.Clear();

            for (int i = 0; i < _activeWolves.Count; i++)
            {
                WolfUnitFacade wolf = _activeWolves[i];
                wolf.Tick(dt);
                _activeMoveAgentsBuffer.Add(wolf.GroupAgent.MoveAgent);
            }

            GroupMovementBalanceData moveBalance = _movementConfig.Balance;
            Algorithms.ApplyCrowdSeparation(
                _activeMoveAgentsBuffer,
                moveBalance.MinWolfSeparationDistance,
                moveBalance.CrowdSeparationStrength,
                dt);
        }

        public void SpawnWolves(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 pos = GetRandomSpawnPosition();
                Quaternion rot = Quaternion.Euler(0f, (float)(_rng.NextDouble() * 360.0), 0f);
                WolfUnitFacade wolf = _wolfPool.Spawn(pos, rot);
                wolf.GroupAgent.MoveAgent.SetAvoidancePriority(30 + (_nextPriorityOffset++ % 40));
                _activeWolves.Add(wolf);
            }

            NotifyPoolStatsChanged();
        }

        public void DespawnWolves(IReadOnlyList<WolfUnitFacade> wolves)
        {
            if (wolves == null || wolves.Count == 0)
            {
                return;
            }

            // Copy to avoid modifying caller's collection while notifying OnWolfDespawned
            WolfUnitFacade[] snapshot = new WolfUnitFacade[wolves.Count];
            for (int i = 0; i < wolves.Count; i++)
            {
                snapshot[i] = wolves[i];
            }

            for (int i = 0; i < snapshot.Length; i++)
            {
                WolfUnitFacade wolf = snapshot[i];
                if (wolf != null && _activeWolves.Remove(wolf))
                {
                    _wolfPool.Despawn(wolf);
                    OnWolfDespawned?.Invoke(wolf);
                }
            }

            NotifyPoolStatsChanged();
        }

        public void ResetPack()
        {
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
            double angle = _rng.NextDouble() * Math.PI * 2.0;
            float dist = (float)Math.Sqrt(_rng.NextDouble()) * _spawnSettings.Balance.SpawnSpreadRadius;
            Vector3 candidate = _spawnCenter + new Vector3(Mathf.Cos((float)angle) * dist, 0f, Mathf.Sin((float)angle) * dist);
            return Algorithms.SampleNavMeshOrFallback(candidate, _spawnCenter);
        }

        private void NotifyPoolStatsChanged()
        {
            OnPoolStatsChanged?.Invoke(_wolfPool.ActiveCount, _wolfPool.PooledCount);
        }
    }
}
