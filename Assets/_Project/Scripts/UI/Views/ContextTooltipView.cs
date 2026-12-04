using TMPro;
using UnityEngine;
using WolfPack.Commands;

namespace WolfPack.UI.Views
{
    public sealed class ContextTooltipView : MonoBehaviour
    {
        [SerializeField] private RectTransform _tooltipRoot;
        [SerializeField] private TMP_Text _labelText;
        [SerializeField] private Vector2 _cursorOffset = new Vector2(18f, -18f);

        private string _lastLabel;

        private void Awake()
        {
            if (_tooltipRoot != null)
            {
                _tooltipRoot.gameObject.SetActive(false);
            }
        }

        public void SetPreview(ContextCommandPreview preview)
        {
            if (_tooltipRoot == null)
            {
                return;
            }

            if (_tooltipRoot.gameObject.activeSelf != preview.IsVisible)
            {
                _tooltipRoot.gameObject.SetActive(preview.IsVisible);
            }

            if (!preview.IsVisible)
            {
                return;
            }

            _tooltipRoot.position = preview.ScreenPosition + _cursorOffset;

            if (_labelText != null)
            {
                if (_lastLabel != preview.Label)
                {
                    _lastLabel = preview.Label;
                    _labelText.text = preview.Label;
                }

                _labelText.color = preview.AccentColor;
            }
        }
    }
}
