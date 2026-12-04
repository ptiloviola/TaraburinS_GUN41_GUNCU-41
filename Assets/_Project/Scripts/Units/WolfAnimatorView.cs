using System;
using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units
{
    public sealed class WolfAnimatorView : MonoBehaviour
    {
        private const float MaxAttackLungeDistance = 0.45f;

        [SerializeField] private Animator _animator;

        private Transform _rootTransform;
        private Transform _modelTransform;
        private Transform _trackedBodyBone;
        private int _currentStateHash;
        private bool _hasCurrentState;
        private bool _clampHorizontalMotion;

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

            if (!_clampHorizontalMotion || _trackedBodyBone == null)
            {
                return;
            }

            Vector3 horizontalOffset = _trackedBodyBone.position - _rootTransform.position;
            horizontalOffset.y = 0f;

            float sqrMag = horizontalOffset.sqrMagnitude;
            float maxSqr = MaxAttackLungeDistance * MaxAttackLungeDistance;
            if (sqrMag > maxSqr)
            {
                float mag = Mathf.Sqrt(sqrMag);
                Vector3 excess = horizontalOffset * ((mag - MaxAttackLungeDistance) / mag);
                _modelTransform.position -= excess;
            }
        }

        public void SetClampHorizontalMotion(bool enabled)
        {
            _clampHorizontalMotion = enabled;
            if (!enabled && _modelTransform != null)
            {
                _modelTransform.localPosition = Vector3.zero;
            }
        }

        public void CrossFade(int stateHash, float fadeDuration, bool forceRestart = false)
        {
            if (!forceRestart && _hasCurrentState && _currentStateHash == stateHash)
            {
                return;
            }

            _currentStateHash = stateHash;
            _hasCurrentState = true;
            _animator.CrossFadeInFixedTime(stateHash, fadeDuration, 0);
        }

        public void ResetAnimator()
        {
            _hasCurrentState = false;
            _currentStateHash = 0;
            _clampHorizontalMotion = false;

            if (_modelTransform != null)
            {
                _modelTransform.localPosition = Vector3.zero;
            }

            if (_animator != null && _animator.isActiveAndEnabled)
            {
                _animator.Rebind();
                _animator.Update(0f);
                CrossFade(GameConstants.AnimatorStates.Wait, 0.05f, true);
            }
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
