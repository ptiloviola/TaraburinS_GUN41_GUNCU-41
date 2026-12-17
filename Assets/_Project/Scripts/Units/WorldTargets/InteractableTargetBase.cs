using System;
using UnityEngine;
using WolfPack.Infrastructure.Pooling;

namespace WolfPack.Units.WorldTargets
{
    public abstract class InteractableTargetBase : MonoBehaviour, IPoolableEntity
    {
        [SerializeField] private float _maxHealth = 100f;
        [SerializeField] private float _interactionRadius = 2.1f;
        [SerializeField] protected WorldHealthBarView _healthBarView;

        private float _currentHealth;
        private Color _surfaceColor = new Color(0.95f, 0.75f, 0.2f, 1f);
        private Action<InteractableTargetBase> _onDepletedCallback;

        public Vector3 Position => transform.position;
        public float MaxHealth => _maxHealth;
        public float CurrentHealth => _currentHealth;
        public float InteractionRadius => _interactionRadius;
        public Color SurfaceColor => _surfaceColor;
        public bool IsDepleted => _currentHealth <= 0f || !gameObject.activeInHierarchy;

        protected virtual void Awake()
        {
            Renderer meshRenderer = GetComponentInChildren<Renderer>();
            if (meshRenderer != null && meshRenderer.sharedMaterial != null && meshRenderer.sharedMaterial.HasProperty("_Color"))
            {
                _surfaceColor = meshRenderer.sharedMaterial.color;
            }
        }

        public void Initialize(
            Camera sceneCamera,
            float maxHealth,
            float interactionRadius,
            Action<InteractableTargetBase> onDepletedCallback)
        {
            _maxHealth = Mathf.Max(1f, maxHealth);
            _interactionRadius = Mathf.Max(0.5f, interactionRadius);
            _currentHealth = _maxHealth;
            _onDepletedCallback = onDepletedCallback ?? throw new ArgumentNullException(nameof(onDepletedCallback));
            if (_healthBarView != null)
            {
                _healthBarView.SetCamera(sceneCamera);
            }

            UpdateHealthBar();
        }

        public virtual void OnSpawned()
        {
            _currentHealth = _maxHealth;
            UpdateHealthBar();
        }

        public virtual void OnDespawned()
        {
            _currentHealth = 0f;
        }

        public void ApplyInteraction(float amount)
        {
            if (IsDepleted || amount <= 0f)
            {
                return;
            }

            _currentHealth = Mathf.Max(0f, _currentHealth - amount);
            UpdateHealthBar();

            if (_currentHealth <= 0f)
            {
                _onDepletedCallback?.Invoke(this);
            }
        }

        public void SyncHealthBarBillboard(Quaternion cameraRotation)
        {
            if (_healthBarView != null)
            {
                _healthBarView.SyncBillboard(cameraRotation);
            }
        }

        private void UpdateHealthBar()
        {
            if (_healthBarView != null)
            {
                float normalized = _maxHealth > 0f ? _currentHealth / _maxHealth : 0f;
                _healthBarView.SetNormalizedValue(normalized);
            }
        }
    }
}
