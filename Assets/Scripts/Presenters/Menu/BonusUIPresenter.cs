using Models.Interfaces;
using TMPro;
using UniRx;
using UnityEngine;
using Zenject;

namespace Presenters.Menu
{
    public sealed class BonusUIPresenter : MonoBehaviour
    {
        [SerializeField] private TMP_Text _starCountText;
        [SerializeField] private TMP_Text _hearthCountText;

        private IBonusModel _bonusModel;

        [Inject]
        private void Inject(IBonusModel bonusModel)
        {
            _bonusModel = bonusModel;

            _bonusModel.CollectedBonuses.ObserveAdd()
                .Subscribe(_ => UpdateBonusCounters())
                .AddTo(this);

            _bonusModel.CollectedBonuses.ObserveRemove()
                .Subscribe(_ => UpdateBonusCounters())
                .AddTo(this);

            _bonusModel.CollectedBonuses.ObserveReset()
                .Subscribe(_ => UpdateBonusCounters())
                .AddTo(this);

            UpdateBonusCounters();
        }

        private void UpdateBonusCounters()
        {
            var starCount = 0;
            var hearthCount = 0;

            foreach (var bonus in _bonusModel.CollectedBonuses)
            {
                switch (bonus)
                {
                    case Bonuses.Star:
                        starCount++;
                        break;
                    case Bonuses.Hearth:
                        hearthCount++;
                        break;
                }
            }

            if (_starCountText != null)
            {
                _starCountText.text = $"Stars: {starCount}";
            }

            if (_hearthCountText != null)
            {
                _hearthCountText.text = $"Hearths: {hearthCount}";
            }
        }
    }
}
