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

            // WolfPack_Animations_v1 / v1.1 — Stage 1: Extended Locomotion & Maneuvers
            public static readonly int T1RunStopSkid = Animator.StringToHash("T1_Run_Stop_Skid");
            public static readonly int T1RunBrakeToWalk = Animator.StringToHash("T1_Run_BrakeToWalk");
            public static readonly int T1SideStepL = Animator.StringToHash("T1_SideStep_L");
            public static readonly int T1SideStepR = Animator.StringToHash("T1_SideStep_R");
            public static readonly int T1SideHopL = Animator.StringToHash("T1_SideHop_L");
            public static readonly int T1SideHopR = Animator.StringToHash("T1_SideHop_R");
            public static readonly int T1Pivot90R = Animator.StringToHash("T1_Pivot_90_R");
            public static readonly int T1Pivot90L = Animator.StringToHash("T1_Pivot_90_L");
            public static readonly int T1Pivot180R = Animator.StringToHash("T1_Pivot_180_R");
            public static readonly int T1Pivot180L = Animator.StringToHash("T1_Pivot_180_L");
            public static readonly int T1WalkReverseClean = Animator.StringToHash("T1_Walk_Reverse_Clean");
            public static readonly int T3SniffWalk = Animator.StringToHash("T3_Sniff_Walk");

            // WolfPack_Animations_v1 — Stage 2: Combat, Duels, Reactions & Deaths
            public static readonly int T2BiteShakeNarrow = Animator.StringToHash("T2_BiteShake_Narrow");
            public static readonly int T2BiteShakeWide = Animator.StringToHash("T2_BiteShake_Wide");
            public static readonly int T2RearUpAttack = Animator.StringToHash("T2_RearUpAttack");
            public static readonly int T2PounceLunge = Animator.StringToHash("T2_Pounce_Lunge");
            public static readonly int T3StaggerBulletHit = Animator.StringToHash("T3_Stagger_BulletHit");
            public static readonly int T2DeathShotKnockback = Animator.StringToHash("T2_Death_ShotKnockback");
            public static readonly int T2DeathSideB = Animator.StringToHash("T2_Death_Side_B");

            // WolfPack_Animations_v1 — Stage 3: Carry & Drag Sequences
            public static readonly int T2PickupGrabMouth = Animator.StringToHash("T2_Pickup_Grab_Mouth");
            public static readonly int T2WalkCarryMouth = Animator.StringToHash("T2_Walk_CarryMouth");
            public static readonly int T2DropDepositMouth = Animator.StringToHash("T2_Drop_Deposit_Mouth");
            public static readonly int T2DragHeavyStart = Animator.StringToHash("T2_DragHeavy_Start");
            public static readonly int T2DragHeavyLoop = Animator.StringToHash("T2_DragHeavy_Loop");
            public static readonly int T2DragHeavyEnd = Animator.StringToHash("T2_DragHeavy_End");

            // WolfPack_Animations_v1 — Stage 4: Social & Rest
            public static readonly int T3SubmissiveCower = Animator.StringToHash("T3_Submissive_Cower");
            public static readonly int T3SubmissiveCowerTremble = Animator.StringToHash("T3_Submissive_Cower_Tremble");
            public static readonly int T3AlphaIntimidate = Animator.StringToHash("T3_Alpha_Intimidate");
            public static readonly int T3ShakeOffSnow = Animator.StringToHash("T3_ShakeOff_Snow");
            public static readonly int T4LieDownCurlStart = Animator.StringToHash("T4_LieDown_Curl_St");
            public static readonly int T3StretchAfterSleep = Animator.StringToHash("T3_Stretch_AfterSleep");
            public static readonly int T4DigSnow = Animator.StringToHash("T4_Dig_Snow");
            public static readonly int T4PlayBow = Animator.StringToHash("T4_PlayBow");
            public static readonly int T4HowlChorusB = Animator.StringToHash("T4_Howl_Chorus_B");
        }

        public static class BoneNames
        {
            public const string Waist = "Waist";
            public const string SklRoot = "Skl_Root";
            public const string Root = "Root";
            public const string Spine1 = "Spine_1";
            public const string Spine2 = "Spine_2";
            public const string Tail1 = "Tail_1";
            public const string Tail2 = "Tail_2";
            public const string Neck1 = "Neck_1";
            public const string Head = "Head";
            public const string Chin = "Chin";
            public const string ChinEnd = "Chin_end";
            public const string ToeFL = "Toe_1_FL";
            public const string ToeFLEnd = "Toe_1_FL_end";
            public const string ToeFR = "Toe_1_FR";
            public const string ToeFREnd = "Toe_1_FR_end";
            public const string ToeBL = "Toe_1_BL";
            public const string ToeBLEnd = "Toe_1_BL_end";
            public const string ToeBR = "Toe_1_BR";
            public const string ToeBREnd = "Toe_1_BR_end";
        }

        public static class Physics
        {
            public const float NavMeshSampleDistance = 6f;
        }
    }
}
