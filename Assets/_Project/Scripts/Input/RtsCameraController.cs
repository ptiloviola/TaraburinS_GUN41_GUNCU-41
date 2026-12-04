using System;
using UnityEngine;
using Zenject;

namespace WolfPack.Input
{
    public sealed class RtsCameraController : MonoBehaviour
    {
        [SerializeField] private float _panSpeed = 18f;
        [SerializeField] private float _zoomSpeed = 0.08f;
        [SerializeField] private float _minHeight = 8f;
        [SerializeField] private float _maxHeight = 32f;
        [SerializeField] private Vector2 _boundsX = new Vector2(-30f, 30f);
        [SerializeField] private Vector2 _boundsZ = new Vector2(-30f, 30f);

        private IInputService _inputService;

        [Inject]
        public void Construct(IInputService inputService)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
        }

        private void Update()
        {
            if (_inputService == null)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            Vector2 moveInput = _inputService.CameraMoveInput;
            float zoomDelta = _inputService.CameraZoomDelta;

            Vector3 position = transform.position;

            if (moveInput.sqrMagnitude > 0.001f)
            {
                Vector3 forward = transform.forward;
                forward.y = 0f;
                forward.Normalize();

                Vector3 right = transform.right;
                right.y = 0f;
                right.Normalize();

                Vector3 delta = (forward * moveInput.y + right * moveInput.x) * (_panSpeed * dt);
                position += delta;
            }

            if (Mathf.Abs(zoomDelta) > 0.01f)
            {
                position.y -= zoomDelta * _zoomSpeed;
            }

            position.x = Mathf.Clamp(position.x, _boundsX.x, _boundsX.y);
            position.y = Mathf.Clamp(position.y, _minHeight, _maxHeight);
            position.z = Mathf.Clamp(position.z, _boundsZ.x, _boundsZ.y);

            transform.position = position;
        }
    }
}
