using System;
using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units
{
    public sealed class WolfAnimatorView : MonoBehaviour
    {
        private const float DefaultMaxLungeDistance = 0.45f;
        private const float MinAnimatorSpeedMultiplier = 0.86f;
        private const float MaxAnimatorSpeedMultiplier = 1.16f;
        private const float MaxTurnRateDegPerSec = 95f;
        private const float TurnDampTime = 0.12f;
        private const float WalkBlendY = 0.33f;
        private const float TrotBlendY = 0.66f;
        private const float WalkLiftFullSpeed = 0.85f;
        private const float WalkOrderSpeedMultiplier = 1.25f;
        private const float PawLeverArmMeters = 0.40f;
        private const float MaxTurnBankDegrees = 6.0f;

        [SerializeField] private Animator _animator;

        private Transform _rootTransform;
        private Transform _modelTransform;
        private Transform _trackedBodyBone;
        private Vector3 _previousForward = Vector3.forward;
        private int _previousStateHash;
        private int _currentStateHash;
        private bool _hasCurrentState;
        private float _maxHorizontalOffset = DefaultMaxLungeDistance;
        private float _baseRandomSpeed = 1f;
        private float _currentBankAngle;
        private bool _isInTemporaryReverseStep;
        private System.Random _rng;

        private void Awake()
        {
            if (_animator == null)
            {
                _animator = GetComponentInChildren<Animator>();
            }

            if (_animator == null)
            {
                throw new InvalidOperationException($"{nameof(WolfAnimatorView)} on '{name}' requires an {nameof(Animator)}.");
            }

            _animator.applyRootMotion = false;
            _animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            _modelTransform = _animator.transform;
            _rootTransform = transform.parent != null ? transform.parent : transform;
            _trackedBodyBone = FindDescendantByName(_modelTransform, GameConstants.BoneNames.Waist)
                               ?? FindDescendantByName(_modelTransform, GameConstants.BoneNames.SklRoot)
                               ?? FindDescendantByName(_modelTransform, GameConstants.BoneNames.Root);

            _previousForward = GetFlatForward();
        }

        public void FreezeCorpsePose()
        {
            if (_animator != null && _animator.enabled)
            {
                _animator.Update(0f);
                ApplyPostAnimatorCorrections(0f);
                // Disable Animator on static corpses -> 0.00 ms CPU for all resting corpses
                _animator.enabled = false;
            }
        }

        // Centralized post-animator pass invoked by WolfSpawnerService.LateTick() (zero per-wolf LateUpdate overhead)
        public void ApplyPostAnimatorCorrections(float deltaTime)
        {
            if (_modelTransform == null)
            {
                return;
            }

            _modelTransform.localPosition = Vector3.zero;

            if (_trackedBodyBone == null)
            {
                return;
            }

            Vector3 horizontalOffset = _trackedBodyBone.position - _rootTransform.position;
            horizontalOffset.y = 0f;

            float sqrMag = horizontalOffset.sqrMagnitude;
            float maxSqr = _maxHorizontalOffset * _maxHorizontalOffset;
            if (sqrMag > maxSqr)
            {
                if (_maxHorizontalOffset <= 0.001f)
                {
                    _modelTransform.position -= horizontalOffset;
                }
                else
                {
                    float mag = Mathf.Sqrt(sqrMag);
                    Vector3 excess = horizontalOffset * ((mag - _maxHorizontalOffset) / mag);
                    _modelTransform.position -= excess;
                }
            }
        }

        public void SetClampHorizontalMotion(bool enabled, float maxHorizontalOffset = DefaultMaxLungeDistance)
        {
            _maxHorizontalOffset = enabled
                ? Mathf.Max(0f, maxHorizontalOffset)
                : DefaultMaxLungeDistance;
        }

        public void InitializeRandomization(System.Random rng)
        {
            _rng = rng;
            ApplyRandomSpeed();
        }

        public void UpdateLocomotion(
            float currentSpeed,
            in WolfBalanceData balance,
            float deltaTime,
            float? explicitTurnNormalized = null,
            float turnSharpness = 0f,
            bool isPivotingInPlace = false,
            float reverseStepIntensity = 0f,
            float backwardPushSpeed = 0f,
            float angularVelocityDegPerSec = 0f)
        {
            if (_animator == null || deltaTime <= 0.0001f)
            {
                return;
            }

            // If any standing idle wolf (Wait / Wait_Random_A..C / Notice_*) is pushed backward continuously,
            // temporarily enter Locomotion so its paws step backward in sync with the push, then return to Wait
            if (_hasCurrentState && IsStandingIdleState(_currentStateHash) && reverseStepIntensity > 0.08f)
            {
                _isInTemporaryReverseStep = true;
                CrossFade(GameConstants.AnimatorStates.Locomotion, 0.08f);
            }
            else if (_isInTemporaryReverseStep && reverseStepIntensity < 0.025f && currentSpeed < 0.14f)
            {
                _isInTemporaryReverseStep = false;
                CrossFade(GameConstants.AnimatorStates.Wait, 0.14f);
            }
            else if (_currentStateHash != GameConstants.AnimatorStates.Locomotion)
            {
                _isInTemporaryReverseStep = false;
            }

            float maxRunSpeed = Mathf.Max(0.5f, balance.SprintRunSpeed);
            float rawSpeedNorm = currentSpeed / maxRunSpeed;
            float speedNorm = Mathf.Clamp01(rawSpeedNorm);

            Vector3 currentForward = GetFlatForward();
            float signedAngle = Vector3.SignedAngle(_previousForward, currentForward, Vector3.up);
            _previousForward = currentForward;

            float turnNorm;
            if (explicitTurnNormalized.HasValue)
            {
                turnNorm = (isPivotingInPlace || speedNorm >= 0.05f || turnSharpness > 0.08f)
                    ? Mathf.Clamp(explicitTurnNormalized.Value, -1f, 1f)
                    : 0f;
            }
            else
            {
                float angularVelocity = signedAngle / deltaTime;
                turnNorm = speedNorm >= 0.06f
                    ? Mathf.Clamp(angularVelocity / MaxTurnRateDegPerSec, -1f, 1f)
                    : 0f;
            }

            bool isReverseStepping = !isPivotingInPlace && reverseStepIntensity > 0.02f;

            // During pivot-in-place, immediately step legs into Move_Walk_Curve_L/R (0.34) with crisp damping;
            // during sustained backward push, blend smoothly into negative Speed (-0.33 * intensity)
            float configuredDamp = Mathf.Clamp(
                balance.LocomotionTurnDampTime > 0.02f ? balance.LocomotionTurnDampTime : TurnDampTime,
                0.04f,
                0.35f);
            float walkOrderSpeed = Mathf.Max(1.2f, balance.PatrolWalkSpeed * WalkOrderSpeedMultiplier);
            float trotPeakSpeed = Mathf.Lerp(walkOrderSpeed, maxRunSpeed, 0.48f);
            float animSpeedNorm;
            float effectiveSpeedDamp;
            float effectiveTurnDamp;
            if (isPivotingInPlace)
            {
                animSpeedNorm = Mathf.Max(speedNorm, 0.34f);
                effectiveSpeedDamp = 0.09f;
                effectiveTurnDamp = 0.08f;
            }
            else if (isReverseStepping)
            {
                // Lift off 0.0 (Wait) clearly into reversed walk (-0.33) while still scaling smoothly with push force & decay
                float revBlend = Mathf.Clamp01(0.24f + 0.76f * Mathf.Clamp01(reverseStepIntensity));
                animSpeedNorm = -WalkBlendY * revBlend;
                effectiveSpeedDamp = 0.07f;
                effectiveTurnDamp = 0.12f;
            }
            else
            {
                // Pure gait bands matching the 2D BlendTree (Walk=0.33, Trot=0.66, Run=1.00):
                // keeps steady walk & 180-deg arcs on pure 4-beat Move_Walk(_Curve_L/R) without muddy Walk+Trot mixing!
                float gaitBlendY;
                if (currentSpeed <= WalkLiftFullSpeed)
                {
                    gaitBlendY = Mathf.SmoothStep(0f, WalkBlendY, Mathf.Clamp01(currentSpeed / WalkLiftFullSpeed));
                }
                else if (currentSpeed <= walkOrderSpeed)
                {
                    gaitBlendY = WalkBlendY;
                }
                else if (currentSpeed <= trotPeakSpeed)
                {
                    float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(walkOrderSpeed, trotPeakSpeed, currentSpeed));
                    gaitBlendY = Mathf.Lerp(WalkBlendY, TrotBlendY, t);
                }
                else
                {
                    float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(trotPeakSpeed, maxRunSpeed, currentSpeed));
                    gaitBlendY = Mathf.Lerp(TrotBlendY, 1.0f, t);
                }

                float smoothSharpness = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((turnSharpness - 0.10f) / 0.90f));
                float minTurnBlendFloor = smoothSharpness * 0.31f;
                animSpeedNorm = Mathf.Max(gaitBlendY, minTurnBlendFloor);
                effectiveSpeedDamp = Mathf.Clamp(configuredDamp * 1.35f, 0.10f, 0.38f);
                effectiveTurnDamp = Mathf.Clamp(configuredDamp * 1.15f, 0.08f, 0.38f);
            }

            _animator.SetFloat(GameConstants.AnimatorStates.SpeedParam, animSpeedNorm, effectiveSpeedDamp, deltaTime);
            _animator.SetFloat(GameConstants.AnimatorStates.TurnParam, turnNorm, effectiveTurnDamp, deltaTime);

            bool isLocomotion = _hasCurrentState && _currentStateHash == GameConstants.AnimatorStates.Locomotion;
            if (isLocomotion)
            {
                float walkScale = balance.WalkAnimSpeedScale > 0.1f ? balance.WalkAnimSpeedScale : 1.0f;
                float runScale = balance.RunAnimSpeedScale > 0.1f ? balance.RunAnimSpeedScale : 1.0f;
                float pivotScale = balance.PivotAnimSpeedScale > 0.1f ? balance.PivotAnimSpeedScale : 1.55f;
                float uturnAnimScale = balance.UturnAnimSpeedScale > 0.1f ? balance.UturnAnimSpeedScale : 0.95f;

                float targetAnimSpeed;
                if (isPivotingInPlace)
                {
                    targetAnimSpeed = Mathf.Clamp(_baseRandomSpeed * pivotScale, 0.70f, 2.40f);
                }
                else if (isReverseStepping)
                {
                    // Proportional nonlinear paw speed matching the backward push speed and its decay
                    float pushRatio = Mathf.Clamp(backwardPushSpeed / Mathf.Max(1.0f, balance.PatrolWalkSpeed), 0.35f, 1.55f);
                    float nonlinearCadence = Mathf.Lerp(0.65f, 1.45f, Mathf.Pow(Mathf.Clamp01(pushRatio / 1.4f), 0.8f));
                    targetAnimSpeed = Mathf.Clamp(_baseRandomSpeed * walkScale * nonlinearCadence, 0.55f, 1.75f);
                }
                else
                {
                    // Calm, single-source paw speed matching along curves (no triple-stacking -> zero limping!)
                    float absAngVelDeg = Mathf.Abs(angularVelocityDegPerSec) > 0.01f
                        ? Mathf.Abs(angularVelocityDegPerSec)
                        : Mathf.Abs(signedAngle / deltaTime);
                    float pawTurnSpeed = absAngVelDeg * Mathf.Deg2Rad * PawLeverArmMeters;
                    float pawGroundSpeed = Mathf.Sqrt(currentSpeed * currentSpeed + pawTurnSpeed * pawTurnSpeed);

                    float walkNaturalSpeed = Mathf.Max(1.2f, balance.PatrolWalkSpeed);
                    float walkGroundMatch = Mathf.Clamp(pawGroundSpeed / walkNaturalSpeed, 0.50f, 1.22f);

                    // Proportional cadence during Trot/Run deceleration and mild gallop curves:
                    // scales animator playback speed smoothly with actual speed drop instead of staying locked at 1.0x!
                    float trotNaturalSpeed = Mathf.Lerp(walkNaturalSpeed, maxRunSpeed, 0.52f);
                    float highSpeedT = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(walkOrderSpeed, maxRunSpeed, currentSpeed));
                    float highGaitNaturalSpeed = Mathf.Lerp(trotNaturalSpeed, maxRunSpeed, highSpeedT);
                    float runGroundMatch = Mathf.Clamp(currentSpeed / Mathf.Max(1.2f, highGaitNaturalSpeed), 0.78f, 1.48f);

                    // Smoothly blend walk-plateau cadence into trot/run cadence with zero discontinuity
                    float runBlendT = Mathf.SmoothStep(
                        0f,
                        1f,
                        Mathf.InverseLerp(walkOrderSpeed * 0.85f, walkOrderSpeed * 1.30f, currentSpeed));
                    float gaitCalibration = Mathf.Lerp(walkScale, runScale, runBlendT);
                    float groundMatch = Mathf.Lerp(walkGroundMatch, runGroundMatch, runBlendT);

                    float smoothSharpness = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((turnSharpness - 0.15f) / 0.85f));
                    float uturnScaleFactor = Mathf.Lerp(1f, uturnAnimScale, smoothSharpness);
                    targetAnimSpeed = Mathf.Clamp(_baseRandomSpeed * gaitCalibration * groundMatch * uturnScaleFactor, 0.45f, 2.00f);
                }

                float cadenceLerp = (isPivotingInPlace || isReverseStepping) ? 10.0f : 8.5f;
                float cadenceExpT = 1f - Mathf.Exp(-cadenceLerp * deltaTime);
                _animator.speed = Mathf.Lerp(_animator.speed, targetAnimSpeed, cadenceExpT);
            }
            else
            {
                _animator.speed = Mathf.Lerp(_animator.speed, _baseRandomSpeed, 1f - Mathf.Exp(-6.5f * deltaTime));
            }

            // Subtle inward body bank lean on curved movement (zeroed while pivoting, reversing, or idle)
            if (_modelTransform != null)
            {
                float maxBank = Mathf.Clamp(balance.TurnBankMaxDegrees, 0f, 15f);
                float targetBank = (isLocomotion && !isPivotingInPlace && !isReverseStepping)
                    ? -turnNorm * Mathf.Clamp01(speedNorm * 1.1f) * maxBank
                    : 0f;
                _currentBankAngle = Mathf.Lerp(_currentBankAngle, targetBank, 1f - Mathf.Exp(-6.0f * deltaTime));
                _modelTransform.localRotation = Quaternion.Euler(0f, 0f, _currentBankAngle);
            }
        }

        public bool HasState(int stateHash)
        {
            return _animator != null && _animator.HasState(0, stateHash);
        }

        public void CrossFade(int stateHash, float fadeDuration, bool forceRestart = false)
        {
            if (_animator == null || !_animator.enabled)
            {
                return;
            }

            if (!_animator.HasState(0, stateHash))
            {
                return;
            }

            if (!forceRestart && _hasCurrentState && _currentStateHash == stateHash)
            {
                return;
            }

            _previousStateHash = _currentStateHash;
            _currentStateHash = stateHash;
            _hasCurrentState = true;

            float effectiveFade = fadeDuration;
            if (_isInTemporaryReverseStep && stateHash == GameConstants.AnimatorStates.Locomotion)
            {
                effectiveFade = 0.08f;
            }
            else if (IsLyingOrLongIdle(_previousStateHash))
            {
                effectiveFade = Mathf.Clamp(fadeDuration, 0.10f, 0.18f);
            }
            else if (stateHash == GameConstants.AnimatorStates.Locomotion)
            {
                // Fast crisp start from Wait/Idle to avoid launch sliding, gentler blend from Attack/Eat/Howl
                effectiveFade = IsStandingIdleState(_previousStateHash)
                    ? Mathf.Min(fadeDuration, 0.11f)
                    : Mathf.Clamp(fadeDuration, 0.14f, 0.22f);
            }
            else if (_previousStateHash == GameConstants.AnimatorStates.Locomotion)
            {
                // Snappier transition out of Locomotion when braking to a stop
                effectiveFade = Mathf.Min(fadeDuration, 0.11f);
            }
            if (_rng != null && IsLoopingState(stateHash))
            {
                float randomTimeOffsetSeconds = (float)_rng.NextDouble() * 2.20f;
                _animator.CrossFadeInFixedTime(stateHash, effectiveFade, 0, randomTimeOffsetSeconds);
            }
            else if (_rng != null && stateHash != GameConstants.AnimatorStates.Dead)
            {
                float microOffset = (float)_rng.NextDouble() * 0.18f;
                _animator.CrossFadeInFixedTime(stateHash, effectiveFade, 0, microOffset);
            }
            else
            {
                _animator.CrossFadeInFixedTime(stateHash, effectiveFade, 0);
            }
        }

        public void ResetAnimator()
        {
            _hasCurrentState = false;
            _currentStateHash = 0;
            _maxHorizontalOffset = DefaultMaxLungeDistance;
            _currentBankAngle = 0f;
            _isInTemporaryReverseStep = false;
            _previousForward = GetFlatForward();

            if (_modelTransform != null)
            {
                _modelTransform.localPosition = Vector3.zero;
                _modelTransform.localRotation = Quaternion.identity;
            }

            if (_animator != null)
            {
                _animator.enabled = true;
                if (_animator.isActiveAndEnabled)
                {
                    _animator.Rebind();
                    _animator.Update(0f);
                    _animator.SetFloat(GameConstants.AnimatorStates.SpeedParam, 0f);
                    _animator.SetFloat(GameConstants.AnimatorStates.TurnParam, 0f);
                    ApplyRandomSpeed();
                    CrossFade(GameConstants.AnimatorStates.Wait, 0.05f, true);
                }
            }
        }

        private Vector3 GetFlatForward()
        {
            Vector3 f = _rootTransform != null ? _rootTransform.forward : transform.forward;
            f.y = 0f;
            return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
        }

        private void ApplyRandomSpeed()
        {
            if (_animator == null || _rng == null)
            {
                return;
            }

            _baseRandomSpeed = MinAnimatorSpeedMultiplier
                               + (float)_rng.NextDouble() * (MaxAnimatorSpeedMultiplier - MinAnimatorSpeedMultiplier);
            _animator.speed = _baseRandomSpeed;
        }

        private static bool IsLoopingState(int stateHash)
        {
            return stateHash == GameConstants.AnimatorStates.Locomotion
                   || stateHash == GameConstants.AnimatorStates.MoveWalk
                   || stateHash == GameConstants.AnimatorStates.MoveTrot
                   || stateHash == GameConstants.AnimatorStates.MoveRun
                   || stateHash == GameConstants.AnimatorStates.AttackWalkCurveL
                   || stateHash == GameConstants.AnimatorStates.AttackWalkCurveR
                   || stateHash == GameConstants.AnimatorStates.Wait
                   || stateHash == GameConstants.AnimatorStates.WaitRandomELoop
                   || stateHash == GameConstants.AnimatorStates.EatLoop;
        }

        private static bool IsStandingIdleState(int stateHash)
        {
            return stateHash == GameConstants.AnimatorStates.Wait
                   || stateHash == GameConstants.AnimatorStates.WaitRandomA
                   || stateHash == GameConstants.AnimatorStates.WaitRandomB
                   || stateHash == GameConstants.AnimatorStates.WaitRandomC
                   || stateHash == GameConstants.AnimatorStates.Notice
                   || stateHash == GameConstants.AnimatorStates.NoticeHearing
                   || stateHash == GameConstants.AnimatorStates.NoticeLook;
        }

        private static bool IsLyingOrLongIdle(int stateHash)
        {
            return stateHash == GameConstants.AnimatorStates.WaitRandomA
                   || stateHash == GameConstants.AnimatorStates.WaitRandomB
                   || stateHash == GameConstants.AnimatorStates.WaitRandomC
                   || stateHash == GameConstants.AnimatorStates.WaitRandomD
                   || stateHash == GameConstants.AnimatorStates.WaitRandomEStart
                   || stateHash == GameConstants.AnimatorStates.WaitRandomELoop
                   || stateHash == GameConstants.AnimatorStates.WaitRandomEEnd;
        }

        private static Transform FindDescendantByName(Transform root, string targetName)
        {
            if (root == null)
            {
                return null;
            }

            if (root.name == targetName)
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDescendantByName(root.GetChild(i), targetName);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
