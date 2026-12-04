using System;
using UnityEngine;

namespace WolfPack.Input
{
    public interface IInputService
    {
        event Action<Vector2> OnPrimaryPointerDown;
        event Action<Vector2> OnPrimaryPointerUp;
        event Action<Vector2> OnSecondaryCommand;
        event Action OnPatrolHotkeyPressed;
        event Action OnSelectAllHotkeyPressed;
        event Action OnAttackMoveHotkeyPressed;
        event Action<int> OnControlGroupHotkeyPressed;

        Vector2 PointerScreenPosition { get; }
        bool IsPrimaryPointerHeld { get; }
        bool IsAdditiveModifierHeld { get; }
        bool IsControlModifierHeld { get; }
        Vector2 CameraMoveInput { get; }
        float CameraZoomDelta { get; }
    }
}
