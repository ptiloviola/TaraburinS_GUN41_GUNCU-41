namespace WolfPack.Ecs
{
    public enum EcsFormationType
    {
        Swarm = 0,
        Platoon = 1,
        Wedge = 2,
        Line = 3,
        Circle = 4
    }

    public static class EcsFormationLabels
    {
        public const int FormationCount = 5;

        public static string GetDisplayName(EcsFormationType formation)
        {
            switch (formation)
            {
                case EcsFormationType.Swarm: return "Рой (Swarm)";
                case EcsFormationType.Platoon: return "Взвод (Platoon)";
                case EcsFormationType.Wedge: return "Клин (Wedge)";
                case EcsFormationType.Line: return "Шеренга (Line)";
                case EcsFormationType.Circle: return "Круг (Circle)";
                default: return "Рой (Swarm)";
            }
        }
    }
}
