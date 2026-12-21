using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace WolfPack.Units
{
    public enum WolfShaderStyle
    {
        AutoLodAnisoAndFur = 0,
        AutoLodStylizedAndFur = 1,
        AnisoCoatOnly = 2,
        StylizedArtOnly = 3,
        OriginalFbx = 4
    }

    /// <summary>
    /// Humble View coat &amp; shader LOD controller (0 ECS refs, 0 GC).
    /// Manages MaterialPropertyBlock caching (unique per-wolf _BloodSeed, coat tint, Alpha aura,
    /// HitFlash, DarkStress, frost, combing direction) and distance-based Shader + Eye LOD switching.
    /// </summary>
    public sealed class WolfCoatVisual : MonoBehaviour
    {
        private static readonly int FurTintId = Shader.PropertyToID("_FurTint");
        private static readonly int FrostAmountId = Shader.PropertyToID("_FrostAmount");
        private static readonly int BloodAmountId = Shader.PropertyToID("_BloodAmount");
        private static readonly int BloodFreshnessId = Shader.PropertyToID("_BloodFreshness");
        private static readonly int BloodSeedId = Shader.PropertyToID("_BloodSeed");
        private static readonly int AlphaGlowId = Shader.PropertyToID("_AlphaGlow");
        private static readonly int HitFlashId = Shader.PropertyToID("_HitFlash");
        private static readonly int DarkStressId = Shader.PropertyToID("_DarkStress");
        private static readonly int WolfBackDirId = Shader.PropertyToID("_WolfBackDir");

        private static readonly Color AlphaCoatTint = new Color(0.56f, 0.60f, 0.68f, 1f);

        [SerializeField] private SkinnedMeshRenderer _bodyRenderer;
        [SerializeField] private SkinnedMeshRenderer _eyeRenderer;
        [SerializeField] private Material _anisoCoatMaterial;
        [SerializeField] private Material _stylizedArtMaterial;
        [SerializeField] private Material _realisticFurMaterial;
        [SerializeField] private Material _originalBodyMaterial;
        [SerializeField] private Material _wolfEyeMaterial;
        [SerializeField] private Material _originalEyeMaterial;

        private MaterialPropertyBlock _mpb;
        private Color _baseIndividualTint = Color.white;
        private Vector4 _bloodSeed = new Vector4(0f, 0f, 1f, 0f);

        private Material _lastAppliedBodyMat;
        private bool _lastEyeEnabled = true;
        private bool _lastUseCustomEye;
        private bool _hasAppliedMpb;
        private bool _lastIsAlpha;
        private float _lastBloodAmount;
        private float _lastBloodFreshness;
        private float _lastHitFlash;
        private float _lastDarkStress;
        private float _lastFrostAmount;
        private Vector3 _lastBackDir;

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();

            if (_eyeRenderer != null)
            {
                // Eyes must never cast 500+ unnecessary shadow draw calls or probe lookups
                _eyeRenderer.shadowCastingMode = ShadowCastingMode.Off;
                _eyeRenderer.receiveShadows = false;
                _eyeRenderer.lightProbeUsage = LightProbeUsage.Off;
                _eyeRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
        }

        public void InitializeCoat(System.Random rng, float coatVariation)
        {
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            // Subtle natural individual coat variation so a 500-wolf pack doesn't look like clones
            float v = Mathf.Clamp(coatVariation, -1f, 1f);
            float brightness = 1f + v * 0.11f;
            float warmth = v * 0.045f;
            _baseIndividualTint = new Color(
                Mathf.Clamp(brightness + warmth, 0.78f, 1.16f),
                Mathf.Clamp(brightness, 0.78f, 1.16f),
                Mathf.Clamp(brightness - warmth * 0.8f, 0.78f, 1.18f),
                1f);

            if (rng != null)
            {
                float ox = (float)(rng.NextDouble() * 14.0 - 7.0);
                float oy = (float)(rng.NextDouble() * 14.0 - 7.0);
                float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
                _bloodSeed = new Vector4(ox, oy, Mathf.Cos(angle), Mathf.Sin(angle));
            }
            else
            {
                _bloodSeed = new Vector4(0f, 0f, 1f, 0f);
            }

            _hasAppliedMpb = false;
            _lastAppliedBodyMat = null;
        }

        public void ResetCoat()
        {
            _hasAppliedMpb = false;
            _lastBloodAmount = 0f;
            _lastBloodFreshness = 1f;
            _lastHitFlash = 0f;
            _lastDarkStress = 0f;
        }

        public void SyncCoatAndLod(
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
            if (_bodyRenderer == null)
            {
                return;
            }

            Material targetBodyMat;
            bool supportsMpb = true;
            bool useCustomEye = true;

            switch (style)
            {
                case WolfShaderStyle.AutoLodAnisoAndFur:
                    targetBodyMat = (useHeroFurLod && _realisticFurMaterial != null)
                        ? _realisticFurMaterial
                        : (_anisoCoatMaterial != null ? _anisoCoatMaterial : _originalBodyMaterial);
                    break;
                case WolfShaderStyle.AutoLodStylizedAndFur:
                    targetBodyMat = (useHeroFurLod && _realisticFurMaterial != null)
                        ? _realisticFurMaterial
                        : (_stylizedArtMaterial != null ? _stylizedArtMaterial : _originalBodyMaterial);
                    break;
                case WolfShaderStyle.AnisoCoatOnly:
                    targetBodyMat = _anisoCoatMaterial != null ? _anisoCoatMaterial : _originalBodyMaterial;
                    break;
                case WolfShaderStyle.StylizedArtOnly:
                    targetBodyMat = _stylizedArtMaterial != null ? _stylizedArtMaterial : _originalBodyMaterial;
                    break;
                case WolfShaderStyle.OriginalFbx:
                default:
                    targetBodyMat = _originalBodyMaterial;
                    supportsMpb = false;
                    useCustomEye = false;
                    break;
            }

            bool materialChanged = targetBodyMat != null && targetBodyMat != _lastAppliedBodyMat;
            if (materialChanged)
            {
                _lastAppliedBodyMat = targetBodyMat;
                _bodyRenderer.sharedMaterial = targetBodyMat;
                if (!supportsMpb)
                {
                    _bodyRenderer.SetPropertyBlock(null);
                    _hasAppliedMpb = false;
                }
            }

            if (_eyeRenderer != null)
            {
                if (_lastEyeEnabled != showEyes)
                {
                    _lastEyeEnabled = showEyes;
                    _eyeRenderer.enabled = showEyes;
                }

                if (showEyes && (_lastUseCustomEye != useCustomEye || materialChanged))
                {
                    _lastUseCustomEye = useCustomEye;
                    Material eyeMat = useCustomEye && _wolfEyeMaterial != null ? _wolfEyeMaterial : _originalEyeMaterial;
                    if (eyeMat != null)
                    {
                        _eyeRenderer.sharedMaterial = eyeMat;
                    }
                }
            }

            if (!supportsMpb)
            {
                return;
            }

            bool needsBackDirUpdate = useHeroFurLod || style == WolfShaderStyle.AnisoCoatOnly || style == WolfShaderStyle.AutoLodAnisoAndFur;
            bool backDirChanged = needsBackDirUpdate && (worldBackDir - _lastBackDir).sqrMagnitude > 0.02f;

            if (!_hasAppliedMpb
                || materialChanged
                || _lastIsAlpha != isAlpha
                || backDirChanged
                || Mathf.Abs(bloodAmount - _lastBloodAmount) > 0.012f
                || Mathf.Abs(bloodFreshness - _lastBloodFreshness) > 0.025f
                || Mathf.Abs(hitFlash - _lastHitFlash) > 0.02f
                || Mathf.Abs(darkStressNorm - _lastDarkStress) > 0.02f
                || Mathf.Abs(frostAmount - _lastFrostAmount) > 0.02f)
            {
                _hasAppliedMpb = true;
                _lastIsAlpha = isAlpha;
                _lastBloodAmount = bloodAmount;
                _lastBloodFreshness = bloodFreshness;
                _lastHitFlash = hitFlash;
                _lastDarkStress = darkStressNorm;
                _lastFrostAmount = frostAmount;
                if (needsBackDirUpdate)
                {
                    _lastBackDir = worldBackDir;
                }

                Color tint = isAlpha ? AlphaCoatTint : _baseIndividualTint;
                _mpb.Clear();
                _mpb.SetColor(FurTintId, tint);
                _mpb.SetFloat(FrostAmountId, frostAmount);
                _mpb.SetFloat(BloodAmountId, bloodAmount);
                _mpb.SetFloat(BloodFreshnessId, bloodFreshness);
                _mpb.SetVector(BloodSeedId, _bloodSeed);
                _mpb.SetFloat(AlphaGlowId, isAlpha ? 0.72f : 0f);
                _mpb.SetFloat(HitFlashId, hitFlash);
                _mpb.SetFloat(DarkStressId, darkStressNorm);
                _mpb.SetVector(WolfBackDirId, new Vector4(worldBackDir.x, worldBackDir.y, worldBackDir.z, 0f));
                _bodyRenderer.SetPropertyBlock(_mpb);
            }
        }
    }
}
