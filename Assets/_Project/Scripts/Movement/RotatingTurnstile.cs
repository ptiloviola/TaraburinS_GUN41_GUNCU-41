using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;
using Zenject;

namespace WolfPack.Movement
{
    public sealed class RotatingTurnstile : MonoBehaviour
    {
        private const float CorpseBodyRadius = 0.72f;
        private const float LiveWolfBodyRadius = 0.62f;
        private const float MaxBladeCullRadiusSqr = 64f;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        [SerializeField] private Transform _rotorTransform;
        [SerializeField] private Transform[] _bladeTransforms;
        [SerializeField] private float _fallbackRotationSpeedDegPerSec = 20f;

        private WolfSpawnerService _spawnerService;
        private RuntimeBalanceService _balanceService;

        [Inject]
        public void Construct(WolfSpawnerService spawnerService, RuntimeBalanceService balanceService)
        {
            _spawnerService = spawnerService;
            _balanceService = balanceService;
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
            float speedDegPerSec = _balanceService != null
                ? _balanceService.Environment.TurnstileRotationSpeedDegPerSec
                : _fallbackRotationSpeedDegPerSec;

            if (Mathf.Abs(speedDegPerSec) > 0.001f)
            {
                float deltaAngle = speedDegPerSec * Time.deltaTime;
                _rotorTransform.Rotate(0f, deltaAngle, 0f, Space.Self);
            }

            float spinDir = Mathf.Abs(speedDegPerSec) > 0.001f ? Mathf.Sign(speedDegPerSec) : 1f;
            SweepOverlappingLiveWolves(spinDir);
            PushOverlappingCorpses(spinDir);
        }

        private void SweepOverlappingLiveWolves(float spinDir)
        {
            if (_spawnerService == null || _bladeTransforms == null || _bladeTransforms.Length == 0)
            {
                return;
            }

            IReadOnlyList<WolfUnitFacade> wolves = _spawnerService.ActiveWolves;
            if (wolves == null || wolves.Count == 0)
            {
                return;
            }

            Vector3 hubPos = _rotorTransform.position;

            for (int b = 0; b < _bladeTransforms.Length; b++)
            {
                Transform blade = _bladeTransforms[b];
                if (blade == null)
                {
                    continue;
                }

                for (int i = 0; i < wolves.Count; i++)
                {
                    WolfUnitFacade wolf = wolves[i];
                    if (wolf == null || wolf.IsDead || !wolf.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    Vector3 wolfPos = wolf.Position;
                    Vector3 radiusVec = wolfPos - hubPos;
                    radiusVec.y = 0f;
                    if (radiusVec.sqrMagnitude > MaxBladeCullRadiusSqr)
                    {
                        continue;
                    }

                    Vector3 tangentHint = radiusVec.sqrMagnitude > 0.001f
                        ? Vector3.Cross(Vector3.up * spinDir, radiusVec).normalized
                        : Vector3.zero;

                    if (Algorithms.PushPointOutOfOrientedBoxXZ(
                            blade,
                            UnitCubeHalfExtents,
                            wolfPos,
                            LiveWolfBodyRadius,
                            tangentHint,
                            out Vector3 push))
                    {
                        // Guide live wolves cleanly along the spinning blade's open pocket
                        wolf.GroupAgent.MoveAgent.ApplySeparationOffset(push + tangentHint * (push.magnitude * 0.35f));
                    }
                }
            }
        }

        private void PushOverlappingCorpses(float spinDir)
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
