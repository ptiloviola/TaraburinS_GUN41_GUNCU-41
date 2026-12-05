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
        private readonly WolfUnitConfig _wolfConfig;
        private readonly CrowdSteeringSystem _crowdSteeringSystem;
        private readonly List<WolfUnitFacade> _activeWolves = new List<WolfUnitFacade>();
        private readonly List<MoveAgent> _activeMoveAgentsBuffer = new List<MoveAgent>();
        private readonly Vector3 _spawnCenter;
        private readonly System.Random _rng = new System.Random(42);
        private float _duelCheckTimer;

        public event Action<int, int> OnPoolStatsChanged;
        public event Action<WolfUnitFacade> OnWolfDespawned;

        public IReadOnlyList<WolfUnitFacade> ActiveWolves => _activeWolves;
        public int ActiveCount => _wolfPool.ActiveCount;
        public int PooledCount => _wolfPool.PooledCount;

        public WolfSpawnerService(
            ComponentPool<WolfUnitFacade> wolfPool,
            ComponentPool<OrderMarkerView> markerPool,
            PackSpawnSettings spawnSettings,
            WolfUnitConfig wolfConfig,
            CrowdSteeringSystem crowdSteeringSystem,
            Vector3 spawnCenter)
        {
            _wolfPool = wolfPool ?? throw new ArgumentNullException(nameof(wolfPool));
            _markerPool = markerPool ?? throw new ArgumentNullException(nameof(markerPool));
            _spawnSettings = spawnSettings != null ? spawnSettings : throw new ArgumentNullException(nameof(spawnSettings));
            _wolfConfig = wolfConfig != null ? wolfConfig : throw new ArgumentNullException(nameof(wolfConfig));
            _crowdSteeringSystem = crowdSteeringSystem ?? throw new ArgumentNullException(nameof(crowdSteeringSystem));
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

            _crowdSteeringSystem.Tick(_activeMoveAgentsBuffer, dt, Time.time);
            TickRivalryDuels(dt);
        }

        private void TickRivalryDuels(float deltaTime)
        {
            WolfBalanceData balance = _wolfConfig.Balance;
            float interval = balance.DuelCheckInterval > 0.1f ? balance.DuelCheckInterval : 1.0f;
            _duelCheckTimer -= deltaTime;
            if (_duelCheckTimer > 0f)
            {
                return;
            }

            _duelCheckTimer = interval;

            float maxDiff = Mathf.Max(1f, balance.RivalryMaxRankDiff);
            float triggerDistSqr = balance.DuelTriggerDistance * balance.DuelTriggerDistance;
            int count = _activeWolves.Count;

            for (int i = 0; i < count; i++)
            {
                WolfUnitFacade wolfA = _activeWolves[i];
                if (!wolfA.CanParticipateInDuel)
                {
                    continue;
                }

                for (int j = i + 1; j < count; j++)
                {
                    WolfUnitFacade wolfB = _activeWolves[j];
                    if (!wolfB.CanParticipateInDuel)
                    {
                        continue;
                    }

                    float rankDiff = Mathf.Abs(wolfA.Dominance - wolfB.Dominance);
                    if (rankDiff > maxDiff)
                    {
                        continue;
                    }

                    Vector3 delta = wolfA.Position - wolfB.Position;
                    delta.y = 0f;
                    if (delta.sqrMagnitude > triggerDistSqr)
                    {
                        continue;
                    }

                    // Closer ranks -> higher probability of rivalry clash
                    float closeness = 1f - (rankDiff / maxDiff);
                    float chance = balance.DuelChancePerCheck * (0.35f + 0.65f * closeness);
                    if (_rng.NextDouble() < chance)
                    {
                        bool aWins = _rng.NextDouble() < 0.5;
                        wolfA.StartDuel(wolfB, aWins);
                        wolfB.StartDuel(wolfA, !aWins);
                        break;
                    }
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
