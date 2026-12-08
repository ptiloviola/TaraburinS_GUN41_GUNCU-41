using System;
using UnityEngine;
using WolfPack.Infrastructure.Pooling;

namespace WolfPack.Units.Vfx
{
    public sealed class GroundDecalView : MonoBehaviour, IPoolableEntity
    {
        private const float FadeOutDuration = 3.5f;
        private static readonly int ColorPropId = Shader.PropertyToID("_Color");

        [SerializeField] private MeshRenderer _meshRenderer;

        private MaterialPropertyBlock _mpb;
        private Action<GroundDecalView> _onExpired;
        private Color _baseColor;
        private Color _lastAppliedColor;
        private bool _hasAppliedColor;
        private Vector2 _startScale;
        private Vector2 _targetScale;
        private float _startDelay;
        private float _growDuration;
        private float _totalLifetime;
        private float _elapsed;
        private bool _isActive;
        private bool _isSmearSource;
        private int _remainingSmearPickups;
        private Vector3 _cachedWorldPosition;
        private float _cachedRadius;

        public bool IsActive => _isActive;
        public bool IsSmearSource => _isSmearSource;
        public Color BaseColor => _baseColor;
        public Vector3 CachedWorldPosition => _cachedWorldPosition;
        public float CachedRadius => _cachedRadius;
        public float CurrentRadius => _cachedRadius;

        private void Awake()
        {
            if (_meshRenderer == null)
            {
                _meshRenderer = GetComponentInChildren<MeshRenderer>();
            }

            if (_meshRenderer != null)
            {
                _meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _meshRenderer.receiveShadows = false;
            }

            _mpb = new MaterialPropertyBlock();
        }

        public void Activate(
            Color color,
            float startScale,
            float targetScale,
            float aspectRatio,
            float growDuration,
            float lifetimeSeconds,
            Action<GroundDecalView> onExpired,
            float startDelay = 0f,
            bool isSmearSource = true,
            int maxSmearPickups = 6)
        {
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            float aspect = Mathf.Clamp(aspectRatio, 0.50f, 1.90f);
            float start = Mathf.Max(0.05f, startScale);
            float target = Mathf.Max(start, targetScale);

            _baseColor = color;
            _startScale = new Vector2(start * aspect, start / aspect);
            _targetScale = new Vector2(target * aspect, target / aspect);
            _startDelay = Mathf.Max(0f, startDelay);
            _growDuration = Mathf.Max(0.08f, growDuration);
            _totalLifetime = Mathf.Max(_startDelay + _growDuration + FadeOutDuration, lifetimeSeconds);
            _elapsed = 0f;
            _onExpired = onExpired;
            _isSmearSource = isSmearSource && maxSmearPickups > 0;
            _remainingSmearPickups = _isSmearSource ? maxSmearPickups : 0;
            _isActive = true;
            _cachedWorldPosition = transform.position;

            if (_startDelay > 0.01f)
            {
                transform.localScale = Vector3.zero;
                _cachedRadius = 0f;
                Color hidden = _baseColor;
                hidden.a = 0f;
                ApplyColor(hidden);
            }
            else
            {
                transform.localScale = new Vector3(_startScale.x, _startScale.y, 1f);
                _cachedRadius = Mathf.Max(_startScale.x, _startScale.y) * 0.42f;
                ApplyColor(_baseColor);
            }
        }

        public void OnSpawned()
        {
            _isActive = false;
            _isSmearSource = false;
            _remainingSmearPickups = 0;
            _hasAppliedColor = false;
            _elapsed = 0f;
            _startDelay = 0f;
            _onExpired = null;
        }

        public void OnDespawned()
        {
            _isActive = false;
            _isSmearSource = false;
            _remainingSmearPickups = 0;
            _hasAppliedColor = false;
            _elapsed = 0f;
            _startDelay = 0f;
            _onExpired = null;
        }

        public void ConsumeSmearPickup()
        {
            if (!_isSmearSource)
            {
                return;
            }

            _remainingSmearPickups--;
            if (_remainingSmearPickups <= 0)
            {
                _remainingSmearPickups = 0;
                _isSmearSource = false;
            }
        }

        // Centralized tick invoked by PackVfxService.Tick() (zero per-decal Update overhead)
        public bool TickDecal(float deltaTime)
        {
            if (!_isActive)
            {
                return false;
            }

            _elapsed += deltaTime;

            if (_elapsed < _startDelay)
            {
                return true;
            }

            float activeTime = _elapsed - _startDelay;

            // Smooth visible viscous spread (steady, clearly noticeable outward ooze)
            if (activeTime <= _growDuration)
            {
                float t = Mathf.Clamp01(activeTime / _growDuration);
                float eased = t * t * (3f - 2f * t);
                eased = Mathf.Lerp(t, eased, 0.55f);
                Vector2 current = Vector2.Lerp(_startScale, _targetScale, eased);
                transform.localScale = new Vector3(current.x, current.y, 1f);
                _cachedRadius = Mathf.Max(current.x, current.y) * 0.42f;

                // Softly fade in over the first 0.35s after delay so death pools emerge organically under the body
                if (_startDelay > 0.01f && activeTime < 0.35f)
                {
                    Color emerging = _baseColor;
                    emerging.a = _baseColor.a * Mathf.Clamp01(activeTime / 0.35f);
                    ApplyColor(emerging);
                }
                else if (_startDelay > 0.01f)
                {
                    ApplyColor(_baseColor);
                }
            }
            else if (Mathf.Abs(transform.localScale.x - _targetScale.x) > 0.002f)
            {
                transform.localScale = new Vector3(_targetScale.x, _targetScale.y, 1f);
                _cachedRadius = Mathf.Max(_targetScale.x, _targetScale.y) * 0.42f;
                ApplyColor(_baseColor);
            }

            // Smooth fade-out at end of lifetime
            float remaining = _totalLifetime - _elapsed;
            if (remaining <= 0f)
            {
                _isActive = false;
                Action<GroundDecalView> cb = _onExpired;
                _onExpired = null;
                cb?.Invoke(this);
                return false;
            }

            if (remaining < FadeOutDuration)
            {
                float alphaScale = Mathf.Clamp01(remaining / FadeOutDuration);
                Color faded = _baseColor;
                faded.a = _baseColor.a * alphaScale;
                ApplyColor(faded);
            }

            return true;
        }

        private void ApplyColor(Color color)
        {
            if (_meshRenderer == null)
            {
                return;
            }

            if (_hasAppliedColor
                && Mathf.Abs(color.r - _lastAppliedColor.r) < 0.002f
                && Mathf.Abs(color.g - _lastAppliedColor.g) < 0.002f
                && Mathf.Abs(color.b - _lastAppliedColor.b) < 0.002f
                && Mathf.Abs(color.a - _lastAppliedColor.a) < 0.002f)
            {
                return;
            }

            _hasAppliedColor = true;
            _lastAppliedColor = color;
            _mpb.SetColor(ColorPropId, color);
            _meshRenderer.SetPropertyBlock(_mpb);
        }
    }
}
