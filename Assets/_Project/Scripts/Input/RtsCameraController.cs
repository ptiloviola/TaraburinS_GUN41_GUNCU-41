using System;
using UnityEngine;
using Zenject;

namespace WolfPack.Input
{
    public sealed class RtsCameraController : MonoBehaviour
    {
        private const float DefaultDragPanSpeed = 0.055f;
        private const float ReferenceCameraHeight = 20f;

        private IInputService _inputService;
        private RtsCameraSettings _settings;

        [Inject]
        public void Construct(IInputService inputService, RtsCameraSettings settings)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _settings = settings != null ? settings : throw new ArgumentNullException(nameof(settings));
        }

        private void Update()
        {
            if (_inputService == null || _settings == null)
            {
                return;
            }

            RtsCameraBalanceData balance = _settings.Balance;
            float dt = Time.unscaledDeltaTime;
            Vector2 moveInput = _inputService.CameraMoveInput;
            float zoomDelta = _inputService.CameraZoomDelta;

            Vector3 position = transform.position;
            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward.Normalize();

            Vector3 right = transform.right;
            right.y = 0f;
            right.Normalize();

            if (moveInput.sqrMagnitude > 0.001f)
            {
                Vector3 delta = (forward * moveInput.y + right * moveInput.x) * (balance.PanSpeed * dt);
                position += delta;
            }

            if (_inputService.IsCameraDragHeld)
            {
                Vector2 pointerDelta = _inputService.PointerDelta;
                if (pointerDelta.sqrMagnitude > 0.0001f)
                {
                    float dragSpeed = balance.DragPanSpeed > 0.001f ? balance.DragPanSpeed : DefaultDragPanSpeed;
                    float heightFactor = Mathf.Max(0.4f, position.y / ReferenceCameraHeight);
                    Vector3 dragMove = (-right * pointerDelta.x - forward * pointerDelta.y) * (dragSpeed * heightFactor);
                    position += dragMove;
                }
            }

            if (Mathf.Abs(zoomDelta) > 0.01f)
            {
                position.y -= zoomDelta * balance.ZoomSpeed;
            }

            position.x = Mathf.Clamp(position.x, balance.BoundsX.x, balance.BoundsX.y);
            position.y = Mathf.Clamp(position.y, balance.MinHeight, balance.MaxHeight);
            position.z = Mathf.Clamp(position.z, balance.BoundsZ.x, balance.BoundsZ.y);

            transform.position = position;
        }
    }
}
