using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WolfPack.UI.Views
{
    public sealed class RuntimeBalanceSliderRowView : MonoBehaviour
    {
        private static readonly Color PrimaryLabelColor = new Color(1.0f, 0.96f, 0.84f, 1.0f);
        private static readonly Color PrimaryValueColor = new Color(0.50f, 0.90f, 1.0f, 1.0f);
        private static readonly Color NuancedLabelColor = new Color(0.74f, 0.78f, 0.84f, 0.94f);
        private static readonly Color NuancedValueColor = new Color(0.68f, 0.76f, 0.84f, 0.92f);

        [SerializeField] private TMP_Text _labelText;
        [SerializeField] private Slider _slider;
        [SerializeField] private TMP_Text _valueText;

        private string _format = "0.00";
        private string _suffix = string.Empty;

        public event Action<float> OnValueChanged;

        public TMP_FontAsset LabelFont => _labelText != null ? _labelText.font : null;
        public float LabelFontSize => _labelText != null ? _labelText.fontSize : 14f;

        private void OnEnable()
        {
            if (_slider != null)
            {
                _slider.onValueChanged.AddListener(HandleSliderValueChanged);
            }
        }

        private void OnDisable()
        {
            if (_slider != null)
            {
                _slider.onValueChanged.RemoveListener(HandleSliderValueChanged);
            }
        }

        public void Configure(
            string label,
            float minValue,
            float maxValue,
            float initialValue,
            string format = "0.00",
            string suffix = "",
            bool isPrimary = false)
        {
            _format = string.IsNullOrEmpty(format) ? "0.00" : format;
            _suffix = suffix ?? string.Empty;

            if (_labelText != null)
            {
                _labelText.text = label;
                _labelText.color = isPrimary ? PrimaryLabelColor : NuancedLabelColor;
                _labelText.fontStyle = isPrimary ? FontStyles.Bold : FontStyles.Normal;
            }

            if (_valueText != null)
            {
                _valueText.color = isPrimary ? PrimaryValueColor : NuancedValueColor;
                _valueText.fontStyle = isPrimary ? FontStyles.Bold : FontStyles.Normal;
            }

            if (_slider != null)
            {
                _slider.minValue = minValue;
                _slider.maxValue = maxValue;
                _slider.SetValueWithoutNotify(Mathf.Clamp(initialValue, minValue, maxValue));
            }

            UpdateValueLabel(initialValue);
        }

        public void SetValueWithoutNotify(float value)
        {
            if (_slider != null)
            {
                _slider.SetValueWithoutNotify(Mathf.Clamp(value, _slider.minValue, _slider.maxValue));
            }

            UpdateValueLabel(value);
        }

        private void HandleSliderValueChanged(float value)
        {
            UpdateValueLabel(value);
            OnValueChanged?.Invoke(value);
        }

        private void UpdateValueLabel(float value)
        {
            if (_valueText != null)
            {
                _valueText.text = string.IsNullOrEmpty(_suffix)
                    ? value.ToString(_format)
                    : $"{value.ToString(_format)}{_suffix}";
            }
        }
    }
}
