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

        private Vector3 _finalDestination;
        private Vector3 _intermediateWaypoint;
        private Vector3 _previousFramePosition;
        private float _realWorldSpeed;
        private float _signedForwardWorldSpeed;
        private float _sustainedBackwardPushTime;
        private float _reverseStepIntensity;
        private bool _hasIntermediateWaypoint;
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
        private int _dominanceAvoidancePriority = 50;

        public Vector3 Position => transform.position;
        public Vector3 Forward => transform.forward;
        public Vector3 FinalDestination => _finalDestination;
        public Vector3 Velocity => _navMeshAgent != null && _navMeshAgent.enabled ? _navMeshAgent.velocity : Vector3.zero;
        public float Radius => _navMeshAgent != null ? _navMeshAgent.radius : 0.72f;
        public float CurrentSpeed => _navMeshAgent != null && _navMeshAgent.enabled ? _navMeshAgent.velocity.magnitude : 0f;
        public float DesiredSpeed => Mathf.Max(0.5f, _baseSpeed * _individualSpeedMultiplier);
        public float RealWorldSpeed => _realWorldSpeed;
        public float ReverseStepIntensity => _reverseStepIntensity;
        public float BackwardPushSpeed => Mathf.Max(0f, -_signedForwardWorldSpeed);
        public float CurrentTurnNormalized => _currentTurnNormalized;
        public float CurrentTurnSharpness => _currentTurnSharpness;
        public bool IsPivotingInPlace => _isPivotingInPlace;
        public bool IsLyingDown { get; set; }
        public float VisualScale { get; set; } = 1f;
        public bool HasActiveDestination => _hasActiveDestination;
        public bool HasIntermediateWaypoint => _hasIntermediateWaypoint;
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
            float standstillEnterAngle = Mathf.Max(36f, stopAngle * 0.72f);
            float enterAngle = currentSpeed < 1.25f ? standstillEnterAngle : stopAngle;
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
                    // Lock turn sign for the entire pivot so crossing +-180 deg can NEVER flip direction!
                    _lockedPivotSign = signedAngle >= 0f ? 1f : -1f;
                }
            }
            else if (absAngle <= exitAngle)
            {
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
            }

            bool holdPosition = _isPivotingInPlace || (_navMeshAgent.pathPending && farEnoughToPivot && absAngle >= standstillEnterAngle);
            _navMeshAgent.isStopped = holdPosition;

            if (_isPivotingInPlace)
            {
                // Rapidly damp residual forward velocity so a running wolf brakes cleanly without coasting while pivoting
                if (_navMeshAgent.velocity.sqrMagnitude > 0.01f)
                {
                    _navMeshAgent.velocity = Vector3.MoveTowards(_navMeshAgent.velocity, Vector3.zero, 20f * deltaTime);
                }

                float turnSign = Mathf.Abs(_lockedPivotSign) > 0.5f ? _lockedPivotSign : (signedAngle >= 0f ? 1f : -1f);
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
            float effectiveMaxTurnRate = _spinFuseTimer > 0f
                ? Mathf.Min(_angularTurnSpeed, 95f)
                : _angularTurnSpeed * Mathf.Lerp(1f, _runTurnRateMultiplier, speedRatio);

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
                : Mathf.SmoothStep(0.35f, 1f, Mathf.InverseLerp(stopAngle, 12f, absAngle));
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

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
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

            _dynamicRepathTimer -= dt;
            if (_dynamicRepathTimer > 0f)
            {
                return;
            }

            // Per-wolf staggered repath cadence (0.24..0.40s) so packs re-evaluate carving obstacles (e.g. turnstiles)
            // without synchronized CPU spikes
            float stagger = Mathf.Repeat(PerlinSeed * 0.37f, 1f);
            _dynamicRepathTimer = 0.24f + stagger * 0.16f;

            if (_navMeshAgent.pathPending)
            {
                return;
            }

            bool pathBlockedOrMissing = !_navMeshAgent.hasPath || _navMeshAgent.pathStatus != NavMeshPathStatus.PathComplete;
            bool stalledFarFromGoal = _navMeshAgent.velocity.sqrMagnitude < 0.16f && DistanceToGoal > 1.35f;

            if (pathBlockedOrMissing || stalledFarFromGoal)
            {
                if (_hasIntermediateWaypoint && pathBlockedOrMissing)
                {
                    _hasIntermediateWaypoint = false;
                }

                Vector3 target = _hasIntermediateWaypoint ? _intermediateWaypoint : _finalDestination;
                _navMeshAgent.isStopped = false;
                _navMeshAgent.SetDestination(target);
            }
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

            _finalDestination = destination;
            _hasIntermediateWaypoint = false;
            _hasActiveDestination = true;
            _navMeshAgent.stoppingDistance = stoppingDistance;
            _navMeshAgent.SetDestination(destination);
            _navMeshAgent.isStopped = _isMovementPaused || ShouldHoldForInitialPivot(destination);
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
            _hasActiveDestination = true;

            _navMeshAgent.stoppingDistance = stoppingDistance;
            _navMeshAgent.SetDestination(intermediateWaypoint);
            _navMeshAgent.isStopped = _isMovementPaused || ShouldHoldForInitialPivot(intermediateWaypoint);
        }

        private bool ShouldHoldForInitialPivot(Vector3 targetPoint)
        {
            if (!_updateRotationEnabled)
            {
                return false;
            }

            Vector3 toTarget = targetPoint - transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude < 0.04f)
            {
                return false;
            }

            Vector3 fwd = transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f)
            {
                return false;
            }

            float signedAngle = Vector3.SignedAngle(fwd.normalized, toTarget.normalized, Vector3.up);
            float absAngle = Mathf.Abs(signedAngle);
            float enterAngle = CurrentSpeed < 1.25f
                ? Mathf.Max(36f, _pivotStopAngle * 0.72f)
                : _pivotStopAngle;

            if (absAngle >= enterAngle && toTarget.sqrMagnitude > 1.44f && _spinFuseTimer <= 0f)
            {
                _isPivotingInPlace = true;
                _lockedPivotSign = signedAngle >= 0f ? 1f : -1f;
                return true;
            }

            return false;
        }

        public void TickWaypoints()
        {
            if (!_hasActiveDestination || !_hasIntermediateWaypoint || !_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            Vector3 delta = _intermediateWaypoint - transform.position;
            delta.y = 0f;

            if (delta.sqrMagnitude <= _cornerReachDistance * _cornerReachDistance)
            {
                _hasIntermediateWaypoint = false;
                _navMeshAgent.SetDestination(_finalDestination);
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
            float maxGeometricDist = effectiveThreshold + 0.75f;
            if (toGoal.sqrMagnitude > maxGeometricDist * maxGeometricDist)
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
            if (_navMeshAgent != null && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
            {
                worldOffset.y = 0f;
                _navMeshAgent.Move(worldOffset);
            }
        }

        public void Stop()
        {
            _hasActiveDestination = false;
            _hasIntermediateWaypoint = false;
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
