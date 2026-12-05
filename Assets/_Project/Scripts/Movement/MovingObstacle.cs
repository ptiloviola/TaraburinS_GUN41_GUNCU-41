using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;
using Zenject;

namespace WolfPack.Movement
{
    [RequireComponent(typeof(NavMeshObstacle))]
    public sealed class MovingObstacle : MonoBehaviour
    {
        private const float CorpseBodyRadius = 0.72f;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        [SerializeField] private Vector3 _moveAxis = Vector3.right;
        [SerializeField] private float _amplitude = 4f;
        [SerializeField] private float _speed = 1.2f;

        private WolfSpawnerService _spawnerService;
        private RuntimeBalanceService _balanceService;
        private Vector3 _origin;
        private Vector3 _previousPosition;
        private float _phase;

        [Inject]
        public void Construct(WolfSpawnerService spawnerService, RuntimeBalanceService balanceService)
        {
            _spawnerService = spawnerService;
            _balanceService = balanceService;
        }

        private void Awake()
        {
            _origin = transform.position;
            _previousPosition = _origin;
        }

        private void Update()
        {
            float speedMult = _balanceService != null
                ? Mathf.Max(0f, _balanceService.Environment.MovingObstacleSpeedMultiplier)
                : 1f;
            _phase += Time.deltaTime * _speed * speedMult;
            float offset = Mathf.Sin(_phase) * _amplitude;
            Vector3 nextPosition = _origin + _moveAxis.normalized * offset;
            Vector3 moveDelta = nextPosition - _previousPosition;
            transform.position = nextPosition;
            _previousPosition = nextPosition;

            PushOverlappingCorpses(moveDelta);
        }

        private void PushOverlappingCorpses(Vector3 moveDelta)
        {
            if (_spawnerService == null)
            {
                return;
            }

            IReadOnlyList<WolfUnitFacade> corpses = _spawnerService.PersistedCorpses;
            if (corpses == null || corpses.Count == 0)
            {
                return;
            }

            Vector3 velocityHint = moveDelta.sqrMagnitude > 0.00001f ? moveDelta.normalized : Vector3.zero;

            for (int i = 0; i < corpses.Count; i++)
            {
                WolfUnitFacade corpse = corpses[i];
                if (corpse == null || !corpse.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Transform corpseTransform = corpse.transform;
                if (Algorithms.PushPointOutOfOrientedBoxXZ(
                        transform,
                        UnitCubeHalfExtents,
                        corpseTransform.position,
                        CorpseBodyRadius,
                        velocityHint,
                        out Vector3 push))
                {
                    Vector3 pushedPos = corpseTransform.position + push;
                    if (NavMesh.SamplePosition(pushedPos, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                    {
                        pushedPos.y = hit.position.y;
                    }

                    corpseTransform.position = pushedPos;
                    float spinSign = (i % 2 == 0) ? 1f : -1f;
                    corpseTransform.Rotate(0f, spinSign * push.magnitude * 28f, 0f, Space.World);
                }
            }
        }
    }
}
