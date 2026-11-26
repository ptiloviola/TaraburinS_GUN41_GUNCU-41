using Models.Interfaces;
using TMPro;
using UnityEngine;
using Zenject;

namespace Presenters.Menu
{
    public sealed class MainMenuBonusPresenter : MonoBehaviour
    {
        [SerializeField] private TMP_Text _starCountText;
        [SerializeField] private TMP_Text _hearthCountText;

        private IBonusModel _bonusModel;

        [Inject]
        private void Inject(IBonusModel bonusModel) => _bonusModel = bonusModel;

        private void Start()
        {
            var lastSessionBonuses = _bonusModel.LoadLastSessionBonuses();

            if (_starCountText != null)
            {
                var stars = lastSessionBonuses.TryGetValue(Bonuses.Star, out var count) ? count : 0;
                _starCountText.text = $"Stars: {stars}";
            }

            if (_hearthCountText != null)
            {
                var hearths = lastSessionBonuses.TryGetValue(Bonuses.Hearth, out var count) ? count : 0;
                _hearthCountText.text = $"Hearths: {hearths}";
            }
        }
    }
}
