using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.UI.Views
{
    public sealed class FormationPreviewView : MonoBehaviour
    {
        [SerializeField] private GameObject _slotMarkerPrefab;
        [SerializeField] private LineRenderer _facingArrowLine;

        private readonly List<Transform> _markerPool = new List<Transform>();

        private void Awake()
        {
            Hide();
        }

        public void Show(IReadOnlyList<Vector3> slotPositions, Vector3 anchorPoint, Vector3 forwardDirection)
        {
            if (slotPositions == null || slotPositions.Count == 0 || _slotMarkerPrefab == null)
            {
                Hide();
                return;
            }

            EnsureMarkerCount(slotPositions.Count);

            for (int i = 0; i < _markerPool.Count; i++)
            {
                bool active = i < slotPositions.Count;
                GameObject markerGo = _markerPool[i].gameObject;
                if (markerGo.activeSelf != active)
                {
                    markerGo.SetActive(active);
                }

                if (active)
                {
                    _markerPool[i].position = slotPositions[i] + Vector3.up * 0.08f;
                }
            }

            if (_facingArrowLine != null)
            {
                Vector3 dir = forwardDirection;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f)
                {
                    dir.Normalize();
                    _facingArrowLine.enabled = true;
                    _facingArrowLine.positionCount = 2;
                    Vector3 start = anchorPoint + Vector3.up * 0.14f;
                    _facingArrowLine.SetPosition(0, start);
                    _facingArrowLine.SetPosition(1, start + dir * 2.8f);
                }
                else
                {
                    _facingArrowLine.enabled = false;
                }
            }
        }

        public void Hide()
        {
            for (int i = 0; i < _markerPool.Count; i++)
            {
                if (_markerPool[i].gameObject.activeSelf)
                {
                    _markerPool[i].gameObject.SetActive(false);
                }
            }

            if (_facingArrowLine != null)
            {
                _facingArrowLine.enabled = false;
            }
        }

        private void EnsureMarkerCount(int required)
        {
            while (_markerPool.Count < required)
            {
                GameObject instance = Instantiate(_slotMarkerPrefab, transform);
                instance.SetActive(false);
                _markerPool.Add(instance.transform);
            }
        }
    }
}
