using System;
using System.Collections.Generic;
using Core.SaveLoad;
using Models.Interfaces;
using UniRx;

namespace Models
{
    public sealed class BonusModel : IBonusModel
    {
        private const string BonusKeyPrefix = "LastSessionBonus_";

        private readonly ISaveLoadDataHandler _saveLoadDataHandler;
        private readonly ReactiveCollection<Bonuses> _collectedBonuses = new();
        private int _confirmedBonusCount;

        public IReadOnlyReactiveCollection<Bonuses> CollectedBonuses => _collectedBonuses;

        public BonusModel(ISaveLoadDataHandler saveLoadDataHandler)
        {
            _saveLoadDataHandler = saveLoadDataHandler;
        }

        public void AddBonus(Bonuses bonus) => _collectedBonuses.Add(bonus);

        public void ConfirmCurrentTurnBonuses()
        {
            _confirmedBonusCount = _collectedBonuses.Count;
            SaveLastSessionBonuses();
        }

        public void DiscardUnconfirmedBonuses()
        {
            while (_collectedBonuses.Count > _confirmedBonusCount)
            {
                _collectedBonuses.RemoveAt(_collectedBonuses.Count - 1);
            }

            SaveLastSessionBonuses();
        }

        public void ResetSessionBonuses()
        {
            _confirmedBonusCount = 0;
            _collectedBonuses.Clear();
        }

        public void SaveLastSessionBonuses()
        {
            var counts = new Dictionary<Bonuses, int>();
            foreach (Bonuses bonusType in Enum.GetValues(typeof(Bonuses)))
            {
                counts[bonusType] = 0;
            }

            foreach (var bonus in _collectedBonuses)
            {
                counts[bonus]++;
            }

            foreach (var pair in counts)
            {
                _saveLoadDataHandler.SaveInt(GetSaveKey(pair.Key), pair.Value);
            }
        }

        public IReadOnlyDictionary<Bonuses, int> LoadLastSessionBonuses()
        {
            var counts = new Dictionary<Bonuses, int>();
            foreach (Bonuses bonusType in Enum.GetValues(typeof(Bonuses)))
            {
                var count = _saveLoadDataHandler.TryLoadInt(GetSaveKey(bonusType), out var saved) ? saved : 0;
                counts[bonusType] = count;
            }

            return counts;
        }

        private static string GetSaveKey(Bonuses bonus) => $"{BonusKeyPrefix}{bonus}";
    }
}
