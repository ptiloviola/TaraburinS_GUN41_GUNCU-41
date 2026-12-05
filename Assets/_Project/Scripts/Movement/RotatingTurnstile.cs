using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Units;
using Zenject;

namespace WolfPack.Movement
{
    public sealed class RotatingTurnstile : MonoBehaviour
    {
        private const float CorpseBodyRadius = 0.72f;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        [SerializeField] private Transform _rotorTransform;
        [SerializeField] private Transform[] _bladeTransforms;
        [SerializeField] private float _rotationSpeedDegPerSec = 32f;

        private WolfSpawnerService _spawnerService;

        [Inject]
        public void Construct(WolfSpawnerService spawnerService)
        {
            _spawnerService = spawnerService;
        }

        private void Awake()
        {
            if (_rotorTransform == null)
            {
                _rotorTransform = transform;
            }
        }

        private void Update()
        {
            float deltaAngle = _rotationSpeedDegPerSec * Time.deltaTime;
            _rotorTransform.Rotate(0f, deltaAngle, 0f, Space.Self);

            PushOverlappingCorpses();
        }

        private void PushOverlappingCorpses()
        {
            if (_spawnerService == null || _bladeTransforms == null || _bladeTransforms.Length == 0)
            {
                return;
            }

            IReadOnlyList<WolfUnitFacade> corpses = _spawnerService.PersistedCorpses;
            if (corpses == null || corpses.Count == 0)
            {
                return;
            }

            Vector3 hubPos = _rotorTransform.position;
            float spinDir = Mathf.Sign(_rotationSpeedDegPerSec);

            for (int b = 0; b < _bladeTransforms.Length; b++)
            {
                Transform blade = _bladeTransforms[b];
                if (blade == null)
                {
                    continue;
                }

                for (int i = 0; i < corpses.Count; i++)
                {
                    WolfUnitFacade corpse = corpses[i];
                    if (corpse == null || !corpse.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    Transform corpseTransform = corpse.transform;
                    Vector3 radiusVec = corpseTransform.position - hubPos;
                    radiusVec.y = 0f;
                    Vector3 tangentHint = radiusVec.sqrMagnitude > 0.001f
                        ? Vector3.Cross(Vector3.up * spinDir, radiusVec).normalized
                        : Vector3.zero;

                    if (Algorithms.PushPointOutOfOrientedBoxXZ(
                            blade,
                            UnitCubeHalfExtents,
                            corpseTransform.position,
                            CorpseBodyRadius,
                            tangentHint,
                            out Vector3 push))
                    {
                        Vector3 pushedPos = corpseTransform.position + push;
                        if (NavMesh.SamplePosition(pushedPos, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                        {
                            pushedPos.y = hit.position.y;
                        }

                        corpseTransform.position = pushedPos;
                        corpseTransform.Rotate(0f, spinDir * push.magnitude * 32f, 0f, Space.World);
                    }
                }
            }
        }
    }
}
