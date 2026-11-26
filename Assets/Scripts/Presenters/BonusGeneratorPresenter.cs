using System;
using Messages;
using Models.Interfaces;
using UniRx;
using UnityEngine;
using Views;
using Zenject;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Presenters
{
    public sealed class BonusGeneratorPresenter : IInitializable, IDisposable
    {
        private const float GapPadding = 0.35f;

        private readonly IBonusModel _bonusModel;
        private readonly IBuildingModel _buildingModel;
        private readonly IMessageBroker _messageBroker;
        private readonly GameObject _bonusPrefab;
        private readonly CompositeDisposable _disposables = new();

        private BonusView _bonusView;

        public BonusGeneratorPresenter(
            IBonusModel bonusModel,
            IBuildingModel buildingModel,
            IMessageBroker messageBroker,
            [Inject(Id = Constants.BonusIdentifier)] GameObject bonusPrefab)
        {
            _bonusModel = bonusModel;
            _buildingModel = buildingModel;
            _messageBroker = messageBroker;
            _bonusPrefab = bonusPrefab;
        }

        public void Initialize()
        {
            _bonusModel.ResetSessionBonuses();

            var bonusObject = Object.Instantiate(_bonusPrefab);
            _bonusView = bonusObject.GetComponent<BonusView>();
            _bonusView.Hide();

            _messageBroker.Receive<CameraMoveCompletedMessage>()
                .Subscribe(_ => SpawnBonusBetweenBuildings())
                .AddTo(_disposables);

            _messageBroker.Receive<MoveSuccessfulMessage>()
                .Subscribe(_ => _bonusModel.ConfirmCurrentTurnBonuses())
                .AddTo(_disposables);

            _messageBroker.Receive<MoveFailedMessage>()
                .Subscribe(_ => OnMoveFailed())
                .AddTo(_disposables);
        }

        public void Dispose() => _disposables.Dispose();

        private void SpawnBonusBetweenBuildings()
        {
            var (minGap, maxGap) = _buildingModel.GetGapBetweenBuildingsRange();
            var minX = minGap + GapPadding;
            var maxX = maxGap - GapPadding;

            if (minX >= maxX)
            {
                _bonusView.Hide();
                return;
            }

            var spawnX = Random.Range(minX, maxX);
            var spawnY = _buildingModel.GetPositionForPlayer(true).y;
            var bonusType = GetRandomBonusType();

            _bonusView.Setup(bonusType, new Vector2(spawnX, spawnY), OnBonusCollected);
        }

        private void OnBonusCollected(Bonuses bonus) => _bonusModel.AddBonus(bonus);

        private void OnMoveFailed()
        {
            _bonusView.Hide();
            _bonusModel.DiscardUnconfirmedBonuses();
        }

        private static Bonuses GetRandomBonusType()
        {
            var values = (Bonuses[])Enum.GetValues(typeof(Bonuses));
            return values[Random.Range(0, values.Length)];
        }
    }
}
