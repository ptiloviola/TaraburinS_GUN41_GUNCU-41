using System;
using UnityEngine;
using UnityEngine.InputSystem;
using WolfPack.Infrastructure;

namespace WolfPack.Units
{
    /// <summary>
    /// Isolated Animation &amp; Procedural Head Look-At Sandbox Studio (WolfAnimationLabScene).
    /// Drives the exact same WolfAnimatorView used in WolfPackEcsScene so neck/head bone rotation,
    /// body pitch/bank lean, and clip playback can be inspected close-up without crowd/camera noise.
    /// </summary>
    public sealed class WolfAnimationLabController : MonoBehaviour
    {
        private enum LabPostureTier
        {
            Suppressed = 0,
            LowHead = 1,
            AlertLevel = 2
        }

        private enum LookMode
        {
            Off = 0,
            OrbitTarget = 1,
            ManualFloorTarget = 2,
            AutoScan = 3,
            ManualSliders = 4,
            TrackStimulus = 5
        }

        private enum BaseAnimPreset
        {
            Wait = 0,
            Walk = 1,
            Trot = 2,
            Run = 3,
            WalkCurveL = 4,
            WalkCurveR = 5,
            Reverse = 6,
            SideStepL = 7,
            SideStepR = 8,
            SniffWalk = 9,
            BrakeToWalk = 10,
            StopSkid = 11,
            Pivot90L = 12,
            Pivot90R = 13,
            Pivot180L = 14,
            Pivot180R = 15,
            SideHopL = 16,
            SideHopR = 17,
            BiteShake = 18,
            RearUpAttack = 19,
            PounceLunge = 20,
            StaggerHit = 21,
            AlphaIntimidate = 22,
            ShakeOffSnow = 23,
            PlayBow = 24,
            Notice = 25,
            NoticeLook = 26,
            NoticeHearing = 27
        }

        [Header("Scene References (auto-wired by Setup Animation Lab Scene)")]
        [SerializeField] private WolfAnimatorView _animatorView;
        [SerializeField] private WolfUnitConfig _wolfConfig;
        [SerializeField] private Camera _orbitCamera;
        [SerializeField] private Transform _targetSphere;
        [SerializeField] private Transform _movingBlock;
        [SerializeField] private Transform _testSheep;
        [SerializeField] private LineRenderer _lookRayLine;

        private LineRenderer _snoutRayLine;
        private WolfBalanceData _balance;
        private Transform _wolfRoot;

        // Orbit camera state
        private float _camYaw = 148f;
        private float _camPitch = 16f;
        private float _camDistance = 3.8f;
        private bool _isDraggingOrbit;
        private Vector2 _lastMousePos;

        // Animation state
        private BaseAnimPreset _activePreset = BaseAnimPreset.Wait;
        private bool _freezeAnimator;
        private int _activeOverrideHash;
        private float _overridePlaybackSpeed = 1f;
        private float _simulatedSpeed;
        private float _simulatedTurnNorm;
        private float _simulatedReverse;

        // Procedural Look-At state
        private LookMode _lookMode = LookMode.OrbitTarget;
        private float _maxYawDeg = 50f;
        private float _maxPitchUpDeg = 20f;
        private float _maxPitchDownDeg = 30f;
        private float _lowPoseMaxLiftDeg = 16f;
        private float _neckShare = 0.42f;
        private float _maxPitchLiftDeg = 38f;
        private float _headRollFactor = 0.08f;
        private float _snoutCalibrationOffsetDeg;
        private float _responsiveness = 8.0f;
        private float _sphereHeight = 0.85f;
        private float _sphereOrbitRadius = 2.6f;
        private float _sphereOrbitSpeed = 0.85f;
        private float _manualYawDeg;
        private float _manualPitchDeg;
        private Vector3 _manualFloorTarget = new Vector3(1.8f, 0.85f, 2.2f);
        private bool _enforcePostureTier = true;
        private bool _autoAlertOnBlock = true;
        private bool _isAutoAlertActive;
        private BaseAnimPreset _preAlertPreset = BaseAnimPreset.Wait;
        private float _autoAlertHoldTimer;

        private float _currentYawDeg;
        private float _currentPitchDeg;
        private float _currentWeight;
        private float _currentEffectiveLiftDeg = 38f;
        private float _targetYawDeg;
        private float _targetPitchDeg;
        private float _targetWeight;
        private LabPostureTier _activePostureTier = LabPostureTier.LowHead;
        private string _activeTargetLabel = "Сфера (орбита)";

        // Body Pitch / Bank Lean & Phase 1.5d Plasticity + Clean Clip Toggle
        private float _manualPitchLeanDeg;
        private float _manualBankLeanDeg;
        private bool _useAutoLean;
        private bool _cleanClipMode;
        private float _spineBendStrength = 0.75f;
        private float _spineBendMaxYawDeg = 10.0f;
        private float _tailPlasticityStrength = 0.85f;
        private float _labTailMoodScalar = 0.25f;

        // Stimuli
        private bool _enableMovingBlock;
        private bool _enableTestSheep;
        private bool _showLookRay = true;
        private float _blockTime;
        private float _sheepTime;
        private float _orbitPhase;

        // UI scroll positions
        private Vector2 _leftScroll;
        private Vector2 _rightScroll;
        private GUIStyle _boxStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _statusOkStyle;
        private GUIStyle _statusErrStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _activeBtnStyle;

        private void Start()
        {
            if (_wolfConfig != null)
            {
                _balance = _wolfConfig.Balance;
                _maxYawDeg = Mathf.Clamp(_balance.HeadLookMaxYawDeg > 1f ? _balance.HeadLookMaxYawDeg : 50f, 5f, 70f);
                _maxPitchUpDeg = Mathf.Clamp(_balance.HeadLookMaxPitchUpDeg > 0.1f ? _balance.HeadLookMaxPitchUpDeg : 20f, 0f, 35f);
                _maxPitchDownDeg = Mathf.Clamp(_balance.HeadLookMaxPitchDownDeg > 0.1f ? _balance.HeadLookMaxPitchDownDeg : 30f, 0f, 45f);
                _lowPoseMaxLiftDeg = Mathf.Clamp(_balance.HeadLookLowPoseMaxLiftDeg > 0.1f ? _balance.HeadLookLowPoseMaxLiftDeg : 16f, 0f, 35f);
                _neckShare = Mathf.Clamp(_balance.HeadLookNeckShare, 0f, 0.72f);
                _responsiveness = Mathf.Clamp(_balance.HeadLookResponsiveness > 0.5f ? _balance.HeadLookResponsiveness : 8.0f, 2f, 16f);
            }
            else
            {
                _balance.PatrolWalkSpeed = 3.8f;
                _balance.SprintRunSpeed = 9.8f;
                _balance.WalkAnimSpeedScale = 1.2f;
                _balance.RunAnimSpeedScale = 1.2f;
                _balance.LocomotionTurnDampTime = 0.14f;
                _balance.TurnBankMaxDegrees = 6f;
                _balance.BodyPitchLeanMaxDegrees = 4.5f;
                _balance.DefaultCrossFadeDuration = 0.14f;
            }

            if (_animatorView != null)
            {
                _wolfRoot = _animatorView.transform.parent != null ? _animatorView.transform.parent : _animatorView.transform;
                _animatorView.InitializeRandomization(new System.Random(42));
                _animatorView.ResetAnimator();
                HideWorldUiClutter(_wolfRoot);
            }

            if (_movingBlock != null) _movingBlock.gameObject.SetActive(_enableMovingBlock);
            if (_testSheep != null) _testSheep.gameObject.SetActive(_enableTestSheep);

            CreateSnoutRayLine();
            ApplyAnimationPreset(BaseAnimPreset.Wait, forceRestart: true);
            UpdateCameraTransform();
        }

        private void CreateSnoutRayLine()
        {
            GameObject go = new GameObject("SnoutActualAimRay");
            _snoutRayLine = go.AddComponent<LineRenderer>();
            _snoutRayLine.useWorldSpace = true;
            _snoutRayLine.positionCount = 2;
            _snoutRayLine.startWidth = 0.025f;
            _snoutRayLine.endWidth = 0.012f;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            Material mat = new Material(shader);
            Color cyan = new Color(0.10f, 0.95f, 1.0f, 1f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", cyan);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", cyan);
            _snoutRayLine.sharedMaterial = mat;
            _snoutRayLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _snoutRayLine.receiveShadows = false;
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            HandleCameraAndPointerInput(dt);
            UpdateStimuli(dt);
            UpdateBaseAnimation(dt);
            UpdateLookAtTarget(dt);
        }

        private void LateUpdate()
        {
            if (_animatorView == null)
            {
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (!_useAutoLean)
            {
                _animatorView.SetDirectBodyLean(_manualPitchLeanDeg, _manualBankLeanDeg);
            }

            _animatorView.SetSnoutPitchCalibrationOffset(_snoutCalibrationOffsetDeg);
            if (_cleanClipMode)
            {
                _animatorView.SetDirectBodyLean(0f, 0f);
                _animatorView.ApplyPostAnimatorCorrections(
                    dt,
                    lookYawDeg: 0f,
                    lookPitchDeg: 0f,
                    lookWeight: 0f,
                    spineBendStrength: 0f,
                    tailPlasticityStrength: 0f);
            }
            else
            {
                _animatorView.ApplyPostAnimatorCorrections(
                    dt,
                    _currentYawDeg,
                    _currentPitchDeg,
                    _currentWeight,
                    _neckShare,
                    _headRollFactor,
                    spinePitchShare: 0f,
                    maxPitchLiftDeg: _currentEffectiveLiftDeg,
                    spineBendStrength: _spineBendStrength,
                    spineBendMaxYawDeg: _spineBendMaxYawDeg,
                    tailPlasticityStrength: _tailPlasticityStrength,
                    turnNormalized: _simulatedTurnNorm,
                    forwardSpeed: _simulatedSpeed,
                    tailMoodScalar: _labTailMoodScalar,
                    plasticityLodFade: 1f);
            }

            UpdateLookRayVisual();
        }

        private void HandleCameraAndPointerInput(float dt)
        {
            Mouse mouse = Mouse.current;
            Keyboard kb = Keyboard.current;

            if (kb != null)
            {
                if (kb.rKey.wasPressedThisFrame)
                {
                    _camYaw = 148f;
                    _camPitch = 16f;
                    _camDistance = 3.8f;
                }

                if (kb.qKey.isPressed) _sphereHeight = Mathf.Clamp(_sphereHeight - 1.4f * dt, 0.10f, 2.40f);
                if (kb.eKey.isPressed) _sphereHeight = Mathf.Clamp(_sphereHeight + 1.4f * dt, 0.10f, 2.40f);
            }

            if (mouse != null)
            {
                Vector2 mousePos = mouse.position.ReadValue();
                bool overUi = IsPointerOverLabPanels(mousePos);

                if (mouse.rightButton.wasPressedThisFrame && !overUi)
                {
                    _isDraggingOrbit = true;
                    _lastMousePos = mousePos;
                }
                else if (mouse.rightButton.wasReleasedThisFrame)
                {
                    _isDraggingOrbit = false;
                }

                if (_isDraggingOrbit)
                {
                    Vector2 delta = mousePos - _lastMousePos;
                    _lastMousePos = mousePos;
                    _camYaw += delta.x * 0.35f;
                    _camPitch = Mathf.Clamp(_camPitch - delta.y * 0.28f, -5f, 75f);
                }

                if (!overUi)
                {
                    float scroll = mouse.scroll.ReadValue().y;
                    if (Mathf.Abs(scroll) > 0.01f)
                    {
                        _camDistance = Mathf.Clamp(_camDistance - Mathf.Sign(scroll) * 0.45f, 1.6f, 14f);
                    }

                    if (mouse.leftButton.isPressed && _orbitCamera != null)
                    {
                        Ray ray = _orbitCamera.ScreenPointToRay(mousePos);
                        Plane floor = new Plane(Vector3.up, Vector3.zero);
                        if (floor.Raycast(ray, out float enter) && enter > 0.1f && enter < 30f)
                        {
                            Vector3 hit = ray.GetPoint(enter);
                            _manualFloorTarget = new Vector3(
                                Mathf.Clamp(hit.x, -8f, 8f),
                                _sphereHeight,
                                Mathf.Clamp(hit.z, -8f, 8f));
                            if (_lookMode != LookMode.ManualFloorTarget)
                            {
                                _lookMode = LookMode.ManualFloorTarget;
                            }
                        }
                    }
                }
            }

            UpdateCameraTransform();
        }

        private void UpdateCameraTransform()
        {
            if (_orbitCamera == null)
            {
                return;
            }

            Vector3 pivot = _wolfRoot != null
                ? _wolfRoot.position + new Vector3(0f, 0.72f, 0.20f)
                : new Vector3(0f, 0.72f, 0.20f);

            Quaternion rot = Quaternion.Euler(_camPitch, _camYaw, 0f);
            Vector3 offset = rot * new Vector3(0f, 0f, -_camDistance);
            _orbitCamera.transform.position = pivot + offset;
            _orbitCamera.transform.LookAt(pivot);
        }

        private void UpdateStimuli(float dt)
        {
            if (_movingBlock != null)
            {
                if (_movingBlock.gameObject.activeSelf != _enableMovingBlock)
                {
                    _movingBlock.gameObject.SetActive(_enableMovingBlock);
                }

                if (_enableMovingBlock)
                {
                    _blockTime += dt;
                    // Slides back and forth across the front/right lane so the wolf tracks an approaching obstacle
                    float z = Mathf.Sin(_blockTime * 0.95f) * 5.2f;
                    float x = Mathf.Cos(_blockTime * 0.475f) >= 0f ? 2.6f : -2.6f;
                    _movingBlock.position = new Vector3(x, 0.75f, z);
                }
            }

            if (_testSheep != null)
            {
                if (_testSheep.gameObject.activeSelf != _enableTestSheep)
                {
                    _testSheep.gameObject.SetActive(_enableTestSheep);
                }

                if (_enableTestSheep)
                {
                    _sheepTime += dt;
                    float angle = Mathf.Sin(_sheepTime * 0.55f) * 72f * Mathf.Deg2Rad;
                    float radius = 3.2f;
                    Vector3 nextPos = new Vector3(Mathf.Sin(angle) * radius, 0f, Mathf.Cos(angle) * radius);
                    Vector3 moveDir = nextPos - _testSheep.position;
                    moveDir.y = 0f;
                    _testSheep.position = nextPos;
                    if (moveDir.sqrMagnitude > 0.00001f)
                    {
                        _testSheep.rotation = Quaternion.Slerp(_testSheep.rotation, Quaternion.LookRotation(moveDir.normalized, Vector3.up), 1f - Mathf.Exp(-6f * dt));
                    }
                }
            }

            if (_targetSphere != null)
            {
                bool showSphere = _lookMode == LookMode.OrbitTarget || _lookMode == LookMode.ManualFloorTarget;
                if (_targetSphere.gameObject.activeSelf != showSphere)
                {
                    _targetSphere.gameObject.SetActive(showSphere);
                }

                if (_lookMode == LookMode.OrbitTarget)
                {
                    _orbitPhase += dt * _sphereOrbitSpeed;
                    // Sweeps smoothly across [-82..+82 deg] in front of the wolf + gentle height wave
                    float sweepRad = Mathf.Sin(_orbitPhase) * 82f * Mathf.Deg2Rad;
                    float y = Mathf.Clamp(_sphereHeight + Mathf.Sin(_orbitPhase * 1.7f) * 0.35f, 0.15f, 2.3f);
                    _targetSphere.position = new Vector3(
                        Mathf.Sin(sweepRad) * _sphereOrbitRadius,
                        y,
                        Mathf.Cos(sweepRad) * _sphereOrbitRadius);
                }
                else if (_lookMode == LookMode.ManualFloorTarget)
                {
                    _manualFloorTarget.y = _sphereHeight;
                    _targetSphere.position = _manualFloorTarget;
                }
            }
        }

        private void UpdateBaseAnimation(float dt)
        {
            if (_animatorView == null)
            {
                return;
            }

            if (_freezeAnimator)
            {
                _animatorView.SetPaused(true);
                return;
            }

            bool isBraking = _activePreset == BaseAnimPreset.BrakeToWalk || _activePreset == BaseAnimPreset.StopSkid;
            float simAccel = _activePreset == BaseAnimPreset.Run ? 3.5f : (isBraking ? -7.5f : 0f);
            _animatorView.UpdateLocomotion(
                _simulatedSpeed,
                in _balance,
                dt,
                explicitTurnNormalized: _simulatedTurnNorm,
                turnSharpness: Mathf.Abs(_simulatedTurnNorm),
                isPivotingInPlace: false,
                reverseStepIntensity: _simulatedReverse,
                backwardPushSpeed: _simulatedReverse > 0.1f ? 0.825f : 0f,
                angularVelocityDegPerSec: _simulatedTurnNorm * 85f,
                overrideStateHash: _activeOverrideHash,
                overridePlaybackSpeed: _overridePlaybackSpeed,
                linearAcceleration: simAccel,
                isBrakingManeuver: isBraking);
        }

        private void UpdateLookAtTarget(float dt)
        {
            Vector3 wolfPos = _wolfRoot != null ? _wolfRoot.position : Vector3.zero;
            Vector3 forward = _wolfRoot != null ? _wolfRoot.forward : Vector3.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
            forward.Normalize();

            // Optional lab preview of the ECS Alert-Stance reaction:
            // When a moving block enters the front arc while wolf is in A Wait or Sniff_Walk,
            // smoothly lift into Notice so Aim-IK tracks at full AlertLevel cone, then relax back.
            UpdateAutoAlertReactionPreview(dt, wolfPos, forward);

            // Use the exact real Head bone position as eyePos so Aim-IK and both debug rays share the exact same origin!
            Transform headBone = _animatorView != null ? _animatorView.HeadBoneTransform : null;
            Vector3 eyePos = headBone != null
                ? headBone.position
                : (wolfPos + Vector3.up * 0.90f + forward * 0.55f);

            _activePostureTier = ClassifyPresetPostureTier(_activePreset);
            float effectiveMaxYaw = _maxYawDeg;
            float effectivePitchUp = _maxPitchUpDeg;
            float effectivePitchDown = _maxPitchDownDeg;
            float targetLiftDeg = _maxPitchLiftDeg;
            bool tierSuppressed = false;

            if (_enforcePostureTier)
            {
                if (_activePostureTier == LabPostureTier.Suppressed)
                {
                    tierSuppressed = true;
                }
                else if (_activePostureTier == LabPostureTier.LowHead)
                {
                    effectiveMaxYaw = Mathf.Min(_maxYawDeg, 38f);
                    effectivePitchUp = Mathf.Min(_maxPitchUpDeg, 12f);
                    targetLiftDeg = _lowPoseMaxLiftDeg;
                }
            }

            _targetYawDeg = 0f;
            _targetPitchDeg = 0f;
            _targetWeight = 0f;

            if (tierSuppressed)
            {
                _activeTargetLabel = "Подавлено тиром позы (Suppressed)";
            }
            else
            {
                switch (_lookMode)
                {
                    case LookMode.Off:
                        _activeTargetLabel = "Выключен";
                        break;

                    case LookMode.OrbitTarget:
                    case LookMode.ManualFloorTarget:
                        if (_targetSphere != null)
                        {
                            _activeTargetLabel = _lookMode == LookMode.OrbitTarget ? "Сфера (авто-орбита)" : "Сфера (ручная ЛКМ)";
                            ComputeAnglesToPoint(
                                eyePos,
                                forward,
                                _targetSphere.position,
                                effectiveMaxYaw,
                                effectivePitchUp,
                                effectivePitchDown,
                                out _targetYawDeg,
                                out _targetPitchDeg,
                                out _targetWeight);
                        }
                        break;

                    case LookMode.AutoScan:
                        _activeTargetLabel = "Авто-скан (Л ↔ П)";
                        _orbitPhase += dt * 1.15f;
                        _targetYawDeg = Mathf.Sin(_orbitPhase) * effectiveMaxYaw;
                        float scanWave = Mathf.Sin(_orbitPhase * 0.65f);
                        _targetPitchDeg = scanWave >= 0f
                            ? scanWave * (effectivePitchDown * 0.55f)
                            : scanWave * (effectivePitchUp * 0.65f);
                        _targetWeight = 1f;
                        break;

                    case LookMode.ManualSliders:
                        _activeTargetLabel = "Ручные ползунки";
                        _targetYawDeg = Mathf.Clamp(_manualYawDeg, -effectiveMaxYaw, effectiveMaxYaw);
                        _targetPitchDeg = Mathf.Clamp(_manualPitchDeg, -effectivePitchUp, effectivePitchDown);
                        _targetWeight = 1f;
                        break;

                    case LookMode.TrackStimulus:
                        if (_enableMovingBlock && _movingBlock != null)
                        {
                            _activeTargetLabel = "Движущийся блок (угроза)";
                            ComputeAnglesToPoint(
                                eyePos,
                                forward,
                                _movingBlock.position,
                                effectiveMaxYaw,
                                effectivePitchUp,
                                effectivePitchDown,
                                out _targetYawDeg,
                                out _targetPitchDeg,
                                out _targetWeight);
                        }
                        else if (_enableTestSheep && _testSheep != null)
                        {
                            _activeTargetLabel = "Овца (интерес)";
                            ComputeAnglesToPoint(
                                eyePos,
                                forward,
                                _testSheep.position + Vector3.up * 0.50f,
                                effectiveMaxYaw,
                                effectivePitchUp,
                                effectivePitchDown,
                                out _targetYawDeg,
                                out _targetPitchDeg,
                                out _targetWeight);
                        }
                        else
                        {
                            _activeTargetLabel = "Включите блок или овцу слева";
                        }
                        break;
                }
            }

            float expT = 1f - Mathf.Exp(-_responsiveness * dt);
            _currentYawDeg = Mathf.Lerp(_currentYawDeg, _targetYawDeg, expT);
            _currentPitchDeg = Mathf.Lerp(_currentPitchDeg, _targetPitchDeg, expT);
            _currentWeight = Mathf.Lerp(_currentWeight, _targetWeight, 1f - Mathf.Exp(-7.5f * dt));
            _currentEffectiveLiftDeg = Mathf.Lerp(_currentEffectiveLiftDeg, targetLiftDeg, 1f - Mathf.Exp(-7.5f * dt));
        }

        private void UpdateAutoAlertReactionPreview(float dt, Vector3 wolfPos, Vector3 forward)
        {
            if (!_autoAlertOnBlock || _freezeAnimator)
            {
                if (_isAutoAlertActive)
                {
                    _isAutoAlertActive = false;
                    _autoAlertHoldTimer = 0f;
                    ApplyAnimationPreset(_preAlertPreset, forceRestart: false, clearAutoAlert: false);
                }

                return;
            }

            bool blockInThreatArc = false;
            if (_enableMovingBlock && _movingBlock != null)
            {
                Vector3 toBlock = _movingBlock.position - wolfPos;
                toBlock.y = 0f;
                float dist = toBlock.magnitude;
                if (dist > 0.2f && dist <= 7.2f)
                {
                    float yaw = Mathf.Abs(Vector3.SignedAngle(forward, toBlock / dist, Vector3.up));
                    blockInThreatArc = yaw <= 115f;
                }
            }

            if (blockInThreatArc)
            {
                _autoAlertHoldTimer = 1.60f;
                if (!_isAutoAlertActive && (_activePreset == BaseAnimPreset.Wait || _activePreset == BaseAnimPreset.SniffWalk))
                {
                    _preAlertPreset = _activePreset;
                    _isAutoAlertActive = true;
                    ApplyAnimationPreset(BaseAnimPreset.Notice, forceRestart: true, clearAutoAlert: false);
                }
            }
            else if (_isAutoAlertActive)
            {
                _autoAlertHoldTimer = Mathf.Max(0f, _autoAlertHoldTimer - dt);
                if (_autoAlertHoldTimer <= 0f)
                {
                    _isAutoAlertActive = false;
                    ApplyAnimationPreset(_preAlertPreset, forceRestart: false, clearAutoAlert: false);
                }
            }
        }

        private static LabPostureTier ClassifyPresetPostureTier(BaseAnimPreset preset)
        {
            switch (preset)
            {
                case BaseAnimPreset.Notice:
                case BaseAnimPreset.NoticeLook:
                case BaseAnimPreset.NoticeHearing:
                case BaseAnimPreset.Run:
                case BaseAnimPreset.SideStepL:
                case BaseAnimPreset.SideStepR:
                case BaseAnimPreset.BrakeToWalk:
                case BaseAnimPreset.Pivot90L:
                case BaseAnimPreset.Pivot90R:
                    return LabPostureTier.AlertLevel;

                case BaseAnimPreset.Wait:
                case BaseAnimPreset.Walk:
                case BaseAnimPreset.Trot:
                case BaseAnimPreset.WalkCurveL:
                case BaseAnimPreset.WalkCurveR:
                case BaseAnimPreset.Reverse:
                    return LabPostureTier.LowHead;

                default:
                    return LabPostureTier.Suppressed;
            }
        }

        private static void ComputeAnglesToPoint(
            Vector3 eyePos,
            Vector3 forward,
            Vector3 targetPos,
            float maxYawDeg,
            float maxPitchUpDeg,
            float maxPitchDownDeg,
            out float yawDeg,
            out float pitchDeg,
            out float weight)
        {
            Vector3 toTarget = targetPos - eyePos;
            Vector3 flat = new Vector3(toTarget.x, 0f, toTarget.z);
            float flatDist = flat.magnitude;
            if (flatDist < 0.15f)
            {
                yawDeg = 0f;
                pitchDeg = 0f;
                weight = 0f;
                return;
            }

            float rawYaw = Vector3.SignedAngle(forward, flat / flatDist, Vector3.up);
            float absYaw = Mathf.Abs(rawYaw);
            if (absYaw > 125f)
            {
                yawDeg = 0f;
                pitchDeg = 0f;
                weight = 0f;
                return;
            }

            float rawPitch = -Mathf.Atan2(toTarget.y, flatDist) * Mathf.Rad2Deg;
            float arcTaper = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(98f, 125f, absYaw));
            yawDeg = Mathf.Clamp(rawYaw, -maxYawDeg, maxYawDeg) * arcTaper;
            pitchDeg = Mathf.Clamp(rawPitch, -maxPitchUpDeg, maxPitchDownDeg) * arcTaper;
            weight = arcTaper;
        }

        private void UpdateLookRayVisual()
        {
            if (_lookRayLine == null)
            {
                return;
            }

            bool visible = _showLookRay && _animatorView != null;
            bool showTargetRay = visible && _currentWeight > 0.05f;
            if (_lookRayLine.enabled != showTargetRay)
            {
                _lookRayLine.enabled = showTargetRay;
            }

            if (!visible)
            {
                if (_snoutRayLine != null) _snoutRayLine.enabled = false;
                return;
            }

            Transform head = _animatorView.HeadBoneTransform;
            Vector3 origin = head != null
                ? head.position
                : (_wolfRoot != null ? _wolfRoot.position + Vector3.up * 0.75f + _wolfRoot.forward * 0.55f : Vector3.up * 0.75f);

            Vector3 targetEnd = origin + (_wolfRoot != null ? _wolfRoot.forward : Vector3.forward) * 2.6f;
            if (showTargetRay)
            {
                if ((_lookMode == LookMode.OrbitTarget || _lookMode == LookMode.ManualFloorTarget) && _targetSphere != null)
                {
                    targetEnd = _targetSphere.position;
                }
                else if (_lookMode == LookMode.TrackStimulus && _enableMovingBlock && _movingBlock != null)
                {
                    targetEnd = _movingBlock.position;
                }
                else if (_lookMode == LookMode.TrackStimulus && _enableTestSheep && _testSheep != null)
                {
                    targetEnd = _testSheep.position + Vector3.up * 0.50f;
                }
                else
                {
                    Vector3 fwd = _wolfRoot != null ? _wolfRoot.forward : Vector3.forward;
                    Vector3 right = _wolfRoot != null ? _wolfRoot.right : Vector3.right;
                    Vector3 lookDir = Quaternion.AngleAxis(_currentYawDeg, Vector3.up)
                                      * Quaternion.AngleAxis(_currentPitchDeg, right)
                                      * fwd;
                    targetEnd = origin + lookDir * 2.6f;
                }

                _lookRayLine.positionCount = 2;
                _lookRayLine.SetPosition(0, origin);
                _lookRayLine.SetPosition(1, targetEnd);
            }

            if (_snoutRayLine != null)
            {
                _snoutRayLine.enabled = visible;
                Vector3 actualSnoutDir = _animatorView.GetCurrentSnoutWorldDirection();
                float len = showTargetRay ? Vector3.Distance(origin, targetEnd) : 2.2f;
                _snoutRayLine.SetPosition(0, origin);
                _snoutRayLine.SetPosition(1, origin + actualSnoutDir * Mathf.Clamp(len, 1.2f, 4.5f));
            }
        }

        private void ApplyAnimationPreset(BaseAnimPreset preset, bool forceRestart = false, bool clearAutoAlert = true)
        {
            if (clearAutoAlert)
            {
                _isAutoAlertActive = false;
                _autoAlertHoldTimer = 0f;
            }

            _activePreset = preset;
            _freezeAnimator = false;
            _activeOverrideHash = 0;
            _overridePlaybackSpeed = 1f;
            _simulatedSpeed = 0f;
            _simulatedTurnNorm = 0f;
            _simulatedReverse = 0f;

            if (_animatorView == null)
            {
                return;
            }

            _animatorView.SetPaused(false);
            switch (preset)
            {
                case BaseAnimPreset.Wait:
                    _animatorView.CrossFade(GameConstants.AnimatorStates.Wait, 0.14f, forceRestart);
                    break;
                case BaseAnimPreset.Walk:
                    _simulatedSpeed = 3.0f;
                    _animatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, 0.14f, forceRestart);
                    break;
                case BaseAnimPreset.Trot:
                    _simulatedSpeed = 6.2f;
                    _animatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, 0.14f, forceRestart);
                    break;
                case BaseAnimPreset.Run:
                    _simulatedSpeed = 9.5f;
                    _animatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, 0.14f, forceRestart);
                    break;
                case BaseAnimPreset.WalkCurveL:
                    _simulatedSpeed = 2.8f;
                    _simulatedTurnNorm = -0.95f;
                    _animatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, 0.14f, forceRestart);
                    break;
                case BaseAnimPreset.WalkCurveR:
                    _simulatedSpeed = 2.8f;
                    _simulatedTurnNorm = 0.95f;
                    _animatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, 0.14f, forceRestart);
                    break;
                case BaseAnimPreset.Reverse:
                    _simulatedReverse = 1.0f;
                    _animatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, 0.10f, forceRestart);
                    break;
                case BaseAnimPreset.SideStepL:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1SideStepL, 1.0f, false);
                    break;
                case BaseAnimPreset.SideStepR:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1SideStepR, 1.0f, false);
                    break;
                case BaseAnimPreset.SniffWalk:
                    PlayOverrideClip(GameConstants.AnimatorStates.T3SniffWalk, 1.0f, false);
                    break;
                case BaseAnimPreset.BrakeToWalk:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1RunBrakeToWalk, 1.0f, true);
                    break;
                case BaseAnimPreset.StopSkid:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1RunStopSkid, 1.0f, true);
                    break;
                case BaseAnimPreset.Pivot90L:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1Pivot90L, 1.0f, true);
                    break;
                case BaseAnimPreset.Pivot90R:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1Pivot90R, 1.0f, true);
                    break;
                case BaseAnimPreset.Pivot180L:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1Pivot180L, 1.0f, true);
                    break;
                case BaseAnimPreset.Pivot180R:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1Pivot180R, 1.0f, true);
                    break;
                case BaseAnimPreset.SideHopL:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1SideHopL, 1.0f, true);
                    break;
                case BaseAnimPreset.SideHopR:
                    PlayOverrideClip(GameConstants.AnimatorStates.T1SideHopR, 1.0f, true);
                    break;
                case BaseAnimPreset.BiteShake:
                    PlayOverrideClip(GameConstants.AnimatorStates.T2BiteShakeNarrow, 1.0f, true);
                    break;
                case BaseAnimPreset.RearUpAttack:
                    PlayOverrideClip(GameConstants.AnimatorStates.T2RearUpAttack, 1.0f, true);
                    break;
                case BaseAnimPreset.PounceLunge:
                    PlayOverrideClip(GameConstants.AnimatorStates.T2PounceLunge, 1.0f, true);
                    break;
                case BaseAnimPreset.StaggerHit:
                    PlayOverrideClip(GameConstants.AnimatorStates.T3StaggerBulletHit, 1.0f, true);
                    break;
                case BaseAnimPreset.AlphaIntimidate:
                    PlayOverrideClip(GameConstants.AnimatorStates.T3AlphaIntimidate, 1.0f, true);
                    break;
                case BaseAnimPreset.ShakeOffSnow:
                    PlayOverrideClip(GameConstants.AnimatorStates.T3ShakeOffSnow, 1.0f, true);
                    break;
                case BaseAnimPreset.PlayBow:
                    PlayOverrideClip(GameConstants.AnimatorStates.T4PlayBow, 1.0f, true);
                    break;
                case BaseAnimPreset.Notice:
                    PlayOverrideClip(GameConstants.AnimatorStates.Notice, 1.0f, true);
                    break;
                case BaseAnimPreset.NoticeLook:
                    PlayOverrideClip(GameConstants.AnimatorStates.NoticeLook, 1.0f, true);
                    break;
                case BaseAnimPreset.NoticeHearing:
                    PlayOverrideClip(GameConstants.AnimatorStates.NoticeHearing, 1.0f, true);
                    break;
            }
        }

        private void PlayOverrideClip(int stateHash, float speed, bool exactOneShot)
        {
            _activeOverrideHash = stateHash;
            _overridePlaybackSpeed = speed;
            _animatorView.CrossFade(stateHash, 0.10f, forceRestart: true, disableMicroOffset: exactOneShot);
        }

        private static void HideWorldUiClutter(Transform root)
        {
            if (root == null) return;
            string[] namesToHide = { "HealthBar", "RankIndicator", "SelectionRing", "PatrolFlagIndicator" };
            for (int i = 0; i < namesToHide.Length; i++)
            {
                Transform child = root.Find(namesToHide[i]);
                if (child != null)
                {
                    child.gameObject.SetActive(false);
                }
            }
        }

        private bool IsPointerOverLabPanels(Vector2 screenPos)
        {
            float guiY = Screen.height - screenPos.y;
            Rect leftRect = new Rect(12f, 12f, 300f, Screen.height - 24f);
            Rect rightRect = new Rect(Screen.width - 412f, 12f, 400f, Screen.height - 24f);
            return leftRect.Contains(new Vector2(screenPos.x, guiY))
                   || rightRect.Contains(new Vector2(screenPos.x, guiY));
        }

        private void EnsureGuiStyles()
        {
            if (_boxStyle != null) return;

            Texture2D bg = MakeSolidTex(new Color(0.11f, 0.13f, 0.17f, 0.88f));
            Texture2D activeBg = MakeSolidTex(new Color(0.20f, 0.50f, 0.78f, 0.95f));

            _boxStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = bg, textColor = Color.white },
                padding = new RectOffset(10, 10, 8, 8)
            };
            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontStyle = FontStyle.Bold,
                fontSize = 13,
                normal = { textColor = new Color(0.65f, 0.88f, 1f, 1f) }
            };
            _statusOkStyle = new GUIStyle(GUI.skin.label)
            {
                fontStyle = FontStyle.Bold,
                fontSize = 12,
                normal = { textColor = new Color(0.45f, 0.96f, 0.55f, 1f) }
            };
            _statusErrStyle = new GUIStyle(GUI.skin.label)
            {
                fontStyle = FontStyle.Bold,
                fontSize = 12,
                normal = { textColor = new Color(1f, 0.42f, 0.42f, 1f) }
            };
            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                normal = { textColor = new Color(0.92f, 0.94f, 0.97f, 1f) }
            };
            _activeBtnStyle = new GUIStyle(GUI.skin.button)
            {
                fontStyle = FontStyle.Bold,
                normal = { background = activeBg, textColor = Color.white },
                hover = { background = activeBg, textColor = Color.white }
            };
        }

        private static Texture2D MakeSolidTex(Color color)
        {
            Texture2D tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        private void OnGUI()
        {
            EnsureGuiStyles();

            // ==================== LEFT PANEL: ANIMATIONS & STIMULI ====================
            GUILayout.BeginArea(new Rect(12f, 12f, 300f, Screen.height - 24f), _boxStyle);
            GUILayout.Label("ЛАБОРАТОРИЯ АНИМАЦИЙ ВОЛКА", _headerStyle);
            GUILayout.Label("ПКМ: орбита | Колесо: зум | ЛКМ по полу: цель | Q/E: высота | R: сброс", _labelStyle);
            GUILayout.Space(4f);

            _leftScroll = GUILayout.BeginScrollView(_leftScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);

            GUILayout.Label("БАЗОВАЯ ЛОКОМОЦИЯ И НАСТОРОЖЕННОСТЬ", _headerStyle);
            DrawAnimButtonRow("A Wait", BaseAnimPreset.Wait, "Move_Walk", BaseAnimPreset.Walk);
            DrawAnimButtonRow("Move_Trot", BaseAnimPreset.Trot, "Move_Run", BaseAnimPreset.Run);
            DrawAnimButtonRow("Walk Curve L", BaseAnimPreset.WalkCurveL, "Walk Curve R", BaseAnimPreset.WalkCurveR);
            DrawAnimButtonRow("Reverse Clean", BaseAnimPreset.Reverse, "Sniff_Walk", BaseAnimPreset.SniffWalk);
            DrawAnimButtonRow("Notice (Алерт)", BaseAnimPreset.Notice, "Notice_Look", BaseAnimPreset.NoticeLook);
            if (GUILayout.Button("Notice_Hearing (прислуш.)", _activePreset == BaseAnimPreset.NoticeHearing ? _activeBtnStyle : GUI.skin.button))
            {
                ApplyAnimationPreset(BaseAnimPreset.NoticeHearing, true);
            }

            GUILayout.Space(6f);
            GUILayout.Label("МАНЁВРЫ v1.1 (ФАЗА 1)", _headerStyle);
            DrawAnimButtonRow("SideStep_L", BaseAnimPreset.SideStepL, "SideStep_R", BaseAnimPreset.SideStepR);
            DrawAnimButtonRow("BrakeToWalk", BaseAnimPreset.BrakeToWalk, "Run_Stop_Skid", BaseAnimPreset.StopSkid);
            DrawAnimButtonRow("Pivot_90_L", BaseAnimPreset.Pivot90L, "Pivot_90_R", BaseAnimPreset.Pivot90R);
            DrawAnimButtonRow("Pivot_180_L", BaseAnimPreset.Pivot180L, "Pivot_180_R", BaseAnimPreset.Pivot180R);
            DrawAnimButtonRow("SideHop_L", BaseAnimPreset.SideHopL, "SideHop_R", BaseAnimPreset.SideHopR);

            GUILayout.Space(6f);
            GUILayout.Label("ПРЕВЬЮ ФАЗ 2–4 (БОЙ / СОЦИАЛКА)", _headerStyle);
            DrawAnimButtonRow("BiteShake", BaseAnimPreset.BiteShake, "RearUpAttack", BaseAnimPreset.RearUpAttack);
            DrawAnimButtonRow("PounceLunge", BaseAnimPreset.PounceLunge, "StaggerHit", BaseAnimPreset.StaggerHit);
            DrawAnimButtonRow("AlphaIntimid.", BaseAnimPreset.AlphaIntimidate, "ShakeOffSnow", BaseAnimPreset.ShakeOffSnow);
            if (GUILayout.Button("T4_PlayBow", _activePreset == BaseAnimPreset.PlayBow ? _activeBtnStyle : GUI.skin.button))
            {
                ApplyAnimationPreset(BaseAnimPreset.PlayBow, true);
            }

            GUILayout.Space(8f);
            GUILayout.Label("СТИМУЛЫ И ДИАГНОСТИКА", _headerStyle);
            _enableMovingBlock = GUILayout.Toggle(_enableMovingBlock, " Движущийся блок (угроза)");
            _enableTestSheep = GUILayout.Toggle(_enableTestSheep, " Овца рядом (живой интерес)");
            _autoAlertOnBlock = GUILayout.Toggle(_autoAlertOnBlock, " Авто-алерт (A Wait/Sniff → Notice)");
            _enforcePostureTier = GUILayout.Toggle(_enforcePostureTier, " Учитывать тир позы (LowHead/Alert)");
            _showLookRay = GUILayout.Toggle(_showLookRay, " Показать луч взгляда");
            bool nextFreeze = GUILayout.Toggle(_freezeAnimator, " Заморозить анимацию тела (стоп-кадр)");
            if (nextFreeze != _freezeAnimator)
            {
                _freezeAnimator = nextFreeze;
                if (_animatorView != null) _animatorView.SetPaused(_freezeAnimator);
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();

            // ==================== RIGHT PANEL: HEAD LOOK-AT & BODY LEAN ====================
            GUILayout.BeginArea(new Rect(Screen.width - 412f, 12f, 400f, Screen.height - 24f), _boxStyle);
            GUILayout.Label("ПРОЦЕДУРНЫЙ ВЗГЛЯД (Neck_1 + Head)", _headerStyle);

            bool hasSpine2 = _animatorView != null && _animatorView.HasSpine2Bone;
            bool hasNeck = _animatorView != null && _animatorView.HasNeckBone;
            bool hasHead = _animatorView != null && _animatorView.HasHeadBone;
            GUILayout.Label(
                $"Кости: Spine_2={(hasSpine2 ? "OK" : "NULL")} | Neck_1={(hasNeck ? "OK" : "NULL")} | Head={(hasHead ? "OK" : "NULL")}",
                (hasNeck && hasHead) ? _statusOkStyle : _statusErrStyle);
            GUILayout.Label($"Цель: {_activeTargetLabel} (жёлт=цель, голуб=нос)", _labelStyle);
            string tierText = _activePostureTier == LabPostureTier.AlertLevel
                ? "AlertLevel (полный конус)"
                : (_activePostureTier == LabPostureTier.LowHead
                    ? $"LowHead (подъём <={_lowPoseMaxLiftDeg:0}°)"
                    : "Suppressed (выкл)");
            GUILayout.Label(
                $"Тир позы: {tierText}{(_enforcePostureTier ? "" : " [ОГРАНИЧ. СНЯТЫ]")}",
                _activePostureTier == LabPostureTier.Suppressed && _enforcePostureTier ? _statusErrStyle : _labelStyle);
            GUILayout.Label(
                $"Цель: Yaw={_currentYawDeg:+0.0;-0.0;0.0}° | Pitch={_currentPitchDeg:+0.0;-0.0;0.0}° | W={_currentWeight:0.00} | Lift={_currentEffectiveLiftDeg:0}°",
                _labelStyle);
            if (_animatorView != null && _wolfRoot != null)
            {
                Vector3 sn = _animatorView.GetCurrentSnoutWorldDirection();
                Vector3 snFlat = new Vector3(sn.x, 0f, sn.z);
                float actualYaw = snFlat.sqrMagnitude > 0.001f ? Vector3.SignedAngle(_wolfRoot.forward, snFlat.normalized, Vector3.up) : 0f;
                float actualPitch = -Mathf.Asin(Mathf.Clamp(sn.y, -0.99f, 0.99f)) * Mathf.Rad2Deg;
                GUILayout.Label(
                    $"Факт носа: Yaw={actualYaw:+0.0;-0.0;0.0}° | Pitch={actualPitch:+0.0;-0.0;0.0}°",
                    _statusOkStyle);
            }

            GUILayout.Space(6f);
            _rightScroll = GUILayout.BeginScrollView(_rightScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);

            // 1-click raw FBX inspection switch (disables 1.5b Look-At + 1.5d Spine/Tail + Lean)
            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = _cleanClipMode ? new Color(0.95f, 0.42f, 0.22f, 1f) : new Color(0.24f, 0.55f, 0.36f, 1f);
            if (GUILayout.Button(_cleanClipMode ? "РЕЖИМ: ЧИСТЫЙ КЛИП (1.5b/1.5d ВЫКЛ)" : "РЕЖИМ: ЖИВАЯ ПЛАСТИКА (1.5b + 1.5d ВКЛ)", GUILayout.Height(28f)))
            {
                _cleanClipMode = !_cleanClipMode;
            }
            GUI.backgroundColor = prevBg;
            GUILayout.Space(6f);

            GUILayout.Label("РЕЖИМ ВЗГЛЯДА", _headerStyle);
            DrawLookModeRow("Выкл", LookMode.Off, "Орбита сферы", LookMode.OrbitTarget);
            DrawLookModeRow("Ручная (ЛКМ)", LookMode.ManualFloorTarget, "Авто-скан", LookMode.AutoScan);
            DrawLookModeRow("Ползунки", LookMode.ManualSliders, "Блок / Овца", LookMode.TrackStimulus);

            GUILayout.Space(6f);
            GUILayout.Label("АНАТОМИЯ И ПОЛЗУНКИ (TRUE AIM-IK)", _headerStyle);
            _maxYawDeg = DrawSlider("Макс. угол Yaw (влево/вправо)", _maxYawDeg, 0f, 65f, "0", "°");
            _maxPitchUpDeg = DrawSlider("Макс. Pitch ВВЕРХ (Alert)", _maxPitchUpDeg, 0f, 35f, "0", "°");
            _maxPitchDownDeg = DrawSlider("Макс. Pitch ВНИЗ", _maxPitchDownDeg, 0f, 45f, "0", "°");
            _lowPoseMaxLiftDeg = DrawSlider("Макс. подъём в LowHead", _lowPoseMaxLiftDeg, 0f, 35f, "0", "°");
            _maxPitchLiftDeg = DrawSlider("Макс. подъём в Alert (Lift)", _maxPitchLiftDeg, 0f, 55f, "0", "°");
            _neckShare = DrawSlider("Доля шеи (Neck_1 / Head)", _neckShare, 0f, 0.72f, "0.00", "");
            _headRollFactor = DrawSlider("Крен головы (Roll)", _headRollFactor, 0f, 0.25f, "0.00", "");
            _snoutCalibrationOffsetDeg = DrawSlider("Тонк. калибр. носа (Pitch)", _snoutCalibrationOffsetDeg, -45f, 45f, "+0;-0;0", "°");
            _responsiveness = DrawSlider("Скорость слежения", _responsiveness, 2f, 16f, "0.0", "");
            _sphereHeight = DrawSlider("Высота цели-сферы", _sphereHeight, 0.10f, 2.40f, "0.00", " м");

            if (_lookMode == LookMode.ManualSliders)
            {
                GUILayout.Space(4f);
                _manualYawDeg = DrawSlider("Ручной Yaw", _manualYawDeg, -65f, 65f, "+0;-0;0", "°");
                _manualPitchDeg = DrawSlider("Ручной Pitch (-вверх/+вниз)", _manualPitchDeg, -35f, 45f, "+0;-0;0", "°");
            }

            GUILayout.Space(8f);
            GUILayout.Label("ПЛАСТИКА СПИНЫ И ХВОСТА (1.5d)", _headerStyle);
            _spineBendStrength = DrawSlider("Изгиб Spine_1 в дуге", _spineBendStrength, 0f, 1f, "0.00", "");
            _spineBendMaxYawDeg = DrawSlider("Макс. угол Spine_1 (Yaw)", _spineBendMaxYawDeg, 0f, 18f, "0.0", "°");
            _tailPlasticityStrength = DrawSlider("Живой хвост Tail_1/2", _tailPlasticityStrength, 0f, 1f, "0.00", "");
            _labTailMoodScalar = DrawSlider("Настроение хвоста (-1..+1)", _labTailMoodScalar, -1f, 1f, "+0.00;-0.00;0.00", "");

            GUILayout.Space(8f);
            GUILayout.Label("НАКЛОН КОРПУСА (PITCH / BANK LEAN)", _headerStyle);
            _useAutoLean = GUILayout.Toggle(_useAutoLean, " Авто-наклон от клипа (Run / Brake)");
            if (!_useAutoLean)
            {
                _manualPitchLeanDeg = DrawSlider("Продольный Pitch Lean", _manualPitchLeanDeg, -10f, 10f, "+0.0;-0.0;0.0", "°");
                _manualBankLeanDeg = DrawSlider("Боковой крен Bank", _manualBankLeanDeg, -12f, 12f, "+0.0;-0.0;0.0", "°");
                if (GUILayout.Button("Сбросить наклон корпуса в 0°"))
                {
                    _manualPitchLeanDeg = 0f;
                    _manualBankLeanDeg = 0f;
                }
            }

#if UNITY_EDITOR
            GUILayout.Space(10f);
            if (_wolfConfig != null && GUILayout.Button("Записать параметры взгляда в WolfUnitSettings (SO)"))
            {
                SaveLookSettingsToSo();
            }
#endif

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawAnimButtonRow(string labelA, BaseAnimPreset presetA, string labelB, BaseAnimPreset presetB)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(labelA, _activePreset == presetA ? _activeBtnStyle : GUI.skin.button))
            {
                ApplyAnimationPreset(presetA, forceRestart: true);
            }
            if (GUILayout.Button(labelB, _activePreset == presetB ? _activeBtnStyle : GUI.skin.button))
            {
                ApplyAnimationPreset(presetB, forceRestart: true);
            }
            GUILayout.EndHorizontal();
        }

        private void DrawLookModeRow(string labelA, LookMode modeA, string labelB, LookMode modeB)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(labelA, _lookMode == modeA ? _activeBtnStyle : GUI.skin.button))
            {
                _lookMode = modeA;
            }
            if (GUILayout.Button(labelB, _lookMode == modeB ? _activeBtnStyle : GUI.skin.button))
            {
                _lookMode = modeB;
            }
            GUILayout.EndHorizontal();
        }

        private float DrawSlider(string label, float value, float min, float max, string format, string suffix)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _labelStyle, GUILayout.Width(255f));
            GUILayout.FlexibleSpace();
            GUILayout.Label(value.ToString(format) + suffix, _labelStyle);
            GUILayout.EndHorizontal();
            return GUILayout.HorizontalSlider(value, min, max);
        }

#if UNITY_EDITOR
        private void SaveLookSettingsToSo()
        {
            var so = new UnityEditor.SerializedObject(_wolfConfig);
            var bal = so.FindProperty("_balance");
            if (bal != null)
            {
                bal.FindPropertyRelative("HeadLookMaxYawDeg").floatValue = _maxYawDeg;
                bal.FindPropertyRelative("HeadLookMaxPitchUpDeg").floatValue = _maxPitchUpDeg;
                bal.FindPropertyRelative("HeadLookMaxPitchDownDeg").floatValue = _maxPitchDownDeg;
                bal.FindPropertyRelative("HeadLookLowPoseMaxLiftDeg").floatValue = _lowPoseMaxLiftDeg;
                bal.FindPropertyRelative("HeadLookNeckShare").floatValue = _neckShare;
                bal.FindPropertyRelative("HeadLookResponsiveness").floatValue = _responsiveness;
                bal.FindPropertyRelative("SpineBendStrength").floatValue = _spineBendStrength;
                bal.FindPropertyRelative("SpineBendMaxYawDeg").floatValue = _spineBendMaxYawDeg;
                bal.FindPropertyRelative("TailPlasticityStrength").floatValue = _tailPlasticityStrength;
                so.ApplyModifiedProperties();
                UnityEditor.EditorUtility.SetDirty(_wolfConfig);
                UnityEditor.AssetDatabase.SaveAssets();
                Debug.Log($"[WolfAnimationLab] Saved HeadLook settings to WolfUnitSettings.asset (Yaw={_maxYawDeg:0}°, Up={_maxPitchUpDeg:0}°, Down={_maxPitchDownDeg:0}°, LowLift={_lowPoseMaxLiftDeg:0}°, Neck={_neckShare:0.00}, Resp={_responsiveness:0.0})");
            }
        }
#endif
    }
}
