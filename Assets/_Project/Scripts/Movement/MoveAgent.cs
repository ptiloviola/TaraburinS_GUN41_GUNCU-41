using System;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;

namespace WolfPack.Movement
{
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class MoveAgent : MonoBehaviour
    {
        private static readonly float[] DetourAnglesDeg = { 85f, -85f, 115f, -115f, 145f, -145f, 55f, -55f, 175f };
        private static readonly float[] DetourDistances = { 5.5f, 9.5f, 13.5f };

        [SerializeField] private NavMeshAgent _navMeshAgent;

        private NavMeshPath _detourProbePath;
        private NavMeshPath _detourLeg2Path;
        private readonly Vector3[] _detourCornerBuffer = new Vector3[32];
        private Vector3 _finalDestination;
        private Vector3 _intermediateWaypoint;
        private Vector3 _previousFramePosition;
        private float _realWorldSpeed;
        private float _signedForwardWorldSpeed;
        private float _sustainedBackwardPushTime;
        private float _reverseStepIntensity;
        private bool _hasIntermediateWaypoint;
        private bool _isDetourWaypoint;
        private bool _hasActiveDestination;
        private float _cornerReachDistance = 1.5f;
        private float _baseSpeed = 4.5f;
        private float _individualSpeedMultiplier = 1f;
        private float _dynamicSpeedMultiplier = 1f;
        private float _turnSpeedMultiplier = 1f;
        private float _angularTurnSpeed = 110f;
        private float _runTurnRateMultiplier = 0.65f;
        private float _turnSlowdownMax = 0.44f;
        private float _turnInertiaResponsiveness = 4.6f;
        private float _pivotStopAngle = 78f;
        private float _pivotExitAngle = 32f;
        private float _pivotInPlaceTurnSpeed = 185f;
        private float _turnAnimSensitivity = 1.0f;
        private float _currentAngularVelocity;
        private float _currentTurnNormalized;
        private float _currentTurnSharpness;
        private bool _updateRotationEnabled = true;
        private bool _isMovementPaused;
        private bool _isPivotingInPlace;
        private float _lockedPivotSign;
        private float _cumulativeTurnDegrees;
        private float _spinFuseTimer;
        private float _dynamicRepathTimer = 0.25f;
        private float _progressCheckTimer = 0.75f;
        private Vector3 _lastProgressPosition;
        private float _stuckDuration;
        private float _nearGoalStallTimer;
        private float _unreachableDuration;
        private float _detourCooldown;
        private float _activeDetourTimer;
        private int _dominanceAvoidancePriority = 50;

        public Vector3 Position => transform.position;
        public Vector3 Forward => transform.forward;
        public Vector3 FinalDestination => _finalDestination;
        public Vector3 Velocity => _navMeshAgent != null && _navMeshAgent.enabled ? _navMeshAgent.velocity : Vector3.zero;
        public float Radius => _navMeshAgent != null ? _navMeshAgent.radius : 0.72f;
        public float CurrentSpeed => _navMeshAgent != null && _navMeshAgent.enabled ? _navMeshAgent.velocity.magnitude : 0f;
        public float DesiredSpeed => Mathf.Max(0.5f, _baseSpeed * _individualSpeedMultiplier);
        public float RealWorldSpeed => _realWorldSpeed;
        public float SignedForwardWorldSpeed => _signedForwardWorldSpeed;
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
        public bool IsAgentStopped => _navMeshAgent != null && _navMeshAgent.isStopped;
        public Vector3 SteeringTarget => _navMeshAgent != null && _navMeshAgent.hasPath ? _navMeshAgent.steeringTarget : _finalDestination;
        public float UnreachableDuration => _unreachableDuration;
        public bool IsTrappedUnreachable(float delaySeconds) => _unreachableDuration >= Mathf.Max(0.4f, delaySeconds);
        public float Dominance { get; private set; } = 50f;
        public float PerlinSeed { get; private set; }
        public bool IsDesperatelyHungry { get; set; }
        public Vector3 SmoothedSteering { get; set; }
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

            // MoveAgent owns smooth inertia-based rotation so wolves carve natural arcs instead of snapping
            _navMeshAgent.updateRotation = false;
            _previousFramePosition = transform.position;
            _lastProgressPosition = transform.position;
            _detourProbePath = new NavMeshPath();
            _detourLeg2Path = new NavMeshPath();
        }

        public void SetMovementPaused(bool paused)
        {
            _isMovementPaused = paused;
            if (_navMeshAgent != null && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
            {
                _navMeshAgent.isStopped = paused || !_hasActiveDestination || _isPivotingInPlace;
                if (paused)
                {
                    _navMeshAgent.velocity = Vector3.zero;
                }
            }
        }

        public void TickTurning(float deltaTime, float maxRunSpeed)
        {
            if (deltaTime <= 0.0001f || _navMeshAgent == null || !_navMeshAgent.enabled || !_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            if (_isMovementPaused || !_hasActiveDestination || !_updateRotationEnabled)
            {
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
                _cumulativeTurnDegrees = Mathf.Max(0f, _cumulativeTurnDegrees - 160f * deltaTime);
                float decayT = Mathf.Clamp01(8f * deltaTime);
                _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, decayT);
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, decayT);
                _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 0f, decayT);
                if (Mathf.Abs(_turnSpeedMultiplier - 1f) > 0.002f)
                {
                    _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, 1f, decayT);
                    ApplyEffectiveSpeed();
                }

                return;
            }

            if (_spinFuseTimer > 0f)
            {
                _spinFuseTimer -= deltaTime;
            }

            // While NavMesh is still solving a freshly issued path (typically 1-2 frames), do NOT pivot toward
            // a wall-blind straight line; wait for the real NavMesh steeringTarget before turning.
            if (_navMeshAgent.pathPending)
            {
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
                _navMeshAgent.isStopped = _isMovementPaused;
                float pendingDecayT = Mathf.Clamp01(6f * deltaTime);
                _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, pendingDecayT);
                return;
            }

            // Decay rolling spin accumulator whenever not turning sharply
            _cumulativeTurnDegrees = Mathf.Max(0f, _cumulativeTurnDegrees - 105f * deltaTime);

            // Compute clean path heading from NavMesh steeringTarget (immune to RVO velocity spikes!),
            // only blending desiredVelocity when it agrees with the path direction
            Vector3 desiredDir = Vector3.zero;
            if (!_navMeshAgent.pathPending && _navMeshAgent.hasPath)
            {
                Vector3 toSteeringTarget = _navMeshAgent.steeringTarget - transform.position;
                toSteeringTarget.y = 0f;
                if (toSteeringTarget.sqrMagnitude >= 0.09f)
                {
                    desiredDir = toSteeringTarget.normalized;
                    if (!_isPivotingInPlace && _spinFuseTimer <= 0f)
                    {
                        Vector3 navDesVel = _navMeshAgent.desiredVelocity;
                        navDesVel.y = 0f;
                        if (navDesVel.sqrMagnitude > 0.25f)
                        {
                            Vector3 navDesDir = navDesVel.normalized;
                            // Reject RVO spikes that point sideways/backwards relative to the actual path
                            if (Vector3.Dot(desiredDir, navDesDir) > 0.40f)
                            {
                                desiredDir = Vector3.Lerp(desiredDir, navDesDir, 0.35f).normalized;
                            }
                        }
                    }
                }
            }

            if (desiredDir.sqrMagnitude < 0.04f)
            {
                Vector3 fallbackTarget = _hasIntermediateWaypoint ? _intermediateWaypoint : _finalDestination;
                Vector3 toFallback = fallbackTarget - transform.position;
                toFallback.y = 0f;
                if (toFallback.sqrMagnitude >= 0.09f)
                {
                    desiredDir = toFallback.normalized;
                }
            }

            if (desiredDir.sqrMagnitude < 0.04f)
            {
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
                _navMeshAgent.isStopped = false;
                float decayT = Mathf.Clamp01(6f * deltaTime);
                _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, decayT);
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, decayT);
                _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 0f, decayT);
                _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, 1f, decayT);
                ApplyEffectiveSpeed();
                return;
            }

            // Gently lean wolf heading into CrowdSteeringSystem lateral weaves (clamped <= 22 deg off-path)
            // so overtaking/avoidance turns the nose naturally instead of skating sideways!
            if (!_isPivotingInPlace && _spinFuseTimer <= 0f && desiredDir.sqrMagnitude >= 0.04f)
            {
                float navSpd = CurrentSpeed;
                if (navSpd > 0.65f)
                {
                    Vector3 steerVel = SmoothedSteering;
                    steerVel.y = 0f;
                    if (steerVel.sqrMagnitude > 0.04f)
                    {
                        Vector3 combined = desiredDir * Mathf.Max(1.8f, navSpd) + steerVel * 0.75f;
                        combined.y = 0f;
                        if (combined.sqrMagnitude > 0.04f)
                        {
                            float offPathDeg = Vector3.SignedAngle(desiredDir, combined.normalized, Vector3.up);
                            float clampedDeg = Mathf.Clamp(offPathDeg, -22f, 22f);
                            desiredDir = (Quaternion.Euler(0f, clampedDeg, 0f) * desiredDir).normalized;
                        }
                    }
                }
            }

            Vector3 currentFwd = transform.forward;
            currentFwd.y = 0f;
            if (currentFwd.sqrMagnitude < 0.001f) currentFwd = Vector3.forward;
            else currentFwd.Normalize();

            float signedAngle = Vector3.SignedAngle(currentFwd, desiredDir, Vector3.up);
            float absAngle = Mathf.Abs(signedAngle);

            float currentSpeed = CurrentSpeed;
            float speedRatio = Mathf.Clamp01(currentSpeed / Mathf.Max(0.5f, maxRunSpeed));

            // Anti-spin circuit breaker: if a wolf ever accumulates > 205 deg in ~1.8s (e.g. crowded corner),
            // disengage pivot and smoothly align directly toward goal so spinning 1-2 revolutions is impossible
            if (_cumulativeTurnDegrees > 205f && _spinFuseTimer <= 0f)
            {
                _spinFuseTimer = 1.25f;
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
                _cumulativeTurnDegrees = 0f;
            }

            float stopAngle = Mathf.Clamp(_pivotStopAngle, 35f, 130f);
            float standstillEnterAngle = Mathf.Max(42f, stopAngle * 0.72f);
            // Moving wolves carve 75..107 deg corners smoothly in motion instead of dead-stopping into traffic cones;
            // reserve full dead-stop pivots while running for true reversals (>= 108 deg) and standstill launches.
            float movingEnterAngle = Mathf.Max(stopAngle, 108f);
            float enterAngle = currentSpeed < 1.25f ? standstillEnterAngle : movingEnterAngle;
            float exitAngle = Mathf.Clamp(_pivotExitAngle, 10f, Mathf.Max(14f, stopAngle - 8f));
            bool farEnoughToPivot = DistanceToGoal > 1.20f;

            if (_spinFuseTimer > 0f || !farEnoughToPivot)
            {
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
            }
            else if (!_isPivotingInPlace)
            {
                if (absAngle >= enterAngle)
                {
                    _isPivotingInPlace = true;
                    _lockedPivotSign = signedAngle >= 0f ? 1f : -1f;
                }
            }
            else if (absAngle <= exitAngle)
            {
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
            }

            _navMeshAgent.isStopped = _isPivotingInPlace;

            if (_isPivotingInPlace)
            {
                // Rapidly damp residual forward velocity so a running wolf brakes cleanly without coasting while pivoting
                Vector3 currentVel = _navMeshAgent.velocity;
                if (currentVel.sqrMagnitude > 0.01f)
                {
                    // Guard against single-frame NavMeshAgent.Move() velocity spikes so braking never coasts at 20+ m/s
                    float maxBrakeVel = Mathf.Max(4f, DesiredSpeed * 1.25f);
                    if (currentVel.sqrMagnitude > maxBrakeVel * maxBrakeVel)
                    {
                        currentVel = currentVel.normalized * maxBrakeVel;
                    }

                    _navMeshAgent.velocity = Vector3.MoveTowards(currentVel, Vector3.zero, 20f * deltaTime);
                }

                // Only lock turn direction inside the rear +-180 deg deadzone (>= 148 deg);
                // below 148 deg ALWAYS take the shortest arc so shifting targets can NEVER cause a 300-deg wrong-way spin!
                float turnSign;
                if (absAngle >= 148f && Mathf.Abs(_lockedPivotSign) > 0.5f)
                {
                    turnSign = _lockedPivotSign;
                }
                else
                {
                    turnSign = signedAngle >= 0f ? 1f : -1f;
                    _lockedPivotSign = turnSign;
                }

                float pivotMaxRate = Mathf.Clamp(_pivotInPlaceTurnSpeed, 90f, 320f);
                float pivotAngleResponse = Mathf.SmoothStep(0.32f, 1f, Mathf.Clamp01(absAngle / 65f));
                float desiredPivotVel = turnSign * pivotAngleResponse * pivotMaxRate;
                float pivotInertia = Mathf.Clamp01(Mathf.Max(9f, _turnInertiaResponsiveness * 2.0f) * deltaTime);
                _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, desiredPivotVel, pivotInertia);

                float stepDeg = _currentAngularVelocity * deltaTime;
                // Strictly clamp step so rotation can NEVER overshoot target angle
                if (Mathf.Sign(stepDeg) == Mathf.Sign(signedAngle) && Mathf.Abs(stepDeg) > absAngle)
                {
                    stepDeg = signedAngle;
                }

                transform.Rotate(0f, stepDeg, 0f, Space.World);
                _cumulativeTurnDegrees += Mathf.Abs(stepDeg);

                _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 1f, Mathf.Clamp01(14f * deltaTime));
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, turnSign, Mathf.Clamp01(14f * deltaTime));

                _turnSpeedMultiplier = 0.36f;
                ApplyEffectiveSpeed();
                return;
            }

            // Normal moving / smooth post-pivot launch (or calm anti-spin recovery)
            float baseMoveTurnRate = _angularTurnSpeed * Mathf.Lerp(1f, _runTurnRateMultiplier, speedRatio);
            float sharpCornerBoost = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(55f, movingEnterAngle, absAngle));
            float sharpTurnRate = Mathf.Max(baseMoveTurnRate, Mathf.Clamp(_pivotInPlaceTurnSpeed, 90f, 320f) * 0.85f);
            float effectiveMaxTurnRate = _spinFuseTimer > 0f
                ? Mathf.Min(_angularTurnSpeed, 95f)
                : Mathf.Lerp(baseMoveTurnRate, sharpTurnRate, sharpCornerBoost);

            float angleRatio = Mathf.Clamp01(absAngle / 55f);
            float smoothAngleResponse = Mathf.SmoothStep(0f, 1f, angleRatio);
            float desiredAngularVel = Mathf.Sign(signedAngle) * smoothAngleResponse * effectiveMaxTurnRate;
            float inertiaT = Mathf.Clamp01(_turnInertiaResponsiveness * deltaTime);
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

            // Smooth C1 heading gate + cornering deceleration
            float headingGate = _spinFuseTimer > 0f
                ? 0.85f
                : Mathf.SmoothStep(0.30f, 1f, Mathf.InverseLerp(movingEnterAngle, 14f, absAngle));
            float angleFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((absAngle - 6f) / 68f));
            float rateFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Abs(_currentAngularVelocity) / Mathf.Max(22f, effectiveMaxTurnRate)));
            float turnSeverity = Mathf.Max(angleFactor * 0.75f, rateFactor * 0.85f);

            float minFloorMultiplier = Mathf.Lerp(0.60f, 0.48f, speedRatio);
            float cornerSlowdown = Mathf.Max(minFloorMultiplier, 1f - _turnSlowdownMax * turnSeverity);
            float targetTurnSpeedMult = Mathf.Min(headingGate, cornerSlowdown);

            _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, Mathf.Clamp(targetTurnSpeedMult, 0.32f, 1f), Mathf.Clamp01(5.5f * deltaTime));
            ApplyEffectiveSpeed();

            bool isActuallyMoving = currentSpeed > 0.15f || _realWorldSpeed > 0.15f;
            float targetSharpness = isActuallyMoving ? Mathf.Clamp01(turnSeverity) : 0f;
            _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, targetSharpness, Mathf.Clamp01(5.5f * deltaTime));

            if (!isActuallyMoving && absAngle < 14f)
            {
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, Mathf.Clamp01(7f * deltaTime));
            }
            else
            {
                float sens = Mathf.Clamp(_turnAnimSensitivity, 0.4f, 2.0f);
                float normFromRate = Mathf.Clamp((_currentAngularVelocity / Mathf.Max(25f, effectiveMaxTurnRate * 0.78f)) * sens, -1f, 1f);
                float normFromAngle = Mathf.Clamp((signedAngle / 50f) * sens, -1f, 1f);
                float rawTurn = Mathf.Clamp(normFromRate * 0.72f + normFromAngle * 0.28f, -1f, 1f);
                float smoothMag = Mathf.SmoothStep(0f, 1f, Mathf.Abs(rawTurn));
                float targetTurnNorm = Mathf.Sign(rawTurn) * smoothMag;
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, targetTurnNorm, Mathf.Clamp01(5.5f * deltaTime));
            }
        }

        // Centralized post-movement tick invoked by WolfSpawnerService.LateTick() (zero per-agent LateUpdate overhead)
        public void TickLate(float dt)
        {
            if (dt > 0.0001f)
            {
                Vector3 delta = transform.position - _previousFramePosition;
                delta.y = 0f;
                float instantSpeed = delta.magnitude / dt;
                _realWorldSpeed = Mathf.Lerp(_realWorldSpeed, instantSpeed, Mathf.Clamp01(12f * dt));

                Vector3 fwd = transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.001f)
                {
                    float instantSignedFwd = Vector3.Dot(delta / dt, fwd.normalized);
                    _signedForwardWorldSpeed = Mathf.Lerp(_signedForwardWorldSpeed, instantSignedFwd, Mathf.Clamp01(14f * dt));
                }
                else
                {
                    _signedForwardWorldSpeed = 0f;
                }

                UpdateBackwardPushResponse(dt);
                TickWaypoints();
                TickDynamicObstacleRepath(dt);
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

        private void TickDynamicObstacleRepath(float dt)
        {
            if (!_hasActiveDestination || _isMovementPaused || _isPivotingInPlace
                || _navMeshAgent == null || !_navMeshAgent.enabled || !_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            if (_detourCooldown > 0f)
            {
                _detourCooldown -= dt;
            }

            // Expire active detour waypoint if it takes too long so the wolf re-evaluates direct/alternate exits
            if (_isDetourWaypoint)
            {
                _activeDetourTimer -= dt;
                if (_activeDetourTimer <= 0f)
                {
                    _hasIntermediateWaypoint = false;
                    _isDetourWaypoint = false;
                    _navMeshAgent.isStopped = false;
                    _navMeshAgent.SetDestination(_finalDestination);
                    ResetProgressTracking();
                }
            }

            // Track stall very close to destination (e.g. player clicked right against a wall or map border
            // where wall-clearance keeps the wolf ~0.85m off the edge)
            if (!_hasIntermediateWaypoint && DistanceToGoal <= 1.85f && _realWorldSpeed < 0.35f)
            {
                _nearGoalStallTimer += dt;
            }
            else
            {
                _nearGoalStallTimer = 0f;
            }

            // Monitor TRUE world displacement from anchor (never Euclidean distance to goal,
            // which temporarily grows in winding maze switchbacks and caused false 180-deg detour reversals!)
            if (DistanceToGoal > 1.85f)
            {
                _progressCheckTimer -= dt;
                if (_progressCheckTimer <= 0f)
                {
                    _progressCheckTimer = 0.75f;
                    float movedFromAnchor = GetHorizontalDistanceBetween(transform.position, _lastProgressPosition);
                    bool pathComplete = _navMeshAgent.hasPath && _navMeshAgent.pathStatus == NavMeshPathStatus.PathComplete;

                    if (pathComplete && (movedFromAnchor >= 0.55f || _realWorldSpeed >= 0.85f))
                    {
                        _stuckDuration = 0f;
                    }
                    else if (movedFromAnchor < 0.45f && _realWorldSpeed < 0.70f)
                    {
                        _stuckDuration += 0.75f;
                    }
                    else
                    {
                        _stuckDuration = Mathf.Max(0f, _stuckDuration - 0.50f);
                    }

                    _lastProgressPosition = transform.position;
                }
            }
            else
            {
                _stuckDuration = 0f;
                _lastProgressPosition = transform.position;
            }

            _dynamicRepathTimer -= dt;
            if (_dynamicRepathTimer > 0f)
            {
                return;
            }

            // Per-wolf staggered repath cadence (0.24..0.40s) so packs re-evaluate carving obstacles (e.g. turnstiles & corpses)
            // without synchronized CPU spikes
            float stagger = Mathf.Repeat(PerlinSeed * 0.37f, 1f);
            float repathStep = 0.24f + stagger * 0.16f;
            _dynamicRepathTimer = repathStep;

            if (_navMeshAgent.pathPending)
            {
                return;
            }

            // Track continuous unreachability to final destination (e.g. trapped behind corpse wall in maze)
            bool directComplete = true;
            if (DistanceToGoal > 1.85f)
            {
                if (_detourProbePath == null) _detourProbePath = new NavMeshPath();
                directComplete = NavMesh.CalculatePath(transform.position, _finalDestination, NavMesh.AllAreas, _detourProbePath)
                                 && _detourProbePath.status == NavMeshPathStatus.PathComplete;
                if (directComplete)
                {
                    _unreachableDuration = 0f;
                }
                else
                {
                    _unreachableDuration += repathStep;
                }
            }
            else
            {
                _unreachableDuration = 0f;
            }

            bool agentLacksCompletePath = !_navMeshAgent.hasPath || _navMeshAgent.pathStatus != NavMeshPathStatus.PathComplete;
            bool pathBlockedOrMissing = !directComplete || agentLacksCompletePath;

            if (pathBlockedOrMissing && DistanceToGoal > 1.8f)
            {
                _stuckDuration += 0.45f;
            }

            // Smart Alternate-Passage Detour: ONLY trigger when the NavMesh path is ACTUALLY blocked/incomplete
            // (never reverse wolves walking along a valid PathComplete inside a winding maze corridor!)
            if (pathBlockedOrMissing && _stuckDuration >= 1.05f && _detourCooldown <= 0f && DistanceToGoal > 2.2f)
            {
                if (TryFindSmartDetourWaypoint(out Vector3 bestDetour))
                {
                    _intermediateWaypoint = bestDetour;
                    _hasIntermediateWaypoint = true;
                    _isDetourWaypoint = true;
                    _cornerReachDistance = 2.2f;
                    _activeDetourTimer = 6.5f;
                    _stuckDuration = 0f;
                    _detourCooldown = 2.2f + Mathf.Repeat(PerlinSeed * 0.53f, 1f) * 0.9f;
                    _lastProgressPosition = transform.position;
                    _progressCheckTimer = 0.75f;
                    _navMeshAgent.isStopped = false;
                    _navMeshAgent.SetDestination(bestDetour);
                    return;
                }

                // Back off briefly if no alternate passage is open at this exact instant (e.g. rotating blade crossing)
                _detourCooldown = 1.0f;
            }

            // ONLY re-issue SetDestination when the agent actually lacks a valid complete path
            if (agentLacksCompletePath)
            {
                if (_hasIntermediateWaypoint)
                {
                    _hasIntermediateWaypoint = false;
                    _isDetourWaypoint = false;
                }

                _navMeshAgent.isStopped = false;
                _navMeshAgent.SetDestination(_finalDestination);
            }
        }

        private bool TryFindSmartDetourWaypoint(out Vector3 bestWaypoint)
        {
            bestWaypoint = Vector3.zero;
            if (_detourProbePath == null) _detourProbePath = new NavMeshPath();
            if (_detourLeg2Path == null) _detourLeg2Path = new NavMeshPath();

            Vector3 selfPos = transform.position;
            Vector3 blockedDir;
            if (_navMeshAgent.hasPath && !_navMeshAgent.pathPending)
            {
                blockedDir = _navMeshAgent.steeringTarget - selfPos;
            }
            else
            {
                blockedDir = _finalDestination - selfPos;
            }

            blockedDir.y = 0f;
            if (blockedDir.sqrMagnitude < 0.04f)
            {
                blockedDir = _finalDestination - selfPos;
                blockedDir.y = 0f;
            }

            if (blockedDir.sqrMagnitude < 0.04f)
            {
                blockedDir = transform.forward;
                blockedDir.y = 0f;
            }

            blockedDir.Normalize();
            float bestScore = float.NegativeInfinity;
            bool found = false;

            for (int d = 0; d < DetourDistances.Length; d++)
            {
                float dist = DetourDistances[d];
                for (int a = 0; a < DetourAnglesDeg.Length; a++)
                {
                    Vector3 dir = Quaternion.Euler(0f, DetourAnglesDeg[a], 0f) * blockedDir;
                    Vector3 rawCandidate = selfPos + dir * dist;

                    if (!NavMesh.SamplePosition(rawCandidate, out NavMeshHit navHit, 2.2f, NavMesh.AllAreas))
                    {
                        continue;
                    }

                    Vector3 candidate = navHit.position;
                    Vector3 toCand = candidate - selfPos;
                    toCand.y = 0f;
                    if (toCand.sqrMagnitude < 9.0f) // At least 3.0m away from the jammed pocket
                    {
                        continue;
                    }

                    if (!NavMesh.CalculatePath(selfPos, candidate, NavMesh.AllAreas, _detourProbePath)
                        || _detourProbePath.status != NavMeshPathStatus.PathComplete)
                    {
                        continue;
                    }

                    // Leg 1 must move AWAY from the jammed heading rather than pushing deeper into the same jam
                    int leg1Corners = _detourProbePath.GetCornersNonAlloc(_detourCornerBuffer);
                    if (leg1Corners >= 2)
                    {
                        Vector3 firstStep = _detourCornerBuffer[1] - selfPos;
                        firstStep.y = 0f;
                        if (firstStep.sqrMagnitude > 0.04f && Vector3.Dot(firstStep.normalized, blockedDir) > 0.50f)
                        {
                            continue;
                        }
                    }

                    float len1 = ComputePathLength(_detourCornerBuffer, leg1Corners);
                    if (len1 > dist * 2.15f)
                    {
                        continue;
                    }

                    // Check whether an open path exists from this flank/opposite side all the way to the goal
                    bool hasLeg2 = NavMesh.CalculatePath(candidate, _finalDestination, NavMesh.AllAreas, _detourLeg2Path);
                    bool leg2Complete = hasLeg2 && _detourLeg2Path.status == NavMeshPathStatus.PathComplete;
                    int leg2Corners = hasLeg2 ? _detourLeg2Path.GetCornersNonAlloc(_detourCornerBuffer) : 0;
                    float len2 = leg2Corners >= 2
                        ? ComputePathLength(_detourCornerBuffer, leg2Corners)
                        : GetHorizontalDistanceBetween(candidate, _finalDestination);

                    // Prefer open areas away from walls/corpse clusters and never pick a map-border lip as a detour
                    float edgeClearance = NavMesh.FindClosestEdge(candidate, out NavMeshHit edgeHit, NavMesh.AllAreas)
                        ? Mathf.Min(edgeHit.distance, 3.0f)
                        : 0f;
                    if (edgeClearance < 0.95f)
                    {
                        continue;
                    }

                    float score;
                    if (leg2Complete)
                    {
                        score = 120f - (len1 + len2) * 0.65f + edgeClearance * 3.5f;

                        // Heavily penalize detours whose second leg simply loops straight back through our jammed spot
                        if (PathPassesNearPoint(_detourCornerBuffer, leg2Corners, selfPos, 2.35f))
                        {
                            score -= 35f;
                        }
                    }
                    else
                    {
                        // Even if a rotating blade momentarily seals the alternate exit too, shift to the open
                        // opposite side of the arena so the wolf immediately streams out when the blade clears
                        float lateralSeparation = Vector3.Cross(blockedDir, toCand).magnitude;
                        score = lateralSeparation * 1.4f + edgeClearance * 4.0f - len1 * 0.35f - len2 * 0.25f;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestWaypoint = candidate;
                        found = true;
                    }
                }
            }

            return found;
        }

        public void ResetUnreachableTracking()
        {
            _unreachableDuration = 0f;
        }

        private void ResetProgressTracking()
        {
            _stuckDuration = 0f;
            _nearGoalStallTimer = 0f;
            _unreachableDuration = 0f;
            _progressCheckTimer = 0.75f;
            _lastProgressPosition = transform.position;
        }

        private float GetHorizontalDistanceTo(Vector3 target)
        {
            Vector3 d = target - transform.position;
            d.y = 0f;
            return d.magnitude;
        }

        private static float GetHorizontalDistanceBetween(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            d.y = 0f;
            return d.magnitude;
        }

        private static float ComputePathLength(Vector3[] corners, int count)
        {
            if (corners == null || count < 2)
            {
                return 0f;
            }

            float total = 0f;
            for (int i = 1; i < count; i++)
            {
                total += Vector3.Distance(corners[i - 1], corners[i]);
            }

            return total;
        }

        private static bool PathPassesNearPoint(Vector3[] corners, int count, Vector3 point, float radius)
        {
            if (corners == null || count < 2)
            {
                return false;
            }

            float radSqr = radius * radius;
            for (int i = 1; i < count; i++)
            {
                Vector3 a = corners[i - 1];
                Vector3 b = corners[i];
                a.y = 0f;
                b.y = 0f;
                Vector3 p = new Vector3(point.x, 0f, point.z);
                Vector3 ab = b - a;
                float lenSqr = ab.sqrMagnitude;
                float t = lenSqr > 0.0001f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSqr) : 0f;
                Vector3 closest = a + ab * t;
                if ((p - closest).sqrMagnitude <= radSqr)
                {
                    return true;
                }
            }

            return false;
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
            _turnSpeedMultiplier = 1f;
            _currentAngularVelocity = 0f;
            _currentTurnNormalized = 0f;
            _currentTurnSharpness = 0f;
            _isPivotingInPlace = false;
            SmoothedSteering = Vector3.zero;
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

            if (_navMeshAgent != null)
            {
                _navMeshAgent.updateRotation = false;
                _navMeshAgent.angularSpeed = _angularTurnSpeed;
                _navMeshAgent.acceleration = Mathf.Clamp(acceleration, 3f, 25f);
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
            _dynamicSpeedMultiplier = Mathf.Clamp(multiplier, 0.50f, 1.40f);
            ApplyEffectiveSpeed();
        }

        public void SetDestination(Vector3 destination, float stoppingDistance = 0.25f)
        {
            if (!_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            // Keep an active smart detour alive if caller re-issues essentially the same goal
            if (_hasActiveDestination && _isDetourWaypoint && GetHorizontalDistanceBetween(_finalDestination, destination) < 0.65f)
            {
                _finalDestination = destination;
                _navMeshAgent.stoppingDistance = stoppingDistance;
                return;
            }

            _finalDestination = destination;
            _hasIntermediateWaypoint = false;
            _isDetourWaypoint = false;
            _activeDetourTimer = 0f;
            _hasActiveDestination = true;
            _isPivotingInPlace = false;
            _lockedPivotSign = 0f;
            _navMeshAgent.stoppingDistance = stoppingDistance;
            _navMeshAgent.SetDestination(destination);
            _navMeshAgent.isStopped = _isMovementPaused;
            ResetProgressTracking();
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
            _isDetourWaypoint = false;
            _activeDetourTimer = 0f;
            _hasActiveDestination = true;
            _isPivotingInPlace = false;
            _lockedPivotSign = 0f;

            _navMeshAgent.stoppingDistance = stoppingDistance;
            _navMeshAgent.SetDestination(intermediateWaypoint);
            _navMeshAgent.isStopped = _isMovementPaused;
            ResetProgressTracking();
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
            if (!reachedWaypoint && !_isDetourWaypoint)
            {
                float distWolfToGoal = GetHorizontalDistanceTo(_finalDestination);
                float distWpToGoal = GetHorizontalDistanceBetween(_intermediateWaypoint, _finalDestination);
                if (distWolfToGoal + 0.5f < distWpToGoal)
                {
                    reachedWaypoint = true;
                }
            }

            if (reachedWaypoint)
            {
                _hasIntermediateWaypoint = false;
                _isDetourWaypoint = false;
                _activeDetourTimer = 0f;
                _navMeshAgent.SetDestination(_finalDestination);
                ResetProgressTracking();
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
            if (_nearGoalStallTimer >= 0.75f && distToGoal <= effectiveThreshold + 1.15f)
            {
                return true;
            }

            float maxGeometricDist = effectiveThreshold + 0.75f;
            if (distToGoal > maxGeometricDist)
            {
                return false;
            }

            return _navMeshAgent.remainingDistance <= effectiveThreshold;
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

            // Cap single-frame separation/push step and guard against thin maze wall warping via NavMesh.Raycast
            const float maxStep = 0.14f;
            if (magSqr > maxStep * maxStep)
            {
                worldOffset = worldOffset.normalized * maxStep;
            }

            Vector3 pos = transform.position;
            if (NavMesh.Raycast(pos, pos + worldOffset, out NavMeshHit hit, NavMesh.AllAreas))
            {
                Vector3 wallNormal = hit.normal;
                wallNormal.y = 0f;
                if (wallNormal.sqrMagnitude > 0.001f)
                {
                    wallNormal.Normalize();
                    Vector3 tangentSlide = worldOffset - wallNormal * Vector3.Dot(worldOffset, wallNormal);
                    if (tangentSlide.sqrMagnitude > 0.00001f
                        && !NavMesh.Raycast(pos, pos + tangentSlide, out _, NavMesh.AllAreas))
                    {
                        _navMeshAgent.Move(tangentSlide);
                    }
                }

                return;
            }

            _navMeshAgent.Move(worldOffset);
        }

        public void Stop()
        {
            _hasActiveDestination = false;
            _hasIntermediateWaypoint = false;
            _isDetourWaypoint = false;
            _activeDetourTimer = 0f;
            _stuckDuration = 0f;
            _nearGoalStallTimer = 0f;
            _unreachableDuration = 0f;
            _detourCooldown = 0f;
            _isMovementPaused = false;
            _isPivotingInPlace = false;
            _lockedPivotSign = 0f;
            _cumulativeTurnDegrees = 0f;
            _spinFuseTimer = 0f;
            _dynamicSpeedMultiplier = 1f;
            _turnSpeedMultiplier = 1f;
            _currentAngularVelocity = 0f;
            _currentTurnNormalized = 0f;
            _currentTurnSharpness = 0f;
            SmoothedSteering = Vector3.zero;
            PreferredOvertakeSign = 0;
            OvertakeCommitTimer = 0f;

            if (_navMeshAgent != null && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
            {
                _navMeshAgent.isStopped = true;
                _navMeshAgent.ResetPath();
                _navMeshAgent.velocity = Vector3.zero;
            }
        }

        public void WarpTo(Vector3 worldPosition)
        {
            _hasActiveDestination = false;
            _hasIntermediateWaypoint = false;
            _isDetourWaypoint = false;
            _activeDetourTimer = 0f;
            _stuckDuration = 0f;
            _nearGoalStallTimer = 0f;
            _unreachableDuration = 0f;
            _detourCooldown = 0f;
            _isMovementPaused = false;
            _isPivotingInPlace = false;
            _lockedPivotSign = 0f;
            _cumulativeTurnDegrees = 0f;
            _spinFuseTimer = 0f;
            _dynamicSpeedMultiplier = 1f;
            _turnSpeedMultiplier = 1f;
            _currentAngularVelocity = 0f;
            _currentTurnNormalized = 0f;
            _currentTurnSharpness = 0f;
            SmoothedSteering = Vector3.zero;
            PreferredOvertakeSign = 0;
            OvertakeCommitTimer = 0f;

            if (NavMesh.SamplePosition(worldPosition, out NavMeshHit hit, GameConstants.Physics.NavMeshSampleDistance, NavMesh.AllAreas))
            {
                _navMeshAgent.Warp(hit.position);
            }
            else
            {
                _navMeshAgent.Warp(worldPosition);
            }

            _navMeshAgent.isStopped = true;
            _navMeshAgent.ResetPath();
            _previousFramePosition = transform.position;
            _realWorldSpeed = 0f;
            _signedForwardWorldSpeed = 0f;
            _sustainedBackwardPushTime = 0f;
            _reverseStepIntensity = 0f;
        }

        private void ApplyEffectiveSpeed()
        {
            if (_navMeshAgent != null)
            {
                _navMeshAgent.speed = Mathf.Max(0.45f, _baseSpeed * _individualSpeedMultiplier * _dynamicSpeedMultiplier * _turnSpeedMultiplier);
            }
        }
    }
}
