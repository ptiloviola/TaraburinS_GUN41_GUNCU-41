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

        [Header("Patrol & Idle")]
        [Min(0.5f)] public float IdleMinDuration;
        [Min(0.5f)] public float IdleMaxDuration;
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

        [Header("Animation")]
        [Min(0.01f)] public float DefaultCrossFadeDuration;
    }

    [CreateAssetMenu(fileName = "WolfUnitConfig", menuName = "WolfPack/Configs/Wolf Unit Config")]
    public sealed class WolfUnitConfig : ScriptableObject
    {
        [SerializeField] private string _unitId = "wolf_standard";
        [SerializeField] private WolfBalanceData _balance = new WolfBalanceData
        {
            PatrolWalkSpeed = 2.4f,
            CommandTrotSpeed = 4.6f,
            SprintRunSpeed = 7.2f,
            SprintDistanceThreshold = 10f,
            IdleMinDuration = 2.0f,
            IdleMaxDuration = 4.5f,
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
            RingSlotSpacing = 1.6f,
            DefaultCrossFadeDuration = 0.18f
        };

        public string UnitId => _unitId;
        public WolfBalanceData Balance => _balance;
    }
}
