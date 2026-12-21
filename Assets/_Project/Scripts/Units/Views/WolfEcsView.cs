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
        [SerializeField] private GameObject _patrolFlagIndicator;
        [SerializeField] private WolfCoatVisual _coatVisual;

        private Transform _cachedTransform;
        private int _boundEntityId = UnboundEntityId;
        private bool _isInLocomotionState;
        private bool _lastSelected;
        private bool _lastPatrolling;
        private bool _isClampHorizontalMotion;
        private uint _lastAmbientRevision;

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

        public void BindEntity(int entityId, float visualScale, System.Random rng, float coatVariation = 0f)
        {
            _boundEntityId = entityId;
            CachedTransform.localScale = Vector3.one * visualScale;
            _animatorView.InitializeRandomization(rng);
            _animatorView.ResetAnimator();
            if (_coatVisual != null)
            {
                _coatVisual.InitializeCoat(rng, coatVariation);
            }
            _isInLocomotionState = false;
            _lastSelected = false;
            _lastPatrolling = false;
            _isClampHorizontalMotion = false;
            _lastAmbientRevision = 0;
            _animatorView.SetClampHorizontalMotion(false, 0.45f);
            _selectionVisual.SetSelected(false);
            if (_patrolFlagIndicator != null) _patrolFlagIndicator.SetActive(false);
            _healthBarView.gameObject.SetActive(true);
            _healthBarView.SetNormalizedValue(1f);
            _rankIndicatorView.gameObject.SetActive(true);
            if (_bodyCollider != null)
            {
                _bodyCollider.enabled = true;
            }
        }

        public void OnSpawned()
        {
            _isInLocomotionState = false;
            _lastSelected = false;
            _lastPatrolling = false;
            _isClampHorizontalMotion = false;
            _lastAmbientRevision = 0;
            _animatorView.SetClampHorizontalMotion(false, 0.45f);
            _selectionVisual.SetSelected(false);
            if (_patrolFlagIndicator != null) _patrolFlagIndicator.SetActive(false);
            _healthBarView.gameObject.SetActive(true);
            _rankIndicatorView.gameObject.SetActive(true);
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
            _lastPatrolling = false;
            _isClampHorizontalMotion = false;
            _lastAmbientRevision = 0;
            _animatorView.SetClampHorizontalMotion(false, 0.45f);
            _selectionVisual.SetSelected(false);
            if (_patrolFlagIndicator != null) _patrolFlagIndicator.SetActive(false);
            if (_coatVisual != null) _coatVisual.ResetCoat();
        }

        public void SyncCoatAndShaderLod(
            WolfShaderStyle style,
            bool useHeroFurLod,
            bool showEyes,
            bool isAlpha,
            float bloodAmount,
            float bloodFreshness,
            float hitFlash,
            float darkStressNorm,
            float frostAmount,
            Vector3 worldBackDir)
        {
            if (_coatVisual != null)
            {
                _coatVisual.SyncCoatAndLod(
                    style,
                    useHeroFurLod,
                    showEyes,
                    isAlpha,
                    bloodAmount,
                    bloodFreshness,
                    hitFlash,
                    darkStressNorm,
                    frostAmount,
                    worldBackDir);
            }
        }

        public void SetPatrolling(bool isPatrolling)
        {
            if (_lastPatrolling == isPatrolling)
            {
                return;
            }

            _lastPatrolling = isPatrolling;
            if (_patrolFlagIndicator != null)
            {
                _patrolFlagIndicator.SetActive(isPatrolling);
            }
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

        public void SetClampHorizontalMotion(bool enabled, float maxOffset)
        {
            _isClampHorizontalMotion = enabled;
            _animatorView.SetClampHorizontalMotion(enabled, maxOffset);
        }

        public void SetHealthNormalized(float normalized)
        {
            _healthBarView.SetNormalizedValue(normalized);
        }

        public void FreezeAsCorpse()
        {
            _lastSelected = false;
            _lastPatrolling = false;
            _selectionVisual.SetSelected(false);
            if (_patrolFlagIndicator != null) _patrolFlagIndicator.SetActive(false);
            _healthBarView.gameObject.SetActive(false);
            _rankIndicatorView.gameObject.SetActive(false);
            if (_bodyCollider != null)
            {
                // Keep collider enabled so players can RMB-click corpses to eat them via context menu!
                _bodyCollider.enabled = true;
            }

            // Disables Animator on static corpse -> 0.00 ms CPU cost!
            _animatorView.FreezeCorpsePose();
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
            int ambientStateHash,
            float ambientCrossFadeDuration,
            bool ambientForceRestart,
            bool isLyingPose,
            uint ambientRevision,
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

            // Lying/sleeping and melee-striking wolves ignore tiny crowd jostling so their pose/bite isn't interrupted
            float wakeSpeedThreshold = (isLyingPose || _isClampHorizontalMotion) ? 0.55f : 0.14f;
            bool shouldPlayLocomotion = isMoving || visualSpeed > wakeSpeedThreshold || isPivotingInPlace || reverseStepIntensity > 0.06f;
            if (shouldPlayLocomotion != _isInLocomotionState)
            {
                _isInLocomotionState = shouldPlayLocomotion;
                if (shouldPlayLocomotion)
                {
                    _animatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
                }
                else
                {
                    int targetHash = ambientStateHash != 0 ? ambientStateHash : GameConstants.AnimatorStates.Wait;
                    float fade = ambientCrossFadeDuration > 0.005f ? ambientCrossFadeDuration : balance.DefaultCrossFadeDuration;
                    _animatorView.CrossFade(targetHash, fade, ambientForceRestart);
                    _lastAmbientRevision = ambientRevision;
                }
            }
            else if (!shouldPlayLocomotion && ambientRevision != _lastAmbientRevision)
            {
                _lastAmbientRevision = ambientRevision;
                if (ambientStateHash != 0)
                {
                    float fade = ambientCrossFadeDuration > 0.005f ? ambientCrossFadeDuration : balance.DefaultCrossFadeDuration;
                    _animatorView.CrossFade(ambientStateHash, fade, ambientForceRestart);
                }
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
            bool isAlpha,
            float satietyNormalized = 1f,
            bool isDesperatelyHungry = false)
        {
            _animatorView.ApplyPostAnimatorCorrections(deltaTime);
            _healthBarView.SyncBillboard(cameraRotation);
            _rankIndicatorView.UpdateVisual(
                normalizedDominance,
                isAlpha,
                satietyNormalized,
                isDesperatelyHungry,
                deltaTime);
        }
    }
}
