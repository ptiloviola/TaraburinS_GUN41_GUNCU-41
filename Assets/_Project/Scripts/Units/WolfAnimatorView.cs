using System;
using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units
{
    public sealed class WolfAnimatorView : MonoBehaviour
    {
        private const float DefaultMaxLungeDistance = 0.45f;
        private const float MinAnimatorSpeedMultiplier = 0.90f;
        private const float MaxAnimatorSpeedMultiplier = 1.12f;

        [SerializeField] private Animator _animator;

        private Transform _rootTransform;
        private Transform _modelTransform;
        private Transform _trackedBodyBone;
        private int _previousStateHash;
        private int _currentStateHash;
        private bool _hasCurrentState;
        private float _maxHorizontalOffset = DefaultMaxLungeDistance;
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
            _trackedBodyBone = FindDescendantByName(_modelTransform, "Waist")
                               ?? FindDescendantByName(_modelTransform, "Skl_Root")
                               ?? FindDescendantByName(_modelTransform, "Root");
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

        public void CrossFade(int stateHash, float fadeDuration, bool forceRestart = false)
        {
            if (!forceRestart && _hasCurrentState && _currentStateHash == stateHash)
            {
                return;
            }

            _previousStateHash = _currentStateHash;
            _currentStateHash = stateHash;
            _hasCurrentState = true;

            if (_rng != null && IsLoopingState(stateHash))
            {
                float randomTimeOffsetSeconds = (float)_rng.NextDouble() * 0.85f;
                float effectiveFade = IsLyingOrLongIdle(_previousStateHash) ? 0.10f : fadeDuration;
                _animator.CrossFadeInFixedTime(stateHash, effectiveFade, 0, randomTimeOffsetSeconds);
            }
            else
            {
                _animator.CrossFadeInFixedTime(stateHash, fadeDuration, 0);
            }
        }

        public void ResetAnimator()
        {
            _hasCurrentState = false;
            _currentStateHash = 0;
            _maxHorizontalOffset = DefaultMaxLungeDistance;

            if (_modelTransform != null)
            {
                _modelTransform.localPosition = Vector3.zero;
            }

            if (_animator != null && _animator.isActiveAndEnabled)
            {
                _animator.Rebind();
                _animator.Update(0f);
                ApplyRandomSpeed();
                CrossFade(GameConstants.AnimatorStates.Wait, 0.05f, true);
            }
        }

        private void ApplyRandomSpeed()
        {
            if (_animator == null || _rng == null)
            {
                return;
            }

            float speed = MinAnimatorSpeedMultiplier
                          + (float)_rng.NextDouble() * (MaxAnimatorSpeedMultiplier - MinAnimatorSpeedMultiplier);
            _animator.speed = speed;
        }

        private static bool IsLoopingState(int stateHash)
        {
            return stateHash == GameConstants.AnimatorStates.MoveWalk
                   || stateHash == GameConstants.AnimatorStates.MoveTrot
                   || stateHash == GameConstants.AnimatorStates.MoveRun
                   || stateHash == GameConstants.AnimatorStates.Wait
                   || stateHash == GameConstants.AnimatorStates.EatLoop;
        }

        private static bool IsLyingOrLongIdle(int stateHash)
        {
            return stateHash == GameConstants.AnimatorStates.WaitRandomA
                   || stateHash == GameConstants.AnimatorStates.WaitRandomB
                   || stateHash == GameConstants.AnimatorStates.WaitRandomC
                   || stateHash == GameConstants.AnimatorStates.WaitRandomD;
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
