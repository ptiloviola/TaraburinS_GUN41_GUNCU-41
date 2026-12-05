using UnityEngine;

namespace WolfPack.Units
{
    public sealed class WolfSelectionVisual : MonoBehaviour
    {
        private const int RingSegments = 36;

        [SerializeField] private GameObject _selectionRing;
        [SerializeField] private LineRenderer _ringLineRenderer;
        [SerializeField] private float _ringRadius = 1.08f;
        [SerializeField] private float _ringWidth = 0.08f;

        private void Awake()
        {
            if (_ringLineRenderer != null)
            {
                BuildHollowRingGeometry(_ringLineRenderer, _ringRadius, _ringWidth);
            }
        }

        public void SetSelected(bool isSelected)
        {
            if (_selectionRing != null && _selectionRing.activeSelf != isSelected)
            {
                _selectionRing.SetActive(isSelected);
            }
        }

        public static void BuildHollowRingGeometry(LineRenderer line, float radius, float width)
        {
            if (line == null)
            {
                return;
            }

            line.useWorldSpace = false;
            line.loop = true;
            line.positionCount = RingSegments;
            line.startWidth = width;
            line.endWidth = width;

            for (int i = 0; i < RingSegments; i++)
            {
                float angle = (i / (float)RingSegments) * Mathf.PI * 2f;
                float x = Mathf.Cos(angle) * radius;
                float z = Mathf.Sin(angle) * radius;
                line.SetPosition(i, new Vector3(x, 0f, z));
            }
        }
    }
}
