using System;
using UnityEngine;
using WolfPack.Infrastructure.Pooling;

namespace WolfPack.Units.WorldTargets
{
    public abstract class InteractableTargetBase : MonoBehaviour, IPoolableEntity
    {
        [SerializeField] private float _maxHealth = 100f;
        [SerializeField] private float _interactionRadius = 2.1f;
        [SerializeField] private WorldHealthBarView _healthBarView;

        private float _currentHealth;
        private Action<InteractableTargetBase> _onDepletedCallback;

        public Vector3 Position => transform.position;
        public float MaxHealth => _maxHealth;
        public float CurrentHealth => _currentHealth;
        public float InteractionRadius => _interactionRadius;
        public bool IsDepleted => _currentHealth <= 0f || !gameObject.activeInHierarchy;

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

        public void OnSpawned()
        {
            _currentHealth = _maxHealth;
            UpdateHealthBar();
        }

        public void OnDespawned()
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
