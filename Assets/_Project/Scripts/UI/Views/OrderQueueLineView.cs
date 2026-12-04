using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.UI.Views
{
    public sealed class OrderQueueLineView : MonoBehaviour
    {
        [SerializeField] private LineRenderer _lineRenderer;

        private void Awake()
        {
            Hide();
        }

        public void SetPath(IReadOnlyList<Vector3> worldPoints)
        {
            if (_lineRenderer == null)
            {
                return;
            }

            if (worldPoints == null || worldPoints.Count < 2)
            {
                Hide();
                return;
            }

            _lineRenderer.enabled = true;
            _lineRenderer.positionCount = worldPoints.Count;

            for (int i = 0; i < worldPoints.Count; i++)
            {
                _lineRenderer.SetPosition(i, worldPoints[i] + Vector3.up * 0.16f);
            }
        }

        public void Hide()
        {
            if (_lineRenderer != null && _lineRenderer.enabled)
            {
                _lineRenderer.enabled = false;
                _lineRenderer.positionCount = 0;
            }
        }
    }
}
