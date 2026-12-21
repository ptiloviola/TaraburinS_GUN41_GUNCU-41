using System;
using UnityEngine;

namespace WolfPack.Units.WorldTargets
{
    [Serializable]
    public struct WorldTargetsBalanceData
    {
        public Vector2 SpawnAreaHalfExtents;
        [Min(0)] public int InitialAttackTargets;
        [Min(0)] public int InitialResourcePoints;
        [Min(1)] public int TargetPrewarmCount;
        [Min(10f)] public float AttackTargetMaxHealth;
        [Min(1f)] public float AttackTargetInteractionRadius;
        [Min(10f)] public float ResourcePointMaxHealth;
        [Min(1f)] public float ResourcePointInteractionRadius;

        [Header("Hunter Enemy (ECS Ranged Cowboy)")]
        [Min(1f)] public float HunterMoveSpeed;
        [Min(1f)] public float HunterBackpedalSpeed;
        [Min(4f)] public float HunterShootRange;
        [Min(3f)] public float HunterKiteDistance;
        [Min(1f)] public float HunterShotDamage;
        [Min(0.2f)] public float HunterFireCooldown;
        [Min(0f)] public float HunterKnockbackForce;
        [Min(0.5f)] public float HunterDeathDuration;
    }

    [CreateAssetMenu(fileName = "WorldTargetsSettings", menuName = "WolfPack/Settings/World Targets Settings")]
    public sealed class WorldTargetsSettings : ScriptableObject
    {
        [SerializeField] private string _settingsId = "default_world_targets";
        [SerializeField] private WorldTargetsBalanceData _balance = new WorldTargetsBalanceData
        {
            SpawnAreaHalfExtents = new Vector2(22f, 22f),
            InitialAttackTargets = 0,
            InitialResourcePoints = 2,
            TargetPrewarmCount = 5,
            AttackTargetMaxHealth = 120f,
            AttackTargetInteractionRadius = 2.4f,
            ResourcePointMaxHealth = 450f,
            ResourcePointInteractionRadius = 2.55f,
            HunterMoveSpeed = 4.4f,
            HunterBackpedalSpeed = 2.6f,
            HunterShootRange = 15.5f,
            HunterKiteDistance = 9.5f,
            HunterShotDamage = 24f,
            HunterFireCooldown = 1.15f,
            HunterKnockbackForce = 9.0f,
            HunterDeathDuration = 2.1f
        };

        public string SettingsId => _settingsId;
        public WorldTargetsBalanceData Balance => _balance;
    }
}
