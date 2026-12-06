using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Pooling;
using Zenject;

namespace WolfPack.Units.WorldTargets
{
    public sealed class WorldTargetsSpawnerService : IInitializable, ILateTickable
    {
        private readonly ComponentPool<AttackTargetView> _attackTargetPool;
        private readonly ComponentPool<ResourcePointView> _resourcePointPool;
        private readonly WorldTargetsSettings _settings;
        private readonly Camera _sceneCamera;
        private readonly List<AttackTargetView> _activeAttackTargets = new List<AttackTargetView>();
        private readonly List<ResourcePointView> _activeResourcePoints = new List<ResourcePointView>();
        private readonly System.Random _rng = new System.Random(777);

        public event Action<int, int> OnTargetsCountChanged;

        public IReadOnlyList<AttackTargetView> ActiveAttackTargetList => _activeAttackTargets;
        public int ActiveAttackTargets => _attackTargetPool.ActiveCount;
        public int ActiveResourcePoints => _resourcePointPool.ActiveCount;

        public WorldTargetsSpawnerService(
            ComponentPool<AttackTargetView> attackTargetPool,
            ComponentPool<ResourcePointView> resourcePointPool,
            WorldTargetsSettings settings,
            Camera sceneCamera)
        {
            _attackTargetPool = attackTargetPool ?? throw new ArgumentNullException(nameof(attackTargetPool));
            _resourcePointPool = resourcePointPool ?? throw new ArgumentNullException(nameof(resourcePointPool));
            _settings = settings != null ? settings : throw new ArgumentNullException(nameof(settings));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
        }

        public void Initialize()
        {
            WorldTargetsBalanceData balance = _settings.Balance;
            _attackTargetPool.Prewarm(Mathf.Max(balance.TargetPrewarmCount, balance.InitialAttackTargets));
            _resourcePointPool.Prewarm(Mathf.Max(balance.TargetPrewarmCount, balance.InitialResourcePoints));

            for (int i = 0; i < balance.InitialAttackTargets; i++)
            {
                SpawnRandomAttackTarget();
            }

            for (int i = 0; i < balance.InitialResourcePoints; i++)
            {
                SpawnRandomResourcePoint();
            }
        }

        public void LateTick()
        {
            if (_sceneCamera == null)
            {
                return;
            }

            Quaternion camRot = _sceneCamera.transform.rotation;
            for (int i = 0; i < _activeAttackTargets.Count; i++)
            {
                _activeAttackTargets[i]?.SyncHealthBarBillboard(camRot);
            }

            for (int i = 0; i < _activeResourcePoints.Count; i++)
            {
                _activeResourcePoints[i]?.SyncHealthBarBillboard(camRot);
            }
        }

        public void SpawnRandomAttackTarget()
        {
            WorldTargetsBalanceData balance = _settings.Balance;
            Vector3 pos = FindValidRandomNavMeshPosition(balance.SpawnAreaHalfExtents);
            AttackTargetView target = _attackTargetPool.Spawn(pos, Quaternion.identity);
            target.Initialize(
                _sceneCamera,
                balance.AttackTargetMaxHealth,
                balance.AttackTargetInteractionRadius,
                HandleTargetDepleted);
            _activeAttackTargets.Add(target);
            NotifyChanged();
        }

        public void SpawnRandomResourcePoint()
        {
            WorldTargetsBalanceData balance = _settings.Balance;
            Vector3 pos = FindValidRandomNavMeshPosition(balance.SpawnAreaHalfExtents);
            ResourcePointView resource = _resourcePointPool.Spawn(pos, Quaternion.identity);
            resource.Initialize(
                _sceneCamera,
                balance.ResourcePointMaxHealth,
                balance.ResourcePointInteractionRadius,
                HandleTargetDepleted);
            _activeResourcePoints.Add(resource);
            NotifyChanged();
        }

        public AttackTargetView FindNearestAttackTarget(Vector3 fromPosition, float maxRange)
        {
            float bestSqr = maxRange * maxRange;
            AttackTargetView nearest = null;

            for (int i = 0; i < _activeAttackTargets.Count; i++)
            {
                AttackTargetView candidate = _activeAttackTargets[i];
                if (candidate == null || candidate.IsDepleted)
                {
                    continue;
                }

                Vector3 delta = candidate.Position - fromPosition;
                delta.y = 0f;
                float sqr = delta.sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    nearest = candidate;
                }
            }

            return nearest;
        }

        private void HandleTargetDepleted(InteractableTargetBase target)
        {
            if (target is AttackTargetView attackTarget)
            {
                _activeAttackTargets.Remove(attackTarget);
                _attackTargetPool.Despawn(attackTarget);
                NotifyChanged();
            }
            else if (target is ResourcePointView resourcePoint)
            {
                _activeResourcePoints.Remove(resourcePoint);
                _resourcePointPool.Despawn(resourcePoint);
                NotifyChanged();
            }
        }

        private Vector3 FindValidRandomNavMeshPosition(Vector2 halfExtents)
        {
            const int maxAttempts = 20;
            for (int i = 0; i < maxAttempts; i++)
            {
                float x = ((float)_rng.NextDouble() * 2f - 1f) * halfExtents.x;
                float z = ((float)_rng.NextDouble() * 2f - 1f) * halfExtents.y;
                Vector3 candidate = new Vector3(x, 0f, z);

                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                {
                    return hit.position;
                }
            }

            return Vector3.zero;
        }

        private void NotifyChanged()
        {
            OnTargetsCountChanged?.Invoke(_attackTargetPool.ActiveCount, _resourcePointPool.ActiveCount);
        }
    }
}
