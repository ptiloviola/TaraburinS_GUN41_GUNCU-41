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
        private const float SpeedDampTime = 0.20f;
        private const float TurnDampTime = 0.22f;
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
            float turnCadenceBoostMax = 0.58f)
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
                turnNorm = (speedNorm >= 0.05f || turnSharpness > 0.08f)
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

            // Smoothly keep a gentle walk-curve floor only during active turns so straight->turn has zero abrupt seam
            float smoothSharpness = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((turnSharpness - 0.10f) / 0.90f));
            float minTurnBlendFloor = smoothSharpness * 0.30f;
            float animSpeedNorm = Mathf.Max(speedNorm, minTurnBlendFloor);

            _animator.SetFloat(GameConstants.AnimatorStates.SpeedParam, animSpeedNorm, SpeedDampTime, deltaTime);
            _animator.SetFloat(GameConstants.AnimatorStates.TurnParam, turnNorm, TurnDampTime, deltaTime);

            bool isLocomotion = _hasCurrentState && _currentStateHash == GameConstants.AnimatorStates.Locomotion;
            if (isLocomotion)
            {
                // Smoothly accelerate paw cadence proportionally to turn steepness + sprint overshoot
                float turnCadence = 1f + smoothSharpness * Mathf.Clamp(turnCadenceBoostMax, 0f, 1.0f);
                float sprintOvershoot = rawSpeedNorm > 1f ? Mathf.Clamp(rawSpeedNorm, 1f, 1.20f) : 1f;
                float targetAnimSpeed = Mathf.Clamp(_baseRandomSpeed * turnCadence * sprintOvershoot, 0.80f, 1.65f);
                _animator.speed = Mathf.Lerp(_animator.speed, targetAnimSpeed, Mathf.Clamp01(5.0f * deltaTime));
            }
            else
            {
                _animator.speed = Mathf.Lerp(_animator.speed, _baseRandomSpeed, Mathf.Clamp01(6.5f * deltaTime));
            }

            // Subtle inward body bank lean on curved movement (zeroed when idle or in other states)
            if (_modelTransform != null)
            {
                float targetBank = isLocomotion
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

            float effectiveFade = IsLyingOrLongIdle(_previousStateHash) ? 0.10f : fadeDuration;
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
