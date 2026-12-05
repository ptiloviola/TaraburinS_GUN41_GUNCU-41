using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Units;
using Zenject;

namespace WolfPack.Movement
{
    [RequireComponent(typeof(NavMeshObstacle))]
    public sealed class MovingObstacle : MonoBehaviour
    {
        private const float CorpseBodyRadius = 0.72f;
        private const float PushExtraClearance = 0.08f;

        [SerializeField] private Vector3 _moveAxis = Vector3.right;
        [SerializeField] private float _amplitude = 4f;
        [SerializeField] private float _speed = 1.2f;

        private WolfSpawnerService _spawnerService;
        private Collider _obstacleCollider;
        private Vector3 _origin;
        private Vector3 _previousPosition;
        private float _phase;

        [Inject]
        public void Construct(WolfSpawnerService spawnerService)
        {
            _spawnerService = spawnerService;
        }

        private void Awake()
        {
            _origin = transform.position;
            _previousPosition = _origin;
            _obstacleCollider = GetComponent<Collider>();
        }

        private void Update()
        {
            _phase += Time.deltaTime * _speed;
            float offset = Mathf.Sin(_phase) * _amplitude;
            Vector3 nextPosition = _origin + _moveAxis.normalized * offset;
            Vector3 moveDelta = nextPosition - _previousPosition;
            transform.position = nextPosition;
            _previousPosition = nextPosition;

            PushOverlappingCorpses(moveDelta);
        }

        private void PushOverlappingCorpses(Vector3 moveDelta)
        {
            if (_spawnerService == null || _obstacleCollider == null)
            {
                return;
            }

            IReadOnlyList<WolfUnitFacade> corpses = _spawnerService.PersistedCorpses;
            if (corpses == null || corpses.Count == 0)
            {
                return;
            }

            Bounds bounds = _obstacleCollider.bounds;
            float halfX = bounds.extents.x + CorpseBodyRadius;
            float halfZ = bounds.extents.z + CorpseBodyRadius;
            Vector3 center = bounds.center;

            Vector3 moveDir = moveDelta;
            moveDir.y = 0f;
            bool hasMoveDir = moveDir.sqrMagnitude > 0.00001f;
            if (hasMoveDir)
            {
                moveDir.Normalize();
            }

            for (int i = 0; i < corpses.Count; i++)
            {
                WolfUnitFacade corpse = corpses[i];
                if (corpse == null || !corpse.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Transform corpseTransform = corpse.transform;
                Vector3 pos = corpseTransform.position;
                float dx = pos.x - center.x;
                float dz = pos.z - center.z;

                if (Mathf.Abs(dx) >= halfX || Mathf.Abs(dz) >= halfZ)
                {
                    continue;
                }

                float penX = halfX - Mathf.Abs(dx);
                float penZ = halfZ - Mathf.Abs(dz);

                Vector3 push;
                if (penX < penZ)
                {
                    float signX = dx >= 0f ? 1f : -1f;
                    if (hasMoveDir && Mathf.Abs(moveDir.x) > 0.35f)
                    {
                        signX = moveDir.x >= 0f ? 1f : -1f;
                    }

                    push = new Vector3(signX * (penX + PushExtraClearance), 0f, 0f);
                }
                else
                {
                    float signZ = dz >= 0f ? 1f : -1f;
                    if (hasMoveDir && Mathf.Abs(moveDir.z) > 0.35f)
                    {
                        signZ = moveDir.z >= 0f ? 1f : -1f;
                    }

                    push = new Vector3(0f, 0f, signZ * (penZ + PushExtraClearance));
                }

                Vector3 pushedPos = pos + push;
                if (NavMesh.SamplePosition(pushedPos, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                {
                    pushedPos.y = hit.position.y;
                }

                corpseTransform.position = pushedPos;

                // Subtle spin as the obstacle shoves the corpse aside
                float spinSign = (i % 2 == 0) ? 1f : -1f;
                corpseTransform.Rotate(0f, spinSign * push.magnitude * 28f, 0f, Space.World);
            }
        }
    }
}
