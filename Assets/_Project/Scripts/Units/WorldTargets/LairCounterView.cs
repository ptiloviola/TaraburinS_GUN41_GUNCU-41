using TMPro;
using UnityEngine;

namespace WolfPack.Units.WorldTargets
{
    /// <summary>
    /// World-space billboard counter floating above the Wolf Lair showing stored Burgers, White Sheep &amp; Grey Sheep.
    /// Zero ECS references.
    /// </summary>
    public sealed class LairCounterView : MonoBehaviour
    {
        [SerializeField] private TMP_Text _counterText;

        private Transform _cachedTransform;
        private int _lastBurgers = -1;
        private int _lastWhite = -1;
        private int _lastGrey = -1;

        private void Awake()
        {
            _cachedTransform = transform;
            SetCounts(0, 0, 0);
        }

        public void SetCounts(int burgers, int whiteSheep, int greySheep)
        {
            if (burgers == _lastBurgers && whiteSheep == _lastWhite && greySheep == _lastGrey)
            {
                return;
            }

            _lastBurgers = burgers;
            _lastWhite = whiteSheep;
            _lastGrey = greySheep;

            if (_counterText != null)
            {
                _counterText.text = $"ЛОГОВО\nБургеры: {burgers}  |  Белые овцы: {whiteSheep}  |  Серые овцы: {greySheep}";
            }
        }

        public void SyncBillboard(Quaternion cameraRotation)
        {
            if (_cachedTransform == null)
            {
                _cachedTransform = transform;
            }

            _cachedTransform.rotation = cameraRotation;
        }
    }
}
