using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WolfPack.UI.Views
{
    public sealed class PerformanceOverlayView : MonoBehaviour
    {
        [SerializeField] private GameObject _panelRoot;
        [SerializeField] private TMP_Text _headlineFpsText;
        [SerializeField] private TMP_Text _timingsText;
        [SerializeField] private TMP_Text _engineStatsText;
        [SerializeField] private TMP_Text _benchmarkStatusText;
        [SerializeField] private Button _benchmarkButton;
        [SerializeField] private TMP_Text _benchmarkButtonText;

        private GameObject _motionBannerRoot;
        private Image _motionBannerBackground;
        private TMP_Text _motionBannerText;

        public event Action OnBenchmarkClicked;

        public bool IsVisible => _panelRoot != null && _panelRoot.activeSelf;

        private void OnEnable()
        {
            if (_benchmarkButton != null)
            {
                _benchmarkButton.onClick.AddListener(HandleBenchmarkClicked);
            }
        }

        private void OnDisable()
        {
            if (_benchmarkButton != null)
            {
                _benchmarkButton.onClick.RemoveListener(HandleBenchmarkClicked);
            }
        }

        public void SetVisible(bool visible)
        {
            if (_panelRoot != null && _panelRoot.activeSelf != visible)
            {
                _panelRoot.SetActive(visible);
            }
        }

        public void SetHeadline(string text, Color color)
        {
            if (_headlineFpsText != null)
            {
                _headlineFpsText.text = text;
                _headlineFpsText.color = color;
            }
        }

        public void SetTimings(string text)
        {
            if (_timingsText != null)
            {
                _timingsText.text = text;
            }
        }

        public void SetEngineStats(string text)
        {
            if (_engineStatsText != null)
            {
                _engineStatsText.text = text;
            }
        }

        public void SetBenchmarkState(bool isRunning, string buttonLabel, string statusSummary)
        {
            if (_benchmarkButton != null)
            {
                _benchmarkButton.interactable = !isRunning;
            }

            if (_benchmarkButtonText != null && !string.IsNullOrEmpty(buttonLabel))
            {
                _benchmarkButtonText.text = buttonLabel;
            }

            if (_benchmarkStatusText != null)
            {
                _benchmarkStatusText.text = statusSummary;
            }
        }

        public void SetMotionDiagnosticsBanner(bool visible, string text, Color backgroundColor)
        {
            if (!visible)
            {
                if (_motionBannerRoot != null && _motionBannerRoot.activeSelf)
                {
                    _motionBannerRoot.SetActive(false);
                }

                return;
            }

            EnsureMotionBannerCreated();
            if (_motionBannerRoot == null)
            {
                return;
            }

            if (!_motionBannerRoot.activeSelf)
            {
                _motionBannerRoot.SetActive(true);
            }

            if (_motionBannerBackground != null)
            {
                _motionBannerBackground.color = backgroundColor;
            }

            if (_motionBannerText != null && _motionBannerText.text != text)
            {
                _motionBannerText.text = text;
            }
        }

        private void EnsureMotionBannerCreated()
        {
            if (_motionBannerRoot != null)
            {
                return;
            }

            Transform canvasParent = transform.parent != null ? transform.parent : transform;
            _motionBannerRoot = new GameObject("MotionDiagnosticsBanner_F3", typeof(RectTransform), typeof(Image));
            _motionBannerRoot.transform.SetParent(canvasParent, false);
            _motionBannerRoot.transform.SetAsLastSibling();

            RectTransform rect = _motionBannerRoot.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -14f);
            rect.sizeDelta = new Vector2(560f, 38f);

            _motionBannerBackground = _motionBannerRoot.GetComponent<Image>();
            _motionBannerBackground.raycastTarget = false;

            GameObject textGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGo.transform.SetParent(_motionBannerRoot.transform, false);

            RectTransform textRect = textGo.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(12f, 4f);
            textRect.offsetMax = new Vector2(-12f, -4f);

            TextMeshProUGUI tmp = textGo.GetComponent<TextMeshProUGUI>();
            if (_headlineFpsText != null && _headlineFpsText.font != null)
            {
                tmp.font = _headlineFpsText.font;
            }

            tmp.fontSize = 15f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.raycastTarget = false;
            _motionBannerText = tmp;
        }

        private void HandleBenchmarkClicked()
        {
            OnBenchmarkClicked?.Invoke();
        }
    }
}
