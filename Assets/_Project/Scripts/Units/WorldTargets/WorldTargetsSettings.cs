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
    }

    [CreateAssetMenu(fileName = "WorldTargetsSettings", menuName = "WolfPack/Settings/World Targets Settings")]
    public sealed class WorldTargetsSettings : ScriptableObject
    {
        [SerializeField] private string _settingsId = "default_world_targets";
        [SerializeField] private WorldTargetsBalanceData _balance = new WorldTargetsBalanceData
        {
            SpawnAreaHalfExtents = new Vector2(22f, 22f),
            InitialAttackTargets = 2,
            InitialResourcePoints = 2,
            TargetPrewarmCount = 5,
            AttackTargetMaxHealth = 120f,
            AttackTargetInteractionRadius = 2.4f,
            ResourcePointMaxHealth = 100f,
            ResourcePointInteractionRadius = 2.35f
        };

        public string SettingsId => _settingsId;
        public WorldTargetsBalanceData Balance => _balance;
    }
}
