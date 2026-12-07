using System;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;

namespace WolfPack.Movement
{
    [RequireComponent(typeof(NavMeshAgent))]
    public sealed class MoveAgent : MonoBehaviour
    {
        private const float DefaultAgentRadius = 0.72f;
        private const float DefaultBaseSpeed = 4.5f;
        private const float DefaultCornerReachDistance = 1.5f;
        private const float DefaultCornerWallOffset = 0.56f;
        private const float NavMeshInternalDummySpeed = 0.01f;
        private const float DynamicSpeedMultiplierLerpRate = 3.8f;
        private const float WorldSpeedSmoothingRate = 14f;
        private const float OffNavMeshSampleRadius = 4.5f;
        private const float OffNavMeshRecoverySpeed = 5.2f;
        private const float OffNavMeshReattachDistSqr = 0.09f;
        private const float CarvedHoleSampleRadius = 3.2f;
        private const float CarvedHoleThresholdSqr = 0.0324f;
        private const float WallAlignMaxDegPerSec = 150f;
        private const float SeamUnstickMaxStep = 0.003f;
        private const float SeamUnstickSpeed = 0.35f;
        private const float MaxSeparationOffsetStep = 0.14f;
        private const float DeflectionHoldWalkSeconds = 0.45f;
        private const float DeflectionNoseInDot = -0.10f;
        private const float DeflectionTrimTargetSpeed = 1.6f;
        private const float DeflectionTrimRate = 14f;
        private const float DeflectionMaxAlignDot = 0.55f;
        private const float DeflectionMaxYawDegPerSec = 145f;
        private const float DetourKeepGoalDistance = 0.65f;
        private const float NearGoalStallCompleteSeconds = 0.75f;
        private const float NearGoalStallExtraMargin = 1.15f;
        private const float ArrivalMaxGeometricExtraMargin = 0.75f;
        private const float MinDominancePriority = 15f;
        private const float MaxDominancePriority = 75f;

        [SerializeField] private NavMeshAgent _navMeshAgent;

        private readonly NavPathCornerAnalyzer _cornerAnalyzer = new NavPathCornerAnalyzer();
        private readonly WolfGaitController _gaitController = new WolfGaitController();
        private readonly NavDetourRecoveryController _detourController = new NavDetourRecoveryController();
        private readonly WolfLocomotionMotor _locomotionMotor = new WolfLocomotionMotor();
        private readonly BackwardPushController _backwardPushController = new BackwardPushController();

        private Vector3 _finalDestination;
        private Vector3 _intermediateWaypoint;
        private Vector3 _previousFramePosition;
        private float _realWorldSpeed;
        private float _signedForwardWorldSpeed;
        private float _lateralWorldSpeed;
        private bool _hasIntermediateWaypoint;
        private bool _hasActiveDestination;
        private float _cornerReachDistance = DefaultCornerReachDistance;
        private float _baseSpeed = DefaultBaseSpeed;
        private float _individualSpeedMultiplier = 1f;
        private float _dynamicSpeedMultiplier = 1f;
        private float _targetDynamicSpeedMultiplier = 1f;
        private float _cornerWallOffset = DefaultCornerWallOffset;
        private bool _updateRotationEnabled = true;
        private bool _isMovementPaused;
        private int _dominanceAvoidancePriority = 50;

        public Vector3 Position => transform.position;
        public Vector3 Forward => transform.forward;
        public Vector3 FinalDestination => _finalDestination;
        public Vector3 Velocity => transform.forward * _locomotionMotor.ForwardSpeed;
        public float Radius => _navMeshAgent != null ? _navMeshAgent.radius : DefaultAgentRadius;
        public float CurrentSpeed => _locomotionMotor.ForwardSpeed;
        public float DesiredSpeed => Mathf.Max(0.5f, _baseSpeed * _individualSpeedMultiplier);
        public float RealWorldSpeed => _realWorldSpeed;
        public float SignedForwardWorldSpeed => _signedForwardWorldSpeed;
        public float LateralWorldSpeed => _lateralWorldSpeed;
        public float ReverseStepIntensity => _backwardPushController.ReverseStepIntensity;
        public float BackwardPushSpeed => Mathf.Max(0f, -_signedForwardWorldSpeed);
        public float CurrentTurnNormalized => _locomotionMotor.CurrentTurnNormalized;
        public float CurrentTurnSharpness => _locomotionMotor.CurrentTurnSharpness;
        public float CurrentAngularVelocity => _locomotionMotor.CurrentAngularVelocity;
        public bool IsPivotingInPlace => _locomotionMotor.IsPivotingInPlace;
        public bool IsLyingDown { get; set; }
        public float VisualScale { get; set; } = 1f;
        public bool HasActiveDestination => _hasActiveDestination;
        public bool HasIntermediateWaypoint => _hasIntermediateWaypoint;
        public NavMeshPathStatus CurrentPathStatus => _navMeshAgent != null ? _navMeshAgent.pathStatus : NavMeshPathStatus.PathInvalid;
        public bool IsPathPending => _navMeshAgent != null && _navMeshAgent.pathPending;
        public bool HasNavMeshPath => _navMeshAgent != null && _navMeshAgent.hasPath;
        public bool IsAgentStopped => _isMovementPaused || !_hasActiveDestination || _locomotionMotor.IsPivotingInPlace;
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
                if (!_hasActiveDestination) return 0f;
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
            if (_navMeshAgent == null) _navMeshAgent = GetComponent<NavMeshAgent>();
            if (_navMeshAgent == null)
            {
                throw new InvalidOperationException($"{nameof(MoveAgent)} on '{name}' requires a {nameof(NavMeshAgent)}.");
            }

            _navMeshAgent.updatePosition = false;
            _navMeshAgent.updateRotation = false;
            _navMeshAgent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
            _navMeshAgent.speed = NavMeshInternalDummySpeed;
            _previousFramePosition = transform.position;
            _detourController.ResetAll(transform.position);
        }

        public void SetMovementPaused(bool paused)
        {
            _isMovementPaused = paused;
            if (paused) _locomotionMotor.StopForwardSpeed();

            if (_navMeshAgent != null && _navMeshAgent.enabled && _navMeshAgent.isOnNavMesh)
            {
                _navMeshAgent.isStopped = paused || !_hasActiveDestination;
                if (paused) _navMeshAgent.velocity = Vector3.zero;
            }
        }

        public void TickLocomotion(float deltaTime, float maxRunSpeed, float patrolWalkSpeed = 2.8f)
        {
            if (deltaTime <= 0.0001f || _navMeshAgent == null || !_navMeshAgent.enabled)
            {
                return;
            }

            if (!_navMeshAgent.isOnNavMesh)
            {
                RecoverOntoNavMesh(deltaTime);
                return;
            }

            _navMeshAgent.nextPosition = transform.position;
            _dynamicSpeedMultiplier = Mathf.Lerp(
                _dynamicSpeedMultiplier,
                _targetDynamicSpeedMultiplier,
                Mathf.Clamp01(DynamicSpeedMultiplierLerpRate * deltaTime));

            if (_isMovementPaused || !_hasActiveDestination || !_updateRotationEnabled)
            {
                _locomotionMotor.StepPausedOrIdle(deltaTime, _gaitController);
                return;
            }

            if (_navMeshAgent.pathPending)
            {
                _navMeshAgent.isStopped = false;
                float pendingStep = _locomotionMotor.StepPendingPath(deltaTime);
                if (pendingStep > 0f)
                {
                    MoveTransformOnNavMesh(transform.forward * pendingStep, deltaTime);
                }

                return;
            }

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
                _locomotionMotor.StepEmptyPath(deltaTime);
                return;
            }

            _navMeshAgent.isStopped = false;
            float maxAllowedSpeed = Mathf.Max(0.45f, _baseSpeed * _individualSpeedMultiplier * _dynamicSpeedMultiplier);
            float forwardStep = _locomotionMotor.StepActiveLocomotion(
                deltaTime,
                transform,
                pathDir,
                maxRunSpeed,
                patrolWalkSpeed,
                maxAllowedSpeed,
                DesiredSpeed,
                _realWorldSpeed,
                DistanceToGoal,
                _navMeshAgent.stoppingDistance,
                _hasIntermediateWaypoint,
                cornerMaxSpeed,
                upcomingSharpBendDist,
                upcomingMaxBendDeg,
                SmoothedSteering,
                CorridorSteerScale,
                ForwardCongestion,
                HasDynamicObstacleThreat,
                IsOvertakingClearFlank,
                HasForwardContact,
                ForwardContactSpeedCap,
                _gaitController,
                out float yawDeltaDeg);

            if (Mathf.Abs(yawDeltaDeg) > 0.0001f)
            {
                transform.Rotate(0f, yawDeltaDeg, 0f, Space.World);
            }

            if (forwardStep > 0f)
            {
                MoveTransformOnNavMesh(transform.forward * forwardStep, deltaTime);
            }
        }

        public void TickLate(float dt, CrowdSteeringSystem crowdSteering = null)
        {
            if (dt > 0.0001f)
            {
                Vector3 delta = transform.position - _previousFramePosition;
                delta.y = 0f;
                Vector3 velXZ = delta / dt;
                float speedLerpT = Mathf.Clamp01(WorldSpeedSmoothingRate * dt);
                _realWorldSpeed = Mathf.Lerp(_realWorldSpeed, velXZ.magnitude, speedLerpT);

                Vector3 fwd = transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.001f)
                {
                    Vector3 fwdNorm = fwd.normalized;
                    Vector3 rightNorm = new Vector3(fwdNorm.z, 0f, -fwdNorm.x);
                    _signedForwardWorldSpeed = Mathf.Lerp(_signedForwardWorldSpeed, Vector3.Dot(velXZ, fwdNorm), speedLerpT);
                    _lateralWorldSpeed = Mathf.Lerp(_lateralWorldSpeed, Mathf.Abs(Vector3.Dot(velXZ, rightNorm)), speedLerpT);
                }
                else
                {
                    _signedForwardWorldSpeed = 0f;
                    _lateralWorldSpeed = 0f;
                }

                _backwardPushController.Tick(dt, IsLyingDown, _locomotionMotor.IsPivotingInPlace, _signedForwardWorldSpeed);
                TickWaypoints();
                TickDynamicObstacleRepath(dt, crowdSteering);
            }

            _previousFramePosition = transform.position;
        }

        public void ResetUnreachableTracking() => _detourController.ResetUnreachableTracking();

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
            _locomotionMotor.ResetAll();
            _gaitController.Reset();
            SmoothedSteering = Vector3.zero;
            ForwardCongestion = 0f;
            IsOvertakingClearFlank = false;
            HasForwardContact = false;
            ForwardContactSpeedCap = 999f;
            PreferredOvertakeSign = 0;
            OvertakeCommitTimer = 0f;

            ApplyTurningProfile(in balance);
            _dominanceAvoidancePriority = Mathf.RoundToInt(Mathf.Lerp(MaxDominancePriority, MinDominancePriority, Dominance / 100f));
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
            _dominanceAvoidancePriority = Mathf.RoundToInt(Mathf.Lerp(MaxDominancePriority, MinDominancePriority, Dominance / 100f));
            SetAvoidancePriority(_dominanceAvoidancePriority);
            ApplyEffectiveSpeed();
        }

        public void RestoreDominancePriority() => SetAvoidancePriority(_dominanceAvoidancePriority);

        public void SetSpeed(float speed)
        {
            if (speed <= 0f) throw new ArgumentOutOfRangeException(nameof(speed), "MoveAgent speed must be positive.");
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
            if (!_navMeshAgent.isOnNavMesh) return;

            if (_hasActiveDestination
                && _detourController.IsDetourWaypoint
                && NavPathCornerAnalyzer.GetHorizontalDistanceBetween(_finalDestination, destination) < DetourKeepGoalDistance)
            {
                _finalDestination = destination;
                _navMeshAgent.stoppingDistance = stoppingDistance;
                return;
            }

            _finalDestination = destination;
            _hasIntermediateWaypoint = false;
            _detourController.ClearDetourState();
            _hasActiveDestination = true;
            _locomotionMotor.ClearPivotLock();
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
            if (!_navMeshAgent.isOnNavMesh) return;

            _finalDestination = finalDestination;
            _intermediateWaypoint = intermediateWaypoint;
            _cornerReachDistance = Mathf.Max(0.5f, cornerReachDistance);
            _hasIntermediateWaypoint = true;
            _detourController.ClearDetourState();
            _hasActiveDestination = true;
            _locomotionMotor.ClearPivotLock();
            _gaitController.ClearHoldTimer();

            _navMeshAgent.stoppingDistance = stoppingDistance;
            _navMeshAgent.SetDestination(intermediateWaypoint);
            _navMeshAgent.isStopped = _isMovementPaused;
            _detourController.ResetProgressTracking(transform.position);
        }

        public void TickWaypoints()
        {
            if (!_hasActiveDestination || !_hasIntermediateWaypoint || !_navMeshAgent.isOnNavMesh) return;

            Vector3 delta = _intermediateWaypoint - transform.position;
            delta.y = 0f;
            bool reachedWaypoint = delta.sqrMagnitude <= _cornerReachDistance * _cornerReachDistance;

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
            if (!_hasActiveDestination) return true;
            if (_hasIntermediateWaypoint) return false;
            if (!_navMeshAgent.isOnNavMesh || _navMeshAgent.pathPending) return false;

            float effectiveThreshold = Mathf.Max(arrivalThreshold, _navMeshAgent.stoppingDistance);
            float distToGoal = GetHorizontalDistanceTo(_finalDestination);

            if (_detourController.NearGoalStallTimer >= NearGoalStallCompleteSeconds
                && distToGoal <= effectiveThreshold + NearGoalStallExtraMargin)
            {
                return true;
            }

            if (distToGoal > effectiveThreshold + ArrivalMaxGeometricExtraMargin) return false;

            if (distToGoal <= effectiveThreshold
                && !NavMesh.Raycast(transform.position, _finalDestination, out _, NavMesh.AllAreas))
            {
                return true;
            }

            return _navMeshAgent.hasPath && _navMeshAgent.remainingDistance <= effectiveThreshold;
        }

        public void SetAgentEnabled(bool enabled)
        {
            if (_navMeshAgent == null) return;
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
            if (_navMeshAgent != null) _navMeshAgent.updateRotation = false;
        }

        public void SetAvoidancePriority(int priority)
        {
            if (_navMeshAgent != null) _navMeshAgent.avoidancePriority = Mathf.Clamp(priority, 0, 99);
        }

        public void ApplySeparationOffset(Vector3 worldOffset)
        {
            if (_navMeshAgent == null || !_navMeshAgent.enabled || !_navMeshAgent.isOnNavMesh) return;

            worldOffset.y = 0f;
            float magSqr = worldOffset.sqrMagnitude;
            if (magSqr < 0.000001f) return;

            if (magSqr > MaxSeparationOffsetStep * MaxSeparationOffsetStep)
            {
                worldOffset = worldOffset.normalized * MaxSeparationOffsetStep;
            }

            MoveTransformOnNavMesh(worldOffset, 0f, false);
        }

        public void ApplyDynamicObstacleDeflection(Vector3 pushDir, Vector3 obstacleVelocity, float deltaTime)
        {
            if (IsLyingDown || deltaTime <= 0.0001f) return;

            pushDir.y = 0f;
            if (pushDir.sqrMagnitude < 0.0001f) return;

            pushDir.Normalize();
            HasDynamicObstacleThreat = true;
            _gaitController.ForceManeuverWalk(DeflectionHoldWalkSeconds);

            Vector3 wolfFwd = transform.forward;
            wolfFwd.y = 0f;
            if (wolfFwd.sqrMagnitude < 0.0001f) return;

            wolfFwd.Normalize();
            float fwdDotPush = Vector3.Dot(wolfFwd, pushDir);
            if (fwdDotPush < DeflectionNoseInDot)
            {
                _locomotionMotor.TrimForwardSpeedTowards(DeflectionTrimTargetSpeed, DeflectionTrimRate, deltaTime);
            }

            if (fwdDotPush < DeflectionMaxAlignDot)
            {
                Vector3 tangent = new Vector3(-pushDir.z, 0f, pushDir.x);
                if (Vector3.Dot(tangent, wolfFwd) < 0f) tangent = -tangent;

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
                float maxDeflectDeg = DeflectionMaxYawDegPerSec * deltaTime;
                transform.Rotate(0f, Mathf.Clamp(signedAngle, -maxDeflectDeg, maxDeflectDeg), 0f, Space.World);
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
            _backwardPushController.Reset();
        }

        private void RecoverOntoNavMesh(float deltaTime)
        {
            if (!NavMesh.SamplePosition(transform.position, out NavMeshHit recoveryHit, OffNavMeshSampleRadius, NavMesh.AllAreas))
            {
                return;
            }

            Vector3 stepped = Vector3.MoveTowards(transform.position, recoveryHit.position, OffNavMeshRecoverySpeed * deltaTime);
            stepped.y = recoveryHit.position.y;
            transform.position = stepped;

            Vector3 toRec = recoveryHit.position - stepped;
            toRec.y = 0f;
            if (toRec.sqrMagnitude <= OffNavMeshReattachDistSqr)
            {
                _navMeshAgent.Warp(recoveryHit.position);
                if (_hasActiveDestination)
                {
                    _navMeshAgent.SetDestination(_hasIntermediateWaypoint ? _intermediateWaypoint : _finalDestination);
                }
            }
        }

        private void MoveTransformOnNavMesh(Vector3 worldOffset, float deltaTime, bool alignBodyToWall = true)
        {
            worldOffset.y = 0f;
            float magSqr = worldOffset.sqrMagnitude;
            if (magSqr < 0.0000001f) return;

            Vector3 pos = transform.position;
            float requestedDist = Mathf.Sqrt(magSqr);

            _navMeshAgent.nextPosition = pos;
            Vector3 safeOffset = worldOffset;
            if (NavMesh.Raycast(pos, pos + safeOffset, out NavMeshHit hit, NavMesh.AllAreas))
            {
                safeOffset = ProjectWallSlideOffset(safeOffset, requestedDist, hit, deltaTime, alignBodyToWall);
            }

            _navMeshAgent.Move(safeOffset);
            Vector3 movedPos = _navMeshAgent.nextPosition;
            Vector3 horizJump = movedPos - pos;
            horizJump.y = 0f;
            float maxAllowed = safeOffset.magnitude + 0.15f;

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

            if (alignBodyToWall && deltaTime > 0.0001f && requestedDist > 0.002f)
            {
                Vector3 actualDelta = transform.position - pos;
                actualDelta.y = 0f;

                // Only run carved-hole NavMesh escape probe when normal movement actually stalled
                // (avoids ~270 unnecessary NavMesh.SamplePosition(3.2m) calls per frame for moving wolves!)
                if (actualDelta.sqrMagnitude < requestedDist * requestedDist * 0.04f
                    && NavMesh.SamplePosition(pos, out NavMeshHit currentNavHit, CarvedHoleSampleRadius, NavMesh.AllAreas))
                {
                    Vector3 toValid = currentNavHit.position - pos;
                    toValid.y = 0f;
                    if (toValid.sqrMagnitude > CarvedHoleThresholdSqr)
                    {
                        float escapeSpeed = Mathf.Max(requestedDist, OffNavMeshRecoverySpeed * deltaTime);
                        Vector3 stepped = Vector3.MoveTowards(pos, currentNavHit.position, escapeSpeed);
                        stepped.y = currentNavHit.position.y;
                        transform.position = stepped;
                        _navMeshAgent.nextPosition = stepped;
                        return;
                    }
                }

                float achievedFwdSpeed = Mathf.Max(0f, Vector3.Dot(actualDelta, transform.forward) / deltaTime);
                _locomotionMotor.BleedSpeedOnBlock(achievedFwdSpeed, deltaTime);
            }
        }

        private Vector3 ProjectWallSlideOffset(
            Vector3 safeOffset,
            float requestedDist,
            NavMeshHit hit,
            float deltaTime,
            bool alignBodyToWall)
        {
            Vector3 wallNormal = hit.normal;
            wallNormal.y = 0f;
            if (wallNormal.sqrMagnitude <= 0.001f) return safeOffset;

            wallNormal.Normalize();
            Vector3 tangent = safeOffset - wallNormal * Vector3.Dot(safeOffset, wallNormal);
            float tanSqr = tangent.sqrMagnitude;
            float unstickStep = deltaTime > 0.0001f ? Mathf.Min(SeamUnstickMaxStep, SeamUnstickSpeed * deltaTime) : 0.001f;

            if (tanSqr <= 0.0000001f)
            {
                return wallNormal * unstickStep;
            }

            Vector3 tangentDir = tangent / Mathf.Sqrt(tanSqr);
            float wallAlign = Mathf.Clamp01(Vector3.Dot(safeOffset / requestedDist, tangentDir));

            if (alignBodyToWall && deltaTime > 0.0001f)
            {
                Vector3 flatFwd = transform.forward;
                flatFwd.y = 0f;
                if (flatFwd.sqrMagnitude > 0.001f)
                {
                    float maxWallAlignDeg = (1f - wallAlign) * WallAlignMaxDegPerSec * deltaTime;
                    if (maxWallAlignDeg > 0.05f)
                    {
                        Quaternion targetRot = Quaternion.LookRotation(tangentDir, Vector3.up);
                        transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, maxWallAlignDeg);
                    }
                }
            }

            Vector3 seamUnstick = hit.distance < 0.004f ? wallNormal * unstickStep : Vector3.zero;
            return (alignBodyToWall ? tangent * (wallAlign * wallAlign) : tangent) + seamUnstick;
        }

        private void TickDynamicObstacleRepath(float dt, CrowdSteeringSystem crowdSteering)
        {
            if (!_hasActiveDestination || _isMovementPaused || _locomotionMotor.IsPivotingInPlace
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

        private void ApplyTurningProfile(in WolfPack.Units.WolfBalanceData balance)
        {
            _locomotionMotor.ConfigureProfile(in balance);
            _gaitController.Configure(
                balance.SprintClearSpaceDistance,
                balance.SprintSafeTurnAngle,
                balance.ManeuverWalkSpeedMultiplier,
                balance.SprintCrowdCongestionLimit,
                balance.GaitHoldDuration);
            _cornerWallOffset = Mathf.Clamp(balance.CornerWallOffset, 0f, 1.0f);

            if (_navMeshAgent != null)
            {
                _navMeshAgent.updatePosition = false;
                _navMeshAgent.updateRotation = false;
                _navMeshAgent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
                _navMeshAgent.speed = NavMeshInternalDummySpeed;
                _navMeshAgent.angularSpeed = _locomotionMotor.AngularTurnSpeed;
                _navMeshAgent.acceleration = _locomotionMotor.MoveAcceleration;
            }
        }

        private void ResetMotorAndSteeringState()
        {
            _hasActiveDestination = false;
            _hasIntermediateWaypoint = false;
            _detourController.ResetAll(transform.position);
            _isMovementPaused = false;
            _locomotionMotor.ResetAll();
            _dynamicSpeedMultiplier = 1f;
            _targetDynamicSpeedMultiplier = 1f;
            _gaitController.Reset();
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

        private float GetHorizontalDistanceTo(Vector3 target)
        {
            Vector3 d = target - transform.position;
            d.y = 0f;
            return d.magnitude;
        }

        private void ApplyEffectiveSpeed()
        {
            if (_navMeshAgent != null) _navMeshAgent.speed = NavMeshInternalDummySpeed;
        }
    }
}
