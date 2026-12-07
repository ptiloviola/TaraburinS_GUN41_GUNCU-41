using System;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;

namespace WolfPack.Movement
{
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class MoveAgent : MonoBehaviour
    {
        [SerializeField] private NavMeshAgent _navMeshAgent;

        private readonly NavPathCornerAnalyzer _cornerAnalyzer = new NavPathCornerAnalyzer();
        private readonly WolfGaitController _gaitController = new WolfGaitController();
        private readonly NavDetourRecoveryController _detourController = new NavDetourRecoveryController();

        private Vector3 _finalDestination;
        private Vector3 _intermediateWaypoint;
        private Vector3 _previousFramePosition;
        private float _motorForwardSpeed;
        private float _moveAcceleration = 10.5f;
        private float _realWorldSpeed;
        private float _signedForwardWorldSpeed;
        private float _lateralWorldSpeed;
        private float _sustainedBackwardPushTime;
        private float _reverseStepIntensity;
        private bool _hasIntermediateWaypoint;
        private bool _hasActiveDestination;
        private float _cornerReachDistance = 1.5f;
        private float _baseSpeed = 4.5f;
        private float _individualSpeedMultiplier = 1f;
        private float _dynamicSpeedMultiplier = 1f;
        private float _targetDynamicSpeedMultiplier = 1f;
        private float _turnSpeedMultiplier = 1f;
        private float _angularTurnSpeed = 110f;
        private float _runTurnRateMultiplier = 0.65f;
        private float _turnSlowdownMax = 0.44f;
        private float _turnInertiaResponsiveness = 4.6f;
        private float _pivotStopAngle = 78f;
        private float _pivotExitAngle = 32f;
        private float _pivotInPlaceTurnSpeed = 185f;
        private float _turnAnimSensitivity = 1.0f;
        private float _cornerWallOffset = 0.56f;
        private float _currentAngularVelocity;
        private float _currentTurnNormalized;
        private float _currentTurnSharpness;
        private bool _updateRotationEnabled = true;
        private bool _isMovementPaused;
        private bool _isPivotingInPlace;
        private float _continuousPivotTimer;
        private float _lockedPivotSign;
        private float _cumulativeTurnDegrees;
        private float _spinFuseTimer;
        private int _dominanceAvoidancePriority = 50;

        public Vector3 Position => transform.position;
        public Vector3 Forward => transform.forward;
        public Vector3 FinalDestination => _finalDestination;
        public Vector3 Velocity => transform.forward * _motorForwardSpeed;
        public float Radius => _navMeshAgent != null ? _navMeshAgent.radius : 0.72f;
        public float CurrentSpeed => _motorForwardSpeed;
        public float DesiredSpeed => Mathf.Max(0.5f, _baseSpeed * _individualSpeedMultiplier);
        public float RealWorldSpeed => _realWorldSpeed;
        public float SignedForwardWorldSpeed => _signedForwardWorldSpeed;
        public float LateralWorldSpeed => _lateralWorldSpeed;
        public float ReverseStepIntensity => _reverseStepIntensity;
        public float BackwardPushSpeed => Mathf.Max(0f, -_signedForwardWorldSpeed);
        public float CurrentTurnNormalized => _currentTurnNormalized;
        public float CurrentTurnSharpness => _currentTurnSharpness;
        public float CurrentAngularVelocity => _currentAngularVelocity;
        public bool IsPivotingInPlace => _isPivotingInPlace;
        public bool IsLyingDown { get; set; }
        public float VisualScale { get; set; } = 1f;
        public bool HasActiveDestination => _hasActiveDestination;
        public bool HasIntermediateWaypoint => _hasIntermediateWaypoint;
        public NavMeshPathStatus CurrentPathStatus => _navMeshAgent != null ? _navMeshAgent.pathStatus : NavMeshPathStatus.PathInvalid;
        public bool IsPathPending => _navMeshAgent != null && _navMeshAgent.pathPending;
        public bool HasNavMeshPath => _navMeshAgent != null && _navMeshAgent.hasPath;
        public bool IsAgentStopped => _isMovementPaused || !_hasActiveDestination || _isPivotingInPlace;
        public Vector3 SteeringTarget => _navMeshAgent != null && _navMeshAgent.hasPath ? _navMeshAgent.steeringTarget : _finalDestination;
        public float UnreachableDuration => _detourController.UnreachableDuration;
        public bool IsTrappedUnreachable(float delaySeconds) => _detourController.UnreachableDuration >= Mathf.Max(0.4f, delaySeconds);
        public float Dominance { get; private set; } = 50f;
        public float PerlinSeed { get; private set; }
        public bool IsDesperatelyHungry { get; set; }
        public Vector3 SmoothedSteering { get; set; }
        public float CorridorSteerScale { get; set; } = 1f;
        public float ForwardCongestion { get; set; }
        public bool HasDynamicObstacleThreat { get; set; }
        public bool IsOvertakingClearFlank { get; set; }
        public bool HasForwardContact { get; set; }
        public float ForwardContactSpeedCap { get; set; } = 999f;
        public bool IsSprintGaitActive => _gaitController.IsSprintGaitActive;
        public int PreferredOvertakeSign { get; set; }
        public float OvertakeCommitTimer { get; set; }

        public float DistanceToGoal
        {
            get
            {
                if (!_hasActiveDestination)
                {
                    return 0f;
                }

                Vector3 delta = _finalDestination - transform.position;
                delta.y = 0f;
                return delta.magnitude;
            }
        }

        public float NavMeshRemainingDistance
        {
            get
            {
                if (!_hasActiveDestination || _navMeshAgent == null || !_navMeshAgent.enabled || !_navMeshAgent.isOnNavMesh)
                {
                    return 0f;
                }

                if (_navMeshAgent.pathPending || !_navMeshAgent.hasPath)
                {
                    return DistanceToGoal;
                }

                return Mathf.Max(DistanceToGoal, _navMeshAgent.remainingDistance);
            }
        }

        private void Awake()
        {
            if (_navMeshAgent == null)
            {
                _navMeshAgent = GetComponent<NavMeshAgent>();
            }

            if (_navMeshAgent == null)
            {
                throw new InvalidOperationException($"{nameof(MoveAgent)} on '{name}' requires a {nameof(NavMeshAgent)}.");
            }

            // Decoupled NavMesh architecture: NavMeshAgent computes paths & NavMesh surface queries ONLY;
            // MoveAgent owns non-holonomic quadruped turning & forward motion so wolves carve arcs instead of skating sideways!
            _navMeshAgent.updatePosition = false;
            _navMeshAgent.updateRotation = false;
            _navMeshAgent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
            _navMeshAgent.speed = 0.01f;
            _previousFramePosition = transform.position;
            _detourController.ResetAll(transform.position);
        }

        public void SetMovementPaused(bool paused)
        {
            _isMovementPaused = paused;
            if (paused)
            {
                _motorForwardSpeed = 0f;
            }

            if (_navMeshAgent != null && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
            {
                _navMeshAgent.isStopped = paused || !_hasActiveDestination;
                if (paused)
                {
                    _navMeshAgent.velocity = Vector3.zero;
                }
            }
        }

        public void TickLocomotion(float deltaTime, float maxRunSpeed, float patrolWalkSpeed = 2.8f)
        {
            if (deltaTime <= 0.0001f || _navMeshAgent == null || !_navMeshAgent.enabled)
            {
                return;
            }

            // If a dynamically carved NavMeshObstacle (corpse or turnstile blade) swallowed this wolf off NavMesh,
            // smoothly walk it back onto the nearest valid NavMesh edge and re-attach cleanly!
            if (!_navMeshAgent.isOnNavMesh)
            {
                if (NavMesh.SamplePosition(transform.position, out NavMeshHit recoveryHit, 4.5f, NavMesh.AllAreas))
                {
                    Vector3 stepped = Vector3.MoveTowards(transform.position, recoveryHit.position, 5.2f * deltaTime);
                    stepped.y = recoveryHit.position.y;
                    transform.position = stepped;
                    Vector3 toRec = recoveryHit.position - stepped;
                    toRec.y = 0f;
                    if (toRec.sqrMagnitude <= 0.09f)
                    {
                        _navMeshAgent.Warp(recoveryHit.position);
                        if (_hasActiveDestination)
                        {
                            _navMeshAgent.SetDestination(_hasIntermediateWaypoint ? _intermediateWaypoint : _finalDestination);
                        }
                    }
                }

                return;
            }

            // Keep Unity's internal NavMesh corridor anchored to the wolf's actual world transform
            _navMeshAgent.nextPosition = transform.position;
            _dynamicSpeedMultiplier = Mathf.Lerp(_dynamicSpeedMultiplier, _targetDynamicSpeedMultiplier, Mathf.Clamp01(3.8f * deltaTime));

            if (_isMovementPaused || !_hasActiveDestination || !_updateRotationEnabled)
            {
                _isPivotingInPlace = false;
                _continuousPivotTimer = 0f;
                _lockedPivotSign = 0f;
                _gaitController.Reset();
                _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, 0f, 18f * deltaTime);
                _cumulativeTurnDegrees = Mathf.Max(0f, _cumulativeTurnDegrees - 160f * deltaTime);
                float decayT = Mathf.Clamp01(8f * deltaTime);
                _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, decayT);
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, decayT);
                _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 0f, decayT);
                _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, 1f, decayT);
                return;
            }

            if (_spinFuseTimer > 0f)
            {
                _spinFuseTimer -= deltaTime;
            }

            // While NavMesh is still solving a freshly issued path (1-2 frames), keep gliding gently
            // without pivoting toward a wall-blind straight line until the real path is ready.
            if (_navMeshAgent.pathPending)
            {
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
                _navMeshAgent.isStopped = false;
                float pendingDecayT = Mathf.Clamp01(6f * deltaTime);
                _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, pendingDecayT);
                if (_motorForwardSpeed > 0.05f)
                {
                    MoveTransformOnNavMesh(transform.forward * (_motorForwardSpeed * deltaTime), deltaTime);
                }

                return;
            }

            // Decay rolling spin accumulator whenever not turning sharply
            _cumulativeTurnDegrees = Mathf.Max(0f, _cumulativeTurnDegrees - 140f * deltaTime);

            // 1) Extract NavMesh path heading (with wall-offset corners) + kinematic corner braking
            Vector3 fallbackTarget = _hasIntermediateWaypoint ? _intermediateWaypoint : _finalDestination;
            Vector3 pathDir = _cornerAnalyzer.ComputePathHeadingAndCornerSpeed(
                _navMeshAgent,
                transform.position,
                fallbackTarget,
                _cornerWallOffset,
                _gaitController.SprintSafeTurnAngle,
                out float cornerMaxSpeed,
                out float upcomingSharpBendDist,
                out float upcomingMaxBendDeg);

            if (pathDir.sqrMagnitude < 0.04f)
            {
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
                _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, 0f, 18f * deltaTime);
                float decayT = Mathf.Clamp01(6f * deltaTime);
                _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, decayT);
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, decayT);
                _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 0f, decayT);
                _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, 1f, decayT);
                return;
            }

            Vector3 currentFwd = transform.forward;
            currentFwd.y = 0f;
            if (currentFwd.sqrMagnitude < 0.001f) currentFwd = Vector3.forward;
            else currentFwd.Normalize();

            // Always evaluate pivot entry/exit & turn direction against CLEAN NavMesh pathDir
            // so CrowdSteering can never deflect a 150-deg turn across 180 deg into a 210-deg wrong-way spin
            // or trigger spurious mid-corridor pivots!
            float distToGoal = DistanceToGoal;
            float rawPathSignedAngle = Vector3.SignedAngle(currentFwd, pathDir, Vector3.up);
            float rawPathAbsAngle = Mathf.Abs(rawPathSignedAngle);

            float speedRatio = Mathf.Clamp01(_motorForwardSpeed / Mathf.Max(0.5f, maxRunSpeed));

            // Anti-spin circuit breaker: if a wolf ever accumulates > 320 deg in ~2s (true full-circle spin, never two normal maze bends),
            // disengage pivot and smoothly align directly toward goal so spinning 1-2 revolutions is impossible
            if (_cumulativeTurnDegrees > 320f && _spinFuseTimer <= 0f)
            {
                _spinFuseTimer = 1.25f;
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
                _cumulativeTurnDegrees = 0f;
            }

            float stopAngle = Mathf.Clamp(_pivotStopAngle, 35f, 130f);
            float standstillEnterAngle = Mathf.Max(46f, stopAngle * 0.74f);
            float movingEnterAngle = Mathf.Max(stopAngle, 112f);
            float enterAngle = _motorForwardSpeed < 1.35f ? standstillEnterAngle : movingEnterAngle;
            float exitAngle = Mathf.Clamp(_pivotExitAngle, 10f, Mathf.Max(14f, stopAngle - 8f));
            bool canPivot = !HasDynamicObstacleThreat
                            && distToGoal > 0.55f
                            && (distToGoal > 1.05f || rawPathAbsAngle >= 68f);

            if (_spinFuseTimer > 0f || !canPivot)
            {
                _isPivotingInPlace = false;
                _continuousPivotTimer = 0f;
                _lockedPivotSign = 0f;
            }
            else if (!_isPivotingInPlace)
            {
                _continuousPivotTimer = 0f;
                if (rawPathAbsAngle >= enterAngle)
                {
                    _isPivotingInPlace = true;
                    _lockedPivotSign = rawPathSignedAngle >= 0f ? 1f : -1f;
                }
            }
            else if (rawPathAbsAngle <= exitAngle)
            {
                _isPivotingInPlace = false;
                _continuousPivotTimer = 0f;
                _lockedPivotSign = 0f;
            }

            if (_isPivotingInPlace)
            {
                _continuousPivotTimer += deltaTime;
                if (_continuousPivotTimer > 1.35f)
                {
                    // Hard safety fuse: never allow a wolf to spin in place continuously if a path/edge flips
                    _isPivotingInPlace = false;
                    _continuousPivotTimer = 0f;
                    _lockedPivotSign = 0f;
                    _spinFuseTimer = 1.0f;
                    _cumulativeTurnDegrees = 0f;
                }
            }

            _navMeshAgent.isStopped = false;

            if (_isPivotingInPlace)
            {
                _gaitController.ForceManeuverWalk(0.65f);
                // Smoothly brake residual forward momentum along current heading (grounded deceleration, no instant freeze!)
                _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, 0f, 28f * deltaTime);

                // Only lock turn direction inside the rear +-180 deg deadzone (>= 148 deg);
                // below 148 deg ALWAYS take the shortest arc so shifting targets can NEVER cause a 300-deg wrong-way spin!
                float turnSign;
                if (rawPathAbsAngle >= 148f && Mathf.Abs(_lockedPivotSign) > 0.5f)
                {
                    turnSign = _lockedPivotSign;
                }
                else
                {
                    turnSign = rawPathSignedAngle >= 0f ? 1f : -1f;
                    _lockedPivotSign = turnSign;
                }

                float pivotMaxRate = Mathf.Clamp(_pivotInPlaceTurnSpeed, 110f, 320f);
                float pivotAngleResponse = Mathf.SmoothStep(0.35f, 1f, Mathf.Clamp01(rawPathAbsAngle / 60f));
                // Gate pivot yaw rate while still shedding sprint momentum so high-speed 180-deg clicks brake cleanly before spinning around
                float sprintPivotGate = Mathf.Lerp(1.0f, 0.45f, Mathf.InverseLerp(1.4f, 5.2f, _motorForwardSpeed));
                float desiredPivotVel = turnSign * pivotAngleResponse * pivotMaxRate * sprintPivotGate;
                float pivotInertia = Mathf.Clamp01(Mathf.Max(10f, _turnInertiaResponsiveness * 2.1f) * deltaTime);
                _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, desiredPivotVel, pivotInertia);

                float stepDeg = _currentAngularVelocity * deltaTime;
                if (Mathf.Sign(stepDeg) == Mathf.Sign(rawPathSignedAngle) && Mathf.Abs(stepDeg) > rawPathAbsAngle)
                {
                    stepDeg = rawPathSignedAngle;
                }

                transform.Rotate(0f, stepDeg, 0f, Space.World);
                _cumulativeTurnDegrees += Mathf.Abs(stepDeg);

                if (_motorForwardSpeed > 0.02f)
                {
                    MoveTransformOnNavMesh(transform.forward * (_motorForwardSpeed * deltaTime), deltaTime);
                }

                _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 1f, Mathf.Clamp01(14f * deltaTime));
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, turnSign, Mathf.Clamp01(14f * deltaTime));
                _turnSpeedMultiplier = 0.30f;
                return;
            }

            // 2) Blend CrowdSteeringSystem into HEADING only when already aligned with the path (< 62 deg, or < 105 deg when dodging a moving obstacle),
            // keep sprint steering focused (no open-field drunken swerving!), and NEVER steer off a clear path into a static wall!
            Vector3 desiredDir = pathDir;
            Vector3 posNow = transform.position;
            float steerMaxPathAngle = HasDynamicObstacleThreat ? 105f : 62f;
            float steerMinGoalDist = HasDynamicObstacleThreat ? 0.60f : 1.25f;
            if (_spinFuseTimer <= 0f && distToGoal > steerMinGoalDist && rawPathAbsAngle < steerMaxPathAngle)
            {
                Vector3 steerVel = SmoothedSteering;
                steerVel.y = 0f;
                if (steerVel.sqrMagnitude > 0.02f)
                {
                    float goalFade = HasDynamicObstacleThreat
                        ? 1f
                        : Mathf.Clamp01((distToGoal - 1.25f) / 2.25f);
                    float steerAngleFade = HasDynamicObstacleThreat ? 1f : Mathf.InverseLerp(62f, 38f, rawPathAbsAngle);
                    float refSpeed = HasDynamicObstacleThreat
                        ? Mathf.Max(2.0f, DesiredSpeed * 0.55f)
                        : Mathf.Max(2.4f, DesiredSpeed * 0.82f);
                    Vector3 combined = pathDir * refSpeed + steerVel * (goalFade * steerAngleFade);
                    combined.y = 0f;
                    if (combined.sqrMagnitude > 0.04f)
                    {
                        float safeTurnDegSteer = _gaitController.SprintSafeTurnAngle;
                        float overtakeMaxDeg = Mathf.Clamp(safeTurnDegSteer, 22f, 40f);
                        float sprintOffPathDeg = IsOvertakingClearFlank ? overtakeMaxDeg : Mathf.Clamp(safeTurnDegSteer * 0.78f, 18f, 32f);
                        float baseMaxOffPath = HasDynamicObstacleThreat
                            ? 86f
                            : Mathf.Lerp(36f, sprintOffPathDeg, speedRatio) * Mathf.Clamp(CorridorSteerScale, 0.45f, 1.0f);
                        float offPathDeg = Vector3.SignedAngle(pathDir, combined.normalized, Vector3.up);
                        float clampedDeg = Mathf.Clamp(offPathDeg, -baseMaxOffPath, baseMaxOffPath);
                        Vector3 candidateDir = (Quaternion.Euler(0f, clampedDeg, 0f) * pathDir).normalized;

                        // Wall-safe steering guard: never let packmate/wander steering bend the wolf into a nearby static obstacle!
                        float wallProbeDist = Mathf.Lerp(1.6f, 3.6f, speedRatio);
                        bool candidateHitsWall = NavMesh.Raycast(posNow, posNow + candidateDir * wallProbeDist, out NavMeshHit candHit, NavMesh.AllAreas);
                        if (!candidateHitsWall)
                        {
                            desiredDir = candidateDir;
                        }
                        else if (NavMesh.Raycast(posNow, posNow + pathDir * wallProbeDist, out NavMeshHit pathHit, NavMesh.AllAreas)
                                 && candHit.distance > pathHit.distance + 0.35f)
                        {
                            desiredDir = candidateDir;
                        }
                    }
                }
            }

            // 2b) Forward NavMesh "eyes": if running nose-first toward a static obstacle corner within 1.5..3.4m,
            // steer smoothly around the clearer side BEFORE impact instead of slamming into the corner!
            if (_spinFuseTimer <= 0f && rawPathAbsAngle < 52f && _motorForwardSpeed > 2.2f)
            {
                float feelerDist = Mathf.Lerp(1.6f, 3.4f, speedRatio);
                if (NavMesh.Raycast(posNow, posNow + currentFwd * feelerDist, out NavMeshHit fwdHit, NavMesh.AllAreas)
                    && fwdHit.distance < feelerDist * 0.92f)
                {
                    Vector3 leftProbe = (Quaternion.Euler(0f, -30f, 0f) * desiredDir).normalized;
                    Vector3 rightProbe = (Quaternion.Euler(0f, 30f, 0f) * desiredDir).normalized;
                    bool leftHit = NavMesh.Raycast(posNow, posNow + leftProbe * feelerDist, out NavMeshHit lHit, NavMesh.AllAreas);
                    bool rightHit = NavMesh.Raycast(posNow, posNow + rightProbe * feelerDist, out NavMeshHit rHit, NavMesh.AllAreas);
                    float leftClear = leftHit ? lHit.distance : feelerDist;
                    float rightClear = rightHit ? rHit.distance : feelerDist;
                    if (Mathf.Abs(leftClear - rightClear) > 0.25f)
                    {
                        float urgency = 1f - Mathf.Clamp01(fwdHit.distance / feelerDist);
                        Vector3 clearerDir = leftClear > rightClear ? leftProbe : rightProbe;
                        desiredDir = Vector3.Lerp(desiredDir, clearerDir, urgency * 0.78f).normalized;
                    }
                }
            }

            float signedAngle = Vector3.SignedAngle(currentFwd, desiredDir, Vector3.up);
            float absAngle = Mathf.Abs(signedAngle);

            // 3) Non-holonomic turning: tight responsive radius when slow/cornering, sweeping natural arc at sprint speed
            float baseMoveTurnRate = _angularTurnSpeed * Mathf.Lerp(1.15f, _runTurnRateMultiplier, speedRatio);
            float sharpCornerBoost = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(40f, movingEnterAngle, absAngle));
            float lowSpeedBoost = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3.5f, 1.2f, _motorForwardSpeed));
            float tightTurnRate = Mathf.Max(baseMoveTurnRate, Mathf.Clamp(_pivotInPlaceTurnSpeed, 110f, 320f) * 0.92f);
            float effectiveMaxTurnRate = _spinFuseTimer > 0f
                ? Mathf.Min(_angularTurnSpeed, 105f)
                : Mathf.Lerp(baseMoveTurnRate, tightTurnRate, Mathf.Max(sharpCornerBoost, lowSpeedBoost * 0.75f));

            float angleRatio = Mathf.Clamp01(absAngle / 48f);
            float smoothAngleResponse = Mathf.SmoothStep(0f, 1f, angleRatio);
            float desiredAngularVel = Mathf.Sign(signedAngle) * smoothAngleResponse * effectiveMaxTurnRate;
            float inertiaT = Mathf.Clamp01(Mathf.Max(5.2f, _turnInertiaResponsiveness * 1.15f) * deltaTime);
            _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, desiredAngularVel, inertiaT);

            if (Mathf.Abs(_currentAngularVelocity) > 0.05f)
            {
                float stepDeg = _currentAngularVelocity * deltaTime;
                if (Mathf.Sign(stepDeg) == Mathf.Sign(signedAngle) && Mathf.Abs(stepDeg) > absAngle)
                {
                    stepDeg = signedAngle;
                }

                transform.Rotate(0f, stepDeg, 0f, Space.World);
                if (_spinFuseTimer <= 0f)
                {
                    _cumulativeTurnDegrees += Mathf.Abs(stepDeg);
                }
            }

            // 4) Clear-Space Hysteresis Gait Controller (Sprint <-> Tactical Walk/Trot)
            float maxAllowedSpeed = Mathf.Max(0.45f, _baseSpeed * _individualSpeedMultiplier * _dynamicSpeedMultiplier);
            float gaitBoundedMax = _gaitController.EvaluateGaitBoundedMaxSpeed(
                deltaTime,
                posNow,
                currentFwd,
                pathDir,
                rawPathAbsAngle,
                upcomingMaxBendDeg,
                upcomingSharpBendDist,
                HasDynamicObstacleThreat,
                HasForwardContact,
                ForwardCongestion,
                _hasIntermediateWaypoint,
                distToGoal,
                maxAllowedSpeed,
                patrolWalkSpeed,
                _motorForwardSpeed);

            // Allow safe small-angle turns up to SprintSafeTurnAngle while sprinting WITHOUT braking or breaking gallop animation!
            bool sprintActive = _gaitController.IsSprintGaitActive;
            float angleDeadzone = sprintActive ? Mathf.Clamp(_gaitController.SprintSafeTurnAngle, 12f, 65f) : 18f;
            float rateDeadzone = sprintActive ? Mathf.Max(42f, angleDeadzone * 1.65f) : 32f;
            float headingGate = _spinFuseTimer > 0f
                ? 0.85f
                : Mathf.SmoothStep(0.18f, 1f, Mathf.InverseLerp(movingEnterAngle, angleDeadzone, absAngle));
            float angleFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((absAngle - angleDeadzone) / 60f));
            float rateFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Mathf.Abs(_currentAngularVelocity) - rateDeadzone) / Mathf.Max(24f, effectiveMaxTurnRate - rateDeadzone)));
            float turnSeverity = Mathf.Max(angleFactor * 0.75f, rateFactor * 0.80f);

            float minFloorMultiplier = sprintActive
                ? 0.76f
                : Mathf.Lerp(0.48f, 0.36f, speedRatio);
            float effectiveTurnSlowdown = sprintActive ? _turnSlowdownMax * 0.38f : _turnSlowdownMax;
            float cornerSlowdown = Mathf.Max(minFloorMultiplier, 1f - effectiveTurnSlowdown * turnSeverity);
            float targetTurnSpeedMult = Mathf.Clamp(Mathf.Min(headingGate, cornerSlowdown), 0.18f, 1f);
            float multLerpRate = targetTurnSpeedMult < _turnSpeedMultiplier ? 9.5f : 5.0f;
            _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, targetTurnSpeedMult, Mathf.Clamp01(multLerpRate * deltaTime));

            float targetForwardSpeed = gaitBoundedMax * _turnSpeedMultiplier;

            // Physical contact yield guard: when physically bumping a packmate ahead, bleed speed to match/yield
            // instead of churning legs or sliding sideways!
            if (HasForwardContact)
            {
                targetForwardSpeed = Mathf.Min(targetForwardSpeed, ForwardContactSpeedCap);
            }

            // Kinematic corner braking: drop smoothly BEFORE sharp bends so runners never overshoot corners!
            targetForwardSpeed = Mathf.Min(targetForwardSpeed, cornerMaxSpeed);

            // Smooth arrival deceleration ramp (prevents 9 m/s -> 0 m/s brick-wall stops & anti-orbit final-meter parking)
            if (!_hasIntermediateWaypoint && distToGoal < 5.5f)
            {
                float remDist = Mathf.Max(0f, distToGoal - _navMeshAgent.stoppingDistance * 0.85f);
                float safeArriveSpeed = Mathf.Sqrt(2f * 8.5f * remDist) + 0.35f;
                if (distToGoal < 1.35f)
                {
                    float alignment = Mathf.Clamp01(Vector3.Dot(transform.forward, desiredDir));
                    safeArriveSpeed *= Mathf.Lerp(0.18f, 1f, alignment * alignment);
                }

                targetForwardSpeed = Mathf.Min(targetForwardSpeed, safeArriveSpeed);
            }

            float accelRate = targetForwardSpeed >= _motorForwardSpeed
                ? _moveAcceleration
                : Mathf.Max(18f, _moveAcceleration * 1.85f);
            _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, targetForwardSpeed, accelRate * deltaTime);

            // 5) Advance strictly along transform.forward on NavMesh surface (exact ramp Y + aligned wall steering!)
            if (_motorForwardSpeed > 0.005f)
            {
                MoveTransformOnNavMesh(transform.forward * (_motorForwardSpeed * deltaTime), deltaTime);
            }

            bool isActuallyMoving = _motorForwardSpeed > 0.15f || _realWorldSpeed > 0.15f;
            float targetSharpness = isActuallyMoving ? Mathf.Clamp01(turnSeverity) : 0f;
            _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, targetSharpness, Mathf.Clamp01(6.5f * deltaTime));

            if (!isActuallyMoving && absAngle < 14f)
            {
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, Mathf.Clamp01(8f * deltaTime));
            }
            else
            {
                float sens = Mathf.Clamp(_turnAnimSensitivity, 0.4f, 2.0f);
                // Drive Bend/Curve animation primarily from real instantaneous turn rate so spine bends in exact sync with the arc
                float turnRefRate = Mathf.Max(28f, baseMoveTurnRate * 0.78f);
                float normFromRate = Mathf.Clamp((_currentAngularVelocity / turnRefRate) * sens, -1f, 1f);
                float normFromAngle = Mathf.Clamp((signedAngle / 55f) * sens, -1f, 1f);
                float rawTurn = Mathf.Clamp(normFromRate * 0.85f + normFromAngle * 0.15f, -1f, 1f);
                float smoothMag = Mathf.SmoothStep(0f, 1f, Mathf.Abs(rawTurn));
                float targetTurnNorm = Mathf.Sign(rawTurn) * smoothMag;
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, targetTurnNorm, Mathf.Clamp01(8.0f * deltaTime));
            }
        }

        private void MoveTransformOnNavMesh(Vector3 worldOffset, float deltaTime, bool alignBodyToWall = true)
        {
            worldOffset.y = 0f;
            float magSqr = worldOffset.sqrMagnitude;
            if (magSqr < 0.0000001f)
            {
                return;
            }

            Vector3 pos = transform.position;
            float requestedDist = Mathf.Sqrt(magSqr);

            // Carved-hole escape guard: if a fresh corpse NavMeshObstacle or spinning turnstile blade just carved
            // a hole underneath this live wolf, smoothly walk/slide it back onto the nearest valid NavMesh edge
            // instead of rejecting the move and freezing the wolf inside the carved hole forever!
            if (NavMesh.SamplePosition(pos, out NavMeshHit currentNavHit, 3.2f, NavMesh.AllAreas))
            {
                Vector3 toValid = currentNavHit.position - pos;
                toValid.y = 0f;
                float offNavDistSqr = toValid.sqrMagnitude;
                if (offNavDistSqr > 0.0324f) // > 0.18m off valid NavMesh
                {
                    float escapeSpeed = deltaTime > 0.0001f ? Mathf.Max(requestedDist, 5.2f * deltaTime) : Mathf.Max(requestedDist, 0.12f);
                    Vector3 stepped = Vector3.MoveTowards(pos, currentNavHit.position, escapeSpeed);
                    stepped.y = currentNavHit.position.y;
                    transform.position = stepped;
                    _navMeshAgent.nextPosition = stepped;
                    return;
                }
            }

            _navMeshAgent.nextPosition = pos;

            Vector3 safeOffset = worldOffset;
            bool hitWall = NavMesh.Raycast(pos, pos + safeOffset, out NavMeshHit hit, NavMesh.AllAreas);
            if (hitWall)
            {
                Vector3 wallNormal = hit.normal;
                wallNormal.y = 0f;
                if (wallNormal.sqrMagnitude > 0.001f)
                {
                    wallNormal.Normalize();
                    Vector3 tangent = safeOffset - wallNormal * Vector3.Dot(safeOffset, wallNormal);
                    float tanSqr = tangent.sqrMagnitude;
                    if (tanSqr > 0.0000001f)
                    {
                        Vector3 tangentDir = tangent / Mathf.Sqrt(tanSqr);
                        Vector3 moveDir = safeOffset / requestedDist;
                        float wallAlign = Mathf.Clamp01(Vector3.Dot(moveDir, tangentDir));

                        // Gently rotate nose parallel to the wall so wolves glide cleanly along walls instead of crab-sliding sideways!
                        if (alignBodyToWall && deltaTime > 0.0001f)
                        {
                            Vector3 flatFwd = transform.forward;
                            flatFwd.y = 0f;
                            if (flatFwd.sqrMagnitude > 0.001f)
                            {
                                float maxWallAlignDeg = (1f - wallAlign) * 150f * deltaTime;
                                if (maxWallAlignDeg > 0.05f)
                                {
                                    Quaternion targetRot = Quaternion.LookRotation(tangentDir, Vector3.up);
                                    transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, maxWallAlignDeg);
                                }
                            }
                        }

                        // Scale wall slide by alignment^2 (kills 90-deg sideways skating while preserving natural glancing turns);
                        // if pinned right on a NavMesh seam (hit.distance < 0.004m), apply a tiny frame-rate-independent inward bias
                        float unstickStep = deltaTime > 0.0001f ? Mathf.Min(0.003f, 0.35f * deltaTime) : 0.001f;
                        Vector3 seamUnstick = hit.distance < 0.004f ? wallNormal * unstickStep : Vector3.zero;
                        safeOffset = (alignBodyToWall ? tangent * (wallAlign * wallAlign) : tangent) + seamUnstick;
                    }
                    else
                    {
                        float unstickStep = deltaTime > 0.0001f ? Mathf.Min(0.003f, 0.35f * deltaTime) : 0.001f;
                        safeOffset = wallNormal * unstickStep;
                    }
                }
            }

            _navMeshAgent.Move(safeOffset);
            Vector3 movedPos = _navMeshAgent.nextPosition;
            Vector3 horizJump = movedPos - pos;
            horizJump.y = 0f;
            float maxAllowed = safeOffset.magnitude + 0.15f;

            // Validate move stays continuous on NavMesh (prevents teleport-warping across thin maze walls)
            if (horizJump.sqrMagnitude <= maxAllowed * maxAllowed)
            {
                transform.position = movedPos;
            }
            else if (!NavMesh.Raycast(pos, pos + safeOffset, out _, NavMesh.AllAreas))
            {
                Vector3 fallback = pos + safeOffset;
                if (NavMesh.SamplePosition(fallback, out NavMeshHit yHit, 1.5f, NavMesh.AllAreas))
                {
                    fallback.y = yHit.position.y;
                }

                transform.position = fallback;
                _navMeshAgent.nextPosition = fallback;
            }
            else
            {
                _navMeshAgent.nextPosition = pos;
            }

            // Anti-treadmill sync: if blocked by wall/corner, bleed motor speed to actual forward ground progress
            if (alignBodyToWall && deltaTime > 0.0001f && requestedDist > 0.002f)
            {
                Vector3 actualDelta = transform.position - pos;
                actualDelta.y = 0f;
                float achievedFwdSpeed = Mathf.Max(0f, Vector3.Dot(actualDelta, transform.forward) / deltaTime);
                if (achievedFwdSpeed < _motorForwardSpeed * 0.55f)
                {
                    _motorForwardSpeed = Mathf.Lerp(_motorForwardSpeed, achievedFwdSpeed, Mathf.Clamp01(14f * deltaTime));
                }
            }
        }

        // Centralized post-movement tick invoked by WolfSpawnerService.LateTick() (zero per-agent LateUpdate overhead)
        public void TickLate(float dt, CrowdSteeringSystem crowdSteering = null)
        {
            if (dt > 0.0001f)
            {
                Vector3 delta = transform.position - _previousFramePosition;
                delta.y = 0f;
                Vector3 velXZ = delta / dt;
                float speedLerpT = Mathf.Clamp01(14f * dt);
                float instantSpeed = velXZ.magnitude;
                _realWorldSpeed = Mathf.Lerp(_realWorldSpeed, instantSpeed, speedLerpT);

                Vector3 fwd = transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.001f)
                {
                    Vector3 fwdNorm = fwd.normalized;
                    float instantSignedFwd = Vector3.Dot(velXZ, fwdNorm);
                    Vector3 rightNorm = new Vector3(fwdNorm.z, 0f, -fwdNorm.x);
                    float instantLat = Mathf.Abs(Vector3.Dot(velXZ, rightNorm));
                    _signedForwardWorldSpeed = Mathf.Lerp(_signedForwardWorldSpeed, instantSignedFwd, speedLerpT);
                    _lateralWorldSpeed = Mathf.Lerp(_lateralWorldSpeed, instantLat, speedLerpT);
                }
                else
                {
                    _signedForwardWorldSpeed = 0f;
                    _lateralWorldSpeed = 0f;
                }

                UpdateBackwardPushResponse(dt);
                TickWaypoints();
                TickDynamicObstacleRepath(dt, crowdSteering);
            }

            _previousFramePosition = transform.position;
        }

        private void UpdateBackwardPushResponse(float dt)
        {
            // Initial impact (~0.13s) lets the wolf absorb a brief physical shove; if backward push persists,
            // smoothly and nonlinearly engage reversed paw stepping proportional to push strength and its decay
            const float initialSlideDelay = 0.13f;
            float backwardSpeed = Mathf.Max(0f, -_signedForwardWorldSpeed);

            if (!IsLyingDown && !_isPivotingInPlace && backwardSpeed > 0.16f)
            {
                _sustainedBackwardPushTime += dt;
                if (_sustainedBackwardPushTime >= initialSlideDelay)
                {
                    float durationRamp = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((_sustainedBackwardPushTime - initialSlideDelay) / 0.22f));
                    float forceNorm = Mathf.Clamp01((backwardSpeed - 0.16f) / 2.2f);
                    // Nonlinear curve: gentle steps on light shove, brisk steps on strong push
                    float nonlinearForce = Mathf.Pow(forceNorm, 0.75f);
                    float targetIntensity = durationRamp * nonlinearForce;
                    _reverseStepIntensity = Mathf.Lerp(_reverseStepIntensity, targetIntensity, Mathf.Clamp01(9f * dt));
                    return;
                }
            }
            else
            {
                _sustainedBackwardPushTime = Mathf.Max(0f, _sustainedBackwardPushTime - 2.2f * dt);
            }

            // Smooth proportional decay as push force fades
            _reverseStepIntensity = Mathf.Lerp(_reverseStepIntensity, 0f, Mathf.Clamp01(6.5f * dt));
            if (_reverseStepIntensity < 0.005f)
            {
                _reverseStepIntensity = 0f;
            }
        }

        private void TickDynamicObstacleRepath(float dt, CrowdSteeringSystem crowdSteering)
        {
            if (!_hasActiveDestination || _isMovementPaused || _isPivotingInPlace
                || _navMeshAgent == null || !_navMeshAgent.enabled || !_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            _detourController.Tick(
                dt,
                _navMeshAgent,
                transform.position,
                transform.forward,
                _finalDestination,
                DistanceToGoal,
                _realWorldSpeed,
                PerlinSeed,
                ForwardCongestion,
                HasForwardContact,
                crowdSteering,
                ref _hasIntermediateWaypoint,
                ref _intermediateWaypoint,
                ref _cornerReachDistance);
        }

        public void ResetUnreachableTracking()
        {
            _detourController.ResetUnreachableTracking();
        }

        private float GetHorizontalDistanceTo(Vector3 target)
        {
            Vector3 d = target - transform.position;
            d.y = 0f;
            return d.magnitude;
        }

        public void ConfigureSteeringProfile(
            float dominance,
            float perlinSeed,
            float individualSpeedMultiplier,
            in WolfPack.Units.WolfBalanceData balance)
        {
            Dominance = Mathf.Clamp(dominance, 0f, 100f);
            PerlinSeed = perlinSeed;
            _individualSpeedMultiplier = Mathf.Clamp(individualSpeedMultiplier, 0.6f, 1.85f);
            _dynamicSpeedMultiplier = 1f;
            _targetDynamicSpeedMultiplier = 1f;
            _turnSpeedMultiplier = 1f;
            _gaitController.Reset();
            _currentAngularVelocity = 0f;
            _currentTurnNormalized = 0f;
            _currentTurnSharpness = 0f;
            _isPivotingInPlace = false;
            _continuousPivotTimer = 0f;
            SmoothedSteering = Vector3.zero;
            ForwardCongestion = 0f;
            IsOvertakingClearFlank = false;
            HasForwardContact = false;
            ForwardContactSpeedCap = 999f;
            PreferredOvertakeSign = 0;
            OvertakeCommitTimer = 0f;

            ApplyTurningProfile(in balance);

            // Higher dominance gets lower NavMesh priority value (higher NavMesh avoidance authority)
            _dominanceAvoidancePriority = Mathf.RoundToInt(Mathf.Lerp(75f, 15f, Dominance / 100f));
            SetAvoidancePriority(_dominanceAvoidancePriority);
            ApplyEffectiveSpeed();
        }

        public void UpdateDynamicRankProfile(
            float dominance,
            float individualSpeedMultiplier,
            in WolfPack.Units.WolfBalanceData balance)
        {
            Dominance = Mathf.Clamp(dominance, 0f, 100f);
            _individualSpeedMultiplier = Mathf.Clamp(individualSpeedMultiplier, 0.6f, 1.85f);

            ApplyTurningProfile(in balance);

            _dominanceAvoidancePriority = Mathf.RoundToInt(Mathf.Lerp(75f, 15f, Dominance / 100f));
            SetAvoidancePriority(_dominanceAvoidancePriority);
            ApplyEffectiveSpeed();
        }

        private void ApplyTurningProfile(in WolfPack.Units.WolfBalanceData balance)
        {
            float angularTurnSpeed = balance.AngularTurnSpeed > 10f ? balance.AngularTurnSpeed : 110f;
            float runTurnRateMultiplier = balance.RunTurnRateMultiplier > 0.1f ? balance.RunTurnRateMultiplier : 0.65f;
            float turnSlowdownMax = Mathf.Clamp(balance.TurnSlowdownMax, 0f, 0.75f);
            float turnInertiaResponsiveness = balance.TurnInertiaResponsiveness > 0.5f ? balance.TurnInertiaResponsiveness : 4.6f;
            float pivotStopAngle = balance.PivotStopAngleDegrees > 20f ? balance.PivotStopAngleDegrees : 78f;
            float pivotExitAngle = balance.PivotExitAngleDegrees > 5f ? balance.PivotExitAngleDegrees : 32f;
            float pivotInPlaceTurnSpeed = balance.PivotInPlaceTurnSpeed > 40f ? balance.PivotInPlaceTurnSpeed : 185f;
            float turnAnimSensitivity = balance.TurnAnimSensitivity > 0.1f ? balance.TurnAnimSensitivity : 1.0f;
            float acceleration = balance.MoveAcceleration > 1f ? balance.MoveAcceleration : 10.5f;

            _angularTurnSpeed = Mathf.Clamp(angularTurnSpeed, 40f, 360f);
            _runTurnRateMultiplier = Mathf.Clamp(runTurnRateMultiplier, 0.25f, 1f);
            _turnSlowdownMax = turnSlowdownMax;
            _turnInertiaResponsiveness = Mathf.Clamp(turnInertiaResponsiveness, 1.5f, 15f);
            _pivotStopAngle = Mathf.Clamp(pivotStopAngle, 35f, 130f);
            _pivotExitAngle = Mathf.Clamp(pivotExitAngle, 10f, 65f);
            _pivotInPlaceTurnSpeed = Mathf.Clamp(pivotInPlaceTurnSpeed, 90f, 320f);
            _turnAnimSensitivity = Mathf.Clamp(turnAnimSensitivity, 0.4f, 2.0f);
            _moveAcceleration = Mathf.Clamp(acceleration, 3f, 25f);
            _gaitController.Configure(
                balance.SprintClearSpaceDistance,
                balance.SprintSafeTurnAngle,
                balance.ManeuverWalkSpeedMultiplier,
                balance.SprintCrowdCongestionLimit,
                balance.GaitHoldDuration);
            _cornerWallOffset = balance.SprintClearSpaceDistance > 0.5f
                ? Mathf.Clamp(balance.CornerWallOffset, 0f, 1.0f)
                : 0.56f;

            if (_navMeshAgent != null)
            {
                _navMeshAgent.updatePosition = false;
                _navMeshAgent.updateRotation = false;
                _navMeshAgent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
                _navMeshAgent.speed = 0.01f;
                _navMeshAgent.angularSpeed = _angularTurnSpeed;
                _navMeshAgent.acceleration = _moveAcceleration;
            }
        }

        public void RestoreDominancePriority()
        {
            SetAvoidancePriority(_dominanceAvoidancePriority);
        }

        public void SetSpeed(float speed)
        {
            if (speed <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(speed), "MoveAgent speed must be positive.");
            }

            _baseSpeed = speed;
            ApplyEffectiveSpeed();
        }

        public void SetDynamicSpeedMultiplier(float multiplier)
        {
            _targetDynamicSpeedMultiplier = Mathf.Clamp(multiplier, 0.50f, 1.40f);
            ApplyEffectiveSpeed();
        }

        public void SetDestination(Vector3 destination, float stoppingDistance = 0.25f)
        {
            if (!_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            // Keep an active smart detour alive if caller re-issues essentially the same goal
            if (_hasActiveDestination
                && _detourController.IsDetourWaypoint
                && NavPathCornerAnalyzer.GetHorizontalDistanceBetween(_finalDestination, destination) < 0.65f)
            {
                _finalDestination = destination;
                _navMeshAgent.stoppingDistance = stoppingDistance;
                return;
            }

            _finalDestination = destination;
            _hasIntermediateWaypoint = false;
            _detourController.ClearDetourState();
            _hasActiveDestination = true;
            _isPivotingInPlace = false;
            _lockedPivotSign = 0f;
            _gaitController.ClearHoldTimer();
            _navMeshAgent.stoppingDistance = stoppingDistance;
            _navMeshAgent.SetDestination(destination);
            _navMeshAgent.isStopped = _isMovementPaused;
            _detourController.ResetProgressTracking(transform.position);
        }

        public void SetDestinationWithCornerWaypoint(
            Vector3 intermediateWaypoint,
            Vector3 finalDestination,
            float cornerReachDistance,
            float stoppingDistance = 0.25f)
        {
            if (!_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            _finalDestination = finalDestination;
            _intermediateWaypoint = intermediateWaypoint;
            _cornerReachDistance = Mathf.Max(0.5f, cornerReachDistance);
            _hasIntermediateWaypoint = true;
            _detourController.ClearDetourState();
            _hasActiveDestination = true;
            _isPivotingInPlace = false;
            _lockedPivotSign = 0f;
            _gaitController.ClearHoldTimer();

            _navMeshAgent.stoppingDistance = stoppingDistance;
            _navMeshAgent.SetDestination(intermediateWaypoint);
            _navMeshAgent.isStopped = _isMovementPaused;
            _detourController.ResetProgressTracking(transform.position);
        }

        public void TickWaypoints()
        {
            if (!_hasActiveDestination || !_hasIntermediateWaypoint || !_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            Vector3 delta = _intermediateWaypoint - transform.position;
            delta.y = 0f;

            bool reachedWaypoint = delta.sqrMagnitude <= _cornerReachDistance * _cornerReachDistance;

            // Safeguard against a missed/bypassed corner waypoint dragging a wolf backwards through the pack
            if (!reachedWaypoint && !_detourController.IsDetourWaypoint)
            {
                float distWolfToGoal = GetHorizontalDistanceTo(_finalDestination);
                float distWpToGoal = NavPathCornerAnalyzer.GetHorizontalDistanceBetween(_intermediateWaypoint, _finalDestination);
                if (distWolfToGoal + 0.5f < distWpToGoal)
                {
                    reachedWaypoint = true;
                }
            }

            if (reachedWaypoint)
            {
                _hasIntermediateWaypoint = false;
                _detourController.ClearDetourState();
                _navMeshAgent.SetDestination(_finalDestination);
                _detourController.ResetProgressTracking(transform.position);
            }
        }

        public bool HasReachedDestination(float arrivalThreshold)
        {
            if (!_hasActiveDestination)
            {
                return true;
            }

            if (_hasIntermediateWaypoint)
            {
                return false;
            }

            if (!_navMeshAgent.isOnNavMesh || _navMeshAgent.pathPending)
            {
                return false;
            }

            float effectiveThreshold = Mathf.Max(arrivalThreshold, _navMeshAgent.stoppingDistance);
            Vector3 toGoal = _finalDestination - transform.position;
            toGoal.y = 0f;
            float distToGoal = toGoal.magnitude;

            // If wall-clearance holds the wolf right next to a map border/wall destination, complete cleanly
            if (_detourController.NearGoalStallTimer >= 0.75f && distToGoal <= effectiveThreshold + 1.15f)
            {
                return true;
            }

            float maxGeometricDist = effectiveThreshold + 0.75f;
            if (distToGoal > maxGeometricDist)
            {
                return false;
            }

            if (distToGoal <= effectiveThreshold
                && !NavMesh.Raycast(transform.position, _finalDestination, out _, NavMesh.AllAreas))
            {
                return true;
            }

            return _navMeshAgent.hasPath && _navMeshAgent.remainingDistance <= effectiveThreshold;
        }

        public void SetAgentEnabled(bool enabled)
        {
            if (_navMeshAgent == null)
            {
                return;
            }

            if (!enabled && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
            {
                _navMeshAgent.isStopped = true;
                _navMeshAgent.ResetPath();
            }

            _navMeshAgent.enabled = enabled;
        }

        public void SetUpdateRotation(bool enabled)
        {
            _updateRotationEnabled = enabled;
            if (_navMeshAgent != null)
            {
                _navMeshAgent.updateRotation = false;
            }
        }

        public void SetAvoidancePriority(int priority)
        {
            if (_navMeshAgent != null)
            {
                _navMeshAgent.avoidancePriority = Mathf.Clamp(priority, 0, 99);
            }
        }

        public void ApplySeparationOffset(Vector3 worldOffset)
        {
            if (_navMeshAgent == null || !_navMeshAgent.enabled || !_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            worldOffset.y = 0f;
            float magSqr = worldOffset.sqrMagnitude;
            if (magSqr < 0.000001f)
            {
                return;
            }

            // Cap single-frame external/depenetration push step and route through wall-safe NavMesh mover
            const float maxStep = 0.14f;
            if (magSqr > maxStep * maxStep)
            {
                worldOffset = worldOffset.normalized * maxStep;
            }

            MoveTransformOnNavMesh(worldOffset, 0f, false);
        }

        public void ApplyDynamicObstacleDeflection(Vector3 pushDir, Vector3 obstacleVelocity, float deltaTime)
        {
            if (IsLyingDown || deltaTime <= 0.0001f)
            {
                return;
            }

            pushDir.y = 0f;
            if (pushDir.sqrMagnitude < 0.0001f)
            {
                return;
            }

            pushDir.Normalize();
            HasDynamicObstacleThreat = true;
            _gaitController.ForceManeuverWalk(0.45f);

            Vector3 wolfFwd = transform.forward;
            wolfFwd.y = 0f;
            if (wolfFwd.sqrMagnitude < 0.0001f)
            {
                return;
            }

            wolfFwd.Normalize();
            float fwdDotPush = Vector3.Dot(wolfFwd, pushDir);

            // If wolf is nosing into the block, trim forward drive so it stops grinding against the face
            if (fwdDotPush < -0.10f)
            {
                _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, 1.6f, 14f * deltaTime);
            }

            // When pushed perpendicular or nose-in by a moving block, smoothly peel heading off the face
            // toward the outward/trailing escape vector instead of riding sideways at 100% slip.
            if (fwdDotPush < 0.55f)
            {
                Vector3 tangent = new Vector3(-pushDir.z, 0f, pushDir.x);
                if (Vector3.Dot(tangent, wolfFwd) < 0f)
                {
                    tangent = -tangent;
                }

                // If the block is moving along the tangent, prefer escaping behind its trailing end unless already past center
                obstacleVelocity.y = 0f;
                if (obstacleVelocity.sqrMagnitude > 0.25f)
                {
                    Vector3 obsDir = obstacleVelocity.normalized;
                    if (Mathf.Abs(Vector3.Dot(pushDir, obsDir)) < 0.55f && Vector3.Dot(tangent, obsDir) > 0.4f)
                    {
                        tangent = -tangent;
                    }
                }

                Vector3 escapeDir = (pushDir * 0.72f + tangent * 0.69f).normalized;
                float signedAngle = Vector3.SignedAngle(wolfFwd, escapeDir, Vector3.up);
                float maxDeflectDeg = 145f * deltaTime;
                float stepDeg = Mathf.Clamp(signedAngle, -maxDeflectDeg, maxDeflectDeg);
                transform.Rotate(0f, stepDeg, 0f, Space.World);
            }
        }

        public void Stop()
        {
            ResetMotorAndSteeringState();

            if (_navMeshAgent != null && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
            {
                _navMeshAgent.nextPosition = transform.position;
                _navMeshAgent.isStopped = true;
                _navMeshAgent.ResetPath();
                _navMeshAgent.velocity = Vector3.zero;
            }
        }

        public void WarpTo(Vector3 worldPosition)
        {
            ResetMotorAndSteeringState();

            if (NavMesh.SamplePosition(worldPosition, out NavMeshHit hit, GameConstants.Physics.NavMeshSampleDistance, NavMesh.AllAreas))
            {
                _navMeshAgent.Warp(hit.position);
                transform.position = hit.position;
            }
            else
            {
                _navMeshAgent.Warp(worldPosition);
                transform.position = worldPosition;
            }

            _detourController.ResetAll(transform.position);
            _navMeshAgent.nextPosition = transform.position;
            _navMeshAgent.isStopped = true;
            _navMeshAgent.ResetPath();
            _previousFramePosition = transform.position;
            _realWorldSpeed = 0f;
            _signedForwardWorldSpeed = 0f;
            _lateralWorldSpeed = 0f;
            _sustainedBackwardPushTime = 0f;
            _reverseStepIntensity = 0f;
        }

        private void ResetMotorAndSteeringState()
        {
            _hasActiveDestination = false;
            _hasIntermediateWaypoint = false;
            _detourController.ResetAll(transform.position);
            _isMovementPaused = false;
            _isPivotingInPlace = false;
            _continuousPivotTimer = 0f;
            _lockedPivotSign = 0f;
            _cumulativeTurnDegrees = 0f;
            _spinFuseTimer = 0f;
            _motorForwardSpeed = 0f;
            _dynamicSpeedMultiplier = 1f;
            _targetDynamicSpeedMultiplier = 1f;
            _turnSpeedMultiplier = 1f;
            _gaitController.Reset();
            _currentAngularVelocity = 0f;
            _currentTurnNormalized = 0f;
            _currentTurnSharpness = 0f;
            SmoothedSteering = Vector3.zero;
            CorridorSteerScale = 1f;
            ForwardCongestion = 0f;
            HasDynamicObstacleThreat = false;
            IsOvertakingClearFlank = false;
            HasForwardContact = false;
            ForwardContactSpeedCap = 999f;
            PreferredOvertakeSign = 0;
            OvertakeCommitTimer = 0f;
        }

        private void ApplyEffectiveSpeed()
        {
            // Keep NavMeshAgent internal speed tiny so Unity's path corridor stays active
            // while MoveAgent's non-holonomic motor owns 100% of world forward speed.
            if (_navMeshAgent != null)
            {
                _navMeshAgent.speed = 0.01f;
            }
        }
    }
}
