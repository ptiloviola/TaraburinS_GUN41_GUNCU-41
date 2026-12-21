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
        private const float OrbitMinDistance = 1.1f;
        private const float OrbitMaxDistance = 28.0f;
        private const float OrbitDefaultDistance = 4.2f;
        private const float OrbitDefaultPitch = 16.0f;
        private const float OrbitMinPitch = -6.0f;
        private const float OrbitMaxPitch = 78.0f;
        private const float OrbitTargetHeightOffset = 0.72f;
        private const float OrbitRotateSpeed = 0.28f;
        private const float OrbitSmoothResponsiveness = 12.0f;

        private IInputService _inputService;
        private RtsCameraSettings _settings;
        private bool _isDraggingCamera;
        private float _targetHeight;
        private bool _hasTargetHeight;

        // V-key orbit inspection mode around selected wolf (for close-up shader/fur inspection)
        private Transform _inspectTarget;
        private bool _isOrbitInspecting;
        private bool _isOrbitDragging;
        private float _orbitYaw;
        private float _orbitPitch = OrbitDefaultPitch;
        private float _orbitDistance = OrbitDefaultDistance;
        private float _orbitTargetDistance = OrbitDefaultDistance;
        private Quaternion _savedRtsRotation;
        private float _savedRtsHeight;
        private bool _hasSavedRtsState;

        public bool IsOrbitInspecting => _isOrbitInspecting;

        [Inject]
        public void Construct(IInputService inputService, RtsCameraSettings settings)
        {
            if (_inputService != null)
            {
                _inputService.OnCameraOrbitTogglePressed -= HandleOrbitTogglePressed;
            }

            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _settings = settings != null ? settings : throw new ArgumentNullException(nameof(settings));
            _inputService.OnCameraOrbitTogglePressed += HandleOrbitTogglePressed;
        }

        private void OnDestroy()
        {
            if (_inputService != null)
            {
                _inputService.OnCameraOrbitTogglePressed -= HandleOrbitTogglePressed;
            }
        }

        public void SetInspectTarget(Transform target)
        {
            _inspectTarget = target;
            if (_isOrbitInspecting && (_inspectTarget == null || !_inspectTarget.gameObject.activeInHierarchy))
            {
                ExitOrbitMode();
            }
        }

        private void HandleOrbitTogglePressed()
        {
            if (_isOrbitInspecting)
            {
                ExitOrbitMode();
                return;
            }

            if (_inspectTarget == null || !_inspectTarget.gameObject.activeInHierarchy)
            {
                return;
            }

            _savedRtsRotation = transform.rotation;
            _savedRtsHeight = _hasTargetHeight ? _targetHeight : transform.position.y;
            _hasSavedRtsState = true;

            _orbitYaw = _inspectTarget.eulerAngles.y + 145f;
            _orbitPitch = OrbitDefaultPitch;
            _orbitDistance = OrbitDefaultDistance;
            _orbitTargetDistance = OrbitDefaultDistance;
            _isOrbitDragging = false;
            _isDraggingCamera = false;
            _isOrbitInspecting = true;
        }

        private void ExitOrbitMode()
        {
            if (!_isOrbitInspecting)
            {
                return;
            }

            _isOrbitInspecting = false;
            _isOrbitDragging = false;

            if (_hasSavedRtsState)
            {
                transform.rotation = _savedRtsRotation;
            }
            else
            {
                transform.rotation = Quaternion.Euler(48f, 0f, 0f);
            }

            if (_settings != null)
            {
                RtsCameraBalanceData balance = _settings.Balance;
                float restoredY = _hasSavedRtsState ? _savedRtsHeight : ReferenceCameraHeight;
                _targetHeight = Mathf.Clamp(restoredY, balance.MinHeight, balance.MaxHeight);
                _hasTargetHeight = true;

                Vector3 focusPoint = _inspectTarget != null && _inspectTarget.gameObject.activeInHierarchy
                    ? _inspectTarget.position
                    : transform.position;
                Vector3 fwd = transform.forward;
                float rayDist = Mathf.Abs(fwd.y) > 0.05f ? (_targetHeight - focusPoint.y) / -fwd.y : _targetHeight;
                Vector3 pos = focusPoint - fwd * Mathf.Clamp(rayDist, 8f, 65f);
                pos.x = Mathf.Clamp(pos.x, balance.BoundsX.x, balance.BoundsX.y);
                pos.y = _targetHeight;
                pos.z = Mathf.Clamp(pos.z, balance.BoundsZ.x, balance.BoundsZ.y);
                transform.position = pos;
            }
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

            if (_isOrbitInspecting)
            {
                if (_inspectTarget == null || !_inspectTarget.gameObject.activeInHierarchy || moveInput.sqrMagnitude > 0.05f)
                {
                    ExitOrbitMode();
                }
                else
                {
                    UpdateOrbitInspection(dt, pointerOverUi, zoomDelta);
                    return;
                }
            }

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

        private void UpdateOrbitInspection(float dt, bool pointerOverUi, float zoomDelta)
        {
            bool orbitHold = _inputService.IsCameraDragHeld || _inputService.IsSecondaryPointerHeld;
            if (orbitHold)
            {
                if (!_isOrbitDragging && !pointerOverUi)
                {
                    _isOrbitDragging = true;
                }

                if (_isOrbitDragging)
                {
                    Vector2 delta = _inputService.PointerDelta;
                    _orbitYaw += delta.x * OrbitRotateSpeed;
                    _orbitPitch = Mathf.Clamp(_orbitPitch - delta.y * OrbitRotateSpeed, OrbitMinPitch, OrbitMaxPitch);
                }
            }
            else
            {
                _isOrbitDragging = false;
            }

            if (Mathf.Abs(zoomDelta) > 0.01f)
            {
                float normalizedScroll = Mathf.Abs(zoomDelta) >= 20f
                    ? Mathf.Clamp(zoomDelta / 120f, -2.5f, 2.5f)
                    : Mathf.Clamp(zoomDelta, -2.5f, 2.5f);
                _orbitTargetDistance = Mathf.Clamp(
                    _orbitTargetDistance * (1f - normalizedScroll * 0.14f),
                    OrbitMinDistance,
                    OrbitMaxDistance);
            }

            float lerpT = 1f - Mathf.Exp(-OrbitSmoothResponsiveness * dt);
            _orbitDistance = Mathf.Lerp(_orbitDistance, _orbitTargetDistance, lerpT);

            Vector3 pivot = _inspectTarget.position + Vector3.up * OrbitTargetHeightOffset;
            Quaternion orbitRot = Quaternion.Euler(_orbitPitch, _orbitYaw, 0f);
            Vector3 desiredPos = pivot - orbitRot * Vector3.forward * _orbitDistance;
            if (desiredPos.y < 0.25f)
            {
                desiredPos.y = 0.25f;
            }

            transform.position = Vector3.Lerp(transform.position, desiredPos, lerpT);
            transform.LookAt(pivot, Vector3.up);
        }
    }
}
