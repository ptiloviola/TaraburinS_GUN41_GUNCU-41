using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace WolfPack.LookDev
{
    public sealed class LookDevOrbitCamera : MonoBehaviour
    {
        private const float DefaultYawDeg = 142f;
        private const float DefaultPitchDeg = 16f;
        private const float DefaultDistance = 3.1f;
        private const float MinDistance = 0.85f;
        private const float MaxDistance = 36f;
        private const float MinPitchDeg = -8f;
        private const float MaxPitchDeg = 82f;
        private const float OrbitSensitivity = 0.28f;
        private const float PanSensitivity = 0.0022f;
        private const float ZoomSpeed = 0.16f;
        private const float SmoothResponsiveness = 12f;

        private static readonly Vector3 DefaultFocusOffset = new Vector3(0f, 0.72f, 0f);

        private Vector3 _targetFocus = DefaultFocusOffset;
        private Vector3 _currentFocus = DefaultFocusOffset;
        private float _targetYaw = DefaultYawDeg;
        private float _currentYaw = DefaultYawDeg;
        private float _targetPitch = DefaultPitchDeg;
        private float _currentPitch = DefaultPitchDeg;
        private float _targetDistance = DefaultDistance;
        private float _currentDistance = DefaultDistance;

        private bool _isOrbiting;
        private bool _isPanning;
        private Func<Vector2, bool> _isPointerOverUi;

        public float CurrentDistance => _currentDistance;

        public void SetPointerOverUiChecker(Func<Vector2, bool> checker)
        {
            _isPointerOverUi = checker;
        }

        public void SetView(Vector3 focus, float distance, float yawDeg, float pitchDeg, bool instant = false)
        {
            _targetFocus = focus;
            _targetDistance = Mathf.Clamp(distance, MinDistance, MaxDistance);
            _targetYaw = yawDeg;
            _targetPitch = Mathf.Clamp(pitchDeg, MinPitchDeg, MaxPitchDeg);

            if (instant)
            {
                _currentFocus = _targetFocus;
                _currentDistance = _targetDistance;
                _currentYaw = _targetYaw;
                _currentPitch = _targetPitch;
                ApplyTransform();
            }
        }

        public void SetFocusPoint(Vector3 focus)
        {
            _targetFocus = focus;
        }

        public void ResetView()
        {
            SetView(DefaultFocusOffset, DefaultDistance, DefaultYawDeg, DefaultPitchDeg, instant: false);
        }

        private void Awake()
        {
            ApplyTransform();
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            HandleMouseInput();
            HandleKeyboardShortcuts(dt);

            float t = 1f - Mathf.Exp(-SmoothResponsiveness * dt);
            _currentYaw = Mathf.LerpAngle(_currentYaw, _targetYaw, t);
            _currentPitch = Mathf.Lerp(_currentPitch, _targetPitch, t);
            _currentDistance = Mathf.Lerp(_currentDistance, _targetDistance, t);
            _currentFocus = Vector3.Lerp(_currentFocus, _targetFocus, t);

            ApplyTransform();
        }

        private void HandleMouseInput()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return;
            }

            Vector2 mousePos = mouse.position.ReadValue();
            bool overUi = _isPointerOverUi != null && _isPointerOverUi(mousePos);

            bool orbitPressed = mouse.rightButton.isPressed || mouse.leftButton.isPressed;
            bool orbitStarted = mouse.rightButton.wasPressedThisFrame || mouse.leftButton.wasPressedThisFrame;
            if (orbitStarted && !overUi)
            {
                _isOrbiting = true;
            }
            else if (!orbitPressed)
            {
                _isOrbiting = false;
            }

            if (mouse.middleButton.wasPressedThisFrame && !overUi)
            {
                _isPanning = true;
            }
            else if (!mouse.middleButton.isPressed)
            {
                _isPanning = false;
            }

            Vector2 delta = mouse.delta.ReadValue();
            if (_isOrbiting && delta.sqrMagnitude > 0.0001f)
            {
                _targetYaw += delta.x * OrbitSensitivity;
                _targetPitch = Mathf.Clamp(_targetPitch - delta.y * OrbitSensitivity, MinPitchDeg, MaxPitchDeg);
            }

            if (_isPanning && delta.sqrMagnitude > 0.0001f)
            {
                float panScale = _currentDistance * PanSensitivity;
                Vector3 move = (-transform.right * delta.x - transform.up * delta.y) * panScale;
                _targetFocus += move;
                _targetFocus.y = Mathf.Clamp(_targetFocus.y, 0.05f, 4.0f);
            }

            if (!overUi)
            {
                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    float normalizedScroll = Mathf.Abs(scrollY) >= 20f
                        ? Mathf.Clamp(scrollY / 120f, -2.5f, 2.5f)
                        : Mathf.Clamp(scrollY, -2.5f, 2.5f);

                    float factor = Mathf.Exp(-normalizedScroll * ZoomSpeed);
                    _targetDistance = Mathf.Clamp(_targetDistance * factor, MinDistance, MaxDistance);
                }
            }
        }

        private void HandleKeyboardShortcuts(float dt)
        {
            Keyboard kb = Keyboard.current;
            if (kb == null)
            {
                return;
            }

            if (kb.rKey.wasPressedThisFrame)
            {
                ResetView();
            }

            float yawInput = 0f;
            if (kb.qKey.isPressed || kb.aKey.isPressed) yawInput -= 1f;
            if (kb.eKey.isPressed || kb.dKey.isPressed) yawInput += 1f;
            if (Mathf.Abs(yawInput) > 0.01f)
            {
                _targetYaw += yawInput * 75f * dt;
            }

            float zoomInput = 0f;
            if (kb.wKey.isPressed) zoomInput += 1f;
            if (kb.sKey.isPressed) zoomInput -= 1f;
            if (Mathf.Abs(zoomInput) > 0.01f)
            {
                _targetDistance = Mathf.Clamp(_targetDistance * Mathf.Exp(-zoomInput * 1.4f * dt), MinDistance, MaxDistance);
            }
        }

        private void ApplyTransform()
        {
            Quaternion rotation = Quaternion.Euler(_currentPitch, _currentYaw, 0f);
            Vector3 offset = rotation * new Vector3(0f, 0f, -_currentDistance);
            transform.SetPositionAndRotation(_currentFocus + offset, rotation);
        }
    }
}
