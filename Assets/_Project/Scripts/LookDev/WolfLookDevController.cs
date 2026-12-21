using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using WolfPack.Infrastructure;
using WolfPack.Units.Vfx;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace WolfPack.LookDev
{
    public sealed class WolfLookDevController : MonoBehaviour
    {
        private enum LightingPreset
        {
            WinterDay = 0,
            GoldenSunset = 1,
            MoonlitNight = 2,
            NeutralStudio = 3
        }

        private const float PanelWidth = 480f;
        private const float PanelMargin = 12f;
        private const float TurntableSpeedDegPerSec = 26f;
        private const float SunOrbitSpeedDegPerSec = 22f;
        private const float HitFlashDecaySpeed = 4.6f;
        private const int MaxActiveDecals = 24;

        // Per-instance MPB properties
        private static readonly int FurTintId = Shader.PropertyToID("_FurTint");
        private static readonly int FrostAmountId = Shader.PropertyToID("_FrostAmount");
        private static readonly int BloodAmountId = Shader.PropertyToID("_BloodAmount");
        private static readonly int BloodFreshnessId = Shader.PropertyToID("_BloodFreshness");
        private static readonly int BloodSeedId = Shader.PropertyToID("_BloodSeed");
        private static readonly int AlphaGlowId = Shader.PropertyToID("_AlphaGlow");
        private static readonly int HitFlashId = Shader.PropertyToID("_HitFlash");
        private static readonly int DarkStressId = Shader.PropertyToID("_DarkStress");
        private static readonly int WolfBackDirId = Shader.PropertyToID("_WolfBackDir");

        // Shared shader properties (applied only to materials that declare them)
        private static readonly int FurLengthId = Shader.PropertyToID("_FurLength");
        private static readonly int FurDepthStrengthId = Shader.PropertyToID("_FurDepthStrength");
        private static readonly int FurTexScaleId = Shader.PropertyToID("_FurTexScale");
        private static readonly int CoatNormalStrengthId = Shader.PropertyToID("_CoatNormalStrength");
        private static readonly int CoatTexScaleId = Shader.PropertyToID("_CoatTexScale");
        private static readonly int AnisoStrengthId = Shader.PropertyToID("_AnisoStrength");
        private static readonly int FurThicknessId = Shader.PropertyToID("_FurThickness");
        private static readonly int FurAttenuationId = Shader.PropertyToID("_FurAttenuation");
        private static readonly int FurOcclusionBiasId = Shader.PropertyToID("_FurOcclusionBias");
        private static readonly int FurCurvatureId = Shader.PropertyToID("_FurCurvature");
        private static readonly int FinLengthId = Shader.PropertyToID("_FinLength");
        private static readonly int FinAlphaId = Shader.PropertyToID("_FinAlpha");
        private static readonly int FurDensityId = Shader.PropertyToID("_FurDensity");
        private static readonly int FurTaperId = Shader.PropertyToID("_FurTaper");
        private static readonly int FurSoftnessId = Shader.PropertyToID("_FurSoftness");
        private static readonly int FurAoId = Shader.PropertyToID("_FurAO");
        private static readonly int FurCombId = Shader.PropertyToID("_FurComb");
        private static readonly int FurStrandContrastId = Shader.PropertyToID("_FurStrandContrast");
        private static readonly int FurGravityId = Shader.PropertyToID("_FurGravity");
        private static readonly int FurWindStrengthId = Shader.PropertyToID("_FurWindStrength");
        private static readonly int RimIntensityId = Shader.PropertyToID("_RimIntensity");
        private static readonly int LightWrapId = Shader.PropertyToID("_LightWrap");
        private static readonly int FrostNormalMinId = Shader.PropertyToID("_FrostNormalMin");
        private static readonly int OutlineWidthId = Shader.PropertyToID("_OutlineWidth");
        private static readonly int RampSoftnessId = Shader.PropertyToID("_RampSoftness");
        private static readonly int EyeIrisGlowId = Shader.PropertyToID("_IrisGlow");

        private static readonly Color CoatTintBase = Color.white;
        private static readonly Color CoatTintAlpha = new Color(0.46f, 0.50f, 0.58f, 1f);
        private static readonly Color CoatTintArctic = new Color(1.18f, 1.22f, 1.28f, 1f);
        private static readonly Color CoatTintTimber = new Color(0.92f, 0.78f, 0.64f, 1f);

        [Header("Scene References")]
        [SerializeField] private LookDevOrbitCamera _orbitCamera;
        [SerializeField] private Light _directionalLight;
        [SerializeField] private Transform _turntableRoot;

        [Header("Wolf Showcase Trio")]
        [SerializeField] private GameObject _leftWolfRoot;
        [SerializeField] private GameObject _centerWolfRoot;
        [SerializeField] private GameObject _rightWolfRoot;
        [SerializeField] private Animator _leftAnimator;
        [SerializeField] private Animator _centerAnimator;
        [SerializeField] private Animator _rightAnimator;
        [SerializeField] private SkinnedMeshRenderer _leftBodyRenderer;
        [SerializeField] private SkinnedMeshRenderer _leftEyeRenderer;
        [SerializeField] private SkinnedMeshRenderer _centerBodyRenderer;
        [SerializeField] private SkinnedMeshRenderer _centerEyeRenderer;
        [SerializeField] private SkinnedMeshRenderer _rightBodyRenderer;
        [SerializeField] private SkinnedMeshRenderer _rightEyeRenderer;

        [Header("Modular Shader Library (Add/Swap Freely!)")]
        [SerializeField] private WolfShaderPresetEntry[] _shaderPresets;
        [SerializeField] private int _defaultLeftPresetIndex;
        [SerializeField] private int _defaultCenterPresetIndex = 1;
        [SerializeField] private int _defaultRightPresetIndex = 2;
        [SerializeField] private int _autoLodClosePresetIndex = 2;
        [SerializeField] private int _autoLodFarPresetIndex = 1;
        [SerializeField] private Material _originalEyeMaterial;
        [SerializeField] private Material _wolfEyeMaterialAsset;

        [Header("Optional World VFX Prefabs")]
        [SerializeField] private ChunkBurstVfxView _chunkBurstPrefab;
        [SerializeField] private GroundDecalView _groundDecalPrefab;

        private Material[] _runtimePresetMaterials;
        private Material _runtimeEyeMat;
        private MaterialPropertyBlock _mpb;
        private System.Random _rng;

        private readonly List<ChunkBurstVfxView> _activeBursts = new List<ChunkBurstVfxView>(8);
        private readonly List<GroundDecalView> _activeDecals = new List<GroundDecalView>(MaxActiveDecals);

        private bool _panelVisible = true;
        private bool _compareTrioMode = true;
        private bool _soloAutoLodEnabled;
        private bool _autoFadeBlood = true;
        private bool _rotateTurntable;
        private bool _rotateSun;
        private bool _hideEyesOnFarLod = true;
        private bool _animationPaused;

        private int _leftPresetIndex;
        private int _centerPresetIndex;
        private int _rightPresetIndex;
        private int _soloPresetIndex;

        private LightingPreset _lightingPreset = LightingPreset.WinterDay;
        private float _lodSwitchDistance = 14f;
        private float _sunAzimuthDeg = -35f;
        private float _sunElevationDeg = 42f;
        private float _animationSpeed = 1f;
        private string _activeAnimLabel = "Idle";

        // Live shader parameters (Multiple-Scattering matte defaults)
        private Color _coatTint = Color.white;
        private float _furLength = 0.042f;
        private float _furDepthStrength = 0.52f;
        private float _furTexScale = 5.0f;
        private float _coatNormalStrength = 1.15f;
        private float _coatTexScale = 3.4f;
        private float _anisoStrength = 0.24f;
        private float _furThickness = 1.08f;
        private float _furAttenuation = 1.45f;
        private float _furOcclusionBias = 0.28f;
        private float _furCurvature = 2.6f;
        private float _finLength = 0.046f;
        private float _finAlpha = 0.72f;
        private float _furDensity = 290f;
        private float _furTaper = 0.84f;
        private float _furSoftness = 0.12f;
        private float _furAo = 0.42f;
        private float _furComb = 0.88f;
        private float _furStrandContrast = 0.46f;
        private float _furGravity = 0.36f;
        private float _furWindStrength = 0.04f;
        private float _outlineWidth = 0.0035f;
        private float _rampSoftness = 0.24f;
        private float _rimIntensity = 0.26f;
        private float _lightWrap = 0.46f;
        private float _frostAmount = 0.22f;
        private float _frostNormalMin = 0.54f;
        private float _bloodAmount;
        private float _bloodFreshness = 1f;
        private Vector4 _leftBloodSeed;
        private Vector4 _centerBloodSeed;
        private Vector4 _rightBloodSeed;
        private float _alphaGlow;
        private float _darkStress;
        private float _hitFlash;

        private Vector2 _scrollPos;
        private Rect _panelRect;
        private GUIStyle _headerStyle;
        private GUIStyle _boxStyle;
        private string _saveFeedbackMessage;
        private float _saveFeedbackTimer;

        private void Awake()
        {
            if (_orbitCamera == null) throw new InvalidOperationException($"{nameof(WolfLookDevController)} requires {nameof(_orbitCamera)}.");
            if (_directionalLight == null) throw new InvalidOperationException($"{nameof(WolfLookDevController)} requires {nameof(_directionalLight)}.");
            if (_centerBodyRenderer == null) throw new InvalidOperationException($"{nameof(WolfLookDevController)} requires {nameof(_centerBodyRenderer)}.");
            if (_shaderPresets == null || _shaderPresets.Length == 0)
            {
                throw new InvalidOperationException($"{nameof(WolfLookDevController)} requires at least one entry in {nameof(_shaderPresets)}.");
            }

            _rng = new System.Random(1337);
            _mpb = new MaterialPropertyBlock();
            RandomizeAllBloodSeeds();

            // Create isolated runtime material clones for every modular preset so tweaking never dirties .mat assets
            _runtimePresetMaterials = new Material[_shaderPresets.Length];
            for (int i = 0; i < _shaderPresets.Length; i++)
            {
                Material src = _shaderPresets[i].BodyMaterial;
                _runtimePresetMaterials[i] = src != null
                    ? new Material(src) { name = $"{src.name} (Runtime)" }
                    : null;
            }

            _runtimeEyeMat = _wolfEyeMaterialAsset != null
                ? new Material(_wolfEyeMaterialAsset) { name = "WolfEye (Runtime)" }
                : _originalEyeMaterial;

            _leftPresetIndex = ClampPresetIndex(_defaultLeftPresetIndex);
            _centerPresetIndex = ClampPresetIndex(_defaultCenterPresetIndex);
            _rightPresetIndex = ClampPresetIndex(_defaultRightPresetIndex);
            _soloPresetIndex = _centerPresetIndex;

            ConfigureEyeShadowsOff();

            _orbitCamera.SetPointerOverUiChecker(IsScreenPointOverPanel);
            ApplyTrioVisibility();
            if (_compareTrioMode)
            {
                _orbitCamera.SetView(new Vector3(0f, 0.72f, 0f), 5.6f, 180f, 15f, instant: true);
            }

            ApplyLightingPreset(LightingPreset.WinterDay);
            ApplyShaderParameters();
            ApplyRendererMaterials();
            PlayAnimationState(GameConstants.AnimatorStates.Wait, "Idle", isLocomotion: false, speedParam: 0f);
        }

        private void OnDestroy()
        {
            if (_runtimePresetMaterials != null)
            {
                for (int i = 0; i < _runtimePresetMaterials.Length; i++)
                {
                    if (_runtimePresetMaterials[i] != null)
                    {
                        Destroy(_runtimePresetMaterials[i]);
                    }
                }
            }

            if (_runtimeEyeMat != null && _runtimeEyeMat != _originalEyeMaterial)
            {
                Destroy(_runtimeEyeMat);
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;

            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.tabKey.wasPressedThisFrame || kb.hKey.wasPressedThisFrame)
                {
                    _panelVisible = !_panelVisible;
                }

                if (kb.spaceKey.wasPressedThisFrame)
                {
                    _animationPaused = !_animationPaused;
                    ApplyAnimatorSpeed();
                }

                if (kb.bKey.wasPressedThisFrame)
                {
                    TriggerBloodSplash();
                }

                if (kb.fKey.wasPressedThisFrame)
                {
                    _hitFlash = 1f;
                    PushPerInstanceMpb();
                }

                if (kb.digit1Key.wasPressedThisFrame && _compareTrioMode)
                {
                    _orbitCamera.SetView(new Vector3(2.45f, 0.72f, 0f), 2.9f, 152f, 14f);
                }
                else if (kb.digit2Key.wasPressedThisFrame && _compareTrioMode)
                {
                    _orbitCamera.SetView(new Vector3(0f, 0.72f, 0f), 2.9f, 152f, 14f);
                }
                else if (kb.digit3Key.wasPressedThisFrame && _compareTrioMode)
                {
                    _orbitCamera.SetView(new Vector3(-2.45f, 0.72f, 0f), 2.9f, 152f, 14f);
                }
            }

            if (_hitFlash > 0.001f)
            {
                _hitFlash = Mathf.Max(0f, _hitFlash - HitFlashDecaySpeed * dt);
                PushPerInstanceMpb();
            }

            // Live demonstration of blood drying (fresh crimson -> dark dried maroon) and gradually washing off fur
            if (_autoFadeBlood && _bloodAmount > 0.001f)
            {
                _bloodFreshness = Mathf.Max(0f, _bloodFreshness - 0.085f * dt);
                float fadeRate = _bloodFreshness > 0.2f ? 0.014f : 0.036f;
                _bloodAmount = Mathf.Max(0f, _bloodAmount - fadeRate * dt);
                PushPerInstanceMpb();
            }

            if (_rotateTurntable && _turntableRoot != null)
            {
                _turntableRoot.Rotate(Vector3.up, TurntableSpeedDegPerSec * dt, Space.World);
                PushPerInstanceMpb();
            }

            if (_rotateSun)
            {
                _sunAzimuthDeg = (_sunAzimuthDeg + SunOrbitSpeedDegPerSec * dt) % 360f;
                ApplySunAngles();
            }

            if (!_compareTrioMode && _soloAutoLodEnabled)
            {
                ApplyRendererMaterials();
            }

            if (_saveFeedbackTimer > 0f)
            {
                _saveFeedbackTimer = Mathf.Max(0f, _saveFeedbackTimer - dt);
            }

            TickActiveVfx(Time.deltaTime);
        }

        private int ClampPresetIndex(int index)
        {
            if (_shaderPresets == null || _shaderPresets.Length == 0)
            {
                return 0;
            }

            int len = _shaderPresets.Length;
            int wrapped = ((index % len) + len) % len;
            return wrapped;
        }

        private void ConfigureEyeShadowsOff()
        {
            DisableEyeShadows(_centerEyeRenderer);
            DisableEyeShadows(_leftEyeRenderer);
            DisableEyeShadows(_rightEyeRenderer);
        }

        private static void DisableEyeShadows(SkinnedMeshRenderer eyeRenderer)
        {
            if (eyeRenderer == null)
            {
                return;
            }

            eyeRenderer.shadowCastingMode = ShadowCastingMode.Off;
            eyeRenderer.receiveShadows = false;
        }

        private void ApplyTrioVisibility()
        {
            if (_leftWolfRoot != null) _leftWolfRoot.SetActive(_compareTrioMode);
            if (_rightWolfRoot != null) _rightWolfRoot.SetActive(_compareTrioMode);
        }

        private void ApplyRendererMaterials()
        {
            if (_compareTrioMode)
            {
                ApplyPresetToWolf(_leftBodyRenderer, _leftEyeRenderer, _leftPresetIndex, hideEyes: false);
                ApplyPresetToWolf(_centerBodyRenderer, _centerEyeRenderer, _centerPresetIndex, hideEyes: false);
                ApplyPresetToWolf(_rightBodyRenderer, _rightEyeRenderer, _rightPresetIndex, hideEyes: false);
            }
            else
            {
                int activeIndex = _soloPresetIndex;
                bool hideEyes = false;
                if (_soloAutoLodEnabled)
                {
                    bool isFar = _orbitCamera.CurrentDistance >= _lodSwitchDistance;
                    activeIndex = ClampPresetIndex(isFar ? _autoLodFarPresetIndex : _autoLodClosePresetIndex);
                    hideEyes = isFar && _hideEyesOnFarLod && _orbitCamera.CurrentDistance >= _lodSwitchDistance * 1.45f;
                }

                ApplyPresetToWolf(_centerBodyRenderer, _centerEyeRenderer, activeIndex, hideEyes);
            }

            PushPerInstanceMpb();
        }

        private void ApplyPresetToWolf(
            SkinnedMeshRenderer bodyRenderer,
            SkinnedMeshRenderer eyeRenderer,
            int presetIndex,
            bool hideEyes)
        {
            if (bodyRenderer == null)
            {
                return;
            }

            int idx = ClampPresetIndex(presetIndex);
            WolfShaderPresetEntry entry = _shaderPresets[idx];
            Material mat = _runtimePresetMaterials[idx];
            if (mat != null)
            {
                bodyRenderer.sharedMaterial = mat;
            }

            if (eyeRenderer != null)
            {
                eyeRenderer.enabled = !hideEyes;
                eyeRenderer.sharedMaterial = entry.UseCustomEyeMaterial ? _runtimeEyeMat : _originalEyeMaterial;
            }
        }

        private void ApplyShaderParameters()
        {
            for (int i = 0; i < _shaderPresets.Length; i++)
            {
                if (_shaderPresets[i].SupportsDynamicParams)
                {
                    ApplyParamsToMaterial(_runtimePresetMaterials[i]);
                }
            }

            PushPerInstanceMpb();
        }

        private void RandomizeAllBloodSeeds()
        {
            _leftBloodSeed = GenerateBloodSeed();
            _centerBloodSeed = GenerateBloodSeed();
            _rightBloodSeed = GenerateBloodSeed();
        }

        private Vector4 GenerateBloodSeed()
        {
            float ox = (float)(_rng.NextDouble() * 12.0 - 6.0);
            float oy = (float)(_rng.NextDouble() * 12.0 - 6.0);
            float angle = (float)(_rng.NextDouble() * Math.PI * 2.0);
            return new Vector4(ox, oy, Mathf.Cos(angle), Mathf.Sin(angle));
        }

        private void PushPerInstanceMpb()
        {
            Vector3 backDir = _centerWolfRoot != null ? -_centerWolfRoot.transform.forward : Vector3.back;
            Vector4 backVec = new Vector4(backDir.x, backDir.y, backDir.z, 0f);

            ApplyMpbToWolf(_leftBodyRenderer, _leftPresetIndex, _leftBloodSeed, backVec);
            ApplyMpbToWolf(_centerBodyRenderer, _compareTrioMode ? _centerPresetIndex : GetActiveSoloPresetIndex(), _centerBloodSeed, backVec);
            ApplyMpbToWolf(_rightBodyRenderer, _rightPresetIndex, _rightBloodSeed, backVec);
        }

        private int GetActiveSoloPresetIndex()
        {
            if (_soloAutoLodEnabled)
            {
                bool isFar = _orbitCamera.CurrentDistance >= _lodSwitchDistance;
                return ClampPresetIndex(isFar ? _autoLodFarPresetIndex : _autoLodClosePresetIndex);
            }

            return ClampPresetIndex(_soloPresetIndex);
        }

        private void ApplyMpbToWolf(SkinnedMeshRenderer bodyRenderer, int presetIndex, Vector4 bloodSeed, Vector4 backVec)
        {
            if (bodyRenderer == null)
            {
                return;
            }

            int idx = ClampPresetIndex(presetIndex);
            if (!_shaderPresets[idx].SupportsDynamicParams)
            {
                bodyRenderer.SetPropertyBlock(null);
                return;
            }

            _mpb.Clear();
            _mpb.SetColor(FurTintId, _coatTint);
            _mpb.SetFloat(FrostAmountId, _frostAmount);
            _mpb.SetFloat(BloodAmountId, _bloodAmount);
            _mpb.SetFloat(BloodFreshnessId, _bloodFreshness);
            _mpb.SetVector(BloodSeedId, bloodSeed);
            _mpb.SetFloat(AlphaGlowId, _alphaGlow);
            _mpb.SetFloat(HitFlashId, _hitFlash);
            _mpb.SetFloat(DarkStressId, _darkStress);
            _mpb.SetVector(WolfBackDirId, backVec);
            bodyRenderer.SetPropertyBlock(_mpb);
        }

        private void ApplyParamsToMaterial(Material mat)
        {
            if (mat == null)
            {
                return;
            }

            if (mat.HasProperty(FurLengthId)) mat.SetFloat(FurLengthId, _furLength);
            if (mat.HasProperty(FurDepthStrengthId)) mat.SetFloat(FurDepthStrengthId, _furDepthStrength);
            if (mat.HasProperty(FurTexScaleId)) mat.SetFloat(FurTexScaleId, _furTexScale);
            if (mat.HasProperty(CoatNormalStrengthId)) mat.SetFloat(CoatNormalStrengthId, _coatNormalStrength);
            if (mat.HasProperty(CoatTexScaleId)) mat.SetFloat(CoatTexScaleId, _coatTexScale);
            if (mat.HasProperty(AnisoStrengthId)) mat.SetFloat(AnisoStrengthId, _anisoStrength);
            if (mat.HasProperty(FurThicknessId)) mat.SetFloat(FurThicknessId, _furThickness);
            if (mat.HasProperty(FurAttenuationId)) mat.SetFloat(FurAttenuationId, _furAttenuation);
            if (mat.HasProperty(FurOcclusionBiasId)) mat.SetFloat(FurOcclusionBiasId, _furOcclusionBias);
            if (mat.HasProperty(FurCurvatureId)) mat.SetFloat(FurCurvatureId, _furCurvature);
            if (mat.HasProperty(FinLengthId)) mat.SetFloat(FinLengthId, _finLength);
            if (mat.HasProperty(FinAlphaId)) mat.SetFloat(FinAlphaId, _finAlpha);
            if (mat.HasProperty(FurDensityId)) mat.SetFloat(FurDensityId, _furDensity);
            if (mat.HasProperty(FurTaperId)) mat.SetFloat(FurTaperId, _furTaper);
            if (mat.HasProperty(FurSoftnessId)) mat.SetFloat(FurSoftnessId, _furSoftness);
            if (mat.HasProperty(FurAoId)) mat.SetFloat(FurAoId, _furAo);
            if (mat.HasProperty(FurCombId)) mat.SetFloat(FurCombId, _furComb);
            if (mat.HasProperty(FurStrandContrastId)) mat.SetFloat(FurStrandContrastId, _furStrandContrast);
            if (mat.HasProperty(FurGravityId)) mat.SetFloat(FurGravityId, _furGravity);
            if (mat.HasProperty(FurWindStrengthId)) mat.SetFloat(FurWindStrengthId, _furWindStrength);
            if (mat.HasProperty(OutlineWidthId)) mat.SetFloat(OutlineWidthId, _outlineWidth);
            if (mat.HasProperty(RampSoftnessId)) mat.SetFloat(RampSoftnessId, _rampSoftness);
            if (mat.HasProperty(RimIntensityId)) mat.SetFloat(RimIntensityId, _rimIntensity);
            if (mat.HasProperty(LightWrapId)) mat.SetFloat(LightWrapId, _lightWrap);
            if (mat.HasProperty(FrostNormalMinId)) mat.SetFloat(FrostNormalMinId, _frostNormalMin);
        }

        private void ApplyLightingPreset(LightingPreset preset)
        {
            _lightingPreset = preset;
            Camera cam = _orbitCamera.GetComponent<Camera>();

            switch (preset)
            {
                case LightingPreset.WinterDay:
                    _sunElevationDeg = 42f;
                    _sunAzimuthDeg = -35f;
                    _directionalLight.color = new Color(1.0f, 0.96f, 0.91f, 1f);
                    _directionalLight.intensity = 1.02f;
                    _directionalLight.shadowStrength = 0.62f;
                    RenderSettings.ambientMode = AmbientMode.Trilight;
                    RenderSettings.ambientSkyColor = new Color(0.56f, 0.70f, 0.88f, 1f);
                    RenderSettings.ambientEquatorColor = new Color(0.70f, 0.78f, 0.86f, 1f);
                    RenderSettings.ambientGroundColor = new Color(0.38f, 0.46f, 0.58f, 1f);
                    RenderSettings.fogColor = new Color(0.74f, 0.82f, 0.91f, 1f);
                    if (cam != null) cam.backgroundColor = new Color(0.70f, 0.78f, 0.88f, 1f);
                    if (_runtimeEyeMat != null && _runtimeEyeMat.HasProperty(EyeIrisGlowId)) _runtimeEyeMat.SetFloat(EyeIrisGlowId, 0.25f);
                    break;

                case LightingPreset.GoldenSunset:
                    _sunElevationDeg = 16f;
                    _sunAzimuthDeg = 135f;
                    _directionalLight.color = new Color(1.0f, 0.72f, 0.46f, 1f);
                    _directionalLight.intensity = 1.18f;
                    _directionalLight.shadowStrength = 0.72f;
                    RenderSettings.ambientMode = AmbientMode.Trilight;
                    RenderSettings.ambientSkyColor = new Color(0.45f, 0.48f, 0.74f, 1f);
                    RenderSettings.ambientEquatorColor = new Color(0.84f, 0.60f, 0.52f, 1f);
                    RenderSettings.ambientGroundColor = new Color(0.28f, 0.24f, 0.34f, 1f);
                    RenderSettings.fogColor = new Color(0.76f, 0.58f, 0.54f, 1f);
                    if (cam != null) cam.backgroundColor = new Color(0.68f, 0.52f, 0.54f, 1f);
                    if (_runtimeEyeMat != null && _runtimeEyeMat.HasProperty(EyeIrisGlowId)) _runtimeEyeMat.SetFloat(EyeIrisGlowId, 0.42f);
                    break;

                case LightingPreset.MoonlitNight:
                    _sunElevationDeg = 32f;
                    _sunAzimuthDeg = 155f;
                    _directionalLight.color = new Color(0.64f, 0.78f, 1.0f, 1f);
                    _directionalLight.intensity = 0.74f;
                    _directionalLight.shadowStrength = 0.76f;
                    RenderSettings.ambientMode = AmbientMode.Trilight;
                    RenderSettings.ambientSkyColor = new Color(0.16f, 0.24f, 0.40f, 1f);
                    RenderSettings.ambientEquatorColor = new Color(0.20f, 0.28f, 0.42f, 1f);
                    RenderSettings.ambientGroundColor = new Color(0.09f, 0.12f, 0.20f, 1f);
                    RenderSettings.fogColor = new Color(0.14f, 0.20f, 0.32f, 1f);
                    if (cam != null) cam.backgroundColor = new Color(0.10f, 0.15f, 0.25f, 1f);
                    if (_runtimeEyeMat != null && _runtimeEyeMat.HasProperty(EyeIrisGlowId)) _runtimeEyeMat.SetFloat(EyeIrisGlowId, 0.90f);
                    break;

                case LightingPreset.NeutralStudio:
                    _sunElevationDeg = 36f;
                    _sunAzimuthDeg = 35f;
                    _directionalLight.color = Color.white;
                    _directionalLight.intensity = 1.05f;
                    _directionalLight.shadowStrength = 0.45f;
                    RenderSettings.ambientMode = AmbientMode.Trilight;
                    RenderSettings.ambientSkyColor = new Color(0.66f, 0.68f, 0.70f, 1f);
                    RenderSettings.ambientEquatorColor = new Color(0.56f, 0.58f, 0.60f, 1f);
                    RenderSettings.ambientGroundColor = new Color(0.38f, 0.40f, 0.42f, 1f);
                    RenderSettings.fogColor = new Color(0.52f, 0.55f, 0.58f, 1f);
                    if (cam != null) cam.backgroundColor = new Color(0.42f, 0.45f, 0.48f, 1f);
                    if (_runtimeEyeMat != null && _runtimeEyeMat.HasProperty(EyeIrisGlowId)) _runtimeEyeMat.SetFloat(EyeIrisGlowId, 0.20f);
                    break;
            }

            ApplySunAngles();
        }

        private void ApplySunAngles()
        {
            _directionalLight.transform.rotation = Quaternion.Euler(_sunElevationDeg, _sunAzimuthDeg, 0f);
        }

        private void PlayAnimationState(int stateHash, string label, bool isLocomotion, float speedParam)
        {
            _activeAnimLabel = label;
            PlayOnAnimator(_centerAnimator, stateHash, isLocomotion, speedParam);
            PlayOnAnimator(_leftAnimator, stateHash, isLocomotion, speedParam);
            PlayOnAnimator(_rightAnimator, stateHash, isLocomotion, speedParam);
            ApplyAnimatorSpeed();
        }

        private static void PlayOnAnimator(Animator anim, int stateHash, bool isLocomotion, float speedParam)
        {
            if (anim == null || !anim.isActiveAndEnabled)
            {
                return;
            }

            if (isLocomotion)
            {
                anim.SetFloat(GameConstants.AnimatorStates.SpeedParam, speedParam);
                anim.SetFloat(GameConstants.AnimatorStates.TurnParam, 0f);
                anim.CrossFade(GameConstants.AnimatorStates.Locomotion, 0.12f, 0);
            }
            else
            {
                anim.SetFloat(GameConstants.AnimatorStates.SpeedParam, 0f);
                anim.SetFloat(GameConstants.AnimatorStates.TurnParam, 0f);
                anim.CrossFade(stateHash, 0.12f, 0);
            }
        }

        private void ApplyAnimatorSpeed()
        {
            float effectiveSpeed = _animationPaused ? 0f : _animationSpeed;
            if (_centerAnimator != null) _centerAnimator.speed = effectiveSpeed;
            if (_leftAnimator != null) _leftAnimator.speed = effectiveSpeed;
            if (_rightAnimator != null) _rightAnimator.speed = effectiveSpeed;
        }

        private void TriggerBloodSplash()
        {
            _bloodAmount = Mathf.Clamp01(_bloodAmount + 0.25f);
            _bloodFreshness = 1f;
            _hitFlash = 0.70f;
            ApplyShaderParameters();

            Vector3 origin = _centerWolfRoot != null ? _centerWolfRoot.transform.position : Vector3.zero;
            Vector3 sprayOrigin = origin + new Vector3(0f, 0.78f, 0.35f);

            if (_chunkBurstPrefab != null)
            {
                ChunkBurstVfxView burst = Instantiate(_chunkBurstPrefab, sprayOrigin, Quaternion.identity);
                Vector3 sprayDir = new Vector3(
                    (float)(_rng.NextDouble() * 1.6 - 0.8),
                    0.75f,
                    (float)(_rng.NextDouble() * 1.4 - 0.2));

                burst.Play(
                    new Color(0.68f, 0.04f, 0.05f, 1f),
                    new Color(0.32f, 0.015f, 0.02f, 1f),
                    sprayDir,
                    chunkCount: 16,
                    dropletCount: 28,
                    sprayForceScale: 1.15f,
                    spreadAngleDeg: 46f,
                    chunkSizeScale: 1.0f,
                    groundLifetimeSeconds: 12f,
                    onCompleted: null);
                _activeBursts.Add(burst);
            }

            if (_groundDecalPrefab != null)
            {
                if (_activeDecals.Count >= MaxActiveDecals)
                {
                    GroundDecalView oldest = _activeDecals[0];
                    _activeDecals.RemoveAt(0);
                    if (oldest != null) Destroy(oldest.gameObject);
                }

                float ox = (float)(_rng.NextDouble() * 1.4 - 0.7);
                float oz = (float)(_rng.NextDouble() * 1.4 - 0.5);
                Vector3 decalPos = new Vector3(origin.x + ox, 0.025f + _activeDecals.Count * 0.001f, origin.z + oz);
                Quaternion decalRot = Quaternion.Euler(90f, (float)(_rng.NextDouble() * 360.0), 0f);
                GroundDecalView decal = Instantiate(_groundDecalPrefab, decalPos, decalRot);
                float targetScale = 0.65f + (float)_rng.NextDouble() * 0.85f;
                float aspect = 0.78f + (float)_rng.NextDouble() * 0.45f;
                decal.Activate(
                    new Color(0.56f, 0.03f, 0.04f, 0.92f),
                    startScale: 0.16f,
                    targetScale: targetScale,
                    aspectRatio: aspect,
                    growDuration: 0.35f,
                    lifetimeSeconds: 60f,
                    onExpired: null);
                _activeDecals.Add(decal);
            }
        }

        private void ClearBloodAndDecals()
        {
            _bloodAmount = 0f;
            _darkStress = 0f;
            ApplyShaderParameters();

            for (int i = 0; i < _activeDecals.Count; i++)
            {
                if (_activeDecals[i] != null) Destroy(_activeDecals[i].gameObject);
            }
            _activeDecals.Clear();

            for (int i = 0; i < _activeBursts.Count; i++)
            {
                if (_activeBursts[i] != null) Destroy(_activeBursts[i].gameObject);
            }
            _activeBursts.Clear();
        }

        private void TickActiveVfx(float deltaTime)
        {
            for (int i = _activeBursts.Count - 1; i >= 0; i--)
            {
                ChunkBurstVfxView burst = _activeBursts[i];
                if (burst == null || !burst.TickBurst(deltaTime))
                {
                    if (burst != null) Destroy(burst.gameObject);
                    _activeBursts.RemoveAt(i);
                }
            }

            for (int i = _activeDecals.Count - 1; i >= 0; i--)
            {
                GroundDecalView decal = _activeDecals[i];
                if (decal == null || !decal.TickDecal(deltaTime))
                {
                    if (decal != null) Destroy(decal.gameObject);
                    _activeDecals.RemoveAt(i);
                }
            }
        }

        private bool IsScreenPointOverPanel(Vector2 screenPoint)
        {
            if (!_panelVisible)
            {
                return false;
            }

            Vector2 guiPoint = new Vector2(screenPoint.x, Screen.height - screenPoint.y);
            return _panelRect.Contains(guiPoint);
        }

        private void EnsureGuiStyles()
        {
            if (_headerStyle == null)
            {
                _headerStyle = new GUIStyle(GUI.skin.label)
                {
                    fontStyle = FontStyle.Bold,
                    fontSize = 13
                };
                _headerStyle.normal.textColor = new Color(0.86f, 0.94f, 1f, 1f);
            }

            if (_boxStyle == null)
            {
                _boxStyle = new GUIStyle(GUI.skin.box);
            }
        }

        private void OnGUI()
        {
            EnsureGuiStyles();

            if (!_panelVisible)
            {
                Rect toggleRect = new Rect(PanelMargin, PanelMargin, 200f, 28f);
                _panelRect = toggleRect;
                if (GUI.Button(toggleRect, "Показать Look-Dev (Tab)"))
                {
                    _panelVisible = true;
                }
                return;
            }

            float panelHeight = Mathf.Min(Screen.height - PanelMargin * 2f, 880f);
            _panelRect = new Rect(PanelMargin, PanelMargin, PanelWidth, panelHeight);

            GUI.Box(_panelRect, string.Empty, _boxStyle);
            GUILayout.BeginArea(new Rect(_panelRect.x + 10f, _panelRect.y + 8f, _panelRect.width - 20f, _panelRect.height - 16f));

            GUILayout.BeginHorizontal();
            GUILayout.Label("Wolf Shader Look-Dev Studio (Модульный)", _headerStyle);
            if (GUILayout.Button("Скрыть (Tab)", GUILayout.Width(100f)))
            {
                _panelVisible = false;
            }
            GUILayout.EndHorizontal();

            float camDist = _orbitCamera.CurrentDistance;
            GUILayout.Label($"Камера: {camDist:0.0} м | Аним: {_activeAnimLabel} | 1/2/3: фокус | F: удар | B: кровь");
            GUILayout.Label("ЛКМ/ПКМ: орбита | СКМ: сдвиг | Колесо: зум | Space: пауза");

            _scrollPos = GUILayout.BeginScrollView(_scrollPos, false, true, GUIStyle.none, GUI.skin.verticalScrollbar);

            DrawModularShaderSelectorSection();
            DrawCameraPresetsSection();
            DrawAnimationSection();
            DrawLightingSection();
            DrawParametersSection();
            DrawVfxAndSaveSection();

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawModularShaderSelectorSection()
        {
            GUILayout.Space(6f);
            GUILayout.Label("1. Модульный выбор шейдеров", _headerStyle);

            GUILayout.BeginHorizontal();
            if (DrawToggleButton("3 волка (Сравнить любые 3)", _compareTrioMode))
            {
                _compareTrioMode = true;
                ApplyTrioVisibility();
                ApplyRendererMaterials();
                _orbitCamera.SetView(new Vector3(0f, 0.72f, 0f), 5.6f, 180f, 15f);
            }
            if (DrawToggleButton("Соло (1 волк крупно)", !_compareTrioMode))
            {
                _compareTrioMode = false;
                ApplyTrioVisibility();
                ApplyRendererMaterials();
                _orbitCamera.SetView(new Vector3(0f, 0.72f, 0f), 3.0f, 148f, 14f);
            }
            GUILayout.EndHorizontal();

            if (_compareTrioMode)
            {
                if (DrawPresetCycleRow("1 (Левый):", ref _leftPresetIndex)) ApplyRendererMaterials();
                if (DrawPresetCycleRow("2 (Центр):", ref _centerPresetIndex)) ApplyRendererMaterials();
                if (DrawPresetCycleRow("3 (Правый):", ref _rightPresetIndex)) ApplyRendererMaterials();
            }
            else
            {
                // Clean 2-column grid of all modular shader presets
                int count = _shaderPresets.Length;
                for (int i = 0; i < count; i += 2)
                {
                    GUILayout.BeginHorizontal();
                    DrawSoloPresetButton(i);
                    if (i + 1 < count)
                    {
                        DrawSoloPresetButton(i + 1);
                    }
                    GUILayout.EndHorizontal();
                }

                bool newAutoLod = GUILayout.Toggle(_soloAutoLodEnabled, "Авто-LOD по дистанции (вблизи Текстурный Мех ↔ вдали Стилизация)");
                if (newAutoLod != _soloAutoLodEnabled)
                {
                    _soloAutoLodEnabled = newAutoLod;
                    ApplyRendererMaterials();
                }

                if (_soloAutoLodEnabled)
                {
                    _lodSwitchDistance = DrawSlider("Порог LOD (м)", _lodSwitchDistance, 6f, 26f);
                    int activeIdx = GetActiveSoloPresetIndex();
                    GUILayout.Label($"Сейчас активен: {_shaderPresets[activeIdx].DisplayName} ({_shaderPresets[activeIdx].PassBadge})");
                }
            }
        }

        private bool DrawPresetCycleRow(string slotLabel, ref int presetIndex)
        {
            WolfShaderPresetEntry entry = _shaderPresets[ClampPresetIndex(presetIndex)];
            bool changed = false;

            GUILayout.BeginHorizontal();
            GUILayout.Label(slotLabel, GUILayout.Width(76f));
            if (GUILayout.Button("<", GUILayout.Width(28f)))
            {
                presetIndex = ClampPresetIndex(presetIndex - 1);
                changed = true;
            }
            GUILayout.Label($"{entry.DisplayName} [{entry.PassBadge}]");
            if (GUILayout.Button(">", GUILayout.Width(28f)))
            {
                presetIndex = ClampPresetIndex(presetIndex + 1);
                changed = true;
            }
            GUILayout.EndHorizontal();
            return changed;
        }

        private void DrawSoloPresetButton(int index)
        {
            WolfShaderPresetEntry entry = _shaderPresets[index];
            bool isSelected = !_soloAutoLodEnabled && _soloPresetIndex == index;
            if (DrawToggleButton($"{entry.DisplayName} ({entry.PassBadge})", isSelected))
            {
                _soloAutoLodEnabled = false;
                _soloPresetIndex = index;
                ApplyRendererMaterials();
            }
        }

        private void DrawCameraPresetsSection()
        {
            GUILayout.Space(6f);
            GUILayout.Label("2. Ракурсы камеры", _headerStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Морда 1.3м")) _orbitCamera.SetView(new Vector3(0f, 0.85f, 0.55f), 1.35f, 152f, 12f);
            if (GUILayout.Button("Сбоку 2.8м")) _orbitCamera.SetView(new Vector3(0f, 0.72f, 0f), 2.85f, 118f, 14f);
            if (GUILayout.Button("RTS 18м")) _orbitCamera.SetView(new Vector3(0f, 0.5f, 0f), 18.0f, 180f, 48f);
            if (GUILayout.Button("Сброс (R)")) _orbitCamera.ResetView();
            GUILayout.EndHorizontal();
        }

        private void DrawAnimationSection()
        {
            GUILayout.Space(6f);
            GUILayout.Label("3. Анимация и подиум", _headerStyle);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Idle")) PlayAnimationState(GameConstants.AnimatorStates.Wait, "Idle", false, 0f);
            if (GUILayout.Button("Walk")) PlayAnimationState(GameConstants.AnimatorStates.Locomotion, "Walk", true, 0.33f);
            if (GUILayout.Button("Trot")) PlayAnimationState(GameConstants.AnimatorStates.Locomotion, "Trot", true, 0.66f);
            if (GUILayout.Button("Run")) PlayAnimationState(GameConstants.AnimatorStates.Locomotion, "Run", true, 1.0f);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Attack")) PlayAnimationState(GameConstants.AnimatorStates.AttackShort, "Attack", false, 0f);
            if (GUILayout.Button("Howl")) PlayAnimationState(GameConstants.AnimatorStates.Howling, "Howl", false, 0f);
            if (GUILayout.Button("Eat")) PlayAnimationState(GameConstants.AnimatorStates.EatLoop, "Eat", false, 0f);
            if (GUILayout.Button("Sleep")) PlayAnimationState(GameConstants.AnimatorStates.WaitRandomD, "Sleep", false, 0f);
            if (GUILayout.Button("Dead")) PlayAnimationState(GameConstants.AnimatorStates.Dead, "Dead", false, 0f);
            GUILayout.EndHorizontal();

            float newSpeed = DrawSlider("Скорость анимации", _animationSpeed, 0f, 1.6f);
            if (Mathf.Abs(newSpeed - _animationSpeed) > 0.001f)
            {
                _animationSpeed = newSpeed;
                ApplyAnimatorSpeed();
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_animationPaused ? "Продолжить (Space)" : "Пауза (Space)"))
            {
                _animationPaused = !_animationPaused;
                ApplyAnimatorSpeed();
            }
            _rotateTurntable = GUILayout.Toggle(_rotateTurntable, "Крутить подиум");
            GUILayout.EndHorizontal();
        }

        private void DrawLightingSection()
        {
            GUILayout.Space(6f);
            GUILayout.Label("4. Освещение", _headerStyle);

            GUILayout.BeginHorizontal();
            if (DrawToggleButton("День", _lightingPreset == LightingPreset.WinterDay)) ApplyLightingPreset(LightingPreset.WinterDay);
            if (DrawToggleButton("Закат", _lightingPreset == LightingPreset.GoldenSunset)) ApplyLightingPreset(LightingPreset.GoldenSunset);
            if (DrawToggleButton("Ночь", _lightingPreset == LightingPreset.MoonlitNight)) ApplyLightingPreset(LightingPreset.MoonlitNight);
            if (DrawToggleButton("Студия", _lightingPreset == LightingPreset.NeutralStudio)) ApplyLightingPreset(LightingPreset.NeutralStudio);
            GUILayout.EndHorizontal();

            float newAzimuth = DrawSlider("Солнце: азимут (°)", _sunAzimuthDeg, -180f, 180f);
            float newElevation = DrawSlider("Солнце: высота (°)", _sunElevationDeg, 5f, 85f);
            if (Mathf.Abs(newAzimuth - _sunAzimuthDeg) > 0.01f || Mathf.Abs(newElevation - _sunElevationDeg) > 0.01f)
            {
                _sunAzimuthDeg = newAzimuth;
                _sunElevationDeg = newElevation;
                ApplySunAngles();
            }

            _rotateSun = GUILayout.Toggle(_rotateSun, "Авто-вращение солнца");
        }

        private void DrawParametersSection()
        {
            GUILayout.Space(6f);
            GUILayout.Label("5. Окрас, Стилизация, Мех и Состояния", _headerStyle);

            bool changed = false;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Базовый")) { _coatTint = CoatTintBase; _alphaGlow = 0f; changed = true; }
            if (GUILayout.Button("Вожак Альфа")) { _coatTint = CoatTintAlpha; _alphaGlow = 0.85f; changed = true; }
            if (GUILayout.Button("Полярный")) { _coatTint = CoatTintArctic; _alphaGlow = 0f; changed = true; }
            if (GUILayout.Button("Лесной бурый")) { _coatTint = CoatTintTimber; _alphaGlow = 0f; changed = true; }
            GUILayout.EndHorizontal();

            // Stylized Art & NormalMap Coat controls
            changed |= SliderChecked("Глубина шерсти (Стиль)", ref _furDepthStrength, 0.0f, 1.0f);
            changed |= SliderChecked("Рельеф шкуры (NormalMap)", ref _coatNormalStrength, 0.0f, 2.0f);
            changed |= SliderChecked("Масштаб прядей (NormalMap)", ref _coatTexScale, 1.5f, 8.0f);
            changed |= SliderChecked("Шёлковый отлив (Kajiya)", ref _anisoStrength, 0.0f, 0.70f);
            changed |= SliderChecked("Контур силуэта (Outline)", ref _outlineWidth, 0.0f, 0.012f);
            changed |= SliderChecked("Мягкость теней (Ramp)", ref _rampSoftness, 0.03f, 0.50f);
            changed |= SliderChecked("Контровой Rim-свет", ref _rimIntensity, 0f, 1.4f);

            // Realistic 32-Shell + Fins controls
            GUILayout.Space(4f);
            changed |= SliderChecked("Длина меха (Shells, м)", ref _furLength, 0.0f, 0.085f);
            changed |= SliderChecked("Плотность волосков (тайл/м)", ref _furTexScale, 1.8f, 12.0f);
            changed |= SliderChecked("Толщина волосков", ref _furThickness, 0.50f, 1.60f);
            changed |= SliderChecked("Глубина корней (AO Curve)", ref _furAttenuation, 0.4f, 2.8f);
            changed |= SliderChecked("Яркость у кожи (AO Bias)", ref _furOcclusionBias, 0.04f, 0.45f);
            changed |= SliderChecked("Кривизна прогиба (h^N)", ref _furCurvature, 1.0f, 4.0f);
            changed |= SliderChecked("Зачёс назад (Comb)", ref _furComb, 0f, 1.5f);
            changed |= SliderChecked("Прогиб гравитации", ref _furGravity, 0f, 1.0f);
            changed |= SliderChecked("Силуэтные плавники (Fins)", ref _finLength, 0.0f, 0.085f);
            changed |= SliderChecked("Плотность плавников", ref _finAlpha, 0.0f, 1.0f);
            changed |= SliderChecked("Контраст волосков", ref _furStrandContrast, 0f, 1f);

            // Weather & Gameplay states
            GUILayout.Space(4f);
            changed |= SliderChecked("Иней / снежная шапка", ref _frostAmount, 0f, 1f);
            changed |= SliderChecked("Порог инея (Up Min)", ref _frostNormalMin, 0.15f, 0.84f);
            changed |= SliderChecked("Кровь на шерсти (0..100%)", ref _bloodAmount, 0f, 1f);
            changed |= SliderChecked("Свежесть крови (алая→бурая)", ref _bloodFreshness, 0f, 1f);
            _autoFadeBlood = GUILayout.Toggle(_autoFadeBlood, "Авто-высыхание и исчезновение крови со временем");
            changed |= SliderChecked("Аура Вожака (AlphaGlow)", ref _alphaGlow, 0f, 1f);
            changed |= SliderChecked("Тёмный стресс (DarkStress)", ref _darkStress, 0f, 1f);

            if (changed)
            {
                ApplyShaderParameters();
            }
        }

        private void DrawVfxAndSaveSection()
        {
            GUILayout.Space(6f);
            GUILayout.Label("6. Игровые тесты и сохранение", _headerStyle);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Тест удара! (F)"))
            {
                _hitFlash = 1f;
                PushPerInstanceMpb();
            }
            if (GUILayout.Button("Брызги крови! (B)"))
            {
                TriggerBloodSplash();
            }
            if (GUILayout.Button("Новый узор крови"))
            {
                RandomizeAllBloodSeeds();
                PushPerInstanceMpb();
            }
            if (GUILayout.Button("Смыть всё"))
            {
                ClearBloodAndDecals();
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Сбросить ползунки"))
            {
                ResetShaderDefaults();
            }
#if UNITY_EDITOR
            if (GUILayout.Button("Сохранить в .mat"))
            {
                SaveCurrentSettingsToMaterialAssets();
            }
#endif
            GUILayout.EndHorizontal();

            if (_saveFeedbackTimer > 0f && !string.IsNullOrEmpty(_saveFeedbackMessage))
            {
                GUILayout.Label(_saveFeedbackMessage);
            }
        }

        private void ResetShaderDefaults()
        {
            _coatTint = CoatTintBase;
            _furLength = 0.042f;
            _furDepthStrength = 0.52f;
            _furTexScale = 5.0f;
            _coatNormalStrength = 1.15f;
            _coatTexScale = 3.4f;
            _anisoStrength = 0.24f;
            _furThickness = 1.08f;
            _furAttenuation = 1.45f;
            _furOcclusionBias = 0.28f;
            _furCurvature = 2.6f;
            _finLength = 0.046f;
            _finAlpha = 0.72f;
            _furDensity = 290f;
            _furTaper = 0.84f;
            _furSoftness = 0.12f;
            _furAo = 0.42f;
            _furComb = 0.88f;
            _furStrandContrast = 0.46f;
            _furGravity = 0.36f;
            _furWindStrength = 0.04f;
            _outlineWidth = 0.0035f;
            _rampSoftness = 0.24f;
            _rimIntensity = 0.26f;
            _lightWrap = 0.46f;
            _frostAmount = 0.22f;
            _frostNormalMin = 0.54f;
            _bloodAmount = 0f;
            _bloodFreshness = 1f;
            _alphaGlow = 0f;
            _darkStress = 0f;
            _hitFlash = 0f;
            ApplyShaderParameters();
        }

#if UNITY_EDITOR
        private void SaveCurrentSettingsToMaterialAssets()
        {
            for (int i = 0; i < _shaderPresets.Length; i++)
            {
                if (!_shaderPresets[i].SupportsDynamicParams || _shaderPresets[i].BodyMaterial == null)
                {
                    continue;
                }

                Material asset = _shaderPresets[i].BodyMaterial;
                ApplyParamsToMaterial(asset);
                if (asset.HasProperty(FrostAmountId)) asset.SetFloat(FrostAmountId, _frostAmount);
                if (asset.HasProperty(BloodAmountId)) asset.SetFloat(BloodAmountId, 0f);
                if (asset.HasProperty(AlphaGlowId)) asset.SetFloat(AlphaGlowId, 0f);
                if (asset.HasProperty(HitFlashId)) asset.SetFloat(HitFlashId, 0f);
                if (asset.HasProperty(DarkStressId)) asset.SetFloat(DarkStressId, 0f);
                EditorUtility.SetDirty(asset);
            }

            AssetDatabase.SaveAssets();
            _saveFeedbackMessage = "Настройки сохранены во все модульные .mat материалы!";
            _saveFeedbackTimer = 3.5f;
        }
#endif

        private static bool DrawToggleButton(string label, bool active)
        {
            Color prevBg = GUI.backgroundColor;
            if (active)
            {
                GUI.backgroundColor = new Color(0.38f, 0.72f, 0.98f, 1f);
            }

            bool clicked = GUILayout.Button(label);
            GUI.backgroundColor = prevBg;
            return clicked;
        }

        private static float DrawSlider(string label, float value, float min, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{label}: {value:0.00}", GUILayout.Width(226f));
            float result = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.EndHorizontal();
            return result;
        }

        private static bool SliderChecked(string label, ref float value, float min, float max)
        {
            float updated = DrawSlider(label, value, min, max);
            if (Mathf.Abs(updated - value) > 0.0005f)
            {
                value = updated;
                return true;
            }
            return false;
        }
    }
}
