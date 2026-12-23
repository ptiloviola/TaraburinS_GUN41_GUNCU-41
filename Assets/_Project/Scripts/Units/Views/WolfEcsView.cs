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
        private int _activeMotionOverrideHash;
        private uint _lastMotionOverrideRevision;
        private Vector3 _smoothedGroundNormal = Vector3.up;

        public Transform CachedTransform => _cachedTransform != null ? _cachedTransform : (_cachedTransform = transform);
        public int BoundEntityId => _boundEntityId;
        public Vector3 HeadWorldPosition => _animatorView != null && _animatorView.HeadBoneTransform != null
            ? _animatorView.HeadBoneTransform.position
            : (CachedTransform.position + Vector3.up * 0.90f + CachedTransform.forward * 0.55f);
        public Vector3 MouthWorldPosition => _animatorView != null
            ? _animatorView.MouthWorldPosition
            : (CachedTransform.position + Vector3.up * 0.55f + CachedTransform.forward * 1.35f);
        public Quaternion MouthWorldRotation => _animatorView != null
            ? _animatorView.MouthWorldRotation
            : CachedTransform.rotation;

        private void Awake()
        {
            _cachedTransform = transform;
            if (_animatorView == null) throw new InvalidOperationException($"{nameof(WolfEcsView)} on '{name}' requires {nameof(WolfAnimatorView)}.");
            if (_selectionVisual == null) throw new InvalidOperationException($"{nameof(WolfEcsView)} on '{name}' requires {nameof(WolfSelectionVisual)}.");
            if (_rankIndicatorView == null) throw new InvalidOperationException($"{nameof(WolfEcsView)} on '{name}' requires {nameof(WolfRankIndicatorView)}.");
            if (_healthBarView == null) throw new InvalidOperationException($"{nameof(WolfEcsView)} on '{name}' requires {nameof(WorldHealthBarView)}.");
        }

        public void BindEntity(
            int entityId,
            float visualScale,
            System.Random rng,
            float coatVariation = 0f,
            float cadenceTrait = 0f,
            float gaitPhaseOffset = 0f)
        {
            _boundEntityId = entityId;
            CachedTransform.localScale = Vector3.one * visualScale;
            _animatorView.InitializeRandomization(rng);
            _animatorView.SetIndividualGaitTraits(cadenceTrait, gaitPhaseOffset);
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
            _activeMotionOverrideHash = 0;
            _lastMotionOverrideRevision = 0;
            _smoothedGroundNormal = Vector3.up;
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
            _activeMotionOverrideHash = 0;
            _lastMotionOverrideRevision = 0;
            _smoothedGroundNormal = Vector3.up;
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
            _activeMotionOverrideHash = 0;
            _lastMotionOverrideRevision = 0;
            _smoothedGroundNormal = Vector3.up;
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
            _smoothedGroundNormal = Vector3.up;
            CachedTransform.SetPositionAndRotation(position, rotation);
        }

        public void SyncTransformWithSlope(Vector3 position, float yawDeg, Vector3 targetGroundNormal, float deltaTime)
        {
            if (targetGroundNormal.sqrMagnitude < 0.01f)
            {
                targetGroundNormal = Vector3.up;
            }

            if (_smoothedGroundNormal.y >= 0.9999f && targetGroundNormal.y >= 0.9999f)
            {
                _smoothedGroundNormal = Vector3.up;
                CachedTransform.SetPositionAndRotation(position, Quaternion.Euler(0f, yawDeg, 0f));
                return;
            }

            float dt = Mathf.Min(Mathf.Max(0f, deltaTime), 0.05f);
            float expT = 1f - Mathf.Exp(-10.0f * dt);
            _smoothedGroundNormal = Vector3.Slerp(_smoothedGroundNormal, targetGroundNormal, expT).normalized;
            if (_smoothedGroundNormal.y >= 0.9998f && targetGroundNormal.y >= 0.9998f)
            {
                _smoothedGroundNormal = Vector3.up;
            }

            Quaternion yawRot = Quaternion.Euler(0f, yawDeg, 0f);
            Quaternion finalRot = _smoothedGroundNormal.y >= 0.9999f
                ? yawRot
                : Quaternion.FromToRotation(Vector3.up, _smoothedGroundNormal) * yawRot;
            CachedTransform.SetPositionAndRotation(position, finalRot);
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
            float deltaTime,
            int motionOverrideHash = 0,
            float motionOverrideFade = 0.10f,
            float motionOverrideSpeed = 1f,
            bool motionOverrideForceRestart = false,
            bool motionOverrideExactStart = false,
            uint motionOverrideRevision = 0,
            float linearAcceleration = 0f,
            float ambientStartTimeOffset = -1f,
            float motionOverrideStartOffset = -1f)
        {
            bool hasValidOverride = motionOverrideHash != 0 && _animatorView.HasState(motionOverrideHash);
            if (hasValidOverride)
            {
                bool changed = motionOverrideHash != _activeMotionOverrideHash
                               || motionOverrideRevision != _lastMotionOverrideRevision;
                if (changed)
                {
                    int prevHash = _activeMotionOverrideHash;
                    _activeMotionOverrideHash = motionOverrideHash;
                    _lastMotionOverrideRevision = motionOverrideRevision;
                    _isInLocomotionState = false;
                    float effectiveFade = motionOverrideFade > 0.005f ? motionOverrideFade : 0.10f;
                    // Smooth landing blend from SideHop into calm SideStep r03
                    if ((prevHash == GameConstants.AnimatorStates.T1SideHopL || prevHash == GameConstants.AnimatorStates.T1SideHopR)
                        && (motionOverrideHash == GameConstants.AnimatorStates.T1SideStepL || motionOverrideHash == GameConstants.AnimatorStates.T1SideStepR))
                    {
                        effectiveFade = 0.14f;
                    }

                    _animatorView.CrossFade(
                        motionOverrideHash,
                        effectiveFade,
                        motionOverrideForceRestart,
                        motionOverrideExactStart,
                        explicitTimeOffsetSeconds: motionOverrideStartOffset);
                }

                bool isBrakingOverride = _activeMotionOverrideHash == GameConstants.AnimatorStates.T1RunBrakeToWalk
                                         || _activeMotionOverrideHash == GameConstants.AnimatorStates.T1RunStopSkid;
                _animatorView.UpdateLocomotion(
                    realWorldSpeed,
                    in balance,
                    deltaTime,
                    explicitTurnNormalized: 0f,
                    turnSharpness: 0f,
                    isPivotingInPlace: false,
                    reverseStepIntensity: 0f,
                    backwardPushSpeed: 0f,
                    angularVelocityDegPerSec: angularVelocityDegPerSec,
                    overrideStateHash: _activeMotionOverrideHash,
                    overridePlaybackSpeed: motionOverrideSpeed,
                    linearAcceleration: linearAcceleration,
                    isBrakingManeuver: isBrakingOverride);
                return;
            }

            int previousOverrideHash = _activeMotionOverrideHash;
            bool exitedOverride = previousOverrideHash != 0;
            if (exitedOverride)
            {
                _activeMotionOverrideHash = 0;
            }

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
            if (exitedOverride || shouldPlayLocomotion != _isInLocomotionState)
            {
                _isInLocomotionState = shouldPlayLocomotion;
                if (shouldPlayLocomotion)
                {
                    if (previousOverrideHash == GameConstants.AnimatorStates.T1RunBrakeToWalk)
                    {
                        // Exact phase handoff from Run_BrakeToWalk into Move_Walk frame 5/25 (0.16s)
                        _animatorView.CrossFadeToLocomotionWalkPhase(0.16f, 0.08f);
                    }
                    else
                    {
                        float enterFade = previousOverrideHash == GameConstants.AnimatorStates.T3SniffWalk
                            ? 0.24f
                            : (previousOverrideHash == GameConstants.AnimatorStates.T1RunStopSkid
                                ? 0.18f
                                : (previousOverrideHash == GameConstants.AnimatorStates.T1Pivot90R
                                   || previousOverrideHash == GameConstants.AnimatorStates.T1Pivot90L
                                   || previousOverrideHash == GameConstants.AnimatorStates.T1SideHopL
                                   || previousOverrideHash == GameConstants.AnimatorStates.T1SideHopR
                                    ? 0.09f
                                    : (exitedOverride ? 0.12f : balance.DefaultCrossFadeDuration)));
                        _animatorView.CrossFade(
                            GameConstants.AnimatorStates.Locomotion,
                            enterFade,
                            forceRestart: false,
                            disableMicroOffset: false,
                            gaitPhaseDesync: balance.GaitPhaseDesyncAmount);
                    }
                }
                else
                {
                    int targetHash = ambientStateHash != 0 ? ambientStateHash : GameConstants.AnimatorStates.Wait;
                    float fade = previousOverrideHash == GameConstants.AnimatorStates.T3SniffWalk
                        ? 0.24f
                        : (previousOverrideHash == GameConstants.AnimatorStates.T1Pivot90R
                           || previousOverrideHash == GameConstants.AnimatorStates.T1Pivot90L
                           || previousOverrideHash == GameConstants.AnimatorStates.T1SideHopL
                           || previousOverrideHash == GameConstants.AnimatorStates.T1SideHopR
                            ? 0.09f
                            : (exitedOverride
                                ? 0.12f
                                : (ambientCrossFadeDuration > 0.005f ? ambientCrossFadeDuration : balance.DefaultCrossFadeDuration)));
                    _animatorView.CrossFade(
                        targetHash,
                        fade,
                        ambientForceRestart,
                        disableMicroOffset: ambientStartTimeOffset >= 0f,
                        explicitTimeOffsetSeconds: ambientStartTimeOffset);
                    _lastAmbientRevision = ambientRevision;
                }
            }
            else if (!shouldPlayLocomotion && ambientRevision != _lastAmbientRevision)
            {
                _lastAmbientRevision = ambientRevision;
                if (ambientStateHash != 0)
                {
                    float fade = ambientCrossFadeDuration > 0.005f ? ambientCrossFadeDuration : balance.DefaultCrossFadeDuration;
                    _animatorView.CrossFade(
                        ambientStateHash,
                        fade,
                        ambientForceRestart,
                        disableMicroOffset: ambientStartTimeOffset >= 0f,
                        explicitTimeOffsetSeconds: ambientStartTimeOffset);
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
                angularVelocityDegPerSec: angularVelocityDegPerSec,
                linearAcceleration: linearAcceleration);
        }

        public void ApplyPostAnimatorAndBillboards(
            float deltaTime,
            Quaternion cameraRotation,
            float normalizedDominance,
            bool isAlpha,
            float satietyNormalized = 1f,
            bool isDesperatelyHungry = false,
            float lookYawDeg = 0f,
            float lookPitchDeg = 0f,
            float lookWeight = 0f,
            float neckShare = 0.42f,
            float maxPitchLiftDeg = 38f,
            float spineBendStrength = 0f,
            float spineBendMaxYawDeg = 10f,
            float tailPlasticityStrength = 0f,
            float turnNormalized = 0f,
            float forwardSpeed = 0f,
            float tailMoodScalar = 0f,
            float plasticityLodFade = 1f)
        {
            _animatorView.ApplyPostAnimatorCorrections(
                deltaTime,
                lookYawDeg,
                lookPitchDeg,
                lookWeight,
                neckShare,
                maxPitchLiftDeg: maxPitchLiftDeg,
                spineBendStrength: spineBendStrength,
                spineBendMaxYawDeg: spineBendMaxYawDeg,
                tailPlasticityStrength: tailPlasticityStrength,
                turnNormalized: turnNormalized,
                forwardSpeed: forwardSpeed,
                tailMoodScalar: tailMoodScalar,
                plasticityLodFade: plasticityLodFade);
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
