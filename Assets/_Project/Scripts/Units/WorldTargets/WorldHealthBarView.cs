using UnityEngine;

namespace WolfPack.Units.WorldTargets
{
    public sealed class WorldHealthBarView : MonoBehaviour
    {
        [SerializeField] private Transform _fillBarTransform;

        private Vector3 _initialFillScale = Vector3.one;
        private Camera _camera;

        private void Awake()
        {
            if (_fillBarTransform != null)
            {
                _initialFillScale = _fillBarTransform.localScale;
            }
        }

        public void SetCamera(Camera camera)
        {
            _camera = camera;
        }

        public void SetNormalizedValue(float normalized)
        {
            if (_fillBarTransform == null)
            {
                return;
            }

            float clamped = Mathf.Clamp01(normalized);
            _fillBarTransform.localScale = new Vector3(
                _initialFillScale.x * clamped,
                _initialFillScale.y,
                _initialFillScale.z);
        }

        private void LateUpdate()
        {
            if (_camera != null)
            {
                transform.rotation = _camera.transform.rotation;
            }
        }
    }
}
