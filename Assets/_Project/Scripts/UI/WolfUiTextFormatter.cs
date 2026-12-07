using WolfPack.Units;

namespace WolfPack.UI
{
    public static class WolfUiTextFormatter
    {
        public static string FormatRankTitle(WolfRankTier tier)
        {
            switch (tier)
            {
                case WolfRankTier.Alpha: return "Альфа";
                case WolfRankTier.Beta: return "Бета";
                default: return "Омега";
            }
        }

        public static string FormatActivityStatus(WolfActivityStatus status)
        {
            switch (status)
            {
                case WolfActivityStatus.Dead: return "Погиб";
                case WolfActivityStatus.Dueling: return "Стычка!";
                case WolfActivityStatus.LyingDown: return "Сытый (лежит)";
                case WolfActivityStatus.Resting: return "Сытый (отдыхает)";
                case WolfActivityStatus.SteppingAwayFromFood: return "Отходит от еды";
                case WolfActivityStatus.ApproachingTarget: return "Пробивается к цели";
                case WolfActivityStatus.Attacking: return "Атака";
                case WolfActivityStatus.ApproachingFood: return "Пробивается к еде";
                case WolfActivityStatus.Eating: return "Ест";
                case WolfActivityStatus.Moving: return "Движение";
                case WolfActivityStatus.TrappedHowl: return "Заперт (воет!)";
                case WolfActivityStatus.Howling: return "Вой";
                case WolfActivityStatus.Patrol: return "Патруль";
                case WolfActivityStatus.Appearing: return "Появление";
                default: return "Покой";
            }
        }
    }
}
