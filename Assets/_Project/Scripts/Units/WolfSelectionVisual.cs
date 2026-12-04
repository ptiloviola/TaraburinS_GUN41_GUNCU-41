using UnityEngine;

namespace WolfPack.Units
{
    public sealed class WolfSelectionVisual : MonoBehaviour
    {
        [SerializeField] private GameObject _selectionRing;

        public void SetSelected(bool isSelected)
        {
            if (_selectionRing != null && _selectionRing.activeSelf != isSelected)
            {
                _selectionRing.SetActive(isSelected);
            }
        }
    }
}
