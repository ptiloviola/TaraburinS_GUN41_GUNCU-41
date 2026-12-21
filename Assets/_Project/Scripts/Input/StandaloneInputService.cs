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
        private InputAction _pointerDeltaAction;
        private InputAction _primaryPressAction;
        private InputAction _secondaryCommandAction;
        private InputAction _cameraDragAction;
        private InputAction _additiveModifierAction;
        private InputAction _controlModifierAction;
        private InputAction _cameraMoveAction;
        private InputAction _cameraZoomAction;
        private InputAction _patrolHotkeyAction;
        private InputAction _selectAllHotkeyAction;
        private InputAction _attackMoveHotkeyAction;
        private InputAction _balanceWindowHotkeyAction;
        private InputAction _telemetryOverlayHotkeyAction;
        private InputAction _motionDiagnosticsHotkeyAction;
        private InputAction _flowFieldDebugHotkeyAction;
        private InputAction _howlDebugHotkeyAction;
        private InputAction _dismissSelectedHotkeyAction;
        private InputAction _testDamageSelectedHotkeyAction;
        private InputAction _cancelPatrolHotkeyAction;
        private InputAction _cameraOrbitToggleAction;
        private InputAction _group1Action;
        private InputAction _group2Action;
        private InputAction _group3Action;

        public event Action<Vector2> OnPrimaryPointerDown;
        public event Action<Vector2> OnPrimaryPointerUp;
        public event Action<Vector2> OnSecondaryPointerDown;
        public event Action<Vector2> OnSecondaryPointerUp;
        public event Action OnPatrolHotkeyPressed;
        public event Action OnCancelPatrolHotkeyPressed;
        public event Action OnSelectAllHotkeyPressed;
        public event Action OnAttackMoveHotkeyPressed;
        public event Action OnBalanceWindowHotkeyPressed;
        public event Action OnTelemetryOverlayHotkeyPressed;
        public event Action OnMotionDiagnosticsHotkeyPressed;
        public event Action OnFlowFieldDebugHotkeyPressed;
        public event Action OnHowlDebugHotkeyPressed;
        public event Action OnDismissSelectedHotkeyPressed;
        public event Action OnTestDamageSelectedHotkeyPressed;
        public event Action OnCameraOrbitTogglePressed;
        public event Action<int> OnControlGroupHotkeyPressed;

        public Vector2 PointerScreenPosition => _pointerPositionAction.ReadValue<Vector2>();
        public Vector2 PointerDelta => _pointerDeltaAction.ReadValue<Vector2>();
        public bool IsPrimaryPointerHeld => _primaryPressAction.IsPressed();
        public bool IsSecondaryPointerHeld => _secondaryCommandAction.IsPressed();
        public bool IsCameraDragHeld => _cameraDragAction.IsPressed();
        public bool IsPointerOverUi => IsPointerOverUiInternal();
        public bool IsAdditiveModifierHeld => _additiveModifierAction.IsPressed();
        public bool IsControlModifierHeld => _controlModifierAction.IsPressed();
        public Vector2 CameraMoveInput => _cameraMoveAction.ReadValue<Vector2>();
        public float CameraZoomDelta => _cameraZoomAction.ReadValue<Vector2>().y;

        public void Initialize()
        {
            _pointerPositionAction = new InputAction("PointerPosition", InputActionType.Value, "<Pointer>/position");
            _pointerDeltaAction = new InputAction("PointerDelta", InputActionType.Value, "<Pointer>/delta");

            _primaryPressAction = new InputAction("PrimaryPress", InputActionType.Button);
            _primaryPressAction.AddBinding("<Mouse>/leftButton");
            _primaryPressAction.AddBinding("<Touchscreen>/primaryTouch/press");
            _primaryPressAction.started += HandlePrimaryStarted;
            _primaryPressAction.canceled += HandlePrimaryCanceled;

            _secondaryCommandAction = new InputAction("SecondaryCommand", InputActionType.Button, "<Mouse>/rightButton");
            _secondaryCommandAction.started += HandleSecondaryStarted;
            _secondaryCommandAction.canceled += HandleSecondaryCanceled;

            _cameraDragAction = new InputAction("CameraDrag", InputActionType.Button, "<Mouse>/middleButton");

            _additiveModifierAction = new InputAction("AdditiveModifier", InputActionType.Button);
            _additiveModifierAction.AddBinding("<Keyboard>/leftShift");
            _additiveModifierAction.AddBinding("<Keyboard>/rightShift");

            _controlModifierAction = new InputAction("ControlModifier", InputActionType.Button);
            _controlModifierAction.AddBinding("<Keyboard>/leftCtrl");
            _controlModifierAction.AddBinding("<Keyboard>/rightCtrl");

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

            _attackMoveHotkeyAction = new InputAction("AttackMoveHotkey", InputActionType.Button, "<Keyboard>/f");
            _attackMoveHotkeyAction.performed += HandleAttackMoveHotkey;

            _balanceWindowHotkeyAction = new InputAction("BalanceWindowHotkey", InputActionType.Button, "<Keyboard>/f1");
            _balanceWindowHotkeyAction.performed += HandleBalanceWindowHotkey;

            _telemetryOverlayHotkeyAction = new InputAction("TelemetryOverlayHotkey", InputActionType.Button, "<Keyboard>/f2");
            _telemetryOverlayHotkeyAction.performed += HandleTelemetryOverlayHotkey;

            _motionDiagnosticsHotkeyAction = new InputAction("MotionDiagnosticsHotkey", InputActionType.Button, "<Keyboard>/f3");
            _motionDiagnosticsHotkeyAction.performed += HandleMotionDiagnosticsHotkey;

            _flowFieldDebugHotkeyAction = new InputAction("FlowFieldDebugHotkey", InputActionType.Button, "<Keyboard>/f4");
            _flowFieldDebugHotkeyAction.performed += HandleFlowFieldDebugHotkey;

            _howlDebugHotkeyAction = new InputAction("HowlDebugHotkey", InputActionType.Button, "<Keyboard>/f5");
            _howlDebugHotkeyAction.performed += HandleHowlDebugHotkey;

            _dismissSelectedHotkeyAction = new InputAction("DismissSelectedHotkey", InputActionType.Button, "<Keyboard>/delete");
            _dismissSelectedHotkeyAction.performed += HandleDismissSelectedHotkey;

            _testDamageSelectedHotkeyAction = new InputAction("TestDamageSelectedHotkey", InputActionType.Button, "<Keyboard>/k");
            _testDamageSelectedHotkeyAction.performed += HandleTestDamageSelectedHotkey;

            _cancelPatrolHotkeyAction = new InputAction("CancelPatrolHotkey", InputActionType.Button, "<Keyboard>/u");
            _cancelPatrolHotkeyAction.performed += HandleCancelPatrolHotkey;

            _cameraOrbitToggleAction = new InputAction("CameraOrbitToggle", InputActionType.Button, "<Keyboard>/v");
            _cameraOrbitToggleAction.performed += HandleCameraOrbitToggleHotkey;

            _group1Action = new InputAction("ControlGroup1", InputActionType.Button, "<Keyboard>/1");
            _group1Action.performed += HandleGroup1;
            _group2Action = new InputAction("ControlGroup2", InputActionType.Button, "<Keyboard>/2");
            _group2Action.performed += HandleGroup2;
            _group3Action = new InputAction("ControlGroup3", InputActionType.Button, "<Keyboard>/3");
            _group3Action.performed += HandleGroup3;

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
                _secondaryCommandAction.started -= HandleSecondaryStarted;
                _secondaryCommandAction.canceled -= HandleSecondaryCanceled;
            }
            if (_patrolHotkeyAction != null) _patrolHotkeyAction.performed -= HandlePatrolHotkey;
            if (_selectAllHotkeyAction != null) _selectAllHotkeyAction.performed -= HandleSelectAllHotkey;
            if (_attackMoveHotkeyAction != null) _attackMoveHotkeyAction.performed -= HandleAttackMoveHotkey;
            if (_balanceWindowHotkeyAction != null) _balanceWindowHotkeyAction.performed -= HandleBalanceWindowHotkey;
            if (_telemetryOverlayHotkeyAction != null) _telemetryOverlayHotkeyAction.performed -= HandleTelemetryOverlayHotkey;
            if (_motionDiagnosticsHotkeyAction != null) _motionDiagnosticsHotkeyAction.performed -= HandleMotionDiagnosticsHotkey;
            if (_flowFieldDebugHotkeyAction != null) _flowFieldDebugHotkeyAction.performed -= HandleFlowFieldDebugHotkey;
            if (_howlDebugHotkeyAction != null) _howlDebugHotkeyAction.performed -= HandleHowlDebugHotkey;
            if (_dismissSelectedHotkeyAction != null) _dismissSelectedHotkeyAction.performed -= HandleDismissSelectedHotkey;
            if (_testDamageSelectedHotkeyAction != null) _testDamageSelectedHotkeyAction.performed -= HandleTestDamageSelectedHotkey;
            if (_cancelPatrolHotkeyAction != null) _cancelPatrolHotkeyAction.performed -= HandleCancelPatrolHotkey;
            if (_cameraOrbitToggleAction != null) _cameraOrbitToggleAction.performed -= HandleCameraOrbitToggleHotkey;
            if (_group1Action != null) _group1Action.performed -= HandleGroup1;
            if (_group2Action != null) _group2Action.performed -= HandleGroup2;
            if (_group3Action != null) _group3Action.performed -= HandleGroup3;

            DisposeAction(ref _pointerPositionAction);
            DisposeAction(ref _pointerDeltaAction);
            DisposeAction(ref _primaryPressAction);
            DisposeAction(ref _secondaryCommandAction);
            DisposeAction(ref _cameraDragAction);
            DisposeAction(ref _additiveModifierAction);
            DisposeAction(ref _controlModifierAction);
            DisposeAction(ref _cameraMoveAction);
            DisposeAction(ref _cameraZoomAction);
            DisposeAction(ref _patrolHotkeyAction);
            DisposeAction(ref _selectAllHotkeyAction);
            DisposeAction(ref _attackMoveHotkeyAction);
            DisposeAction(ref _balanceWindowHotkeyAction);
            DisposeAction(ref _telemetryOverlayHotkeyAction);
            DisposeAction(ref _motionDiagnosticsHotkeyAction);
            DisposeAction(ref _flowFieldDebugHotkeyAction);
            DisposeAction(ref _howlDebugHotkeyAction);
            DisposeAction(ref _dismissSelectedHotkeyAction);
            DisposeAction(ref _testDamageSelectedHotkeyAction);
            DisposeAction(ref _cancelPatrolHotkeyAction);
            DisposeAction(ref _cameraOrbitToggleAction);
            DisposeAction(ref _group1Action);
            DisposeAction(ref _group2Action);
            DisposeAction(ref _group3Action);
        }

        private void HandlePrimaryStarted(InputAction.CallbackContext _)
        {
            if (IsPointerOverUiInternal()) return;
            OnPrimaryPointerDown?.Invoke(PointerScreenPosition);
        }

        private void HandlePrimaryCanceled(InputAction.CallbackContext _)
        {
            OnPrimaryPointerUp?.Invoke(PointerScreenPosition);
        }

        private void HandleSecondaryStarted(InputAction.CallbackContext _)
        {
            if (IsPointerOverUiInternal()) return;
            OnSecondaryPointerDown?.Invoke(PointerScreenPosition);
        }

        private void HandleSecondaryCanceled(InputAction.CallbackContext _)
        {
            OnSecondaryPointerUp?.Invoke(PointerScreenPosition);
        }

        private void HandlePatrolHotkey(InputAction.CallbackContext _) => OnPatrolHotkeyPressed?.Invoke();
        private void HandleCancelPatrolHotkey(InputAction.CallbackContext _) => OnCancelPatrolHotkeyPressed?.Invoke();
        private void HandleSelectAllHotkey(InputAction.CallbackContext _) => OnSelectAllHotkeyPressed?.Invoke();
        private void HandleAttackMoveHotkey(InputAction.CallbackContext _) => OnAttackMoveHotkeyPressed?.Invoke();
        private void HandleBalanceWindowHotkey(InputAction.CallbackContext _) => OnBalanceWindowHotkeyPressed?.Invoke();
        private void HandleTelemetryOverlayHotkey(InputAction.CallbackContext _) => OnTelemetryOverlayHotkeyPressed?.Invoke();
        private void HandleMotionDiagnosticsHotkey(InputAction.CallbackContext _) => OnMotionDiagnosticsHotkeyPressed?.Invoke();
        private void HandleFlowFieldDebugHotkey(InputAction.CallbackContext _) => OnFlowFieldDebugHotkeyPressed?.Invoke();
        private void HandleHowlDebugHotkey(InputAction.CallbackContext _) => OnHowlDebugHotkeyPressed?.Invoke();
        private void HandleDismissSelectedHotkey(InputAction.CallbackContext _) => OnDismissSelectedHotkeyPressed?.Invoke();
        private void HandleTestDamageSelectedHotkey(InputAction.CallbackContext _) => OnTestDamageSelectedHotkeyPressed?.Invoke();
        private void HandleCameraOrbitToggleHotkey(InputAction.CallbackContext _) => OnCameraOrbitTogglePressed?.Invoke();
        private void HandleGroup1(InputAction.CallbackContext _) => OnControlGroupHotkeyPressed?.Invoke(1);
        private void HandleGroup2(InputAction.CallbackContext _) => OnControlGroupHotkeyPressed?.Invoke(2);
        private void HandleGroup3(InputAction.CallbackContext _) => OnControlGroupHotkeyPressed?.Invoke(3);

        private static bool IsPointerOverUiInternal()
        {
            return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        }

        private void EnableAll()
        {
            _pointerPositionAction.Enable();
            _pointerDeltaAction.Enable();
            _primaryPressAction.Enable();
            _secondaryCommandAction.Enable();
            _cameraDragAction.Enable();
            _additiveModifierAction.Enable();
            _controlModifierAction.Enable();
            _cameraMoveAction.Enable();
            _cameraZoomAction.Enable();
            _patrolHotkeyAction.Enable();
            _selectAllHotkeyAction.Enable();
            _attackMoveHotkeyAction.Enable();
            _balanceWindowHotkeyAction.Enable();
            _telemetryOverlayHotkeyAction.Enable();
            _motionDiagnosticsHotkeyAction.Enable();
            _flowFieldDebugHotkeyAction.Enable();
            _howlDebugHotkeyAction.Enable();
            _dismissSelectedHotkeyAction.Enable();
            _testDamageSelectedHotkeyAction.Enable();
            _cancelPatrolHotkeyAction.Enable();
            _cameraOrbitToggleAction.Enable();
            _group1Action.Enable();
            _group2Action.Enable();
            _group3Action.Enable();
        }

        private static void DisposeAction(ref InputAction action)
        {
            if (action == null) return;
            action.Disable();
            action.Dispose();
            action = null;
        }
    }
}
