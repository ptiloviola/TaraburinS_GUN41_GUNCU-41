using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using Zenject;

namespace WolfPack.Movement
{
    [RequireComponent(typeof(NavMeshObstacle))]
    public sealed class MovingObstacle : MonoBehaviour
    {
        private const float CorpseBodyRadius = 0.72f;
        private const float LiveWolfBodyRadius = 0.62f;
        private const float HeadOnRecoilMinClosingSpeed = 2.8f;
        private const float BroadPhaseMargin = 0.45f;
        private const float SmearPickupIntervalSeconds = 0.08f;
        private const float CorpseSampleMaxDistance = 2.5f;
        private const float CorpseSpinDegreesPerMeter = 28f;
        private const float HeadOnAlignmentDotThreshold = -0.30f;
        private const float MinObstacleSpeedSqrForRecoil = 0.25f;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        [SerializeField] private Vector3 _moveAxis = Vector3.right;
        [SerializeField] private float _amplitude = 4f;
        [SerializeField] private float _speed = 1.2f;

        private WolfSpawnerService _spawnerService;
        private RuntimeBalanceService _balanceService;
        private PackVfxService _vfxService;
        private CrowdSteeringSystem _crowdSteeringSystem;
        private DynamicObstacleRegistry _obstacleRegistry;
        private Vector3 _origin;
        private Vector3 _previousPosition;
        private Vector3 _currentVelocity;
        private float _phase;
        private float _smearCharge;
        private float _smearStepAccum;
        private float _smearPickupTimer;
        private float _liveBroadPhaseRadiusSqr;
        private float _corpseBroadPhaseRadiusSqr;
        private Color _smearColor;

        public Vector3 CurrentVelocity => _currentVelocity;

        [Inject]
        public void Construct(
            RuntimeBalanceService balanceService,
            [Inject(Optional = true)] WolfSpawnerService spawnerService = null,
            [Inject(Optional = true)] PackVfxService vfxService = null,
            [Inject(Optional = true)] CrowdSteeringSystem crowdSteeringSystem = null,
            [Inject(Optional = true)] DynamicObstacleRegistry obstacleRegistry = null)
        {
            _spawnerService = spawnerService;
            _balanceService = balanceService;
            _vfxService = vfxService;
            _crowdSteeringSystem = crowdSteeringSystem;
            _obstacleRegistry = obstacleRegistry;
            if (isActiveAndEnabled)
            {
                _crowdSteeringSystem?.RegisterDynamicObstacle(this);
                _obstacleRegistry?.Register(this);
            }
        }

        private void OnEnable()
        {
            _crowdSteeringSystem?.RegisterDynamicObstacle(this);
            _obstacleRegistry?.Register(this);
        }

        private void OnDisable()
        {
            _crowdSteeringSystem?.UnregisterDynamicObstacle(this);
            _obstacleRegistry?.Unregister(this);
        }

        private void Awake()
        {
            _origin = transform.position;
            _previousPosition = _origin;

            Vector3 lossy = transform.lossyScale;
            float halfDiag = Mathf.Sqrt(lossy.x * lossy.x + lossy.z * lossy.z) * 0.5f;
            float liveR = halfDiag + LiveWolfBodyRadius + BroadPhaseMargin;
            float corpseR = halfDiag + CorpseBodyRadius + BroadPhaseMargin;
            _liveBroadPhaseRadiusSqr = liveR * liveR;
            _corpseBroadPhaseRadiusSqr = corpseR * corpseR;

            // Continuously sliding obstacles MUST NOT carve the NavMesh every frame (carving invalidates
            // the entire NavMesh tile and freezes all agents' paths!). Non-carving NavMeshObstacle provides
            // smooth local RVO avoidance while HandleLiveWolfImpacts handles exact physical collision/recoil.
            NavMeshObstacle navObstacle = GetComponent<NavMeshObstacle>();
            if (navObstacle != null)
            {
                navObstacle.carving = false;
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            float speedMult = _balanceService != null
                ? Mathf.Max(0f, _balanceService.Environment.MovingObstacleSpeedMultiplier)
                : 1f;
            _phase += dt * _speed * speedMult;
            float offset = Mathf.Sin(_phase) * _amplitude;
            Vector3 nextPosition = _origin + _moveAxis.normalized * offset;
            Vector3 moveDelta = nextPosition - _previousPosition;
            transform.position = nextPosition;
            _previousPosition = nextPosition;

            Vector3 obstacleVelocity = dt > 0.0001f ? moveDelta / dt : Vector3.zero;
            _currentVelocity = obstacleVelocity;
            HandleLiveWolfImpacts(nextPosition, moveDelta, obstacleVelocity, dt);
            PushOverlappingCorpses(nextPosition, moveDelta);
            UpdateBloodSmearing(moveDelta, dt);
        }

        private void UpdateBloodSmearing(Vector3 moveDelta, float dt)
        {
            if (_vfxService == null || _balanceService == null)
            {
                return;
            }

            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            if (vfxCfg.ObstacleSmearStrength <= 0.01f)
            {
                _smearCharge = 0f;
                return;
            }

            float stepDist = moveDelta.magnitude;
            if (stepDist < 0.0005f)
            {
                return;
            }

            _smearPickupTimer -= dt;
            if (_smearPickupTimer <= 0f)
            {
                _smearPickupTimer = SmearPickupIntervalSeconds;
                if (_vfxService.TryPickUpSmearPaint(transform, UnitCubeHalfExtents, out Color picked))
                {
                    _smearColor = _smearCharge > 0.1f ? Color.Lerp(_smearColor, picked, 0.55f) : picked;
                    _smearCharge = 1.0f;
                }
            }

            if (_smearCharge <= 0.04f)
            {
                return;
            }

            float smearDistance = Mathf.Max(1.0f, vfxCfg.ObstacleSmearDistanceMeters > 0.5f ? vfxCfg.ObstacleSmearDistanceMeters : 7.5f);
            float stepSpacing = Mathf.Clamp(vfxCfg.ObstacleSmearStepSpacing > 0.1f ? vfxCfg.ObstacleSmearStepSpacing : 0.62f, 0.25f, 2.0f);

            _smearStepAccum += stepDist;
            if (_smearStepAccum >= stepSpacing)
            {
                _smearStepAccum -= stepSpacing;
                Vector3 travelDir = moveDelta / stepDist;
                travelDir.y = 0f;
                if (travelDir.sqrMagnitude > 0.001f)
                {
                    travelDir.Normalize();
                    // Stamp just behind the trailing edge of the sliding block so it never raycasts onto the block itself
                    Vector3 localMove = transform.InverseTransformDirection(travelDir);
                    float extentAlongMove = Mathf.Abs(localMove.x) * (transform.lossyScale.x * 0.5f)
                                            + Mathf.Abs(localMove.z) * (transform.lossyScale.z * 0.5f);
                    Vector3 trailPos = transform.position - travelDir * (extentAlongMove + 0.28f);
                    trailPos.y = 0f;
                    _vfxService.SpawnSmearTrailDecal(trailPos, travelDir, _smearColor, _smearCharge);
                }
            }

            _smearCharge = Mathf.Max(0f, _smearCharge - stepDist / smearDistance);
        }

        private void HandleLiveWolfImpacts(Vector3 obstaclePos, Vector3 moveDelta, Vector3 obstacleVelocity, float dt)
        {
            if (_spawnerService == null)
            {
                return;
            }

            IReadOnlyList<WolfUnitFacade> wolves = _spawnerService.ActiveWolves;
            if (wolves == null || wolves.Count == 0)
            {
                return;
            }

            Vector3 velocityHint = moveDelta.sqrMagnitude > 0.00001f ? moveDelta.normalized : Vector3.zero;

            for (int i = 0; i < wolves.Count; i++)
            {
                WolfUnitFacade wolf = wolves[i];
                if (wolf == null || wolf.IsDead)
                {
                    continue;
                }

                Vector3 wolfPos = wolf.Position;
                float dx = wolfPos.x - obstaclePos.x;
                float dz = wolfPos.z - obstaclePos.z;
                if (dx * dx + dz * dz > _liveBroadPhaseRadiusSqr)
                {
                    continue;
                }

                if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                        transform,
                        UnitCubeHalfExtents,
                        wolfPos,
                        LiveWolfBodyRadius,
                        velocityHint,
                        out Vector3 push))
                {
                    MoveAgent moveAgent = wolf.GroupAgent.MoveAgent;
                    moveAgent.ApplySeparationOffset(push);

                    Vector3 pushDir = push.sqrMagnitude > 0.0001f ? push.normalized : velocityHint;
                    if (pushDir.sqrMagnitude > 0.0001f)
                    {
                        moveAgent.ApplyDynamicObstacleDeflection(pushDir, obstacleVelocity, dt);
                    }

                    Vector3 wolfFwd = moveAgent.Forward;
                    wolfFwd.y = 0f;
                    if (wolfFwd.sqrMagnitude > 0.001f)
                    {
                        wolfFwd.Normalize();
                        bool frontalHit = Vector3.Dot(wolfFwd, pushDir) < HeadOnAlignmentDotThreshold;
                        bool oncomingObject = obstacleVelocity.sqrMagnitude > MinObstacleSpeedSqrForRecoil
                                              && Vector3.Dot(obstacleVelocity.normalized, wolfFwd) < HeadOnAlignmentDotThreshold;
                        float closingSpeed = Vector3.Dot(obstacleVelocity - moveAgent.Velocity, pushDir);
                        if (frontalHit && oncomingObject && closingSpeed >= HeadOnRecoilMinClosingSpeed)
                        {
                            wolf.TriggerImpactRecoil(pushDir, closingSpeed);
                        }
                    }
                }
            }
        }

        private void PushOverlappingCorpses(Vector3 obstaclePos, Vector3 moveDelta)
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
                if (corpse == null)
                {
                    continue;
                }

                Transform corpseTransform = corpse.transform;
                Vector3 corpsePos = corpseTransform.position;
                float dx = corpsePos.x - obstaclePos.x;
                float dz = corpsePos.z - obstaclePos.z;
                if (dx * dx + dz * dz > _corpseBroadPhaseRadiusSqr)
                {
                    continue;
                }

                if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                        transform,
                        UnitCubeHalfExtents,
                        corpsePos,
                        CorpseBodyRadius,
                        velocityHint,
                        out Vector3 push))
                {
                    Vector3 pushedPos = corpsePos + push;
                    if (NavMesh.SamplePosition(pushedPos, out NavMeshHit hit, CorpseSampleMaxDistance, NavMesh.AllAreas))
                    {
                        pushedPos.y = hit.position.y;
                    }

                    corpseTransform.position = pushedPos;
                    float spinSign = (i % 2 == 0) ? 1f : -1f;
                    corpseTransform.Rotate(0f, spinSign * push.magnitude * CorpseSpinDegreesPerMeter, 0f, Space.World);

                    if (_vfxService != null)
                    {
                        _smearColor = _vfxService.GetCurrentBloodColor();
                        _smearCharge = 1.0f;
                    }
                }
            }
        }
    }
}
