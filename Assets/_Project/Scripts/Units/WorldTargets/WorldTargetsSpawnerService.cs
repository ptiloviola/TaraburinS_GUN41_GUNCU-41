using System;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Pooling;
using Zenject;

namespace WolfPack.Units.WorldTargets
{
    public sealed class WorldTargetsSpawnerService : IInitializable
    {
        private readonly ComponentPool<AttackTargetView> _attackTargetPool;
        private readonly ComponentPool<ResourcePointView> _resourcePointPool;
        private readonly Camera _sceneCamera;
        private readonly Vector2 _spawnAreaHalfExtents;
        private readonly int _initialAttackTargets;
        private readonly int _initialResourcePoints;
        private readonly System.Random _rng = new System.Random(777);

        public event Action<int, int> OnTargetsCountChanged;

        public int ActiveAttackTargets => _attackTargetPool.ActiveCount;
        public int ActiveResourcePoints => _resourcePointPool.ActiveCount;

        public WorldTargetsSpawnerService(
            ComponentPool<AttackTargetView> attackTargetPool,
            ComponentPool<ResourcePointView> resourcePointPool,
            Camera sceneCamera,
            Vector2 spawnAreaHalfExtents,
            int initialAttackTargets,
            int initialResourcePoints)
        {
            _attackTargetPool = attackTargetPool ?? throw new ArgumentNullException(nameof(attackTargetPool));
            _resourcePointPool = resourcePointPool ?? throw new ArgumentNullException(nameof(resourcePointPool));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
            _spawnAreaHalfExtents = spawnAreaHalfExtents;
            _initialAttackTargets = Mathf.Max(0, initialAttackTargets);
            _initialResourcePoints = Mathf.Max(0, initialResourcePoints);
        }

        public void Initialize()
        {
            _attackTargetPool.Prewarm(Mathf.Max(4, _initialAttackTargets));
            _resourcePointPool.Prewarm(Mathf.Max(4, _initialResourcePoints));

            for (int i = 0; i < _initialAttackTargets; i++)
            {
                SpawnRandomAttackTarget();
            }

            for (int i = 0; i < _initialResourcePoints; i++)
            {
                SpawnRandomResourcePoint();
            }
        }

        public void SpawnRandomAttackTarget()
        {
            Vector3 pos = FindValidRandomNavMeshPosition();
            AttackTargetView target = _attackTargetPool.Spawn(pos, Quaternion.identity);
            target.Initialize(_sceneCamera, HandleTargetDepleted);
            NotifyChanged();
        }

        public void SpawnRandomResourcePoint()
        {
            Vector3 pos = FindValidRandomNavMeshPosition();
            ResourcePointView resource = _resourcePointPool.Spawn(pos, Quaternion.identity);
            resource.Initialize(_sceneCamera, HandleTargetDepleted);
            NotifyChanged();
        }

        private void HandleTargetDepleted(InteractableTargetBase target)
        {
            if (target is AttackTargetView attackTarget)
            {
                _attackTargetPool.Despawn(attackTarget);
                NotifyChanged();
            }
            else if (target is ResourcePointView resourcePoint)
            {
                _resourcePointPool.Despawn(resourcePoint);
                NotifyChanged();
            }
        }

        private Vector3 FindValidRandomNavMeshPosition()
        {
            const int maxAttempts = 20;
            for (int i = 0; i < maxAttempts; i++)
            {
                float x = ((float)_rng.NextDouble() * 2f - 1f) * _spawnAreaHalfExtents.x;
                float z = ((float)_rng.NextDouble() * 2f - 1f) * _spawnAreaHalfExtents.y;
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
