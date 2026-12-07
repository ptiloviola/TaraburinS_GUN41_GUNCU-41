using System;
using UnityEngine;
using Zenject;

namespace WolfPack.Input
{
    public sealed class RtsCameraController : MonoBehaviour
    {
        private const float DefaultDragPanSpeed = 0.055f;
        private const float ReferenceCameraHeight = 20f;
        private const float ZoomSmoothResponsiveness = 8.5f;

        private IInputService _inputService;
        private RtsCameraSettings _settings;
        private bool _isDraggingCamera;
        private float _targetHeight;
        private bool _hasTargetHeight;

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
            bool pointerOverUi = _inputService.IsPointerOverUi;
            Vector2 moveInput = _inputService.CameraMoveInput;
            float zoomDelta = pointerOverUi ? 0f : _inputService.CameraZoomDelta;

            Vector3 position = transform.position;
            if (!_hasTargetHeight)
            {
                _targetHeight = Mathf.Clamp(position.y, balance.MinHeight, balance.MaxHeight);
                _hasTargetHeight = true;
            }

            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward.Normalize();

            Vector3 right = transform.right;
            right.y = 0f;
            right.Normalize();

            float heightFactor = Mathf.Max(0.45f, position.y / ReferenceCameraHeight);

            if (moveInput.sqrMagnitude > 0.001f)
            {
                Vector3 delta = (forward * moveInput.y + right * moveInput.x) * (balance.PanSpeed * Mathf.Lerp(0.85f, 1.45f, Mathf.Clamp01((heightFactor - 0.5f) / 3.0f)) * dt);
                position += delta;
            }

            if (_inputService.IsCameraDragHeld)
            {
                if (!_isDraggingCamera && !pointerOverUi)
                {
                    _isDraggingCamera = true;
                }

                if (_isDraggingCamera)
                {
                    Vector2 pointerDelta = _inputService.PointerDelta;
                    if (pointerDelta.sqrMagnitude > 0.0001f)
                    {
                        float dragSpeed = balance.DragPanSpeed > 0.001f ? balance.DragPanSpeed : DefaultDragPanSpeed;
                        Vector3 dragMove = (-right * pointerDelta.x - forward * pointerDelta.y) * (dragSpeed * heightFactor);
                        position += dragMove;
                    }
                }
            }
            else
            {
                _isDraggingCamera = false;
            }

            if (Mathf.Abs(zoomDelta) > 0.01f)
            {
                // Normalize standard mouse wheel ticks (Windows +-120) while preserving precision trackpad scrolling
                float normalizedScroll = Mathf.Abs(zoomDelta) >= 20f
                    ? Mathf.Clamp(zoomDelta / 120f, -2.5f, 2.5f)
                    : Mathf.Clamp(zoomDelta, -2.5f, 2.5f);
                float zoomStep = normalizedScroll * (balance.ZoomSpeed * 42f) * Mathf.Lerp(0.65f, 1.75f, Mathf.Clamp01((_targetHeight - balance.MinHeight) / Mathf.Max(1f, balance.MaxHeight - balance.MinHeight)));
                _targetHeight = Mathf.Clamp(_targetHeight - zoomStep, balance.MinHeight, balance.MaxHeight);
            }

            float zoomLerpT = 1f - Mathf.Exp(-ZoomSmoothResponsiveness * dt);
            position.y = Mathf.Lerp(position.y, _targetHeight, zoomLerpT);

            position.x = Mathf.Clamp(position.x, balance.BoundsX.x, balance.BoundsX.y);
            position.y = Mathf.Clamp(position.y, balance.MinHeight, balance.MaxHeight);
            position.z = Mathf.Clamp(position.z, balance.BoundsZ.x, balance.BoundsZ.y);

            transform.position = position;
        }
    }
}
