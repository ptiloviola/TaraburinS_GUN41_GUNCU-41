using System.Collections.Generic;
using UniRx;

namespace Models.Interfaces
{
    public enum Bonuses
    {
        Star,
        Hearth
    }

    public interface IBonusModel
    {
        IReadOnlyReactiveCollection<Bonuses> CollectedBonuses { get; }

        void AddBonus(Bonuses bonus);

        void ConfirmCurrentTurnBonuses();

        void DiscardUnconfirmedBonuses();

        void ResetSessionBonuses();

        void SaveLastSessionBonuses();

        IReadOnlyDictionary<Bonuses, int> LoadLastSessionBonuses();
    }
}
