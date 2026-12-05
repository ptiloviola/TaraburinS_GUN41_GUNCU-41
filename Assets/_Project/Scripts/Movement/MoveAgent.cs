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
        private float _turnInertiaResponsiveness = 5.0f;
        private float _currentAngularVelocity;
        private float _currentTurnNormalized;
        private float _currentTurnSharpness;
        private bool _updateRotationEnabled = true;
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
        public float CurrentTurnNormalized => _currentTurnNormalized;
        public float CurrentTurnSharpness => _currentTurnSharpness;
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

        public void TickTurning(float deltaTime, float maxRunSpeed)
        {
            if (deltaTime <= 0.0001f || _navMeshAgent == null || !_navMeshAgent.enabled || !_navMeshAgent.isOnNavMesh)
            {
                return;
            }

            if (!_hasActiveDestination || !_updateRotationEnabled)
            {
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

            // Prefer NavMesh desiredVelocity (clean path intent, unpolluted by crowd separation pushes)
            Vector3 desiredDir = _navMeshAgent.desiredVelocity;
            desiredDir.y = 0f;
            if (desiredDir.sqrMagnitude < 0.09f)
            {
                desiredDir = _navMeshAgent.steeringTarget - transform.position;
                desiredDir.y = 0f;
            }

            if (desiredDir.sqrMagnitude < 0.04f)
            {
                float decayT = Mathf.Clamp01(6f * deltaTime);
                _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, decayT);
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, decayT);
                _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 0f, decayT);
                _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, 1f, decayT);
                ApplyEffectiveSpeed();
                return;
            }

            desiredDir.Normalize();
            Vector3 currentFwd = transform.forward;
            currentFwd.y = 0f;
            if (currentFwd.sqrMagnitude < 0.001f) currentFwd = Vector3.forward;
            else currentFwd.Normalize();

            float signedAngle = Vector3.SignedAngle(currentFwd, desiredDir, Vector3.up);
            float absAngle = Mathf.Abs(signedAngle);

            // Speed-dependent turn rate: tighter arc at Walk, wider sweeping curve at Run
            float currentSpeed = CurrentSpeed;
            float speedRatio = Mathf.Clamp01(currentSpeed / Mathf.Max(0.5f, maxRunSpeed));
            float effectiveMaxTurnRate = _angularTurnSpeed * Mathf.Lerp(1f, _runTurnRateMultiplier, speedRatio);

            // Prevent stationary "spinning on a pin" when nearly halted in a jam
            float movementTurnScale = Mathf.Lerp(0.45f, 1.0f, Mathf.Clamp01(Mathf.Max(currentSpeed, _realWorldSpeed) / 1.2f));
            effectiveMaxTurnRate *= movementTurnScale;

            // Smooth proportional target angular velocity with gentle ease-in near 0 deg (no jerk entering a turn)
            float angleRatio = Mathf.Clamp01(absAngle / 55f);
            float smoothAngleResponse = Mathf.SmoothStep(0f, 1f, angleRatio);
            float desiredAngularVel = Mathf.Sign(signedAngle) * smoothAngleResponse * effectiveMaxTurnRate;
            float inertiaT = Mathf.Clamp01(_turnInertiaResponsiveness * deltaTime);
            _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, desiredAngularVel, inertiaT);

            if (Mathf.Abs(_currentAngularVelocity) > 0.05f)
            {
                transform.Rotate(0f, _currentAngularVelocity * deltaTime, 0f, Space.World);
            }

            // Smooth C1 cornering deceleration (works for both Walk and Run without fighting NavMeshAgent.velocity)
            float angleFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((absAngle - 6f) / 68f));
            float rateFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Abs(_currentAngularVelocity) / Mathf.Max(22f, effectiveMaxTurnRate)));
            float turnSeverity = Mathf.Max(angleFactor * 0.75f, rateFactor * 0.85f);

            float minFloorMultiplier = Mathf.Lerp(0.62f, 0.50f, speedRatio);
            float targetTurnSpeedMult = Mathf.Max(minFloorMultiplier, 1f - _turnSlowdownMax * turnSeverity);

            _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, Mathf.Clamp(targetTurnSpeedMult, 0.45f, 1f), Mathf.Clamp01(5.0f * deltaTime));
            ApplyEffectiveSpeed();

            // Smooth turn sharpness [0..1] for paw cadence boost & S-curved normalized turn [-1..1] for Blend Tree
            bool isActuallyMoving = currentSpeed > 0.15f || _realWorldSpeed > 0.15f;
            float targetSharpness = isActuallyMoving ? Mathf.Clamp01(turnSeverity) : 0f;
            _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, targetSharpness, Mathf.Clamp01(5.5f * deltaTime));

            if (!isActuallyMoving && absAngle < 14f)
            {
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, Mathf.Clamp01(7f * deltaTime));
            }
            else
            {
                float normFromRate = Mathf.Clamp(_currentAngularVelocity / Mathf.Max(25f, effectiveMaxTurnRate * 0.78f), -1f, 1f);
                float normFromAngle = Mathf.Clamp(signedAngle / 50f, -1f, 1f);
                float rawTurn = Mathf.Clamp(normFromRate * 0.72f + normFromAngle * 0.28f, -1f, 1f);
                // S-curve around 0 eliminates any abrupt visual boundary when transitioning from straight to curved clips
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
                TickWaypoints();
                TickDynamicObstacleRepath(dt);
            }

            _previousFramePosition = transform.position;
        }

        private void TickDynamicObstacleRepath(float dt)
        {
            if (!_hasActiveDestination || _navMeshAgent == null || !_navMeshAgent.enabled || !_navMeshAgent.isOnNavMesh)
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
            float angularTurnSpeed,
            float runTurnRateMultiplier,
            float turnSlowdownMax,
            float turnInertiaResponsiveness,
            float acceleration)
        {
            Dominance = Mathf.Clamp(dominance, 0f, 100f);
            PerlinSeed = perlinSeed;
            _individualSpeedMultiplier = Mathf.Clamp(individualSpeedMultiplier, 0.6f, 1.85f);
            _dynamicSpeedMultiplier = 1f;
            _turnSpeedMultiplier = 1f;
            _currentAngularVelocity = 0f;
            _currentTurnNormalized = 0f;
            _currentTurnSharpness = 0f;
            SmoothedSteering = Vector3.zero;
            PreferredOvertakeSign = 0;
            OvertakeCommitTimer = 0f;

            ApplyTurningProfile(angularTurnSpeed, runTurnRateMultiplier, turnSlowdownMax, turnInertiaResponsiveness, acceleration);

            // Higher dominance gets lower NavMesh priority value (higher NavMesh avoidance authority)
            _dominanceAvoidancePriority = Mathf.RoundToInt(Mathf.Lerp(75f, 15f, Dominance / 100f));
            SetAvoidancePriority(_dominanceAvoidancePriority);
            ApplyEffectiveSpeed();
        }

        public void UpdateDynamicRankProfile(
            float dominance,
            float individualSpeedMultiplier,
            float angularTurnSpeed,
            float runTurnRateMultiplier,
            float turnSlowdownMax,
            float turnInertiaResponsiveness,
            float acceleration)
        {
            Dominance = Mathf.Clamp(dominance, 0f, 100f);
            _individualSpeedMultiplier = Mathf.Clamp(individualSpeedMultiplier, 0.6f, 1.85f);

            ApplyTurningProfile(angularTurnSpeed, runTurnRateMultiplier, turnSlowdownMax, turnInertiaResponsiveness, acceleration);

            _dominanceAvoidancePriority = Mathf.RoundToInt(Mathf.Lerp(75f, 15f, Dominance / 100f));
            SetAvoidancePriority(_dominanceAvoidancePriority);
            ApplyEffectiveSpeed();
        }

        private void ApplyTurningProfile(
            float angularTurnSpeed,
            float runTurnRateMultiplier,
            float turnSlowdownMax,
            float turnInertiaResponsiveness,
            float acceleration)
        {
            _angularTurnSpeed = Mathf.Clamp(angularTurnSpeed, 40f, 360f);
            _runTurnRateMultiplier = Mathf.Clamp(runTurnRateMultiplier, 0.25f, 1f);
            _turnSlowdownMax = Mathf.Clamp(turnSlowdownMax, 0f, 0.75f);
            _turnInertiaResponsiveness = Mathf.Clamp(turnInertiaResponsiveness, 1.5f, 15f);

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
            _navMeshAgent.isStopped = false;
            _navMeshAgent.SetDestination(destination);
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
            _navMeshAgent.isStopped = false;
            _navMeshAgent.SetDestination(intermediateWaypoint);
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
