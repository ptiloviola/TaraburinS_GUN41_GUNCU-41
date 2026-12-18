using UnityEngine;

namespace WolfPack.Units.WorldTargets
{
    /// <summary>
    /// Humble View for a movable red Patrol Waypoint Flag on the arena perimeter (P0.3, 0 ECS refs).
    /// Supports runtime relocation via RMB context menu: visually lifts up and turns semi-transparent while being carried!
    /// </summary>
    public sealed class PatrolFlagView : MonoBehaviour
    {
        private const float DragLiftHeight = 1.05f;

        [SerializeField] private int _waypointIndex;
        [SerializeField] private Transform _visualRoot;
        [SerializeField] private GameObject _hoverHighlightRing;
        [SerializeField] private Renderer[] _flagRenderers;
        [SerializeField] private Material _normalPoleMaterial;
        [SerializeField] private Material _normalClothMaterial;
        [SerializeField] private Material _hoverClothMaterial;
        [SerializeField] private Material _draggingGhostMaterial;

        private Transform _cachedTransform;
        private bool _isDragging;
        private bool _isHovered;

        public int WaypointIndex => _waypointIndex;
        public bool IsDragging => _isDragging;
        public Vector3 Position => (_cachedTransform != null ? _cachedTransform : (_cachedTransform = transform)).position;

        private void Awake()
        {
            _cachedTransform = transform;
            if (_hoverHighlightRing != null)
            {
                _hoverHighlightRing.SetActive(false);
            }
        }

        public void SetWorldPosition(Vector3 worldPos)
        {
            if (_cachedTransform == null)
            {
                _cachedTransform = transform;
            }

            _cachedTransform.position = worldPos;
        }

        public void SetHovered(bool isHovered)
        {
            if (_isHovered == isHovered)
            {
                return;
            }

            _isHovered = isHovered;
            RefreshVisualState();
        }

        public void SetDraggingVisual(bool isDragging)
        {
            if (_isDragging == isDragging)
            {
                return;
            }

            _isDragging = isDragging;
            if (isDragging)
            {
                _isHovered = false;
            }

            RefreshVisualState();
        }

        private void RefreshVisualState()
        {
            if (_visualRoot != null)
            {
                _visualRoot.localPosition = _isDragging ? new Vector3(0f, DragLiftHeight, 0f) : Vector3.zero;
                _visualRoot.localScale = (!_isDragging && _isHovered) ? Vector3.one * 1.10f : Vector3.one;
            }

            if (_hoverHighlightRing != null)
            {
                _hoverHighlightRing.SetActive(!_isDragging && _isHovered);
            }

            if (_flagRenderers == null || _flagRenderers.Length == 0)
            {
                return;
            }

            if (_isDragging && _draggingGhostMaterial != null)
            {
                for (int i = 0; i < _flagRenderers.Length; i++)
                {
                    if (_flagRenderers[i] != null)
                    {
                        _flagRenderers[i].sharedMaterial = _draggingGhostMaterial;
                    }
                }

                return;
            }

            for (int i = 0; i < _flagRenderers.Length; i++)
            {
                Renderer r = _flagRenderers[i];
                if (r == null)
                {
                    continue;
                }

                bool isCloth = r.name.IndexOf("Cloth", System.StringComparison.OrdinalIgnoreCase) >= 0;
                Material mat = isCloth
                    ? (_isHovered && _hoverClothMaterial != null ? _hoverClothMaterial : _normalClothMaterial)
                    : _normalPoleMaterial;
                if (mat != null)
                {
                    r.sharedMaterial = mat;
                }
            }
        }
    }
}
