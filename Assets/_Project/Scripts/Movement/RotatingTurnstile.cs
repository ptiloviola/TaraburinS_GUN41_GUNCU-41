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
        private const float HeadOnRecoilMinClosingSpeed = 2.8f;
        private const float MaxBladeCullRadiusSqr = 64f;
        private const float CarvingActivationRadiusSqr = 196f; // 14m around turnstile hub
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        [SerializeField] private Transform _rotorTransform;
        [SerializeField] private Transform[] _bladeTransforms;
        [SerializeField] private float _fallbackRotationSpeedDegPerSec = 20f;

        private WolfSpawnerService _spawnerService;
        private RuntimeBalanceService _balanceService;
        private NavMeshObstacle[] _bladeObstacles;
        private bool _bladesCarvingActive;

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

            if (_bladeTransforms != null && _bladeTransforms.Length > 0)
            {
                _bladeObstacles = new NavMeshObstacle[_bladeTransforms.Length];
                for (int i = 0; i < _bladeTransforms.Length; i++)
                {
                    Transform blade = _bladeTransforms[i];
                    if (blade == null) continue;
                    NavMeshObstacle obs = blade.GetComponent<NavMeshObstacle>();
                    if (obs != null)
                    {
                        obs.carvingMoveThreshold = 0.50f;
                        obs.carvingTimeToStationary = 0.15f;
                        obs.carving = false;
                        _bladeObstacles[i] = obs;
                    }
                }
            }

            _bladesCarvingActive = false;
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

            UpdateProximityBladeCarving();

            float spinDir = Mathf.Abs(speedDegPerSec) > 0.001f ? Mathf.Sign(speedDegPerSec) : 1f;
            SweepOverlappingLiveWolves(speedDegPerSec, spinDir);
            PushOverlappingCorpses(spinDir);
        }

        private void UpdateProximityBladeCarving()
        {
            if (_bladeObstacles == null || _bladeObstacles.Length == 0 || _spawnerService == null)
            {
                return;
            }

            bool shouldCarve = false;
            Vector3 hubPos = _rotorTransform.position;
            IReadOnlyList<WolfUnitFacade> wolves = _spawnerService.ActiveWolves;
            if (wolves != null)
            {
                for (int i = 0; i < wolves.Count; i++)
                {
                    WolfUnitFacade wolf = wolves[i];
                    if (wolf == null || wolf.IsDead || !wolf.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    Vector3 toWolf = wolf.Position - hubPos;
                    toWolf.y = 0f;
                    if (toWolf.sqrMagnitude <= CarvingActivationRadiusSqr)
                    {
                        shouldCarve = true;
                        break;
                    }

                    MoveAgent agent = wolf.GroupAgent != null ? wolf.GroupAgent.MoveAgent : null;
                    if (agent != null && agent.HasActiveDestination)
                    {
                        Vector3 toGoal = agent.FinalDestination - hubPos;
                        toGoal.y = 0f;
                        if (toGoal.sqrMagnitude <= CarvingActivationRadiusSqr)
                        {
                            shouldCarve = true;
                            break;
                        }
                    }
                }
            }

            if (shouldCarve != _bladesCarvingActive)
            {
                _bladesCarvingActive = shouldCarve;
                for (int i = 0; i < _bladeObstacles.Length; i++)
                {
                    if (_bladeObstacles[i] != null)
                    {
                        _bladeObstacles[i].carving = shouldCarve;
                    }
                }
            }
        }

        private void SweepOverlappingLiveWolves(float speedDegPerSec, float spinDir)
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
            float angularRadPerSec = speedDegPerSec * Mathf.Deg2Rad;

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
                        MoveAgent moveAgent = wolf.GroupAgent.MoveAgent;
                        // Guide live wolves cleanly along the spinning blade's open pocket
                        moveAgent.ApplySeparationOffset(push + tangentHint * (push.magnitude * 0.35f));

                        // High-speed head-on impact against an oncoming spinning blade triggers controlled recoil
                        Vector3 bladeVelocity = Vector3.Cross(Vector3.up * angularRadPerSec, radiusVec);
                        Vector3 pushDir = push.sqrMagnitude > 0.0001f ? push.normalized : tangentHint;
                        Vector3 wolfFwd = moveAgent.Forward;
                        wolfFwd.y = 0f;
                        if (wolfFwd.sqrMagnitude > 0.001f && bladeVelocity.sqrMagnitude > 0.25f)
                        {
                            wolfFwd.Normalize();
                            bool frontalHit = Vector3.Dot(wolfFwd, pushDir) < -0.30f;
                            bool oncomingBlade = Vector3.Dot(bladeVelocity.normalized, wolfFwd) < -0.30f;
                            float closingSpeed = Vector3.Dot(bladeVelocity - moveAgent.Velocity, pushDir);
                            if (frontalHit && oncomingBlade && closingSpeed >= HeadOnRecoilMinClosingSpeed)
                            {
                                wolf.TriggerImpactRecoil(pushDir, closingSpeed);
                            }
                        }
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
