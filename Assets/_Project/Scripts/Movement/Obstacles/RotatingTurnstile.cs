using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using Zenject;

namespace WolfPack.Movement
{
    public sealed class RotatingTurnstile : MonoBehaviour
    {
        private const float CorpseBodyRadius = 0.72f;
        private const float LiveWolfBodyRadius = 0.62f;
        private const float HeadOnRecoilMinClosingSpeed = 2.8f;
        private const float BladeCarvingMoveThreshold = 0.50f;
        private const float BladeCarvingStationaryTime = 0.15f;
        private const float DefaultBladeRadius = 5.5f;
        private const float MinBladeRadius = 2.5f;
        private const float CullRadiusMargin = 2.2f;
        private const float CarvingActivationMargin = 9.5f;
        private const float CarvingProbeIntervalSeconds = 0.15f;
        private const float LiveWolfTangentGuideFactor = 0.35f;
        private const float HeadOnAlignmentDotThreshold = -0.30f;
        private const float MinBladeSpeedSqrForRecoil = 0.25f;
        private const float CorpseSpinDegreesPerMeter = 32f;
        private const float CorpseSampleMaxDistance = 2.5f;
        private const int TurnstileRngSeedBase = 7919;
        private const int TurnstileRngSlotStride = 1009;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        [SerializeField] private Transform _rotorTransform;
        [SerializeField] private Transform[] _bladeTransforms;
        [SerializeField] private int _turnstileSlotIndex;
        [SerializeField] private float _fallbackRotationSpeedDegPerSec = 20f;

        private WolfSpawnerService _spawnerService;
        private RuntimeBalanceService _balanceService;
        private PackVfxService _vfxService;
        private DynamicObstacleRegistry _obstacleRegistry;
        private float _currentSpeedDegPerSec;
        private TurnstileBloodSmearController _bloodSmearController;
        private NavMeshObstacle[] _bladeObstacles;
        private bool _bladesCarvingActive;
        private float _maxBladeRadius = DefaultBladeRadius;
        private float _bladeCullRadiusSqr;
        private float _carvingActivationRadiusSqr;
        private float _carvingProbeTimer;

        public int TurnstileSlotIndex => _turnstileSlotIndex;
        public Transform RotorTransform => _rotorTransform != null ? _rotorTransform : transform;
        public Transform[] BladeTransforms => _bladeTransforms;
        public float MaxBladeRadius => _maxBladeRadius;
        public float CurrentSpeedDegPerSec => _currentSpeedDegPerSec;

        [Inject]
        public void Construct(
            RuntimeBalanceService balanceService,
            [Inject(Optional = true)] WolfSpawnerService spawnerService = null,
            [Inject(Optional = true)] PackVfxService vfxService = null,
            [Inject(Optional = true)] DynamicObstacleRegistry obstacleRegistry = null)
        {
            _spawnerService = spawnerService;
            _balanceService = balanceService;
            _vfxService = vfxService;
            _obstacleRegistry = obstacleRegistry;
            if (isActiveAndEnabled)
            {
                _obstacleRegistry?.Register(this);
            }
        }

        private void OnEnable()
        {
            _obstacleRegistry?.Register(this);
        }

        private void OnDisable()
        {
            _obstacleRegistry?.Unregister(this);
        }

        private void Awake()
        {
            if (_rotorTransform == null)
            {
                _rotorTransform = transform;
            }

            float detectedMaxHalfLength = DefaultBladeRadius;
            if (_bladeTransforms != null && _bladeTransforms.Length > 0)
            {
                _bladeObstacles = new NavMeshObstacle[_bladeTransforms.Length];
                for (int i = 0; i < _bladeTransforms.Length; i++)
                {
                    Transform blade = _bladeTransforms[i];
                    if (blade == null) continue;

                    Vector3 lossy = blade.lossyScale;
                    float halfLen = Mathf.Max(Mathf.Abs(lossy.x), Mathf.Abs(lossy.z)) * 0.5f;
                    if (halfLen > detectedMaxHalfLength)
                    {
                        detectedMaxHalfLength = halfLen;
                    }

                    NavMeshObstacle obs = blade.GetComponent<NavMeshObstacle>();
                    if (obs != null)
                    {
                        obs.carvingMoveThreshold = BladeCarvingMoveThreshold;
                        obs.carvingTimeToStationary = BladeCarvingStationaryTime;
                        obs.carving = false;
                        _bladeObstacles[i] = obs;
                    }
                }
            }

            _maxBladeRadius = Mathf.Max(MinBladeRadius, detectedMaxHalfLength);
            float cullRadius = _maxBladeRadius + CullRadiusMargin;
            float carveRadius = _maxBladeRadius + CarvingActivationMargin;
            _bladeCullRadiusSqr = cullRadius * cullRadius;
            _carvingActivationRadiusSqr = carveRadius * carveRadius;
            _bladesCarvingActive = false;
            _carvingProbeTimer = (_turnstileSlotIndex & 3) * 0.035f;
            _bloodSmearController = new TurnstileBloodSmearController(
                TurnstileRngSeedBase + _turnstileSlotIndex * TurnstileRngSlotStride + GetInstanceID());
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            float speedDegPerSec = _balanceService != null
                ? _balanceService.Environment.GetTurnstileSpeed(_turnstileSlotIndex)
                : _fallbackRotationSpeedDegPerSec;
            _currentSpeedDegPerSec = speedDegPerSec;

            if (Mathf.Abs(speedDegPerSec) > 0.001f)
            {
                _rotorTransform.Rotate(0f, speedDegPerSec * dt, 0f, Space.Self);
            }

            _carvingProbeTimer -= dt;
            if (_carvingProbeTimer <= 0f)
            {
                _carvingProbeTimer = CarvingProbeIntervalSeconds;
                UpdateProximityBladeCarving();
            }

            float spinDir = Mathf.Abs(speedDegPerSec) > 0.001f ? Mathf.Sign(speedDegPerSec) : 1f;
            SweepOverlappingLiveWolves(speedDegPerSec, spinDir, dt);
            PushOverlappingCorpses(spinDir);

            if (_balanceService != null && _vfxService != null)
            {
                _bloodSmearController.Tick(
                    _rotorTransform,
                    _maxBladeRadius,
                    speedDegPerSec,
                    spinDir,
                    dt,
                    in _balanceService.Vfx,
                    _vfxService);
            }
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
                    if (wolf == null || wolf.IsDead)
                    {
                        continue;
                    }

                    Vector3 wolfPos = wolf.Position;
                    float dx = wolfPos.x - hubPos.x;
                    float dz = wolfPos.z - hubPos.z;
                    if (dx * dx + dz * dz <= _carvingActivationRadiusSqr)
                    {
                        shouldCarve = true;
                        break;
                    }

                    MoveAgent agent = wolf.GroupAgent != null ? wolf.GroupAgent.MoveAgent : null;
                    if (agent != null && agent.HasActiveDestination)
                    {
                        Vector3 goal = agent.FinalDestination;
                        float gx = goal.x - hubPos.x;
                        float gz = goal.z - hubPos.z;
                        if (gx * gx + gz * gz <= _carvingActivationRadiusSqr)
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

        private void SweepOverlappingLiveWolves(float speedDegPerSec, float spinDir, float dt)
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
            int bladeCount = _bladeTransforms.Length;

            // Single outer pass over wolves: 95%+ of distant wolves are rejected in 2 multiplies before touching any blade
            for (int i = 0; i < wolves.Count; i++)
            {
                WolfUnitFacade wolf = wolves[i];
                if (wolf == null || wolf.IsDead)
                {
                    continue;
                }

                Vector3 wolfPos = wolf.Position;
                float rx = wolfPos.x - hubPos.x;
                float rz = wolfPos.z - hubPos.z;
                float radSqr = rx * rx + rz * rz;
                if (radSqr > _bladeCullRadiusSqr)
                {
                    continue;
                }

                Vector3 radiusVec = new Vector3(rx, 0f, rz);
                Vector3 tangentHint = radSqr > 0.001f
                    ? Vector3.Cross(Vector3.up * spinDir, radiusVec).normalized
                    : Vector3.zero;

                for (int b = 0; b < bladeCount; b++)
                {
                    Transform blade = _bladeTransforms[b];
                    if (blade == null) continue;

                    if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                            blade,
                            UnitCubeHalfExtents,
                            wolfPos,
                            LiveWolfBodyRadius,
                            tangentHint,
                            out Vector3 push))
                    {
                        MoveAgent moveAgent = wolf.GroupAgent.MoveAgent;
                        Vector3 bladeVelocity = Vector3.Cross(Vector3.up * angularRadPerSec, radiusVec);
                        Vector3 pushDir = push.sqrMagnitude > 0.0001f ? push.normalized : tangentHint;

                        moveAgent.ApplySeparationOffset(push + tangentHint * (push.magnitude * LiveWolfTangentGuideFactor));
                        if (pushDir.sqrMagnitude > 0.0001f)
                        {
                            moveAgent.ApplyDynamicObstacleDeflection(pushDir, bladeVelocity, dt);
                        }

                        Vector3 wolfFwd = moveAgent.Forward;
                        wolfFwd.y = 0f;
                        if (wolfFwd.sqrMagnitude > 0.001f && bladeVelocity.sqrMagnitude > MinBladeSpeedSqrForRecoil)
                        {
                            wolfFwd.Normalize();
                            bool frontalHit = Vector3.Dot(wolfFwd, pushDir) < HeadOnAlignmentDotThreshold;
                            bool oncomingBlade = Vector3.Dot(bladeVelocity.normalized, wolfFwd) < HeadOnAlignmentDotThreshold;
                            float closingSpeed = Vector3.Dot(bladeVelocity - moveAgent.Velocity, pushDir);
                            if (frontalHit && oncomingBlade && closingSpeed >= HeadOnRecoilMinClosingSpeed)
                            {
                                wolf.TriggerImpactRecoil(pushDir, closingSpeed);
                            }
                        }

                        wolfPos = wolf.Position;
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
            int bladeCount = _bladeTransforms.Length;

            for (int i = 0; i < corpses.Count; i++)
            {
                WolfUnitFacade corpse = corpses[i];
                if (corpse == null)
                {
                    continue;
                }

                Transform corpseTransform = corpse.transform;
                Vector3 corpsePos = corpseTransform.position;
                float rx = corpsePos.x - hubPos.x;
                float rz = corpsePos.z - hubPos.z;
                float radSqr = rx * rx + rz * rz;
                if (radSqr > _bladeCullRadiusSqr)
                {
                    continue;
                }

                Vector3 radiusVec = new Vector3(rx, 0f, rz);
                Vector3 tangentHint = radSqr > 0.001f
                    ? Vector3.Cross(Vector3.up * spinDir, radiusVec).normalized
                    : Vector3.zero;

                for (int b = 0; b < bladeCount; b++)
                {
                    Transform blade = _bladeTransforms[b];
                    if (blade == null) continue;

                    if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                            blade,
                            UnitCubeHalfExtents,
                            corpsePos,
                            CorpseBodyRadius,
                            tangentHint,
                            out Vector3 push))
                    {
                        Vector3 pushedPos = corpsePos + push;
                        if (NavMesh.SamplePosition(pushedPos, out NavMeshHit hit, CorpseSampleMaxDistance, NavMesh.AllAreas))
                        {
                            pushedPos.y = hit.position.y;
                        }

                        corpseTransform.position = pushedPos;
                        corpsePos = pushedPos;
                        corpseTransform.Rotate(0f, spinDir * push.magnitude * CorpseSpinDegreesPerMeter, 0f, Space.World);

                        if (_vfxService != null)
                        {
                            _bloodSmearController.ChargeArmFromWorldPoint(
                                _rotorTransform,
                                _maxBladeRadius,
                                pushedPos,
                                _vfxService.GetCurrentBloodColor(),
                                1.0f);
                        }
                    }
                }
            }
        }
    }
}
