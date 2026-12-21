using System;
using UnityEngine;

namespace WolfPack.Input
{
    public interface IInputService
    {
        event Action<Vector2> OnPrimaryPointerDown;
        event Action<Vector2> OnPrimaryPointerUp;
        event Action<Vector2> OnSecondaryPointerDown;
        event Action<Vector2> OnSecondaryPointerUp;
        event Action OnPatrolHotkeyPressed;
        event Action OnCancelPatrolHotkeyPressed;
        event Action OnSelectAllHotkeyPressed;
        event Action OnAttackMoveHotkeyPressed;
        event Action OnBalanceWindowHotkeyPressed;
        event Action OnTelemetryOverlayHotkeyPressed;
        event Action OnMotionDiagnosticsHotkeyPressed;
        event Action OnFlowFieldDebugHotkeyPressed;
        event Action OnHowlDebugHotkeyPressed;
        event Action OnDismissSelectedHotkeyPressed;
        event Action OnTestDamageSelectedHotkeyPressed;
        event Action OnCameraOrbitTogglePressed;
        event Action<int> OnControlGroupHotkeyPressed;

        Vector2 PointerScreenPosition { get; }
        Vector2 PointerDelta { get; }
        bool IsPrimaryPointerHeld { get; }
        bool IsSecondaryPointerHeld { get; }
        bool IsCameraDragHeld { get; }
        bool IsPointerOverUi { get; }
        bool IsAdditiveModifierHeld { get; }
        bool IsControlModifierHeld { get; }
        Vector2 CameraMoveInput { get; }
        float CameraZoomDelta { get; }
    }
}
