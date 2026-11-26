using System;
using Models.Interfaces;
using UnityEngine;

namespace Views
{
    [RequireComponent(typeof(CircleCollider2D))]
    public sealed class BonusView : MonoBehaviour
    {
        [SerializeField] private GameObject _starVisual;
        [SerializeField] private GameObject _hearthVisual;

        private Bonuses _bonusType;
        private Action<Bonuses> _onCollected;
        private bool _isCollected;

        public void Setup(Bonuses bonusType, Vector2 position, Action<Bonuses> onCollected)
        {
            _bonusType = bonusType;
            _onCollected = onCollected;
            _isCollected = false;

            transform.position = position;

            if (_starVisual != null)
            {
                _starVisual.SetActive(bonusType == Bonuses.Star);
            }

            if (_hearthVisual != null)
            {
                _hearthVisual.SetActive(bonusType == Bonuses.Hearth);
            }

            gameObject.SetActive(true);
        }

        public void Hide()
        {
            _isCollected = true;
            gameObject.SetActive(false);
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (_isCollected)
            {
                return;
            }

            _isCollected = true;
            gameObject.SetActive(false);
            _onCollected?.Invoke(_bonusType);
        }
    }
}
