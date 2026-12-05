using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WolfPack.UI.Views
{
    public sealed class RuntimeBalanceSliderRowView : MonoBehaviour
    {
        [SerializeField] private TMP_Text _labelText;
        [SerializeField] private Slider _slider;
        [SerializeField] private TMP_Text _valueText;

        private string _format = "0.00";
        private string _suffix = string.Empty;

        public event Action<float> OnValueChanged;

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

        public void Configure(string label, float minValue, float maxValue, float initialValue, string format = "0.00", string suffix = "")
        {
            _format = string.IsNullOrEmpty(format) ? "0.00" : format;
            _suffix = suffix ?? string.Empty;

            if (_labelText != null)
            {
                _labelText.text = label;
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
