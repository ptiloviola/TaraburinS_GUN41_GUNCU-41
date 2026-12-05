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
        private const float SpeedDampTime = 0.11f;
        private const float TurnDampTime = 0.20f;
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
            _modelTransform = _animator.transform;
            _rootTransform = transform.parent != null ? transform.parent : transform;
            _trackedBodyBone = FindDescendantByName(_modelTransform, GameConstants.BoneNames.Waist)
                               ?? FindDescendantByName(_modelTransform, GameConstants.BoneNames.SklRoot)
                               ?? FindDescendantByName(_modelTransform, GameConstants.BoneNames.Root);

            _previousForward = GetFlatForward();
        }

        private void LateUpdate()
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
            float maxRunSpeed,
            float deltaTime,
            float? explicitTurnNormalized = null,
            float turnSharpness = 0f,
            float turnCadenceBoostMax = 0.42f,
            bool isPivotingInPlace = false)
        {
            if (_animator == null || deltaTime <= 0.0001f)
            {
                return;
            }

            float rawSpeedNorm = currentSpeed / Mathf.Max(0.5f, maxRunSpeed);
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

            // During pivot-in-place, immediately step legs into Move_Walk_Curve_L/R (0.34) with crisp damping;
            // during normal locomotion, use soft SmoothStep damping so straight->turn has zero abrupt seam
            float animSpeedNorm;
            float effectiveSpeedDamp;
            float effectiveTurnDamp;
            if (isPivotingInPlace)
            {
                animSpeedNorm = Mathf.Max(speedNorm, 0.34f);
                effectiveSpeedDamp = 0.09f;
                effectiveTurnDamp = 0.08f;
            }
            else
            {
                float smoothSharpness = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((turnSharpness - 0.10f) / 0.90f));
                float minTurnBlendFloor = smoothSharpness * 0.30f;
                animSpeedNorm = Mathf.Max(speedNorm, minTurnBlendFloor);
                effectiveSpeedDamp = SpeedDampTime;
                effectiveTurnDamp = TurnDampTime;
            }

            _animator.SetFloat(GameConstants.AnimatorStates.SpeedParam, animSpeedNorm, effectiveSpeedDamp, deltaTime);
            _animator.SetFloat(GameConstants.AnimatorStates.TurnParam, turnNorm, effectiveTurnDamp, deltaTime);

            bool isLocomotion = _hasCurrentState && _currentStateHash == GameConstants.AnimatorStates.Locomotion;
            if (isLocomotion)
            {
                float targetAnimSpeed;
                if (isPivotingInPlace)
                {
                    // Brisk nimble paw-stepping while turning on the spot
                    float pivotCadence = 1f + Mathf.Max(0.45f, Mathf.Clamp(turnCadenceBoostMax, 0f, 1.0f));
                    targetAnimSpeed = Mathf.Clamp(_baseRandomSpeed * pivotCadence, 1.15f, 1.72f);
                }
                else
                {
                    // Ground-speed stride matching: reduces foot sliding when moving slower or faster than clip reference
                    float groundMatch = 1f;
                    if (rawSpeedNorm > 0.04f && rawSpeedNorm < 0.28f)
                    {
                        groundMatch = Mathf.Lerp(0.74f, 1.0f, rawSpeedNorm / 0.28f);
                    }
                    else if (rawSpeedNorm > 1.0f)
                    {
                        groundMatch = Mathf.Clamp(rawSpeedNorm, 1.0f, 1.25f);
                    }

                    float smoothSharpness = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((turnSharpness - 0.10f) / 0.90f));
                    float turnCadence = 1f + smoothSharpness * Mathf.Clamp(turnCadenceBoostMax, 0f, 1.0f);
                    targetAnimSpeed = Mathf.Clamp(_baseRandomSpeed * groundMatch * turnCadence, 0.72f, 1.65f);
                }

                float cadenceLerp = isPivotingInPlace ? 10.0f : 6.5f;
                _animator.speed = Mathf.Lerp(_animator.speed, targetAnimSpeed, Mathf.Clamp01(cadenceLerp * deltaTime));
            }
            else
            {
                _animator.speed = Mathf.Lerp(_animator.speed, _baseRandomSpeed, Mathf.Clamp01(6.5f * deltaTime));
            }

            // Subtle inward body bank lean on curved movement (zeroed while pivoting on the spot or idle)
            if (_modelTransform != null)
            {
                float targetBank = (isLocomotion && !isPivotingInPlace)
                    ? -turnNorm * Mathf.Clamp01(speedNorm * 1.1f) * MaxTurnBankDegrees
                    : 0f;
                _currentBankAngle = Mathf.Lerp(_currentBankAngle, targetBank, Mathf.Clamp01(5.5f * deltaTime));
                _modelTransform.localRotation = Quaternion.Euler(0f, 0f, _currentBankAngle);
            }
        }

        public void CrossFade(int stateHash, float fadeDuration, bool forceRestart = false)
        {
            if (!forceRestart && _hasCurrentState && _currentStateHash == stateHash)
            {
                return;
            }

            _previousStateHash = _currentStateHash;
            _currentStateHash = stateHash;
            _hasCurrentState = true;

            float effectiveFade = fadeDuration;
            if (IsLyingOrLongIdle(_previousStateHash))
            {
                effectiveFade = 0.10f;
            }
            else if (stateHash == GameConstants.AnimatorStates.Locomotion || _previousStateHash == GameConstants.AnimatorStates.Locomotion)
            {
                // Snappier transitions into/out of Locomotion prevent gliding on start and stop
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
            _previousForward = GetFlatForward();

            if (_modelTransform != null)
            {
                _modelTransform.localPosition = Vector3.zero;
                _modelTransform.localRotation = Quaternion.identity;
            }

            if (_animator != null && _animator.isActiveAndEnabled)
            {
                _animator.Rebind();
                _animator.Update(0f);
                _animator.SetFloat(GameConstants.AnimatorStates.SpeedParam, 0f);
                _animator.SetFloat(GameConstants.AnimatorStates.TurnParam, 0f);
                ApplyRandomSpeed();
                CrossFade(GameConstants.AnimatorStates.Wait, 0.05f, true);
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
                   || stateHash == GameConstants.AnimatorStates.Wait
                   || stateHash == GameConstants.AnimatorStates.WaitRandomELoop
                   || stateHash == GameConstants.AnimatorStates.EatLoop;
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
