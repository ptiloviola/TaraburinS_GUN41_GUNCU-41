using UnityEngine;

namespace WolfPack.Units
{
    public sealed class WolfRankIndicatorView : MonoBehaviour
    {
        private static readonly int ColorPropId = Shader.PropertyToID("_Color");

        private static readonly Color CalmNormalColor = new Color(0.35f, 0.85f, 0.72f, 1f);
        private static readonly Color CalmAlphaColor = new Color(1f, 0.84f, 0.16f, 1f);
        private static readonly Color HungryOrangeColor = new Color(1f, 0.48f, 0.10f, 1f);
        private static readonly Color StarvingRedColor = new Color(0.98f, 0.14f, 0.14f, 1f);

        [SerializeField] private Renderer _cubeRenderer;

        private MaterialPropertyBlock _mpb;
        private Vector3 _baseLocalPosition;
        private Color _lastAppliedColor;
        private bool _hasAppliedColor;
        private float _spinAngle;

        private void Awake()
        {
            if (_cubeRenderer == null)
            {
                _cubeRenderer = GetComponent<Renderer>();
            }

            if (_cubeRenderer != null)
            {
                _cubeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _cubeRenderer.receiveShadows = false;
            }

            _mpb = new MaterialPropertyBlock();
            _baseLocalPosition = transform.localPosition;
        }

        public void UpdateVisual(
            float normalizedDominance,
            bool isAlpha,
            float satietyNormalized,
            bool isDesperatelyHungry,
            float deltaTime)
        {
            if (_cubeRenderer == null)
            {
                return;
            }

            float baseScale = Mathf.Lerp(0.13f, 0.36f, normalizedDominance);
            float pulse = 1f;
            float spinSpeed = Mathf.Lerp(35f, 95f, normalizedDominance);

            Color calmColor = isAlpha ? CalmAlphaColor : CalmNormalColor;
            Color targetColor;

            if (isDesperatelyHungry)
            {
                float wave = 0.5f + 0.5f * Mathf.Sin(Time.time * 9f);
                targetColor = Color.Lerp(HungryOrangeColor, StarvingRedColor, 0.55f + 0.45f * wave);
                pulse = 1f + 0.22f * wave;
                spinSpeed = 220f;
            }
            else if (satietyNormalized < 0.45f)
            {
                float hungerT = 1f - Mathf.Clamp01(satietyNormalized / 0.45f);
                targetColor = Color.Lerp(calmColor, HungryOrangeColor, hungerT);
                spinSpeed += hungerT * 80f;
            }
            else
            {
                targetColor = calmColor;
            }

            _spinAngle = (_spinAngle + spinSpeed * deltaTime) % 360f;
            float bobOffset = Mathf.Sin(Time.time * (isDesperatelyHungry ? 6.5f : 2.5f)) * 0.06f;

            transform.localPosition = _baseLocalPosition + new Vector3(0f, bobOffset, 0f);
            transform.localRotation = Quaternion.Euler(45f, _spinAngle, 45f);
            transform.localScale = Vector3.one * (baseScale * pulse);

            if (!_hasAppliedColor
                || Mathf.Abs(targetColor.r - _lastAppliedColor.r) > 0.004f
                || Mathf.Abs(targetColor.g - _lastAppliedColor.g) > 0.004f
                || Mathf.Abs(targetColor.b - _lastAppliedColor.b) > 0.004f)
            {
                _hasAppliedColor = true;
                _lastAppliedColor = targetColor;
                _mpb.SetColor(ColorPropId, targetColor);
                _cubeRenderer.SetPropertyBlock(_mpb);
            }
        }
    }
}
