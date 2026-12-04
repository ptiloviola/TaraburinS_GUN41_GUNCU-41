using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Zenject;

namespace WolfPack.Input
{
    public sealed class StandaloneInputService : IInputService, IInitializable, IDisposable
    {
        private InputAction _pointerPositionAction;
        private InputAction _primaryPressAction;
        private InputAction _secondaryCommandAction;
        private InputAction _additiveModifierAction;
        private InputAction _cameraMoveAction;
        private InputAction _cameraZoomAction;
        private InputAction _patrolHotkeyAction;
        private InputAction _selectAllHotkeyAction;

        public event Action<Vector2> OnPrimaryPointerDown;
        public event Action<Vector2> OnPrimaryPointerUp;
        public event Action<Vector2> OnSecondaryCommand;
        public event Action OnPatrolHotkeyPressed;
        public event Action OnSelectAllHotkeyPressed;

        public Vector2 PointerScreenPosition => _pointerPositionAction.ReadValue<Vector2>();
        public bool IsPrimaryPointerHeld => _primaryPressAction.IsPressed();
        public bool IsAdditiveModifierHeld => _additiveModifierAction.IsPressed();
        public Vector2 CameraMoveInput => _cameraMoveAction.ReadValue<Vector2>();
        public float CameraZoomDelta => _cameraZoomAction.ReadValue<Vector2>().y;

        public void Initialize()
        {
            _pointerPositionAction = new InputAction("PointerPosition", InputActionType.Value, "<Pointer>/position");

            _primaryPressAction = new InputAction("PrimaryPress", InputActionType.Button);
            _primaryPressAction.AddBinding("<Mouse>/leftButton");
            _primaryPressAction.AddBinding("<Touchscreen>/primaryTouch/press");
            _primaryPressAction.started += HandlePrimaryStarted;
            _primaryPressAction.canceled += HandlePrimaryCanceled;

            _secondaryCommandAction = new InputAction("SecondaryCommand", InputActionType.Button, "<Mouse>/rightButton");
            _secondaryCommandAction.performed += HandleSecondaryPerformed;

            _additiveModifierAction = new InputAction("AdditiveModifier", InputActionType.Button);
            _additiveModifierAction.AddBinding("<Keyboard>/leftShift");
            _additiveModifierAction.AddBinding("<Keyboard>/rightShift");

            _cameraMoveAction = new InputAction("CameraMove", InputActionType.Value);
            _cameraMoveAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            _cameraMoveAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow")
                .With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow")
                .With("Right", "<Keyboard>/rightArrow");

            _cameraZoomAction = new InputAction("CameraZoom", InputActionType.Value, "<Mouse>/scroll");

            _patrolHotkeyAction = new InputAction("PatrolHotkey", InputActionType.Button, "<Keyboard>/p");
            _patrolHotkeyAction.performed += HandlePatrolHotkey;

            _selectAllHotkeyAction = new InputAction("SelectAllHotkey", InputActionType.Button, "<Keyboard>/space");
            _selectAllHotkeyAction.performed += HandleSelectAllHotkey;

            EnableAll();
        }

        public void Dispose()
        {
            if (_primaryPressAction != null)
            {
                _primaryPressAction.started -= HandlePrimaryStarted;
                _primaryPressAction.canceled -= HandlePrimaryCanceled;
            }

            if (_secondaryCommandAction != null)
            {
                _secondaryCommandAction.performed -= HandleSecondaryPerformed;
            }

            if (_patrolHotkeyAction != null)
            {
                _patrolHotkeyAction.performed -= HandlePatrolHotkey;
            }

            if (_selectAllHotkeyAction != null)
            {
                _selectAllHotkeyAction.performed -= HandleSelectAllHotkey;
            }

            DisposeAction(ref _pointerPositionAction);
            DisposeAction(ref _primaryPressAction);
            DisposeAction(ref _secondaryCommandAction);
            DisposeAction(ref _additiveModifierAction);
            DisposeAction(ref _cameraMoveAction);
            DisposeAction(ref _cameraZoomAction);
            DisposeAction(ref _patrolHotkeyAction);
            DisposeAction(ref _selectAllHotkeyAction);
        }

        private void HandlePrimaryStarted(InputAction.CallbackContext _)
        {
            if (IsPointerOverUi())
            {
                return;
            }

            OnPrimaryPointerDown?.Invoke(PointerScreenPosition);
        }

        private void HandlePrimaryCanceled(InputAction.CallbackContext _)
        {
            OnPrimaryPointerUp?.Invoke(PointerScreenPosition);
        }

        private void HandleSecondaryPerformed(InputAction.CallbackContext _)
        {
            if (IsPointerOverUi())
            {
                return;
            }

            OnSecondaryCommand?.Invoke(PointerScreenPosition);
        }

        private void HandlePatrolHotkey(InputAction.CallbackContext _)
        {
            OnPatrolHotkeyPressed?.Invoke();
        }

        private void HandleSelectAllHotkey(InputAction.CallbackContext _)
        {
            OnSelectAllHotkeyPressed?.Invoke();
        }

        private static bool IsPointerOverUi()
        {
            return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        }

        private void EnableAll()
        {
            _pointerPositionAction.Enable();
            _primaryPressAction.Enable();
            _secondaryCommandAction.Enable();
            _additiveModifierAction.Enable();
            _cameraMoveAction.Enable();
            _cameraZoomAction.Enable();
            _patrolHotkeyAction.Enable();
            _selectAllHotkeyAction.Enable();
        }

        private static void DisposeAction(ref InputAction action)
        {
            if (action == null)
            {
                return;
            }

            action.Disable();
            action.Dispose();
            action = null;
        }
    }
}
