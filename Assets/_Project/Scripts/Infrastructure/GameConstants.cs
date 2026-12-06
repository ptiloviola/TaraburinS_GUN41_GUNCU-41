using UnityEngine;

namespace WolfPack.Infrastructure
{
    public static class GameConstants
    {
        public static class AnimatorStates
        {
            public static readonly int Locomotion = Animator.StringToHash("Locomotion");
            public static readonly int SpeedParam = Animator.StringToHash("Speed");
            public static readonly int TurnParam = Animator.StringToHash("Turn");

            public static readonly int Wait = Animator.StringToHash("A Wait");
            public static readonly int WaitRandomA = Animator.StringToHash("Wait_Random_A");
            public static readonly int WaitRandomB = Animator.StringToHash("Wait_Random_B");
            public static readonly int WaitRandomC = Animator.StringToHash("Wait_Random_C");
            public static readonly int WaitRandomD = Animator.StringToHash("Wait_Random_D");
            public static readonly int WaitRandomEStart = Animator.StringToHash("Wait_Random_E_St");
            public static readonly int WaitRandomELoop = Animator.StringToHash("Wait_Random_E_Loop");
            public static readonly int WaitRandomEEnd = Animator.StringToHash("Wait_Random_E_Ed");
            public static readonly int Howling = Animator.StringToHash("Howling");

            public static readonly int MoveWalk = Animator.StringToHash("Move_Walk");
            public static readonly int MoveTrot = Animator.StringToHash("Move_Trot");
            public static readonly int MoveRun = Animator.StringToHash("Move_Run");

            public static readonly int AttackStart = Animator.StringToHash("Attack_Attack_St");
            public static readonly int AttackShort = Animator.StringToHash("Attack_Attack_Short");
            public static readonly int AttackLong = Animator.StringToHash("Attack_Attack_Long");
            public static readonly int AttackWolfLink = Animator.StringToHash("Attack_Attack_WolfLink");
            public static readonly int AttackEnd = Animator.StringToHash("Attack_Attack_Ed");
            public static readonly int AttackWalkCurveL = Animator.StringToHash("Attack_Walk_Curve_L");
            public static readonly int AttackWalkCurveR = Animator.StringToHash("Attack_Walk_Curve_R");
            public static readonly int MoveAttackGear3 = Animator.StringToHash("Move_Attack_Gear_3");

            public static readonly int EatStart = Animator.StringToHash("Eat_St");
            public static readonly int EatLoop = Animator.StringToHash("Eat");
            public static readonly int EatEnd = Animator.StringToHash("Eat_Ed");

            public static readonly int ExRoar = Animator.StringToHash("Ex_Roar");
            public static readonly int Notice = Animator.StringToHash("Notice");
            public static readonly int NoticeHearing = Animator.StringToHash("Notice_Hearing");
            public static readonly int NoticeLook = Animator.StringToHash("Notice_Look");
            public static readonly int BackStep = Animator.StringToHash("BackStep");
            public static readonly int HitBackStep = Animator.StringToHash("Hit_BackStep");
            public static readonly int Damage = Animator.StringToHash("Damage");
            public static readonly int Standup = Animator.StringToHash("Standup");
            public static readonly int Dead = Animator.StringToHash("Dead");
            public static readonly int Appear = Animator.StringToHash("Appear");
        }

        public static class BoneNames
        {
            public const string Waist = "Waist";
            public const string SklRoot = "Skl_Root";
            public const string Root = "Root";
        }

        public static class Physics
        {
            public const float NavMeshSampleDistance = 6f;
        }
    }
}
