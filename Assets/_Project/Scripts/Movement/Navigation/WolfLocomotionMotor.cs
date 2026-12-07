using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    public sealed class WolfLocomotionMotor
    {
        private const float MinAngularTurnSpeed = 40f;
        private const float MaxAngularTurnSpeed = 360f;
        private const float MinRunTurnRateMultiplier = 0.25f;
        private const float MaxTurnSlowdown = 0.75f;
        private const float MinTurnInertia = 1.5f;
        private const float MaxTurnInertia = 15f;
        private const float MinPivotStopAngle = 35f;
        private const float MaxPivotStopAngle = 130f;
        private const float MinPivotExitAngle = 10f;
        private const float MaxPivotExitAngle = 65f;
        private const float MinPivotTurnSpeed = 90f;
        private const float MaxPivotTurnSpeed = 320f;
        private const float MinTurnAnimSensitivity = 0.4f;
        private const float MaxTurnAnimSensitivity = 2.0f;
        private const float MinMoveAcceleration = 3f;
        private const float MaxMoveAcceleration = 25f;

        private const float PausedBrakeRate = 18f;
        private const float PausedTurnDecayRate = 160f;
        private const float PausedMetricLerpRate = 8f;
        private const float PendingPathLerpRate = 6f;
        private const float RollingSpinDecayRate = 140f;
        private const float SpinFuseTriggerDegrees = 320f;
        private const float SpinFuseDurationSeconds = 1.25f;
        private const float ContinuousPivotFuseSeconds = 1.35f;
        private const float ContinuousPivotFuseLockSeconds = 1.0f;

        private const float StandstillPivotAngleRatio = 0.74f;
        private const float MinStandstillPivotAngle = 46f;
        private const float MinMovingPivotAngle = 112f;
        private const float StandstillSpeedThreshold = 1.35f;
        private const float PivotMinGoalDistance = 0.55f;
        private const float PivotNearGoalDistance = 1.05f;
        private const float PivotNearGoalMinAngle = 68f;
        private const float PivotWalkHoldSeconds = 0.65f;
        private const float PivotBrakeRate = 28f;
        private const float PivotRearDeadzoneAngle = 148f;
        private const float PivotAngleResponseSpan = 60f;
        private const float PivotTurnMetricLerpRate = 14f;
        private const float PivotTurnSpeedMultiplier = 0.30f;

        private const float SteerMaxPathAngleNormal = 62f;
        private const float SteerMaxPathAngleDynamic = 105f;
        private const float SteerMinGoalDistNormal = 1.25f;
        private const float SteerMinGoalDistDynamic = 0.60f;
        private const float SteerGoalFadeSpan = 2.25f;
        private const float SteerAngleFadeFull = 38f;
        private const float SteerMaxOffPathDynamicDeg = 86f;
        private const float SteerMaxOffPathWalkDeg = 36f;
        private const float FeelerMaxPathAngle = 52f;
        private const float FeelerMinSpeed = 2.2f;
        private const float FeelerAngleDeg = 30f;
        private const float FeelerMinClearanceDiff = 0.25f;
        private const float FeelerBlendWeight = 0.78f;

        private const float TurnAngleResponseSpan = 48f;
        private const float SpinFuseMaxTurnRate = 105f;
        private const float WalkTurnDeadzoneDeg = 18f;
        private const float WalkRateDeadzoneDegPerSec = 32f;
        private const float SprintMinFloorMultiplier = 0.76f;
        private const float SprintTurnSlowdownScale = 0.38f;
        private const float TurnMultDecelLerpRate = 9.5f;
        private const float TurnMultAccelLerpRate = 5.0f;
        private const float ArrivalRampDistance = 5.5f;
        private const float ArrivalDeceleration = 8.5f;
        private const float ArrivalCloseAlignDist = 1.35f;
        private const float DecelerationAccelRatio = 1.85f;
        private const float SharpnessLerpRate = 6.5f;
        private const float TurnNormLerpRate = 8.0f;

        private float _motorForwardSpeed;
        private float _moveAcceleration = 10.5f;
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
        private bool _isPivotingInPlace;
        private float _continuousPivotTimer;
        private float _lockedPivotSign;
        private float _cumulativeTurnDegrees;
        private float _spinFuseTimer;

        public float ForwardSpeed => _motorForwardSpeed;
        public float MoveAcceleration => _moveAcceleration;
        public float AngularTurnSpeed => _angularTurnSpeed;
        public float CurrentAngularVelocity => _currentAngularVelocity;
        public float CurrentTurnNormalized => _currentTurnNormalized;
        public float CurrentTurnSharpness => _currentTurnSharpness;
        public bool IsPivotingInPlace => _isPivotingInPlace;

        public void ConfigureProfile(in WolfPack.Units.WolfBalanceData balance)
        {
            _angularTurnSpeed = Mathf.Clamp(balance.AngularTurnSpeed > 10f ? balance.AngularTurnSpeed : 110f, MinAngularTurnSpeed, MaxAngularTurnSpeed);
            _runTurnRateMultiplier = Mathf.Clamp(balance.RunTurnRateMultiplier > 0.1f ? balance.RunTurnRateMultiplier : 0.65f, MinRunTurnRateMultiplier, 1f);
            _turnSlowdownMax = Mathf.Clamp(balance.TurnSlowdownMax, 0f, MaxTurnSlowdown);
            _turnInertiaResponsiveness = Mathf.Clamp(balance.TurnInertiaResponsiveness > 0.5f ? balance.TurnInertiaResponsiveness : 4.6f, MinTurnInertia, MaxTurnInertia);
            _pivotStopAngle = Mathf.Clamp(balance.PivotStopAngleDegrees > 20f ? balance.PivotStopAngleDegrees : 78f, MinPivotStopAngle, MaxPivotStopAngle);
            _pivotExitAngle = Mathf.Clamp(balance.PivotExitAngleDegrees > 5f ? balance.PivotExitAngleDegrees : 32f, MinPivotExitAngle, MaxPivotExitAngle);
            _pivotInPlaceTurnSpeed = Mathf.Clamp(balance.PivotInPlaceTurnSpeed > 40f ? balance.PivotInPlaceTurnSpeed : 185f, MinPivotTurnSpeed, MaxPivotTurnSpeed);
            _turnAnimSensitivity = Mathf.Clamp(balance.TurnAnimSensitivity > 0.1f ? balance.TurnAnimSensitivity : 1.0f, MinTurnAnimSensitivity, MaxTurnAnimSensitivity);
            _moveAcceleration = Mathf.Clamp(balance.MoveAcceleration > 1f ? balance.MoveAcceleration : 10.5f, MinMoveAcceleration, MaxMoveAcceleration);
        }

        public void ResetAll()
        {
            _motorForwardSpeed = 0f;
            _turnSpeedMultiplier = 1f;
            _currentAngularVelocity = 0f;
            _currentTurnNormalized = 0f;
            _currentTurnSharpness = 0f;
            _isPivotingInPlace = false;
            _continuousPivotTimer = 0f;
            _lockedPivotSign = 0f;
            _cumulativeTurnDegrees = 0f;
            _spinFuseTimer = 0f;
        }

        public void ClearPivotLock()
        {
            _isPivotingInPlace = false;
            _lockedPivotSign = 0f;
        }

        public void StopForwardSpeed()
        {
            _motorForwardSpeed = 0f;
        }

        public void BleedSpeedOnBlock(float achievedForwardSpeed, float deltaTime)
        {
            if (achievedForwardSpeed < _motorForwardSpeed * 0.55f)
            {
                _motorForwardSpeed = Mathf.Lerp(_motorForwardSpeed, achievedForwardSpeed, Mathf.Clamp01(14f * deltaTime));
            }
        }

        public void TrimForwardSpeedTowards(float targetSpeed, float ratePerSecond, float deltaTime)
        {
            _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, targetSpeed, ratePerSecond * deltaTime);
        }

        public void StepPausedOrIdle(float deltaTime, WolfGaitController gaitController)
        {
            _isPivotingInPlace = false;
            _continuousPivotTimer = 0f;
            _lockedPivotSign = 0f;
            gaitController.Reset();
            _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, 0f, PausedBrakeRate * deltaTime);
            _cumulativeTurnDegrees = Mathf.Max(0f, _cumulativeTurnDegrees - PausedTurnDecayRate * deltaTime);
            float decayT = Mathf.Clamp01(PausedMetricLerpRate * deltaTime);
            _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, decayT);
            _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, decayT);
            _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 0f, decayT);
            _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, 1f, decayT);
        }

        public float StepPendingPath(float deltaTime)
        {
            if (_spinFuseTimer > 0f) _spinFuseTimer -= deltaTime;
            _isPivotingInPlace = false;
            _lockedPivotSign = 0f;
            _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, Mathf.Clamp01(PendingPathLerpRate * deltaTime));
            return _motorForwardSpeed > 0.05f ? _motorForwardSpeed * deltaTime : 0f;
        }

        public void StepEmptyPath(float deltaTime)
        {
            _isPivotingInPlace = false;
            _lockedPivotSign = 0f;
            _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, 0f, PausedBrakeRate * deltaTime);
            float decayT = Mathf.Clamp01(PendingPathLerpRate * deltaTime);
            _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, 0f, decayT);
            _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, decayT);
            _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 0f, decayT);
            _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, 1f, decayT);
        }

        public float StepActiveLocomotion(
            float deltaTime,
            Transform bodyTransform,
            Vector3 pathDir,
            float maxRunSpeed,
            float patrolWalkSpeed,
            float maxAllowedSpeed,
            float desiredSpeed,
            float realWorldSpeed,
            float distToGoal,
            float stoppingDistance,
            bool hasIntermediateWaypoint,
            float cornerMaxSpeed,
            float upcomingSharpBendDist,
            float upcomingMaxBendDeg,
            Vector3 smoothedSteering,
            float corridorSteerScale,
            float forwardCongestion,
            bool hasDynamicObstacleThreat,
            bool isOvertakingClearFlank,
            bool hasForwardContact,
            float forwardContactSpeedCap,
            WolfGaitController gaitController,
            out float yawDeltaDeg)
        {
            yawDeltaDeg = 0f;
            if (_spinFuseTimer > 0f) _spinFuseTimer -= deltaTime;
            _cumulativeTurnDegrees = Mathf.Max(0f, _cumulativeTurnDegrees - RollingSpinDecayRate * deltaTime);

            Vector3 currentFwd = bodyTransform.forward;
            currentFwd.y = 0f;
            if (currentFwd.sqrMagnitude < 0.001f) currentFwd = Vector3.forward;
            else currentFwd.Normalize();

            float rawPathSignedAngle = Vector3.SignedAngle(currentFwd, pathDir, Vector3.up);
            float rawPathAbsAngle = Mathf.Abs(rawPathSignedAngle);
            float speedRatio = Mathf.Clamp01(_motorForwardSpeed / Mathf.Max(0.5f, maxRunSpeed));

            UpdatePivotAndSpinFuse(deltaTime, rawPathSignedAngle, rawPathAbsAngle, distToGoal, hasDynamicObstacleThreat, out float movingEnterAngle);

            if (_isPivotingInPlace)
            {
                return StepPivotInPlace(deltaTime, rawPathSignedAngle, rawPathAbsAngle, gaitController, out yawDeltaDeg);
            }

            Vector3 posNow = bodyTransform.position;
            Vector3 desiredDir = BlendSteeringIntoHeading(
                posNow,
                pathDir,
                rawPathAbsAngle,
                distToGoal,
                desiredSpeed,
                speedRatio,
                smoothedSteering,
                corridorSteerScale,
                hasDynamicObstacleThreat,
                isOvertakingClearFlank,
                gaitController.SprintSafeTurnAngle);

            desiredDir = ApplyForwardWallFeelers(posNow, currentFwd, desiredDir, rawPathAbsAngle, speedRatio);

            float signedAngle = Vector3.SignedAngle(currentFwd, desiredDir, Vector3.up);
            float absAngle = Mathf.Abs(signedAngle);

            float baseMoveTurnRate = _angularTurnSpeed * Mathf.Lerp(1.15f, _runTurnRateMultiplier, speedRatio);
            float sharpCornerBoost = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(40f, movingEnterAngle, absAngle));
            float lowSpeedBoost = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3.5f, 1.2f, _motorForwardSpeed));
            float tightTurnRate = Mathf.Max(baseMoveTurnRate, Mathf.Clamp(_pivotInPlaceTurnSpeed, 110f, MaxPivotTurnSpeed) * 0.92f);
            float effectiveMaxTurnRate = _spinFuseTimer > 0f
                ? Mathf.Min(_angularTurnSpeed, SpinFuseMaxTurnRate)
                : Mathf.Lerp(baseMoveTurnRate, tightTurnRate, Mathf.Max(sharpCornerBoost, lowSpeedBoost * 0.75f));

            float smoothAngleResponse = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(absAngle / TurnAngleResponseSpan));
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

                yawDeltaDeg = stepDeg;
                if (_spinFuseTimer <= 0f)
                {
                    _cumulativeTurnDegrees += Mathf.Abs(stepDeg);
                }
            }

            float gaitBoundedMax = gaitController.EvaluateGaitBoundedMaxSpeed(
                deltaTime,
                posNow,
                currentFwd,
                pathDir,
                rawPathAbsAngle,
                upcomingMaxBendDeg,
                upcomingSharpBendDist,
                hasDynamicObstacleThreat,
                hasForwardContact,
                forwardCongestion,
                hasIntermediateWaypoint,
                distToGoal,
                maxAllowedSpeed,
                patrolWalkSpeed,
                _motorForwardSpeed);

            float turnSeverity = UpdateTurnSpeedMultiplier(
                deltaTime,
                absAngle,
                movingEnterAngle,
                speedRatio,
                effectiveMaxTurnRate,
                gaitController);

            float targetForwardSpeed = gaitBoundedMax * _turnSpeedMultiplier;
            if (hasForwardContact)
            {
                targetForwardSpeed = Mathf.Min(targetForwardSpeed, forwardContactSpeedCap);
            }

            targetForwardSpeed = Mathf.Min(targetForwardSpeed, cornerMaxSpeed);

            if (!hasIntermediateWaypoint && distToGoal < ArrivalRampDistance)
            {
                float remDist = Mathf.Max(0f, distToGoal - stoppingDistance * 0.85f);
                float safeArriveSpeed = Mathf.Sqrt(2f * ArrivalDeceleration * remDist) + 0.35f;
                if (distToGoal < ArrivalCloseAlignDist)
                {
                    Vector3 postTurnFwd = Quaternion.Euler(0f, yawDeltaDeg, 0f) * currentFwd;
                    float alignment = Mathf.Clamp01(Vector3.Dot(postTurnFwd, desiredDir));
                    safeArriveSpeed *= Mathf.Lerp(0.18f, 1f, alignment * alignment);
                }

                targetForwardSpeed = Mathf.Min(targetForwardSpeed, safeArriveSpeed);
            }

            float accelRate = targetForwardSpeed >= _motorForwardSpeed
                ? _moveAcceleration
                : Mathf.Max(PausedBrakeRate, _moveAcceleration * DecelerationAccelRatio);
            _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, targetForwardSpeed, accelRate * deltaTime);

            UpdateTurnAnimationMetrics(deltaTime, signedAngle, absAngle, baseMoveTurnRate, realWorldSpeed, turnSeverity);
            return _motorForwardSpeed > 0.005f ? _motorForwardSpeed * deltaTime : 0f;
        }

        private void UpdatePivotAndSpinFuse(
            float deltaTime,
            float rawPathSignedAngle,
            float rawPathAbsAngle,
            float distToGoal,
            bool hasDynamicObstacleThreat,
            out float movingEnterAngle)
        {
            if (_cumulativeTurnDegrees > SpinFuseTriggerDegrees && _spinFuseTimer <= 0f)
            {
                _spinFuseTimer = SpinFuseDurationSeconds;
                _isPivotingInPlace = false;
                _lockedPivotSign = 0f;
                _cumulativeTurnDegrees = 0f;
            }

            float stopAngle = Mathf.Clamp(_pivotStopAngle, MinPivotStopAngle, MaxPivotStopAngle);
            float standstillEnterAngle = Mathf.Max(MinStandstillPivotAngle, stopAngle * StandstillPivotAngleRatio);
            movingEnterAngle = Mathf.Max(stopAngle, MinMovingPivotAngle);
            float enterAngle = _motorForwardSpeed < StandstillSpeedThreshold ? standstillEnterAngle : movingEnterAngle;
            float exitAngle = Mathf.Clamp(_pivotExitAngle, MinPivotExitAngle, Mathf.Max(14f, stopAngle - 8f));
            bool canPivot = !hasDynamicObstacleThreat
                            && distToGoal > PivotMinGoalDistance
                            && (distToGoal > PivotNearGoalDistance || rawPathAbsAngle >= PivotNearGoalMinAngle);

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
                if (_continuousPivotTimer > ContinuousPivotFuseSeconds)
                {
                    _isPivotingInPlace = false;
                    _continuousPivotTimer = 0f;
                    _lockedPivotSign = 0f;
                    _spinFuseTimer = ContinuousPivotFuseLockSeconds;
                    _cumulativeTurnDegrees = 0f;
                }
            }
        }

        private float StepPivotInPlace(
            float deltaTime,
            float rawPathSignedAngle,
            float rawPathAbsAngle,
            WolfGaitController gaitController,
            out float yawDeltaDeg)
        {
            gaitController.ForceManeuverWalk(PivotWalkHoldSeconds);
            _motorForwardSpeed = Mathf.MoveTowards(_motorForwardSpeed, 0f, PivotBrakeRate * deltaTime);

            float turnSign;
            if (rawPathAbsAngle >= PivotRearDeadzoneAngle && Mathf.Abs(_lockedPivotSign) > 0.5f)
            {
                turnSign = _lockedPivotSign;
            }
            else
            {
                turnSign = rawPathSignedAngle >= 0f ? 1f : -1f;
                _lockedPivotSign = turnSign;
            }

            float pivotMaxRate = Mathf.Clamp(_pivotInPlaceTurnSpeed, 110f, MaxPivotTurnSpeed);
            float pivotAngleResponse = Mathf.SmoothStep(0.35f, 1f, Mathf.Clamp01(rawPathAbsAngle / PivotAngleResponseSpan));
            float sprintPivotGate = Mathf.Lerp(1.0f, 0.45f, Mathf.InverseLerp(1.4f, 5.2f, _motorForwardSpeed));
            float desiredPivotVel = turnSign * pivotAngleResponse * pivotMaxRate * sprintPivotGate;
            float pivotInertia = Mathf.Clamp01(Mathf.Max(10f, _turnInertiaResponsiveness * 2.1f) * deltaTime);
            _currentAngularVelocity = Mathf.Lerp(_currentAngularVelocity, desiredPivotVel, pivotInertia);

            float stepDeg = _currentAngularVelocity * deltaTime;
            if (Mathf.Sign(stepDeg) == Mathf.Sign(rawPathSignedAngle) && Mathf.Abs(stepDeg) > rawPathAbsAngle)
            {
                stepDeg = rawPathSignedAngle;
            }

            yawDeltaDeg = stepDeg;
            _cumulativeTurnDegrees += Mathf.Abs(stepDeg);

            float metricLerp = Mathf.Clamp01(PivotTurnMetricLerpRate * deltaTime);
            _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, 1f, metricLerp);
            _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, turnSign, metricLerp);
            _turnSpeedMultiplier = PivotTurnSpeedMultiplier;
            return _motorForwardSpeed > 0.02f ? _motorForwardSpeed * deltaTime : 0f;
        }

        private Vector3 BlendSteeringIntoHeading(
            Vector3 posNow,
            Vector3 pathDir,
            float rawPathAbsAngle,
            float distToGoal,
            float desiredSpeed,
            float speedRatio,
            Vector3 smoothedSteering,
            float corridorSteerScale,
            bool hasDynamicObstacleThreat,
            bool isOvertakingClearFlank,
            float sprintSafeTurnAngle)
        {
            float steerMaxPathAngle = hasDynamicObstacleThreat ? SteerMaxPathAngleDynamic : SteerMaxPathAngleNormal;
            float steerMinGoalDist = hasDynamicObstacleThreat ? SteerMinGoalDistDynamic : SteerMinGoalDistNormal;
            if (_spinFuseTimer > 0f || distToGoal <= steerMinGoalDist || rawPathAbsAngle >= steerMaxPathAngle)
            {
                return pathDir;
            }

            Vector3 steerVel = smoothedSteering;
            steerVel.y = 0f;
            if (steerVel.sqrMagnitude <= 0.02f)
            {
                return pathDir;
            }

            float goalFade = hasDynamicObstacleThreat ? 1f : Mathf.Clamp01((distToGoal - SteerMinGoalDistNormal) / SteerGoalFadeSpan);
            float steerAngleFade = hasDynamicObstacleThreat ? 1f : Mathf.InverseLerp(SteerMaxPathAngleNormal, SteerAngleFadeFull, rawPathAbsAngle);
            float refSpeed = hasDynamicObstacleThreat
                ? Mathf.Max(2.0f, desiredSpeed * 0.55f)
                : Mathf.Max(2.4f, desiredSpeed * 0.82f);

            Vector3 combined = pathDir * refSpeed + steerVel * (goalFade * steerAngleFade);
            combined.y = 0f;
            if (combined.sqrMagnitude <= 0.04f)
            {
                return pathDir;
            }

            float overtakeMaxDeg = Mathf.Clamp(sprintSafeTurnAngle, 22f, 40f);
            float sprintOffPathDeg = isOvertakingClearFlank ? overtakeMaxDeg : Mathf.Clamp(sprintSafeTurnAngle * 0.78f, 18f, 32f);
            float baseMaxOffPath = hasDynamicObstacleThreat
                ? SteerMaxOffPathDynamicDeg
                : Mathf.Lerp(SteerMaxOffPathWalkDeg, sprintOffPathDeg, speedRatio) * Mathf.Clamp(corridorSteerScale, 0.45f, 1.0f);
            float offPathDeg = Vector3.SignedAngle(pathDir, combined.normalized, Vector3.up);
            float clampedDeg = Mathf.Clamp(offPathDeg, -baseMaxOffPath, baseMaxOffPath);
            Vector3 candidateDir = (Quaternion.Euler(0f, clampedDeg, 0f) * pathDir).normalized;

            float wallProbeDist = Mathf.Lerp(1.6f, 3.6f, speedRatio);
            bool candidateHitsWall = NavMesh.Raycast(posNow, posNow + candidateDir * wallProbeDist, out NavMeshHit candHit, NavMesh.AllAreas);
            if (!candidateHitsWall)
            {
                return candidateDir;
            }

            if (NavMesh.Raycast(posNow, posNow + pathDir * wallProbeDist, out NavMeshHit pathHit, NavMesh.AllAreas)
                && candHit.distance > pathHit.distance + 0.35f)
            {
                return candidateDir;
            }

            return pathDir;
        }

        private Vector3 ApplyForwardWallFeelers(
            Vector3 posNow,
            Vector3 currentFwd,
            Vector3 desiredDir,
            float rawPathAbsAngle,
            float speedRatio)
        {
            if (_spinFuseTimer > 0f || rawPathAbsAngle >= FeelerMaxPathAngle || _motorForwardSpeed <= FeelerMinSpeed)
            {
                return desiredDir;
            }

            float feelerDist = Mathf.Lerp(1.6f, 3.4f, speedRatio);
            if (!NavMesh.Raycast(posNow, posNow + currentFwd * feelerDist, out NavMeshHit fwdHit, NavMesh.AllAreas)
                || fwdHit.distance >= feelerDist * 0.92f)
            {
                return desiredDir;
            }

            Vector3 leftProbe = (Quaternion.Euler(0f, -FeelerAngleDeg, 0f) * desiredDir).normalized;
            Vector3 rightProbe = (Quaternion.Euler(0f, FeelerAngleDeg, 0f) * desiredDir).normalized;
            bool leftHit = NavMesh.Raycast(posNow, posNow + leftProbe * feelerDist, out NavMeshHit lHit, NavMesh.AllAreas);
            bool rightHit = NavMesh.Raycast(posNow, posNow + rightProbe * feelerDist, out NavMeshHit rHit, NavMesh.AllAreas);
            float leftClear = leftHit ? lHit.distance : feelerDist;
            float rightClear = rightHit ? rHit.distance : feelerDist;
            if (Mathf.Abs(leftClear - rightClear) <= FeelerMinClearanceDiff)
            {
                return desiredDir;
            }

            float urgency = 1f - Mathf.Clamp01(fwdHit.distance / feelerDist);
            Vector3 clearerDir = leftClear > rightClear ? leftProbe : rightProbe;
            return Vector3.Lerp(desiredDir, clearerDir, urgency * FeelerBlendWeight).normalized;
        }

        private float UpdateTurnSpeedMultiplier(
            float deltaTime,
            float absAngle,
            float movingEnterAngle,
            float speedRatio,
            float effectiveMaxTurnRate,
            WolfGaitController gaitController)
        {
            bool sprintActive = gaitController.IsSprintGaitActive;
            float angleDeadzone = sprintActive ? Mathf.Clamp(gaitController.SprintSafeTurnAngle, 12f, 65f) : WalkTurnDeadzoneDeg;
            float rateDeadzone = sprintActive ? Mathf.Max(42f, angleDeadzone * 1.65f) : WalkRateDeadzoneDegPerSec;
            float headingGate = _spinFuseTimer > 0f
                ? 0.85f
                : Mathf.SmoothStep(0.18f, 1f, Mathf.InverseLerp(movingEnterAngle, angleDeadzone, absAngle));
            float angleFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((absAngle - angleDeadzone) / 60f));
            float rateFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Mathf.Abs(_currentAngularVelocity) - rateDeadzone) / Mathf.Max(24f, effectiveMaxTurnRate - rateDeadzone)));
            float turnSeverity = Mathf.Max(angleFactor * 0.75f, rateFactor * 0.80f);

            float minFloorMultiplier = sprintActive ? SprintMinFloorMultiplier : Mathf.Lerp(0.48f, 0.36f, speedRatio);
            float effectiveTurnSlowdown = sprintActive ? _turnSlowdownMax * SprintTurnSlowdownScale : _turnSlowdownMax;
            float cornerSlowdown = Mathf.Max(minFloorMultiplier, 1f - effectiveTurnSlowdown * turnSeverity);
            float targetTurnSpeedMult = Mathf.Clamp(Mathf.Min(headingGate, cornerSlowdown), 0.18f, 1f);
            float multLerpRate = targetTurnSpeedMult < _turnSpeedMultiplier ? TurnMultDecelLerpRate : TurnMultAccelLerpRate;
            _turnSpeedMultiplier = Mathf.Lerp(_turnSpeedMultiplier, targetTurnSpeedMult, Mathf.Clamp01(multLerpRate * deltaTime));
            return turnSeverity;
        }

        private void UpdateTurnAnimationMetrics(
            float deltaTime,
            float signedAngle,
            float absAngle,
            float baseMoveTurnRate,
            float realWorldSpeed,
            float turnSeverity)
        {
            bool isActuallyMoving = _motorForwardSpeed > 0.15f || realWorldSpeed > 0.15f;
            float targetSharpness = isActuallyMoving ? Mathf.Clamp01(turnSeverity) : 0f;
            _currentTurnSharpness = Mathf.Lerp(_currentTurnSharpness, targetSharpness, Mathf.Clamp01(SharpnessLerpRate * deltaTime));

            if (!isActuallyMoving && absAngle < 14f)
            {
                _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, 0f, Mathf.Clamp01(TurnNormLerpRate * deltaTime));
                return;
            }

            float sens = Mathf.Clamp(_turnAnimSensitivity, MinTurnAnimSensitivity, MaxTurnAnimSensitivity);
            float turnRefRate = Mathf.Max(28f, baseMoveTurnRate * 0.78f);
            float normFromRate = Mathf.Clamp((_currentAngularVelocity / turnRefRate) * sens, -1f, 1f);
            float normFromAngle = Mathf.Clamp((signedAngle / 55f) * sens, -1f, 1f);
            float rawTurn = Mathf.Clamp(normFromRate * 0.85f + normFromAngle * 0.15f, -1f, 1f);
            float smoothMag = Mathf.SmoothStep(0f, 1f, Mathf.Abs(rawTurn));
            float targetTurnNorm = Mathf.Sign(rawTurn) * smoothMag;
            _currentTurnNormalized = Mathf.Lerp(_currentTurnNormalized, targetTurnNorm, Mathf.Clamp01(TurnNormLerpRate * deltaTime));
        }
    }
}
