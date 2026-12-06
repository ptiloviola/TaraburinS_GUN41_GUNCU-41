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

            // World-space UI bars must never cast or receive distracting shadows on snow
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderers[i].receiveShadows = false;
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

        // Centralized billboard sync invoked by spawner services (zero per-bar LateUpdate overhead)
        public void SyncBillboard(Quaternion cameraRotation)
        {
            if (gameObject.activeInHierarchy)
            {
                transform.rotation = cameraRotation;
            }
        }
    }
}
