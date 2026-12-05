using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace WolfPack.UI.Views
{
    public sealed class RuntimeBalanceWindowView : MonoBehaviour
    {
        private static readonly Color ActiveTabColor = new Color(0.24f, 0.56f, 0.82f, 1f);
        private static readonly Color InactiveTabColor = new Color(0.18f, 0.21f, 0.26f, 1f);

        [Header("Root")]
        [SerializeField] private GameObject _windowRoot;

        [Header("Tabs")]
        [SerializeField] private Button[] _tabButtons;
        [SerializeField] private Image[] _tabButtonImages;
        [SerializeField] private GameObject[] _tabPages;
        [SerializeField] private Transform[] _tabContentRoots;

        [Header("Slider Row Template")]
        [SerializeField] private RuntimeBalanceSliderRowView _rowTemplate;

        [Header("Footer Controls")]
        [SerializeField] private Button _saveToSoButton;
        [SerializeField] private TMP_Text _saveToSoButtonText;
        [SerializeField] private Button _resetToSoButton;
        [SerializeField] private Button _closeButton;
        [SerializeField] private TMP_Text _statusText;

        private UnityAction[] _tabClickHandlers;

        public event Action<int> OnTabSelected;
        public event Action OnSaveToSoClicked;
        public event Action OnResetToSoClicked;
        public event Action OnCloseClicked;

        public bool IsVisible => _windowRoot != null && _windowRoot.activeSelf;

        private void Awake()
        {
            EnsureTabHandlers();
            if (_rowTemplate != null)
            {
                _rowTemplate.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            EnsureTabHandlers();
            if (_tabButtons != null)
            {
                for (int i = 0; i < _tabButtons.Length; i++)
                {
                    if (_tabButtons[i] != null)
                    {
                        _tabButtons[i].onClick.AddListener(_tabClickHandlers[i]);
                    }
                }
            }

            BindButton(_saveToSoButton, HandleSaveToSo);
            BindButton(_resetToSoButton, HandleResetToSo);
            BindButton(_closeButton, HandleClose);
        }

        private void OnDisable()
        {
            if (_tabButtons != null && _tabClickHandlers != null)
            {
                int count = Mathf.Min(_tabButtons.Length, _tabClickHandlers.Length);
                for (int i = 0; i < count; i++)
                {
                    if (_tabButtons[i] != null)
                    {
                        _tabButtons[i].onClick.RemoveListener(_tabClickHandlers[i]);
                    }
                }
            }

            UnbindButton(_saveToSoButton, HandleSaveToSo);
            UnbindButton(_resetToSoButton, HandleResetToSo);
            UnbindButton(_closeButton, HandleClose);
        }

        public void SetVisible(bool visible)
        {
            if (_windowRoot != null && _windowRoot.activeSelf != visible)
            {
                _windowRoot.SetActive(visible);
            }
        }

        public void SetActiveTab(int tabIndex)
        {
            if (_tabPages != null)
            {
                for (int i = 0; i < _tabPages.Length; i++)
                {
                    if (_tabPages[i] != null)
                    {
                        _tabPages[i].SetActive(i == tabIndex);
                    }
                }
            }

            if (_tabButtonImages != null)
            {
                for (int i = 0; i < _tabButtonImages.Length; i++)
                {
                    if (_tabButtonImages[i] != null)
                    {
                        _tabButtonImages[i].color = i == tabIndex ? ActiveTabColor : InactiveTabColor;
                    }
                }
            }
        }

        public RuntimeBalanceSliderRowView CreateSliderRow(int tabIndex)
        {
            if (_rowTemplate == null || _tabContentRoots == null || tabIndex < 0 || tabIndex >= _tabContentRoots.Length)
            {
                throw new InvalidOperationException($"{nameof(RuntimeBalanceWindowView)} cannot create slider row for tab {tabIndex}.");
            }

            Transform parent = _tabContentRoots[tabIndex];
            RuntimeBalanceSliderRowView row = Instantiate(_rowTemplate, parent);
            row.gameObject.SetActive(true);
            return row;
        }

        public void SetStatusMessage(string message, Color color)
        {
            if (_statusText != null)
            {
                _statusText.text = message;
                _statusText.color = color;
            }
        }

        public void SetSaveButtonInteractable(bool interactable, string label)
        {
            if (_saveToSoButton != null)
            {
                _saveToSoButton.interactable = interactable;
            }

            if (_saveToSoButtonText != null && !string.IsNullOrEmpty(label))
            {
                _saveToSoButtonText.text = label;
            }
        }

        private void EnsureTabHandlers()
        {
            if (_tabClickHandlers != null || _tabButtons == null)
            {
                return;
            }

            _tabClickHandlers = new UnityAction[_tabButtons.Length];
            for (int i = 0; i < _tabButtons.Length; i++)
            {
                int capturedIndex = i;
                _tabClickHandlers[i] = () => OnTabSelected?.Invoke(capturedIndex);
            }
        }

        private void HandleSaveToSo() => OnSaveToSoClicked?.Invoke();
        private void HandleResetToSo() => OnResetToSoClicked?.Invoke();
        private void HandleClose() => OnCloseClicked?.Invoke();

        private static void BindButton(Button button, UnityAction action)
        {
            if (button != null)
            {
                button.onClick.AddListener(action);
            }
        }

        private static void UnbindButton(Button button, UnityAction action)
        {
            if (button != null)
            {
                button.onClick.RemoveListener(action);
            }
        }
    }
}
