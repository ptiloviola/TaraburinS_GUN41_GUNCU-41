using System;
using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units
{
    public sealed class WolfAnimatorView : MonoBehaviour
    {
        private const float DefaultMaxLungeDistance = 0.45f;
        private const float DefaultInitialCadenceSpread = 0.05f;
        private const float MaxTurnRateDegPerSec = 95f;
        private const float TurnDampTime = 0.12f;
        private const float WalkBlendY = 0.33f;
        private const float TrotBlendY = 0.66f;
        private const float WalkLiftFullSpeed = 0.85f;
        private const float WalkOrderSpeedMultiplier = 1.25f;
        private const float PawLeverArmMeters = 0.40f;
        private const float MaxTurnBankDegrees = 6.0f;
        private const float CleanReverseNaturalSpeed = 0.825f;

        [SerializeField] private Animator _animator;

        private Transform _rootTransform;
        private Transform _modelTransform;
        private Transform _trackedBodyBone;
        private Transform _spine1Bone;
        private Transform _spine2Bone;
        private Transform _neckBone;
        private Transform _headBone;
        private Transform _chinEndBone;
        private Transform _tail1Bone;
        private Transform _tail2Bone;
        private Vector3 _headSnoutLocalDir = Vector3.forward;
        private Vector3 _headRightLocalAxis = Vector3.right;
        private float _snoutPitchCalibrationDeg;
        private Vector3 _previousForward = Vector3.forward;
        private int _previousStateHash;
        private int _currentStateHash;
        private bool _hasCurrentState;
        private float _maxHorizontalOffset = DefaultMaxLungeDistance;
        private float _baseRandomSpeed = 1f;
        private float _cadenceTrait;
        private float _gaitPhaseOffset;
        private float _currentBankAngle;
        private float _currentPitchLean;
        private float _smoothedSpineYawDeg;
        private float _smoothedTailPitchDeg;
        private float _smoothedTailYawDeg;
        private float _smoothedTailLagYawDeg;
        private float _tailWagPhase;
        private bool _isInTemporaryReverseStep;
        private System.Random _rng;

        public bool HasSpine2Bone => _spine2Bone != null;
        public bool HasNeckBone => _neckBone != null;
        public bool HasHeadBone => _headBone != null;
        public Transform NeckBoneTransform => _neckBone;
        public Transform HeadBoneTransform => _headBone;
        public Transform ModelTransform => _modelTransform;

        /// <summary>
        /// Live world position of the wolf's front jaws (derived from Head + Chin_end + calibrated snout axis)
        /// so MouthCarry items lift, bob, and lower in exact sync with Pickup_Grab_Mouth / Walk_CarryMouth / Drop_Deposit_Mouth!
        /// </summary>
        public Vector3 MouthWorldPosition
        {
            get
            {
                if (_headBone != null)
                {
                    Vector3 snoutDir = GetCurrentSnoutWorldDirection();
                    Vector3 jawBase = _chinEndBone != null
                        ? Vector3.Lerp(_headBone.position, _chinEndBone.position, 0.72f)
                        : _headBone.position;
                    float scale = _rootTransform != null ? _rootTransform.lossyScale.y : 1f;
                    return jawBase + snoutDir * (0.28f * scale);
                }

                Transform fallback = _rootTransform != null ? _rootTransform : transform;
                return fallback.position + Vector3.up * 0.55f + fallback.forward * 1.35f;
            }
        }

        public Quaternion MouthWorldRotation
        {
            get
            {
                Vector3 snoutDir = GetCurrentSnoutWorldDirection();
                if (snoutDir.sqrMagnitude > 0.0001f)
                {
                    Vector3 upRef = _rootTransform != null ? _rootTransform.up : Vector3.up;
                    return Quaternion.LookRotation(snoutDir, upRef);
                }

                return _rootTransform != null ? _rootTransform.rotation : transform.rotation;
            }
        }

        public Vector3 GetCurrentSnoutWorldDirection()
        {
            if (_headBone != null)
            {
                Vector3 dir = _headBone.TransformDirection(_headSnoutLocalDir);
                if (dir.sqrMagnitude > 0.0001f)
                {
                    dir.Normalize();
                    if (Mathf.Abs(_snoutPitchCalibrationDeg) > 0.01f)
                    {
                        Vector3 headRight = _headBone.TransformDirection(_headRightLocalAxis);
                        if (headRight.sqrMagnitude > 0.0001f)
                        {
                            dir = (Quaternion.AngleAxis(_snoutPitchCalibrationDeg, headRight.normalized) * dir).normalized;
                        }
                    }

                    return dir;
                }
            }

            return _rootTransform != null ? _rootTransform.forward : transform.forward;
        }

        public void SetSnoutPitchCalibrationOffset(float offsetDeg)
        {
            _snoutPitchCalibrationDeg = Mathf.Clamp(offsetDeg, -60f, 60f);
        }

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
            _spine1Bone = FindDescendantByName(_modelTransform, GameConstants.BoneNames.Spine1);
            _spine2Bone = FindDescendantByName(_modelTransform, GameConstants.BoneNames.Spine2);
            _neckBone = FindDescendantByName(_modelTransform, GameConstants.BoneNames.Neck1);
            _headBone = FindDescendantByName(_modelTransform, GameConstants.BoneNames.Head);
            _chinEndBone = _headBone != null
                ? (FindDescendantByName(_headBone, GameConstants.BoneNames.ChinEnd)
                   ?? FindDescendantByName(_headBone, GameConstants.BoneNames.Chin))
                : null;
            _tail1Bone = FindDescendantByName(_modelTransform, GameConstants.BoneNames.Tail1);
            _tail2Bone = FindDescendantByName(_modelTransform, GameConstants.BoneNames.Tail2);
            CalibrateHeadSnoutAxis();

            _previousForward = GetFlatForward();
        }

        private void CalibrateHeadSnoutAxis()
        {
            if (_headBone == null)
            {
                _headSnoutLocalDir = Vector3.forward;
                _headRightLocalAxis = Vector3.right;
                return;
            }

            // Cache the skull's rigid horizontal right axis from bind pose so live pitch calibration stays pure.
            Vector3 rightAxis = _rootTransform != null ? _rootTransform.right : Vector3.right;
            Vector3 localRight = _headBone.InverseTransformDirection(rightAxis);
            _headRightLocalAxis = localRight.sqrMagnitude > 0.0001f ? localRight.normalized : Vector3.right;

            // Calibrate exact skull-to-nose sight axis ONCE from bind pose (rigidly attached to Head, unaffected by jaw opening).
            // Measured directly on Wolf.fbx (Notice level-head reference): +62 deg around +rightAxis aligns the sight ray
            // dead-center along the eyes and black nose tip (0.0 deg residual error).
            Transform chinTip = FindDescendantByName(_headBone, GameConstants.BoneNames.ChinEnd)
                                ?? FindDescendantByName(_headBone, GameConstants.BoneNames.Chin);
            Vector3 worldSnoutDir;
            if (chinTip != null)
            {
                Vector3 toChin = chinTip.position - _headBone.position;
                if (toChin.sqrMagnitude > 0.0001f)
                {
                    worldSnoutDir = (Quaternion.AngleAxis(62f, rightAxis) * toChin.normalized).normalized;
                }
                else
                {
                    Vector3 fwd = _rootTransform != null ? _rootTransform.forward : Vector3.forward;
                    worldSnoutDir = (Quaternion.AngleAxis(62f, rightAxis) * fwd).normalized;
                }
            }
            else
            {
                Vector3 fwd = _rootTransform != null ? _rootTransform.forward : Vector3.forward;
                worldSnoutDir = (Quaternion.AngleAxis(62f, rightAxis) * fwd).normalized;
            }

            Vector3 localDir = _headBone.InverseTransformDirection(worldSnoutDir);
            _headSnoutLocalDir = localDir.sqrMagnitude > 0.0001f ? localDir.normalized : Vector3.forward;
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

        // Centralized post-animator pass invoked by LateTick() (zero per-wolf LateUpdate overhead).
        // Applies: 1) horizontal root clamp, 2) whitelist-safe 1.5d Spine_1 Yaw & Tail_1/2 plasticity,
        // and 3) 2-bone World-Space True Aim-IK (Neck_1 + Head only, never Spine_2).
        public void ApplyPostAnimatorCorrections(
            float deltaTime,
            float lookYawDeg = 0f,
            float lookPitchDeg = 0f,
            float lookWeight = 0f,
            float neckShare = 0.42f,
            float headRollFactor = 0.10f,
            float spinePitchShare = 0.20f,
            float maxPitchLiftDeg = 38f,
            float spineBendStrength = 0f,
            float spineBendMaxYawDeg = 10f,
            float tailPlasticityStrength = 0f,
            float turnNormalized = 0f,
            float forwardSpeed = 0f,
            float tailMoodScalar = 0f,
            float plasticityLodFade = 1f)
        {
            if (_modelTransform == null)
            {
                return;
            }

            _modelTransform.localPosition = Vector3.zero;

            if (_trackedBodyBone != null)
            {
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

            float dt = Mathf.Min(Mathf.Max(0f, deltaTime), 0.05f);
            float lod = Mathf.Clamp01(plasticityLodFade);
            Vector3 up = Vector3.up;
            Vector3 rootForward = GetFlatForward();
            Vector3 rootRight = Vector3.Cross(up, rootForward).normalized;

            // Phase 1.5d — Whitelist-Safe Spine_1 Horizontal Yaw ONLY (straight/curving Trot & Run Locomotion, NEVER pitch/roll!)
            // Applied BEFORE True Aim-IK so Head/Neck automatically stay locked dead-on to targets.
            if (_spine1Bone != null)
            {
                bool allowSpineYaw = lod > 0.01f
                    && spineBendStrength > 0.001f
                    && _hasCurrentState
                    && _currentStateHash == GameConstants.AnimatorStates.Locomotion
                    && forwardSpeed >= 1.20f;
                float targetSpineYaw = 0f;
                if (allowSpineYaw)
                {
                    float speedFactor = Mathf.InverseLerp(1.20f, 4.60f, forwardSpeed);
                    float maxYaw = Mathf.Clamp(spineBendMaxYawDeg, 0f, 18f);
                    targetSpineYaw = Mathf.Clamp(turnNormalized * maxYaw * Mathf.Clamp01(spineBendStrength) * speedFactor * lod, -18f, 18f);
                }

                float spineExpT = dt > 0.0001f ? (1f - Mathf.Exp(-8.5f * dt)) : 1f;
                _smoothedSpineYawDeg = Mathf.Lerp(_smoothedSpineYawDeg, targetSpineYaw, spineExpT);
                if (Mathf.Abs(_smoothedSpineYawDeg) > 0.05f)
                {
                    _spine1Bone.rotation = Quaternion.AngleAxis(_smoothedSpineYawDeg, up) * _spine1Bone.rotation;
                }
            }

            // Phase 1.5d — Whitelist-Safe Live Tail_1 + Tail_2 (strictly skipped on Cower/PlayBow/Shake/Sleep/Drag/Combat/Death!)
            if (_tail1Bone != null)
            {
                bool allowTail = lod > 0.01f
                    && tailPlasticityStrength > 0.001f
                    && _hasCurrentState
                    && IsTailPlasticitySafeState(_currentStateHash);

                float targetTailPitch = 0f;
                float targetTailYaw = 0f;
                if (allowTail)
                {
                    float tStr = Mathf.Clamp01(tailPlasticityStrength) * lod;
                    float mood = Mathf.Clamp(tailMoodScalar, -1f, 1f);
                    // Positive angle around rootRight lifts backward-pointing tail UP (+14 deg proud Alpha);
                    // negative drops/tucks tail DOWN (-18 deg stressed/low-rank/wounded).
                    targetTailPitch = (mood >= 0f ? mood * 14.0f : mood * 18.0f) * tStr;

                    // Centrifugal turn counterbalance (swings outward opposite to turn) + calm organic sway
                    float counterYaw = -Mathf.Clamp(turnNormalized, -1f, 1f) * 16.0f * Mathf.Clamp01(forwardSpeed / 3.5f);
                    float wagFreq = forwardSpeed > 0.5f ? 3.4f : 2.1f;
                    _tailWagPhase += dt * wagFreq * (1f + _cadenceTrait * 0.25f);
                    float calmFactor = Mathf.Clamp01((mood + 0.45f) / 1.15f);
                    float wagAmp = (forwardSpeed > 0.5f ? 3.5f : 7.5f) * calmFactor;
                    float wagYaw = Mathf.Sin(_tailWagPhase) * wagAmp;

                    targetTailYaw = Mathf.Clamp((counterYaw + wagYaw) * tStr, -26f, 26f);
                }

                float tailFastT = dt > 0.0001f ? (1f - Mathf.Exp(-9.5f * dt)) : 1f;
                float tailLagT = dt > 0.0001f ? (1f - Mathf.Exp(-5.2f * dt)) : 1f;
                _smoothedTailPitchDeg = Mathf.Lerp(_smoothedTailPitchDeg, targetTailPitch, tailFastT);
                _smoothedTailYawDeg = Mathf.Lerp(_smoothedTailYawDeg, targetTailYaw, tailFastT);
                _smoothedTailLagYawDeg = Mathf.Lerp(_smoothedTailLagYawDeg, _smoothedTailYawDeg, tailLagT);

                if (Mathf.Abs(_smoothedTailPitchDeg) > 0.05f || Mathf.Abs(_smoothedTailYawDeg) > 0.05f)
                {
                    Quaternion tail1Delta = Quaternion.AngleAxis(_smoothedTailYawDeg * 0.55f, up)
                                            * Quaternion.AngleAxis(_smoothedTailPitchDeg * 0.60f, rootRight);
                    _tail1Bone.rotation = tail1Delta * _tail1Bone.rotation;

                    if (_tail2Bone != null)
                    {
                        Quaternion tail2Delta = Quaternion.AngleAxis(_smoothedTailLagYawDeg * 0.65f, up)
                                                * Quaternion.AngleAxis(_smoothedTailPitchDeg * 0.40f, rootRight);
                        _tail2Bone.rotation = tail2Delta * _tail2Bone.rotation;
                    }
                }
            }

            // 2-Bone World-Space True Aim-IK (Neck_1 + Head ONLY):
            // - Measures actual snout orientation AFTER Animator evaluation (accounts for bowed head in A Wait / Move_Walk
            //   and curve head offset in Walk_Curve_L/R!)
            // - Computes exact deltaYaw / deltaPitch so snout aims straight along the look ray on EVERY clip
            // - Left-multiplies in world space -> preserves breathing, gallop bob & ear bounce, immune to Blender bone roll!
            float w = Mathf.Clamp01(lookWeight);
            if (w > 0.001f && _headBone != null)
            {

                Vector3 currentSnoutDir = GetCurrentSnoutWorldDirection();
                Vector3 currentFlat = new Vector3(currentSnoutDir.x, 0f, currentSnoutDir.z);
                float currentYaw = currentFlat.sqrMagnitude > 0.0004f
                    ? Vector3.SignedAngle(rootForward, currentFlat.normalized, up)
                    : 0f;
                // Positive pitch = snout DOWN, negative pitch = snout UP (matches Unity left-handed +X axis)
                float currentPitch = -Mathf.Asin(Mathf.Clamp(currentSnoutDir.y, -0.99f, 0.99f)) * Mathf.Rad2Deg;

                float rawDeltaYaw = Mathf.DeltaAngle(currentYaw, lookYawDeg);
                float rawDeltaPitch = lookPitchDeg - currentPitch;

                // Anatomical correction clamps (prevents unnatural over-bend if animation is deeply bowed)
                float liftClamp = Mathf.Clamp(maxPitchLiftDeg, 0f, 55f);
                float deltaYaw = Mathf.Clamp(rawDeltaYaw, -75f, 75f) * w;
                float deltaPitch = Mathf.Clamp(rawDeltaPitch, -liftClamp, 32f) * w;

                if (Mathf.Abs(deltaYaw) > 0.10f || Mathf.Abs(deltaPitch) > 0.10f)
                {
                    // Rotate ONLY Neck_1 + Head (never Spine_2, which parents the front shoulders/legs -> 0% paw sinking!).
                    float nFrac = (_neckBone != null) ? Mathf.Clamp(neckShare, 0f, 0.72f) : 0f;
                    float hFrac = 1f - nFrac;
                    float accumYaw = currentYaw;

                    // 1. Neck (Neck_1)
                    if (_neckBone != null && nFrac > 0.005f)
                    {
                        float neckYaw = deltaYaw * nFrac;
                        float neckPitch = deltaPitch * nFrac;
                        Vector3 neckRight = Quaternion.AngleAxis(accumYaw, up) * rootRight;
                        Quaternion qNeck = Quaternion.AngleAxis(neckYaw, up)
                                           * Quaternion.AngleAxis(neckPitch, neckRight);
                        _neckBone.rotation = qNeck * _neckBone.rotation;
                        accumYaw += neckYaw;
                    }

                    // 2. Skull (Head) + subtle canine head tilt
                    float headYaw = deltaYaw * hFrac;
                    float headPitch = deltaPitch * hFrac;
                    float rollRatio = Mathf.Clamp(headRollFactor, 0f, 0.35f);
                    float headRoll = Mathf.Clamp(-deltaYaw * rollRatio, -10f, 10f);
                    Quaternion neckTurn = Quaternion.AngleAxis(accumYaw, up);
                    Vector3 headRight = neckTurn * rootRight;
                    Vector3 headForward = neckTurn * rootForward;
                    Quaternion qHead = Quaternion.AngleAxis(headYaw, up)
                                       * Quaternion.AngleAxis(headPitch, headRight)
                                       * Quaternion.AngleAxis(headRoll, headForward);
                    _headBone.rotation = qHead * _headBone.rotation;
                }
            }
        }

        public void SetDirectBodyLean(float pitchDeg, float bankDeg)
        {
            _currentPitchLean = Mathf.Clamp(pitchDeg, -15f, 15f);
            _currentBankAngle = Mathf.Clamp(bankDeg, -18f, 18f);
            if (_modelTransform != null)
            {
                _modelTransform.localRotation = Quaternion.Euler(_currentPitchLean, 0f, _currentBankAngle);
            }
        }

        public void SetPaused(bool paused)
        {
            if (_animator != null)
            {
                _animator.speed = paused ? 0f : Mathf.Max(0.1f, _baseRandomSpeed);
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
            if (_rng != null)
            {
                _cadenceTrait = (float)(_rng.NextDouble() * 2.0 - 1.0);
                _gaitPhaseOffset = (float)_rng.NextDouble();
            }

            ApplyRandomSpeed();
        }

        public void SetIndividualGaitTraits(float cadenceTrait, float gaitPhaseOffset)
        {
            _cadenceTrait = Mathf.Clamp(cadenceTrait, -1f, 1f);
            _gaitPhaseOffset = Mathf.Repeat(gaitPhaseOffset, 1f);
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
            float angularVelocityDegPerSec = 0f,
            int overrideStateHash = 0,
            float overridePlaybackSpeed = 1f,
            float linearAcceleration = 0f,
            bool isBrakingManeuver = false)
        {
            if (_animator == null || deltaTime <= 0.0001f)
            {
                return;
            }

            bool isMotionOverride = overrideStateHash != 0 && _hasCurrentState && _currentStateHash == overrideStateHash;
            if (isMotionOverride)
            {
                _isInTemporaryReverseStep = false;
                _previousForward = GetFlatForward();

                float clampedOverrideSpeed = Mathf.Clamp(overridePlaybackSpeed, 0.45f, 2.00f);
                if (IsPhaseExactState(overrideStateHash))
                {
                    // Exact phase-locked maneuvers (Run_Stop_Skid, Pivot_180) must track ECS curves 1:1
                    _animator.speed = clampedOverrideSpeed;
                }
                else
                {
                    float cadenceExpT = 1f - Mathf.Exp(-10.0f * deltaTime);
                    _animator.speed = Mathf.Lerp(_animator.speed, clampedOverrideSpeed, cadenceExpT);
                }

                if (_modelTransform != null)
                {
                    float maxPitch = Mathf.Clamp(balance.BodyPitchLeanMaxDegrees, 0f, 10f);
                    float targetOverridePitch = isBrakingManeuver ? -maxPitch * 0.65f : 0f;
                    float leanExpT = 1f - Mathf.Exp(-8.0f * deltaTime);
                    _currentBankAngle = Mathf.Lerp(_currentBankAngle, 0f, leanExpT);
                    _currentPitchLean = Mathf.Lerp(_currentPitchLean, targetOverridePitch, leanExpT);
                    _modelTransform.localRotation = Quaternion.Euler(_currentPitchLean, 0f, _currentBankAngle);
                }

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
            // Live per-wolf stride cadence spread driven by SO/F1 IndividualCadenceSpread (e.g. +/- 5%)
            float cadenceSpread = Mathf.Clamp(balance.IndividualCadenceSpread, 0f, 0.25f);
            float individualCadence = Mathf.Clamp(1f + _cadenceTrait * cadenceSpread, 0.75f, 1.25f);

            if (isLocomotion)
            {
                float walkScale = balance.WalkAnimSpeedScale > 0.1f ? balance.WalkAnimSpeedScale : 1.0f;
                float runScale = balance.RunAnimSpeedScale > 0.1f ? balance.RunAnimSpeedScale : 1.0f;
                float pivotScale = balance.PivotAnimSpeedScale > 0.1f ? balance.PivotAnimSpeedScale : 1.55f;
                float uturnAnimScale = balance.UturnAnimSpeedScale > 0.1f ? balance.UturnAnimSpeedScale : 0.95f;

                float targetAnimSpeed;
                if (isPivotingInPlace)
                {
                    targetAnimSpeed = Mathf.Clamp(individualCadence * pivotScale, 0.70f, 2.40f);
                }
                else if (isReverseStepping)
                {
                    // Calibrated to T1_Walk_Reverse_Clean natural ground speed (0.825 m/s)
                    float pushRatio = Mathf.Clamp(backwardPushSpeed / CleanReverseNaturalSpeed, 0.55f, 1.85f);
                    targetAnimSpeed = Mathf.Clamp(individualCadence * pushRatio, 0.55f, 1.90f);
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
                    targetAnimSpeed = Mathf.Clamp(individualCadence * gaitCalibration * groundMatch * uturnScaleFactor, 0.45f, 2.00f);
                }

                float cadenceLerp = (isPivotingInPlace || isReverseStepping) ? 10.0f : 8.5f;
                float cadenceExpT = 1f - Mathf.Exp(-cadenceLerp * deltaTime);
                _animator.speed = Mathf.Lerp(_animator.speed, targetAnimSpeed, cadenceExpT);
            }
            else
            {
                _animator.speed = Mathf.Lerp(_animator.speed, individualCadence, 1f - Mathf.Exp(-6.5f * deltaTime));
            }

            // Subtle inward body bank lean on curves + longitudinal pitch lean on launch/braking
            if (_modelTransform != null)
            {
                float maxBank = Mathf.Clamp(balance.TurnBankMaxDegrees, 0f, 15f);
                float targetBank = (isLocomotion && !isPivotingInPlace && !isReverseStepping)
                    ? -turnNorm * Mathf.Clamp01(speedNorm * 1.1f) * maxBank
                    : 0f;

                float maxPitch = Mathf.Clamp(balance.BodyPitchLeanMaxDegrees, 0f, 10f);
                float targetPitch = 0f;
                if (isLocomotion && !isPivotingInPlace && !isReverseStepping && maxPitch > 0.05f)
                {
                    if (linearAcceleration > 1.5f)
                    {
                        float accelT = Mathf.Clamp01((linearAcceleration - 1.5f) / 7.0f);
                        targetPitch = maxPitch * 0.72f * accelT;
                    }
                    else if (linearAcceleration < -2.0f)
                    {
                        float decelT = Mathf.Clamp01((-linearAcceleration - 2.0f) / 8.0f);
                        targetPitch = -maxPitch * decelT;
                    }
                }

                float bankExpT = 1f - Mathf.Exp(-6.0f * deltaTime);
                float pitchExpT = 1f - Mathf.Exp(-7.5f * deltaTime);
                _currentBankAngle = Mathf.Lerp(_currentBankAngle, targetBank, bankExpT);
                _currentPitchLean = Mathf.Lerp(_currentPitchLean, targetPitch, pitchExpT);
                _modelTransform.localRotation = Quaternion.Euler(_currentPitchLean, 0f, _currentBankAngle);
            }
        }

        public bool HasState(int stateHash)
        {
            return _animator != null && _animator.HasState(0, stateHash);
        }

        /// <summary>
        /// Phase-aligned transition into LocomotionBlendTree at Move_Walk (Speed=0.33, Turn=0)
        /// at a specific fixed clip time in seconds (e.g. 0.16s = Move_Walk frame 5/25 after Run_BrakeToWalk).
        /// </summary>
        public void CrossFadeToLocomotionWalkPhase(float fixedWalkTimeSeconds, float fadeDuration = 0.08f)
        {
            if (_animator == null || !_animator.enabled)
            {
                return;
            }

            int locomotionHash = GameConstants.AnimatorStates.Locomotion;
            if (!_animator.HasState(0, locomotionHash))
            {
                return;
            }

            _previousStateHash = _currentStateHash;
            _currentStateHash = locomotionHash;
            _hasCurrentState = true;
            _isInTemporaryReverseStep = false;

            // Pre-seed BlendTree directly onto pure Move_Walk so frame 5 phase matches immediately
            _animator.SetFloat(GameConstants.AnimatorStates.SpeedParam, WalkBlendY);
            _animator.SetFloat(GameConstants.AnimatorStates.TurnParam, 0f);
            _animator.CrossFadeInFixedTime(locomotionHash, Mathf.Clamp(fadeDuration, 0.04f, 0.14f), 0, fixedWalkTimeSeconds);
        }

        public void CrossFade(
            int stateHash,
            float fadeDuration,
            bool forceRestart = false,
            bool disableMicroOffset = false,
            float gaitPhaseDesync = 1f,
            float explicitTimeOffsetSeconds = -1f)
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
            else if (IsPhaseExactState(stateHash))
            {
                float maxFade = stateHash == GameConstants.AnimatorStates.T3StretchAfterSleep ? 0.22f : 0.14f;
                effectiveFade = Mathf.Clamp(fadeDuration, 0.05f, maxFade);
            }
            else if (IsPhaseExactState(_previousStateHash))
            {
                // Keep clean, honest exit crossfades without excessive masking
                effectiveFade = Mathf.Clamp(fadeDuration, 0.07f, 0.18f);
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

            if (explicitTimeOffsetSeconds >= 0f)
            {
                _animator.CrossFadeInFixedTime(stateHash, effectiveFade, 0, explicitTimeOffsetSeconds);
            }
            else if (disableMicroOffset || IsPhaseExactState(stateHash))
            {
                _animator.CrossFadeInFixedTime(stateHash, effectiveFade, 0, 0f);
            }
            else if (stateHash == GameConstants.AnimatorStates.Locomotion)
            {
                // Exact normalized [0..1) stride-cycle phase offset across Move_Walk / Move_Trot / Move_Run,
                // while preserving exact transition duration in seconds (0 = synchronized, 1 = full cycle spread).
                float desync = Mathf.Clamp01(gaitPhaseDesync);
                if (desync > 0.001f)
                {
                    float phaseNorm = Mathf.Repeat(_gaitPhaseOffset, 1f) * desync;
                    float currentStateLen = Mathf.Max(0.25f, _animator.GetCurrentAnimatorStateInfo(0).length);
                    float normalizedFade = Mathf.Clamp(effectiveFade / currentStateLen, 0.03f, 0.35f);
                    _animator.CrossFade(stateHash, normalizedFade, 0, phaseNorm);
                }
                else
                {
                    _animator.CrossFadeInFixedTime(stateHash, effectiveFade, 0, 0f);
                }
            }
            else if (_rng != null && IsLoopingState(stateHash))
            {
                float randomTimeOffsetSeconds = (float)_rng.NextDouble() * 2.20f;
                _animator.CrossFadeInFixedTime(stateHash, effectiveFade, 0, randomTimeOffsetSeconds);
            }
            else if (_rng != null
                     && stateHash != GameConstants.AnimatorStates.Dead
                     && stateHash != GameConstants.AnimatorStates.T2DeathShotKnockback
                     && stateHash != GameConstants.AnimatorStates.T2DeathSideB)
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
            _currentPitchLean = 0f;
            _smoothedSpineYawDeg = 0f;
            _smoothedTailPitchDeg = 0f;
            _smoothedTailYawDeg = 0f;
            _smoothedTailLagYawDeg = 0f;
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
            if (_animator == null)
            {
                return;
            }

            _baseRandomSpeed = Mathf.Clamp(1f + _cadenceTrait * DefaultInitialCadenceSpread, 0.85f, 1.15f);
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
                   || stateHash == GameConstants.AnimatorStates.EatLoop
                   || stateHash == GameConstants.AnimatorStates.T1SideStepL
                   || stateHash == GameConstants.AnimatorStates.T1SideStepR
                   || stateHash == GameConstants.AnimatorStates.T1WalkReverseClean
                   || stateHash == GameConstants.AnimatorStates.T3SniffWalk
                   || stateHash == GameConstants.AnimatorStates.T2DragHeavyLoop
                   || stateHash == GameConstants.AnimatorStates.T2WalkCarryMouth
                   || stateHash == GameConstants.AnimatorStates.T4DigSnow;
        }

        private static bool IsPhaseExactState(int stateHash)
        {
            return stateHash == GameConstants.AnimatorStates.T1RunStopSkid
                   || stateHash == GameConstants.AnimatorStates.T1RunBrakeToWalk
                   || stateHash == GameConstants.AnimatorStates.T1Pivot90R
                   || stateHash == GameConstants.AnimatorStates.T1Pivot90L
                   || stateHash == GameConstants.AnimatorStates.T1Pivot180R
                   || stateHash == GameConstants.AnimatorStates.T1Pivot180L
                   || stateHash == GameConstants.AnimatorStates.T1SideHopL
                   || stateHash == GameConstants.AnimatorStates.T1SideHopR
                   || stateHash == GameConstants.AnimatorStates.T2PounceLunge
                   || stateHash == GameConstants.AnimatorStates.T2BiteShakeNarrow
                   || stateHash == GameConstants.AnimatorStates.T2BiteShakeWide
                   || stateHash == GameConstants.AnimatorStates.T2RearUpAttack
                   || stateHash == GameConstants.AnimatorStates.T3StaggerBulletHit
                   || stateHash == GameConstants.AnimatorStates.T2DeathShotKnockback
                   || stateHash == GameConstants.AnimatorStates.T2DeathSideB
                   || stateHash == GameConstants.AnimatorStates.T2PickupGrabMouth
                   || stateHash == GameConstants.AnimatorStates.T2DropDepositMouth
                   || stateHash == GameConstants.AnimatorStates.T2DragHeavyStart
                   || stateHash == GameConstants.AnimatorStates.T2DragHeavyEnd
                   || stateHash == GameConstants.AnimatorStates.T4LieDownCurlStart
                   || stateHash == GameConstants.AnimatorStates.T3StretchAfterSleep
                   || stateHash == GameConstants.AnimatorStates.T3ShakeOffSnow
                   || stateHash == GameConstants.AnimatorStates.T3AlphaIntimidate
                   || stateHash == GameConstants.AnimatorStates.T3SubmissiveCower
                   || stateHash == GameConstants.AnimatorStates.T3SubmissiveCowerTremble
                   || stateHash == GameConstants.AnimatorStates.T4PlayBow
                   || stateHash == GameConstants.AnimatorStates.T4HowlChorusB;
        }

        private static bool IsTailPlasticitySafeState(int stateHash)
        {
            // Strict whitelist (1.5d): ONLY basic locomotion, calm standing, alert Notice, sniff & mouth-carry.
            // Every authored social/sleep/drag/combat/death clip (Cower, PlayBow, ShakeOff, Sleep, DragHeavy, Duel, Death)
            // is excluded so authored tail poses are NEVER altered!
            return stateHash == GameConstants.AnimatorStates.Locomotion
                   || stateHash == GameConstants.AnimatorStates.Wait
                   || stateHash == GameConstants.AnimatorStates.WaitRandomA
                   || stateHash == GameConstants.AnimatorStates.WaitRandomB
                   || stateHash == GameConstants.AnimatorStates.WaitRandomC
                   || stateHash == GameConstants.AnimatorStates.Notice
                   || stateHash == GameConstants.AnimatorStates.NoticeHearing
                   || stateHash == GameConstants.AnimatorStates.NoticeLook
                   || stateHash == GameConstants.AnimatorStates.T3SniffWalk
                   || stateHash == GameConstants.AnimatorStates.T2WalkCarryMouth;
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
                   || stateHash == GameConstants.AnimatorStates.WaitRandomEEnd
                   || stateHash == GameConstants.AnimatorStates.T4LieDownCurlStart;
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
