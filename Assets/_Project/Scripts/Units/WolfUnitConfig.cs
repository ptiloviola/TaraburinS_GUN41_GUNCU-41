using System;
using UnityEngine;

namespace WolfPack.Units
{
    [Serializable]
    public struct WolfBalanceData
    {
        [Header("Movement Speeds")]
        [Min(0.5f)] public float PatrolWalkSpeed;
        [Min(0.5f)] public float CommandTrotSpeed;
        [Min(0.5f)] public float SprintRunSpeed;
        [Min(1f)] public float SprintDistanceThreshold;
        [Min(60f)] public float AngularTurnSpeed;
        [Min(2f)] public float MoveAcceleration;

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
        [Min(0.5f)] public float AttackRange;
        [Min(0.2f)] public float AttackStartDuration;
        [Min(0.2f)] public float AttackCycleDuration;
        [Min(1f)] public float AttackDamagePerHit;
        [Min(0.5f)] public float EatRange;
        [Min(0.2f)] public float EatStartDuration;
        [Min(0.5f)] public float EatLoopDuration;
        [Min(0.2f)] public float EatEndDuration;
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

        [Header("Animation & Dynamic Gait")]
        [Min(0.01f)] public float DefaultCrossFadeDuration;
        [Min(0.05f)] public float MaxAttackLungeDistance;
        [Min(0.1f)] public float AppearDuration;
        [Range(0f, 1f)] public float VictoryHowlChance;
        [Min(0.5f)] public float VictoryHowlDuration;
        [Min(1f)] public float TrotGaitSpeedThreshold;
        [Min(2f)] public float RunGaitSpeedThreshold;
    }

    [CreateAssetMenu(fileName = "WolfUnitSettings", menuName = "WolfPack/Settings/Wolf Unit Settings")]
    public sealed class WolfUnitConfig : ScriptableObject
    {
        [SerializeField] private string _unitId = "wolf_standard";
        [SerializeField] private WolfBalanceData _balance = new WolfBalanceData
        {
            PatrolWalkSpeed = 2.4f,
            CommandTrotSpeed = 4.6f,
            SprintRunSpeed = 7.2f,
            SprintDistanceThreshold = 10f,
            AngularTurnSpeed = 195f,
            MoveAcceleration = 10.5f,
            IdleMinDuration = 2.0f,
            IdleMaxDuration = 4.5f,
            PostCommandIdleMinDuration = 3.5f,
            PostCommandIdleMaxDuration = 8.5f,
            PatrolRadius = 14f,
            PatrolArrivalThreshold = 0.7f,
            RandomIdleVariantChance = 0.35f,
            AttackRange = 2.2f,
            AttackStartDuration = 0.45f,
            AttackCycleDuration = 1.1f,
            AttackDamagePerHit = 12f,
            EatRange = 2.0f,
            EatStartDuration = 0.5f,
            EatLoopDuration = 3.5f,
            EatEndDuration = 0.5f,
            EatAmountPerSecond = 10f,
            RingSlotSpacing = 1.85f,
            AlphaChance = 0.16f,
            AlphaRankThreshold = 80f,
            AlphaVisualScaleBonus = 0.14f,
            MaxReactionDelay = 0.22f,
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
            KeepCorpsesAsObstaclesByDefault = false,
            HungerAggressionMultiplier = 2.8f,
            SatiatedIdleRestChance = 0.35f,
            SatietyPerEatSecond = 11.5f,
            SatietyPerAttackHit = 5.5f,
            HungerDecayPerSecond = 1.2f,
            SatietyFullThreshold = 95f,
            DesperateHungerThreshold = 20f,
            RestDurationMin = 5.5f,
            RestDurationMax = 9.0f,
            RestRetreatDistance = 5.0f,
            RivalryMaxRankDiff = 16f,
            DuelTriggerDistance = 1.9f,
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
            DefaultCrossFadeDuration = 0.18f,
            MaxAttackLungeDistance = 0.45f,
            AppearDuration = 0.7f,
            VictoryHowlChance = 0.45f,
            VictoryHowlDuration = 1.85f,
            TrotGaitSpeedThreshold = 3.5f,
            RunGaitSpeedThreshold = 5.4f
        };

        public string UnitId => _unitId;
        public WolfBalanceData Balance => _balance;
    }
}
