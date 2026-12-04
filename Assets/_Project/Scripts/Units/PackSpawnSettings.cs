using System;
using UnityEngine;

namespace WolfPack.Units
{
    [Serializable]
    public struct PackSpawnBalanceData
    {
        [Min(1f)] public float SpawnSpreadRadius;
        [Min(0)] public int InitialPackSize;
        [Min(1)] public int PrewarmCount;
        [Min(1)] public int MarkerPrewarmCount;
    }

    [CreateAssetMenu(fileName = "PackSpawnSettings", menuName = "WolfPack/Settings/Pack Spawn Settings")]
    public sealed class PackSpawnSettings : ScriptableObject
    {
        [SerializeField] private string _settingsId = "default_pack_spawn";
        [SerializeField] private PackSpawnBalanceData _balance = new PackSpawnBalanceData
        {
            SpawnSpreadRadius = 5f,
            InitialPackSize = 8,
            PrewarmCount = 15,
            MarkerPrewarmCount = 8
        };

        public string SettingsId => _settingsId;
        public PackSpawnBalanceData Balance => _balance;
    }
}
