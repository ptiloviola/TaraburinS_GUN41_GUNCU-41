using System;
using UnityEngine;
using WolfPack.Movement;
using WolfPack.Units;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace WolfPack.Infrastructure.Balance
{
    public sealed class RuntimeBalanceService : IRuntimeBalancePersistence
    {
        private readonly WolfUnitConfig _wolfBlueprint;
        private readonly CrowdSteeringSettings _steeringBlueprint;
        private readonly GroupMovementConfig _groupBlueprint;
        private readonly EnvironmentSettings _environmentBlueprint;

        private WolfBalanceData _wolfBalance;
        private CrowdSteeringBalanceData _steeringBalance;
        private GroupMovementBalanceData _groupBalance;
        private EnvironmentBalanceData _environmentBalance;

        public event Action OnBalanceChanged;

        public ref readonly WolfBalanceData Wolf => ref _wolfBalance;
        public ref readonly CrowdSteeringBalanceData Steering => ref _steeringBalance;
        public ref readonly GroupMovementBalanceData Group => ref _groupBalance;
        public ref readonly EnvironmentBalanceData Environment => ref _environmentBalance;

        public bool CanSaveToAssets
        {
            get
            {
#if UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        public RuntimeBalanceService(
            WolfUnitConfig wolfBlueprint,
            CrowdSteeringSettings steeringBlueprint,
            GroupMovementConfig groupBlueprint,
            EnvironmentSettings environmentBlueprint)
        {
            _wolfBlueprint = wolfBlueprint != null ? wolfBlueprint : throw new ArgumentNullException(nameof(wolfBlueprint));
            _steeringBlueprint = steeringBlueprint != null ? steeringBlueprint : throw new ArgumentNullException(nameof(steeringBlueprint));
            _groupBlueprint = groupBlueprint != null ? groupBlueprint : throw new ArgumentNullException(nameof(groupBlueprint));
            _environmentBlueprint = environmentBlueprint != null ? environmentBlueprint : throw new ArgumentNullException(nameof(environmentBlueprint));

            ResetToBlueprints();
        }

        public void ResetToBlueprints()
        {
            _wolfBalance = _wolfBlueprint.Balance;
            _steeringBalance = _steeringBlueprint.Balance;
            _groupBalance = _groupBlueprint.Balance;
            _environmentBalance = _environmentBlueprint.Balance;
            OnBalanceChanged?.Invoke();
        }

        public void UpdateWolfBalance(in WolfBalanceData updated)
        {
            _wolfBalance = updated;
            OnBalanceChanged?.Invoke();
        }

        public void UpdateSteeringBalance(in CrowdSteeringBalanceData updated)
        {
            _steeringBalance = updated;
            OnBalanceChanged?.Invoke();
        }

        public void UpdateGroupBalance(in GroupMovementBalanceData updated)
        {
            _groupBalance = updated;
            OnBalanceChanged?.Invoke();
        }

        public void UpdateEnvironmentBalance(in EnvironmentBalanceData updated)
        {
            _environmentBalance = updated;
            OnBalanceChanged?.Invoke();
        }

        public bool SaveToScriptableObjects()
        {
#if UNITY_EDITOR
            WriteJsonToAsset(_wolfBlueprint, JsonUtility.ToJson(new WolfBalanceWrapper { _balance = _wolfBalance }));
            WriteJsonToAsset(_steeringBlueprint, JsonUtility.ToJson(new SteeringBalanceWrapper { _balance = _steeringBalance }));
            WriteJsonToAsset(_groupBlueprint, JsonUtility.ToJson(new GroupBalanceWrapper { _balance = _groupBalance }));
            WriteJsonToAsset(_environmentBlueprint, JsonUtility.ToJson(new EnvironmentBalanceWrapper { _balance = _environmentBalance }));
            AssetDatabase.SaveAssets();
            return true;
#else
            return false;
#endif
        }

#if UNITY_EDITOR
        private static void WriteJsonToAsset(ScriptableObject asset, string json)
        {
            if (asset == null || string.IsNullOrEmpty(json))
            {
                return;
            }

            Undo.RecordObject(asset, $"Save Runtime Balance to {asset.name}");
            JsonUtility.FromJsonOverwrite(json, asset);
            EditorUtility.SetDirty(asset);
        }

        [Serializable]
        private struct WolfBalanceWrapper
        {
            public WolfBalanceData _balance;
        }

        [Serializable]
        private struct SteeringBalanceWrapper
        {
            public CrowdSteeringBalanceData _balance;
        }

        [Serializable]
        private struct GroupBalanceWrapper
        {
            public GroupMovementBalanceData _balance;
        }

        [Serializable]
        private struct EnvironmentBalanceWrapper
        {
            public EnvironmentBalanceData _balance;
        }
#endif
    }
}
