using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WolfPack.UI.Views
{
    /// <summary>
    /// Lightweight Passive MVP screen-space context menu shown on RMB over Burger-Mushrooms, Sheep, or Corpses (P0.2).
    /// </summary>
    public sealed class ContextActionMenuView : MonoBehaviour
    {
        [SerializeField] private RectTransform _panelRect;
        [SerializeField] private TMP_Text _titleText;
        [SerializeField] private Button _eatButton;
        [SerializeField] private TMP_Text _eatButtonText;
        [SerializeField] private Button _carryButton;
        [SerializeField] private TMP_Text _carryButtonText;

        public event Action OnEatClicked;
        public event Action OnCarryClicked;

        public bool IsVisible => _panelRect != null && _panelRect.gameObject.activeSelf;

        private void Awake()
        {
            Hide();
        }

        private void OnEnable()
        {
            if (_eatButton != null) _eatButton.onClick.AddListener(HandleEatClicked);
            if (_carryButton != null) _carryButton.onClick.AddListener(HandleCarryClicked);
        }

        private void OnDisable()
        {
            if (_eatButton != null) _eatButton.onClick.RemoveListener(HandleEatClicked);
            if (_carryButton != null) _carryButton.onClick.RemoveListener(HandleCarryClicked);
        }

        public void ShowAtScreenPosition(
            Vector2 screenPos,
            string title,
            string eatLabel,
            bool showCarry,
            string carryLabel = "Нести в Логово")
        {
            if (_panelRect == null)
            {
                return;
            }

            if (_titleText != null) _titleText.text = title;
            if (_eatButtonText != null) _eatButtonText.text = eatLabel;
            if (_carryButton != null) _carryButton.gameObject.SetActive(showCarry);
            if (_carryButtonText != null) _carryButtonText.text = carryLabel;

            float clampedX = Mathf.Clamp(screenPos.x + 12f, 12f, Mathf.Max(20f, Screen.width - 230f));
            float clampedY = Mathf.Clamp(screenPos.y - 8f, 110f, Mathf.Max(120f, Screen.height - 16f));
            _panelRect.position = new Vector3(clampedX, clampedY, 0f);
            _panelRect.gameObject.SetActive(true);
        }

        public void Hide()
        {
            if (_panelRect != null)
            {
                _panelRect.gameObject.SetActive(false);
            }
        }

        private void HandleEatClicked()
        {
            Hide();
            OnEatClicked?.Invoke();
        }

        private void HandleCarryClicked()
        {
            Hide();
            OnCarryClicked?.Invoke();
        }
    }
}
