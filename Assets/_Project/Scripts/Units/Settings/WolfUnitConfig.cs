using System;
using UnityEngine;

namespace WolfPack.Units
{
    [Serializable]
    public struct WolfBalanceData
    {
        [Header("Movement Speeds & Turning")]
        [Min(0.5f)] public float PatrolWalkSpeed;
        [Min(0.5f)] public float SprintRunSpeed;
        [Tooltip("Базовая угловая скорость поворота на шаге (°/с)")]
        [Min(40f)] public float AngularTurnSpeed;
        [Tooltip("Множитель скорости поворота на полном бегу (0.62 = более широкая, плавная дуга разворота на галопе)")]
        [Range(0.25f, 1f)] public float RunTurnRateMultiplier;
        [Tooltip("Максимальное снижение скорости в крутом повороте — работает и на бегу, и на шаге")]
        [Range(0f, 0.75f)] public float TurnSlowdownMax;
        [Tooltip("Плавность набора угловой скорости (инерция корпуса при входе/выходе из поворота)")]
        [Range(1.5f, 15f)] public float TurnInertiaResponsiveness;
        [Tooltip("Ускорение перебора лап (Animator.speed) при крутых поворотах (0.42 = до +42% к частоте шагов)")]
        [Range(0f, 1.0f)] public float TurnCadenceBoostMax;
        [Tooltip("Угол (°), свыше которого волк сначала разворачивается на месте, прежде чем начать движение")]
        [Range(35f, 130f)] public float PivotStopAngleDegrees;
        [Tooltip("Скорость разворота на месте (°/с) при переборе лапами с нулевой точки")]
        [Range(90f, 320f)] public float PivotInPlaceTurnSpeed;
        [Tooltip("Угол (°), при достижении которого волк выходит из разворота на месте и начинает движение вперёд")]
        [Range(10f, 65f)] public float PivotExitAngleDegrees;
        [Tooltip("Темп перебора лап (Animator.speed) на шаге/рыси — подгонка шага лап под скорость земли")]
        [Range(0.4f, 2.5f)] public float WalkAnimSpeedScale;
        [Tooltip("Темп перебора лап (Animator.speed) на бегу/галопе — подгонка галопа под скорость земли")]
        [Range(0.4f, 2.5f)] public float RunAnimSpeedScale;
        [Tooltip("Темп перебора лап (Animator.speed) при радикальном развороте на месте")]
        [Range(0.7f, 2.4f)] public float PivotAnimSpeedScale;
        [Tooltip("Чувствительность входа в клипы поворота Move_*_Curve_L/R (больше = раньше и сильнее изгиб корпуса)")]
        [Range(0.4f, 2.0f)] public float TurnAnimSensitivity;
        [Tooltip("Плавность перетекания Blend Tree между прямым ходом и поворотом (сек)")]
        [Range(0.04f, 0.45f)] public float LocomotionTurnDampTime;
        [Tooltip("Макс. крен (наклон) корпуса внутрь поворота на скорости (°)")]
        [Range(0f, 15f)] public float TurnBankMaxDegrees;
        [Min(2f)] public float MoveAcceleration;

        [Header("Clear-Space Sprint Gait & Corner Offset")]
        [Tooltip("Сколько метров чистого пути впереди нужно для перехода в галоп (сброс в шаг происходит на ~70% от этой дистанции)")]
        [Range(4f, 15f)] public float SprintClearSpaceDistance;
        [Tooltip("Максимальный безопасный угол поворота/изгиба на бегу (°), при котором галоп и анимация бега не прерываются")]
        [Range(12f, 65f)] public float SprintSafeTurnAngle;
        [Tooltip("Множитель скорости шага для манёвров в лабиринте, поворотах и толпе (1.18 = ~3.3 м/с)")]
        [Range(0.85f, 1.75f)] public float ManeuverWalkSpeedMultiplier;
        [Tooltip("Порог плотности толпы впереди, при котором бегущий волк плавно переходит на шаг")]
        [Range(0.3f, 2.8f)] public float SprintCrowdCongestionLimit;
        [Tooltip("Минимальное время удержания шага/галопа перед обратной сменой аллюра (гистерезис, сек)")]
        [Range(0.2f, 2.0f)] public float GaitHoldDuration;
        [Tooltip("Отступ промежуточных углов NavMesh от стен к центру коридора (м)")]
        [Range(0f, 1.0f)] public float CornerWallOffset;

        [Header("Smooth Braking & 180 U-Turn Geometry (ECS / Flow Field)")]
        [Tooltip("За сколько метров до поворота или лобовой стены волк начинает плавно сбрасывать скорость (м)")]
        [Range(3.0f, 12.0f)] public float ObstacleBrakeDistance;
        [Tooltip("Плавность торможения перед поворотом, стеной или разворотом (м/с²)")]
        [Range(3.0f, 18.0f)] public float CornerBrakeDeceleration;
        [Tooltip("Плавность разгона при переходе с шага/манёвра обратно в галоп (м/с²)")]
        [Range(2.0f, 15.0f)] public float SprintTransitionRate;
        [Tooltip("Компактный радиус дуги разворота 180° при старте с места (м)")]
        [Range(0.25f, 1.60f)] public float StandstillUturnRadius;
        [Tooltip("Более широкий радиус дуги разворота 180° при развороте с шага или после торможения с галопа (м)")]
        [Range(0.50f, 2.80f)] public float MovingUturnRadius;
        [Tooltip("Угловая скорость корпуса в полном развороте 180° (°/с) — автоматически задаёт линейную скорость v = w * R")]
        [Range(60f, 155f)] public float UturnAngularSpeed;
        [Tooltip("Калибровка темпа проигрывания клипа поворота под землю во время крутых дуг и разворота 180°")]
        [Range(0.50f, 2.20f)] public float UturnAnimSpeedScale;

        [Header("Maneuvers: Pivot 90/180 & Wander Cone (v1.1)")]
        [Tooltip("Мин. угол поворота для разворота на месте Pivot_90 (°)")]
        [Range(40f, 115f)] public float Pivot90MinAngleDeg;
        [Tooltip("Мин. угол поворота для разворота на месте Pivot_180 (°)")]
        [Range(110f, 165f)] public float Pivot180MinAngleDeg;
        [Tooltip("Макс. скорость хода для входа в разворот на месте (м/с)")]
        [Range(0.3f, 3.0f)] public float PivotMaxEntrySpeed;
        [Tooltip("Кулдаун между разворотами на месте (с)")]
        [Range(0.2f, 4.0f)] public float PivotCooldownSeconds;
        [Tooltip("Макс. теснота толпы впереди для разрешения Pivot (меньше = только на просторе)")]
        [Range(0.05f, 1.5f)] public float PivotMaxCongestion;
        [Tooltip("Полуширина конуса взгляда при свободном блуждании (±°)")]
        [Range(25f, 180f)] public float WanderForwardConeDeg;

        [Header("Maneuvers: Gallop Braking (BrakeToWalk / Skid)")]
        [Tooltip("Мин. скорость галопа для запуска плавного торможения BrakeToWalk (м/с)")]
        [Range(4.0f, 9.5f)] public float BrakeToWalkMinSpeed;
        [Tooltip("Дистанция до цели для плавного торможения BrakeToWalk (м)")]
        [Range(1.8f, 7.0f)] public float BrakeToWalkApproachDistance;
        [Tooltip("Длительность плавного гашения скорости внутри BrakeToWalk (с)")]
        [Range(0.25f, 0.72f)] public float BrakeToWalkDecelDuration;
        [Tooltip("Целевая скорость выхода из BrakeToWalk в шаг (м/с)")]
        [Range(1.4f, 3.6f)] public float BrakeToWalkExitSpeed;
        [Tooltip("Угол резкого разворота на галопе для экстренного юза Run_Stop_Skid (°)")]
        [Range(95f, 175f)] public float SkidReversalAngleDeg;

        [Header("Maneuvers: Dodges & Sniff (SideHop / SideStep / Sniff)")]
        [Tooltip("Мин. скорость бокового толчка блока/турникета для отпрыжки SideHop (м/с)")]
        [Range(0.7f, 3.5f)] public float SideHopMinImpactSpeed;
        [Tooltip("Множитель дистанции/импульса боковой отпрыжки SideHop (1.0 = базовый прыжок)")]
        [Range(0.4f, 2.2f)] public float SideHopLeapScale;
        [Tooltip("Кулдаун между боковыми отпрыжками SideHop (с)")]
        [Range(0.2f, 2.5f)] public float SideHopCooldownSeconds;
        [Tooltip("Порог боковой скорости для включения переступа SideStep (м/с)")]
        [Range(0.10f, 0.80f)] public float SideStepEnterSpeed;
        [Tooltip("Мин. время удержания стороны SideStep (анти-дребезг в толпе, с)")]
        [Range(0.15f, 1.0f)] public float SideStepHoldDuration;
        [Tooltip("Шанс включения Sniff_Walk на прямой прогулке в блуждании (0..1)")]
        [Range(0f, 1f)] public float SniffWalkChance;

        [Header("Pack Liveliness: Reaction Wave & Gait Desync (1.5)")]
        [Tooltip("Макс. задержка реакции Альфы на групповой приказ (с)")]
        [Range(0f, 0.25f)] public float AlphaReactionDelayMax;
        [Tooltip("Вес пространственной волны от точки клика (0 = случайный разброс, 1 = строгая волна от ближних к дальним)")]
        [Range(0f, 1f)] public float ReactionWaveSpatialWeight;
        [Tooltip("Приоритет высокого ранга в скорости реакции на приказ (0 = все равны, 1 = высокий ранг заметно быстрее)")]
        [Range(0f, 1f)] public float ReactionRankPriority;
        [Tooltip("Рассинхрон стартовой фазы шага/галопа по стае (0 = в ногу, 1 = полный разброс цикла 0..100%)")]
        [Range(0f, 1f)] public float GaitPhaseDesyncAmount;
        [Tooltip("Индивидуальный разброс темпа/каденции лап (±0.05 = ±5% между волками)")]
        [Range(0f, 0.20f)] public float IndividualCadenceSpread;

        [Header("Pack Liveliness: Procedural Head Look-At & Body Pitch Lean (1.5b)")]
        [Tooltip("Макс. горизонтальный угол поворота головы/шеи на цель или угрозу (°, 0 = выкл.)")]
        [Range(0f, 65f)] public float HeadLookMaxYawDeg;
        [Tooltip("Макс. угол взгляда ВВЕРХ относительно горизонта (°, напр. на высокого охотника)")]
        [Range(0f, 35f)] public float HeadLookMaxPitchUpDeg;
        [Tooltip("Макс. угол взгляда ВНИЗ относительно горизонта (°, напр. на бургер или овцу)")]
        [Range(0f, 45f)] public float HeadLookMaxPitchDownDeg;
        [Tooltip("Мягкий предел подъёма головы вверх на спокойных позах с опущенной мордой (A Wait / Move_Walk / Move_Trot)")]
        [Range(0f, 40f)] public float HeadLookLowPoseMaxLiftDeg;
        [Tooltip("Доля поворота, которую берёт шея Neck_1 (остальное добирает Head)")]
        [Range(0f, 0.70f)] public float HeadLookNeckShare;
        [Tooltip("Плавность/скорость поворота головы при слежении за целью")]
        [Range(2f, 16f)] public float HeadLookResponsiveness;
        [Tooltip("Дистанция от камеры, в пределах которой активен процедурный взгляд (м)")]
        [Range(0f, 90f)] public float HeadLookLodDistanceMeters;
        [Tooltip("Макс. количество ближайших к камере волков с активным взглядом (LOD бюджет)")]
        [Range(0, 120)] public int HeadLookMaxActiveWolves;
        [Tooltip("Макс. продольный наклон корпуса при старте галопа и торможении (°)")]
        [Range(0f, 10f)] public float BodyPitchLeanMaxDegrees;

        [Header("Terrain Slope Alignment (1.5c)")]
        [Tooltip("Сила выравнивания корпуса волка по уклону холмов Hill_* (0 = строго горизонтально, 1 = полный уклон)")]
        [Range(0f, 1f)] public float SlopeAlignmentStrength;
        [Tooltip("Макс. угол наклона корпуса волка на крутых склонах (°)")]
        [Range(0f, 35f)] public float SlopeAlignmentMaxDeg;

        [Header("Procedural Plasticity (1.5d — Whitelist-Safe Spine & Tail)")]
        [Tooltip("Сила горизонтального изгиба Spine_1 на дугах Trot/Run (0 = выкл, только прямой бег!)")]
        [Range(0f, 1f)] public float SpineBendStrength;
        [Tooltip("Максимальный горизонтальный угол изгиба Spine_1 в повороте (градусы, строго вокруг +Y)")]
        [Range(0f, 18f)] public float SpineBendMaxYawDeg;
        [Tooltip("Сила живой пластики хвоста Tail_1/2 (ранг/настроение, противовес в дуге, мягкое покачивание; 0 = выкл)")]
        [Range(0f, 1f)] public float TailPlasticityStrength;

        [Header("Patrol & Idle")]
        [Min(0.5f)] public float IdleMinDuration;
        [Min(0.5f)] public float IdleMaxDuration;
        [Tooltip("Мин. время ожидания на точке после приказа перемещения до авто-перехода в патруль")]
        [Min(0.5f)] public float PostCommandIdleMinDuration;
        [Tooltip("Макс. время ожидания на точке после приказа перемещения (разбежка по стае)")]
        [Min(1f)] public float PostCommandIdleMaxDuration;
        [Min(2f)] public float PatrolRadius;
        [Min(0.2f)] public float PatrolArrivalThreshold;
        [Range(0f, 1f)] public float RandomIdleVariantChance;

        [Header("Attack & Eat")]
        [Min(0.2f)] public float AttackStartDuration;
        [Min(0.2f)] public float AttackCycleDuration;
        [Min(1f)] public float AttackDamagePerHit;
        [Min(0.2f)] public float EatStartDuration;
        [Min(1f)] public float EatAmountPerSecond;
        [Min(0.8f)] public float RingSlotSpacing;

        [Header("Social & Dominance")]
        [Range(0f, 0.5f)] public float AlphaChance;
        [Range(50f, 95f)] public float AlphaRankThreshold;
        [Range(0f, 0.3f)] public float AlphaVisualScaleBonus;
        [Min(0f)] public float MaxReactionDelay;
        [Range(0f, 0.25f)] public float IndividualSpeedSpread;
        [Min(0f)] public float DominancePerAttackHit;
        [Min(0f)] public float DominancePerKillBonus;
        [Min(0f)] public float DominancePerEatSecond;
        [Min(0f)] public float DominancePerLastBiteBonus;
        [Min(0f)] public float DominancePerDuelWin;
        [Min(0f)] public float DominancePerDuelKillBonus;
        [Min(0f)] public float DominancePerDuelLoss;

        [Header("Pack Balance & Rank Decay")]
        [Tooltip("Базовое падение ранга в секунду вне активного боя/еды")]
        [Min(0f)] public float DominanceDecayPerSecond;
        [Tooltip("Порог сытости, ниже которого ранг начинает таять быстрее")]
        [Range(5f, 70f)] public float HungryDecaySatietyThreshold;
        [Tooltip("Множитель скорости падения ранга при полном голоде (Satiety = 0)")]
        [Min(1f)] public float HungryDominanceDecayMultiplier;
        [Tooltip("Преимущество в скорости от высокого ранга (например 0.42 = ощутимый перевес Альфы над Омегой)")]
        [Range(0f, 0.8f)] public float RankSpeedBonusMax;
        [Tooltip("Прибавка к силе удара от высокого ранга (1.10 = более чем вдвое сильнее Омеги)")]
        [Range(0f, 2.5f)] public float RankDamageBonusMax;
        [Tooltip("Прибавка к силе удара от сытости (0.35 = до +35% урона у сытого волка)")]
        [Range(0f, 1.0f)] public float SatietyDamageBonusMax;
        [Tooltip("Насколько сильно перевес боевой мощи влияет на исход стычки (0 = 50/50, 1 = строго по силе)")]
        [Range(0f, 1f)] public float DuelPowerInfluence;

        [Header("Health & Duel Combat")]
        [Min(10f)] public float MaxHealth;
        [Min(0f)] public float DuelLoserDamage;
        [Min(0f)] public float DuelWinnerDamage;
        [Min(0f)] public float HealthRegenWhenSatiatedPerSec;
        [Min(0.5f)] public float DeathAnimationDuration;
        [Tooltip("Если включено, трупы волков остаются лежать на сцене и становятся NavMeshObstacle-препятствиями")]
        public bool KeepCorpsesAsObstaclesByDefault;
        [Tooltip("Во сколько раз чаще голодный волк вступает в стычки")]
        [Min(1f)] public float HungerAggressionMultiplier;
        [Tooltip("Шанс того, что сытый волк в простое/патруле сам отойдёт полежать")]
        [Range(0f, 1f)] public float SatiatedIdleRestChance;
        [Tooltip("Шанс того, что наевшийся волк после отхода в сторону именно приляжет (иначе просто спокойно стоит)")]
        [Range(0f, 1f)] public float SatiatedRestLieDownChance;

        [Header("Satiety & Rest")]
        [Min(0.5f)] public float SatietyPerEatSecond;
        [Min(0.5f)] public float SatietyPerAttackHit;
        [Min(0f)] public float HungerDecayPerSecond;
        [Range(50f, 100f)] public float SatietyFullThreshold;
        [Range(5f, 40f)] public float DesperateHungerThreshold;
        [Min(1f)] public float RestDurationMin;
        [Min(2f)] public float RestDurationMax;
        [Min(2f)] public float RestRetreatDistance;
        [Min(1f)] public float RivalryMaxRankDiff;
        [Min(0.8f)] public float DuelTriggerDistance;
        [Tooltip("Дистанция между концами голов (мордами) дерущихся волков (м)")]
        [Range(0f, 3f)] public float DuelSnoutDistance;
        [Range(0f, 1f)] public float DuelChancePerCheck;
        [Min(0.3f)] public float DuelCheckInterval;
        [Min(0.5f)] public float DuelDuration;
        [Min(1f)] public float DuelCooldown;
        [Min(0.5f)] public float SnarlTriggerDistance;
        [Range(0f, 1f)] public float SnarlChancePerCheck;
        [Min(0.3f)] public float SnarlCheckInterval;
        [Min(0.3f)] public float SnarlDuration;
        [Min(1f)] public float SnarlCooldown;
        [Min(2f)] public float AttackMoveAggroRadius;
        [Tooltip("Максимальный радиус распространения тревожного воя стаи при виде охотника (м)")]
        [Range(6f, 65f)] public float HowlAlertRadius;
        [Tooltip("Скорость распространения звуковой волны тревожного воя по карте (м/с)")]
        [Range(5f, 45f)] public float HowlAlertWaveSpeed;

        [Header("Animation")]
        [Min(0.01f)] public float DefaultCrossFadeDuration;
        [Min(0.05f)] public float MaxAttackLungeDistance;
        [Min(0.1f)] public float AppearDuration;
        [Range(0f, 1f)] public float VictoryHowlChance;
        [Min(0.5f)] public float VictoryHowlDuration;
        [Tooltip("Сколько секунд подряд путь должен быть недостижим, прежде чем запертый волк начнёт выть")]
        [Range(0.5f, 12f)] public float TrappedHowlDelaySeconds;

        [Header("Phase 4: Sleep, Winter Idle & Social Animations")]
        [Tooltip("Минимальная длительность глубокого свёрнутого сна Wait_Random_D после T4_LieDown_Curl_St (с)")]
        [Range(4f, 20f)] public float SleepCurlDurationMin;
        [Tooltip("Максимальная длительность глубокого свёрнутого сна Wait_Random_D (с)")]
        [Range(6f, 24f)] public float SleepCurlDurationMax;
        [Tooltip("Шанс отряхнуться от снега (T3_ShakeOff_Snow) сразу после потягивания (T3_Stretch_AfterSleep)")]
        [Range(0f, 1f)] public float PostSleepShakeChance;
        [Tooltip("Шанс рытья снега (T4_Dig_Snow) в спокойном Idle")]
        [Range(0f, 1f)] public float IdleDigSnowChance;
        [Tooltip("Минимальная длительность рытья снега T4_Dig_Snow (с)")]
        [Range(1.0f, 6.0f)] public float IdleDigSnowDurationMin;
        [Tooltip("Максимальная длительность рытья снега T4_Dig_Snow (с)")]
        [Range(1.5f, 8.0f)] public float IdleDigSnowDurationMax;
        [Tooltip("Шанс спонтанного отряхивания от снега (T3_ShakeOff_Snow) в спокойном Idle")]
        [Range(0f, 1f)] public float IdleShakeOffSnowChance;
        [Tooltip("Интервал проверки бескровных социальных сценок в стае (с)")]
        [Range(0.4f, 8.0f)] public float SocialCheckInterval;
        [Tooltip("Максимальная дистанция между волками для социальной сценки (м)")]
        [Range(1.5f, 8.0f)] public float SocialTriggerDistance;
        [Tooltip("Кулдаун между социальными сценками у одного волка (с)")]
        [Range(1.0f, 30.0f)] public float SocialCooldown;
        [Tooltip("Минимальная разница ранга (Dominance) для запугивания Альфа -> младший")]
        [Range(5f, 60f)] public float SocialRankDiffThreshold;
        [Tooltip("Шанс сценки запугивания (T3_Alpha_Intimidate + T3_Submissive_Cower)")]
        [Range(0f, 1f)] public float SocialIntimidateChance;
        [Tooltip("Разница ранга для длинной дрожи (T3_Submissive_Cower_Tremble, 4.6 с) вместо короткого прижимания")]
        [Range(15f, 80f)] public float SocialTrembleRankDiff;
        [Tooltip("Шанс дружелюбного парного поклона (T4_PlayBow) среди равных сытых волков")]
        [Range(0f, 1f)] public float SocialPlayBowChance;
        [Tooltip("Шанс подхвата хорового воя (T4_Howl_Chorus_B) свободными соседями")]
        [Range(0f, 1f)] public float ChorusHowlChance;
        [Tooltip("Радиус подхвата хорового воя стаей (м)")]
        [Range(4f, 35f)] public float ChorusHowlRadius;
        [Tooltip("Максимум волков, подхватывающих один хоровой вой")]
        [Range(0, 12)] public int ChorusHowlMaxResponders;
        [Tooltip("Шанс атмосферного сольного воя свободной Альфы в покое (запускает хор)")]
        [Range(0f, 0.5f)] public float AmbientAlphaHowlChance;
    }

    [CreateAssetMenu(fileName = "WolfUnitSettings", menuName = "WolfPack/Settings/Wolf Unit Settings")]
    public sealed class WolfUnitConfig : ScriptableObject
    {
        [SerializeField] private string _unitId = "wolf_standard";
        [SerializeField] private WolfBalanceData _balance = new WolfBalanceData
        {
            PatrolWalkSpeed = 2.8f,
            SprintRunSpeed = 8.0f,
            AngularTurnSpeed = 95f,
            RunTurnRateMultiplier = 0.65f,
            TurnSlowdownMax = 0.35f,
            TurnInertiaResponsiveness = 4.6f,
            TurnCadenceBoostMax = 0.45f,
            PivotStopAngleDegrees = 78f,
            PivotInPlaceTurnSpeed = 185f,
            PivotExitAngleDegrees = 32f,
            WalkAnimSpeedScale = 1.0f,
            RunAnimSpeedScale = 1.0f,
            PivotAnimSpeedScale = 1.55f,
            TurnAnimSensitivity = 1.0f,
            LocomotionTurnDampTime = 0.18f,
            TurnBankMaxDegrees = 6.0f,
            MoveAcceleration = 10.5f,
            SprintClearSpaceDistance = 7.5f,
            SprintSafeTurnAngle = 28f,
            ManeuverWalkSpeedMultiplier = 1.18f,
            SprintCrowdCongestionLimit = 1.15f,
            GaitHoldDuration = 0.72f,
            CornerWallOffset = 0.56f,
            ObstacleBrakeDistance = 6.5f,
            CornerBrakeDeceleration = 9.0f,
            SprintTransitionRate = 4.0f,
            StandstillUturnRadius = 0.90f,
            MovingUturnRadius = 1.40f,
            UturnAngularSpeed = 90f,
            UturnAnimSpeedScale = 0.95f,
            Pivot90MinAngleDeg = 65f,
            Pivot180MinAngleDeg = 132f,
            PivotMaxEntrySpeed = 1.15f,
            PivotCooldownSeconds = 1.25f,
            PivotMaxCongestion = 0.35f,
            WanderForwardConeDeg = 65f,
            BrakeToWalkMinSpeed = 6.20f,
            BrakeToWalkApproachDistance = 3.85f,
            BrakeToWalkDecelDuration = 0.56f,
            BrakeToWalkExitSpeed = 2.35f,
            SkidReversalAngleDeg = 135f,
            SideHopMinImpactSpeed = 1.35f,
            SideHopLeapScale = 1.00f,
            SideHopCooldownSeconds = 0.65f,
            SideStepEnterSpeed = 0.22f,
            SideStepHoldDuration = 0.40f,
            SniffWalkChance = 0.50f,
            AlphaReactionDelayMax = 0.05f,
            ReactionWaveSpatialWeight = 0.65f,
            ReactionRankPriority = 0.50f,
            GaitPhaseDesyncAmount = 1.00f,
            IndividualCadenceSpread = 0.05f,
            HeadLookMaxYawDeg = 50f,
            HeadLookMaxPitchUpDeg = 20f,
            HeadLookMaxPitchDownDeg = 30f,
            HeadLookLowPoseMaxLiftDeg = 16f,
            HeadLookNeckShare = 0.42f,
            HeadLookResponsiveness = 8.0f,
            HeadLookLodDistanceMeters = 55f,
            HeadLookMaxActiveWolves = 45,
            BodyPitchLeanMaxDegrees = 4.5f,
            SlopeAlignmentStrength = 1.0f,
            SlopeAlignmentMaxDeg = 28f,
            SpineBendStrength = 0.75f,
            SpineBendMaxYawDeg = 10.0f,
            TailPlasticityStrength = 0.85f,
            IdleMinDuration = 2.0f,
            IdleMaxDuration = 4.5f,
            PostCommandIdleMinDuration = 3.5f,
            PostCommandIdleMaxDuration = 8.5f,
            PatrolRadius = 14f,
            PatrolArrivalThreshold = 0.7f,
            RandomIdleVariantChance = 0.35f,
            AttackStartDuration = 0.45f,
            AttackCycleDuration = 1.1f,
            AttackDamagePerHit = 12f,
            EatStartDuration = 0.5f,
            EatAmountPerSecond = 7.5f,
            RingSlotSpacing = 1.85f,
            AlphaChance = 0.16f,
            AlphaRankThreshold = 80f,
            AlphaVisualScaleBonus = 0.14f,
            MaxReactionDelay = 0.25f,
            IndividualSpeedSpread = 0.10f,
            DominancePerAttackHit = 3.5f,
            DominancePerKillBonus = 12.0f,
            DominancePerEatSecond = 2.4f,
            DominancePerLastBiteBonus = 6.0f,
            DominancePerDuelWin = 14.0f,
            DominancePerDuelKillBonus = 28.0f,
            DominancePerDuelLoss = 9.0f,
            DominanceDecayPerSecond = 0.55f,
            HungryDecaySatietyThreshold = 35f,
            HungryDominanceDecayMultiplier = 2.6f,
            RankSpeedBonusMax = 0.42f,
            RankDamageBonusMax = 1.10f,
            SatietyDamageBonusMax = 0.35f,
            DuelPowerInfluence = 0.65f,
            MaxHealth = 100f,
            DuelLoserDamage = 28f,
            DuelWinnerDamage = 10f,
            HealthRegenWhenSatiatedPerSec = 3.5f,
            DeathAnimationDuration = 2.0f,
            KeepCorpsesAsObstaclesByDefault = true,
            HungerAggressionMultiplier = 2.8f,
            SatiatedIdleRestChance = 0.45f,
            SatiatedRestLieDownChance = 0.80f,
            SatietyPerEatSecond = 22.0f,
            SatietyPerAttackHit = 6.0f,
            HungerDecayPerSecond = 1.35f,
            SatietyFullThreshold = 92f,
            DesperateHungerThreshold = 20f,
            RestDurationMin = 6.0f,
            RestDurationMax = 12.0f,
            RestRetreatDistance = 7.5f,
            RivalryMaxRankDiff = 16f,
            DuelTriggerDistance = 1.9f,
            DuelSnoutDistance = 0.75f,
            DuelChancePerCheck = 0.26f,
            DuelCheckInterval = 1.0f,
            DuelDuration = 1.35f,
            DuelCooldown = 5.5f,
            SnarlTriggerDistance = 2.3f,
            SnarlChancePerCheck = 0.28f,
            SnarlCheckInterval = 1.2f,
            SnarlDuration = 0.95f,
            SnarlCooldown = 4.0f,
            AttackMoveAggroRadius = 9.0f,
            HowlAlertRadius = 26.0f,
            HowlAlertWaveSpeed = 18.0f,
            DefaultCrossFadeDuration = 0.18f,
            MaxAttackLungeDistance = 0.45f,
            AppearDuration = 0.7f,
            VictoryHowlChance = 0.45f,
            VictoryHowlDuration = 1.85f,
            TrappedHowlDelaySeconds = 2.0f,
            SleepCurlDurationMin = 10.0f,
            SleepCurlDurationMax = 15.0f,
            PostSleepShakeChance = 0.60f,
            IdleDigSnowChance = 0.28f,
            IdleDigSnowDurationMin = 2.15f,
            IdleDigSnowDurationMax = 3.30f,
            IdleShakeOffSnowChance = 0.18f,
            SocialCheckInterval = 1.6f,
            SocialTriggerDistance = 3.8f,
            SocialCooldown = 7.0f,
            SocialRankDiffThreshold = 22f,
            SocialIntimidateChance = 0.38f,
            SocialTrembleRankDiff = 40f,
            SocialPlayBowChance = 0.28f,
            ChorusHowlChance = 0.72f,
            ChorusHowlRadius = 15.0f,
            ChorusHowlMaxResponders = 4,
            AmbientAlphaHowlChance = 0.08f
        };

        public string UnitId => _unitId;
        public WolfBalanceData Balance => _balance;
    }
}
