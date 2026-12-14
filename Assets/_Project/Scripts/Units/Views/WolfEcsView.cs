using System;
using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units
{
    public sealed class WolfEcsView : MonoBehaviour, IPoolableEntity
    {
        public const int UnboundEntityId = -1;

        [SerializeField] private WolfAnimatorView _animatorView;
        [SerializeField] private WolfSelectionVisual _selectionVisual;
        [SerializeField] private WolfRankIndicatorView _rankIndicatorView;
        [SerializeField] private WorldHealthBarView _healthBarView;
        [SerializeField] private CapsuleCollider _bodyCollider;

        private Transform _cachedTransform;
        private int _boundEntityId = UnboundEntityId;
        private bool _isInLocomotionState;
        private bool _lastSelected;

        public Transform CachedTransform => _cachedTransform != null ? _cachedTransform : (_cachedTransform = transform);
        public int BoundEntityId => _boundEntityId;

        private void Awake()
        {
            _cachedTransform = transform;
            if (_animatorView == null) throw new InvalidOperationException($"{nameof(WolfEcsView)} on '{name}' requires {nameof(WolfAnimatorView)}.");
            if (_selectionVisual == null) throw new InvalidOperationException($"{nameof(WolfEcsView)} on '{name}' requires {nameof(WolfSelectionVisual)}.");
            if (_rankIndicatorView == null) throw new InvalidOperationException($"{nameof(WolfEcsView)} on '{name}' requires {nameof(WolfRankIndicatorView)}.");
            if (_healthBarView == null) throw new InvalidOperationException($"{nameof(WolfEcsView)} on '{name}' requires {nameof(WorldHealthBarView)}.");
        }

        public void BindEntity(int entityId, float visualScale, System.Random rng)
        {
            _boundEntityId = entityId;
            CachedTransform.localScale = Vector3.one * visualScale;
            _animatorView.InitializeRandomization(rng);
            _animatorView.ResetAnimator();
            _isInLocomotionState = false;
            _lastSelected = false;
            _selectionVisual.SetSelected(false);
            _healthBarView.SetNormalizedValue(1f);
            if (_bodyCollider != null)
            {
                _bodyCollider.enabled = true;
            }
        }

        public void OnSpawned()
        {
            _isInLocomotionState = false;
            _lastSelected = false;
            _selectionVisual.SetSelected(false);
            if (_bodyCollider != null)
            {
                _bodyCollider.enabled = true;
            }
        }

        public void OnDespawned()
        {
            _boundEntityId = UnboundEntityId;
            _isInLocomotionState = false;
            _lastSelected = false;
            _selectionVisual.SetSelected(false);
        }

        public void SetSelected(bool isSelected)
        {
            if (_lastSelected == isSelected)
            {
                return;
            }

            _lastSelected = isSelected;
            _selectionVisual.SetSelected(isSelected);
        }

        public void SetHealthNormalized(float normalized)
        {
            _healthBarView.SetNormalizedValue(normalized);
        }

        public void SyncTransform(Vector3 position, Quaternion rotation)
        {
            CachedTransform.SetPositionAndRotation(position, rotation);
        }

        public void SyncLocomotionAnimation(
            bool isMoving,
            float forwardSpeed,
            float signedForwardGroundSpeed,
            float realWorldSpeed,
            float angularVelocityDegPerSec,
            float turnNormalized,
            float turnSharpness,
            bool isPivotingInPlace,
            float reverseStepIntensity,
            float backwardPushSpeed,
            in WolfBalanceData balance,
            float deltaTime)
        {
            float fwdGround = Mathf.Max(0f, signedForwardGroundSpeed);
            // Drive paw animation from true total ground displacement (including sideways pushes/turns)
            // so wolves never glide like frozen statues without paw motion!
            float effectiveGround = reverseStepIntensity > 0.05f
                ? fwdGround
                : Mathf.Max(fwdGround, realWorldSpeed * 0.88f);
            float visualSpeed = isMoving
                ? Mathf.Lerp(effectiveGround, Mathf.Max(effectiveGround, forwardSpeed * 0.92f), 0.25f)
                : effectiveGround;

            bool shouldPlayLocomotion = isMoving || visualSpeed > 0.14f || isPivotingInPlace || reverseStepIntensity > 0.06f;
            if (shouldPlayLocomotion != _isInLocomotionState)
            {
                _isInLocomotionState = shouldPlayLocomotion;
                int stateHash = shouldPlayLocomotion
                    ? GameConstants.AnimatorStates.Locomotion
                    : GameConstants.AnimatorStates.Wait;
                _animatorView.CrossFade(stateHash, balance.DefaultCrossFadeDuration);
            }

            _animatorView.UpdateLocomotion(
                visualSpeed,
                in balance,
                deltaTime,
                explicitTurnNormalized: turnNormalized,
                turnSharpness: turnSharpness,
                isPivotingInPlace: isPivotingInPlace,
                reverseStepIntensity: reverseStepIntensity,
                backwardPushSpeed: backwardPushSpeed,
                angularVelocityDegPerSec: angularVelocityDegPerSec);
        }

        public void ApplyPostAnimatorAndBillboards(
            float deltaTime,
            Quaternion cameraRotation,
            float normalizedDominance,
            bool isAlpha)
        {
            _animatorView.ApplyPostAnimatorCorrections(deltaTime);
            _healthBarView.SyncBillboard(cameraRotation);
            _rankIndicatorView.UpdateVisual(
                normalizedDominance,
                isAlpha,
                satietyNormalized: 1f,
                isDesperatelyHungry: false,
                deltaTime);
        }
    }
}
