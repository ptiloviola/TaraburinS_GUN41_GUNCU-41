using UnityEngine;

namespace WolfPack.UI.Views
{
    public sealed class SelectionBoxView : MonoBehaviour
    {
        [SerializeField] private RectTransform _boxRectTransform;
        [SerializeField] private Canvas _rootCanvas;

        private void Awake()
        {
            if (_rootCanvas == null)
            {
                _rootCanvas = GetComponentInParent<Canvas>();
            }

            if (_boxRectTransform != null)
            {
                _boxRectTransform.gameObject.SetActive(false);
            }
        }

        public void SetBox(bool visible, Rect screenRect)
        {
            if (_boxRectTransform == null)
            {
                return;
            }

            if (_boxRectTransform.gameObject.activeSelf != visible)
            {
                _boxRectTransform.gameObject.SetActive(visible);
            }

            if (!visible)
            {
                return;
            }

            float scaleFactor = _rootCanvas != null && _rootCanvas.scaleFactor > 0.001f
                ? _rootCanvas.scaleFactor
                : 1f;

            _boxRectTransform.position = new Vector2(screenRect.xMin, screenRect.yMin);
            _boxRectTransform.sizeDelta = new Vector2(screenRect.width / scaleFactor, screenRect.height / scaleFactor);
        }
    }
}
