using System;
using UnityEngine;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.Vfx;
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
        private readonly PackVfxSettings _vfxBlueprint;

        private WolfBalanceData _wolfBalance;
        private CrowdSteeringBalanceData _steeringBalance;
        private GroupMovementBalanceData _groupBalance;
        private EnvironmentBalanceData _environmentBalance;
        private PackVfxBalanceData _vfxBalance;

        public event Action OnBalanceChanged;

        public ref readonly WolfBalanceData Wolf => ref _wolfBalance;
        public ref readonly CrowdSteeringBalanceData Steering => ref _steeringBalance;
        public ref readonly GroupMovementBalanceData Group => ref _groupBalance;
        public ref readonly EnvironmentBalanceData Environment => ref _environmentBalance;
        public ref readonly PackVfxBalanceData Vfx => ref _vfxBalance;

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
            EnvironmentSettings environmentBlueprint,
            PackVfxSettings vfxBlueprint)
        {
            _wolfBlueprint = wolfBlueprint != null ? wolfBlueprint : throw new ArgumentNullException(nameof(wolfBlueprint));
            _steeringBlueprint = steeringBlueprint != null ? steeringBlueprint : throw new ArgumentNullException(nameof(steeringBlueprint));
            _groupBlueprint = groupBlueprint != null ? groupBlueprint : throw new ArgumentNullException(nameof(groupBlueprint));
            _environmentBlueprint = environmentBlueprint != null ? environmentBlueprint : throw new ArgumentNullException(nameof(environmentBlueprint));
            _vfxBlueprint = vfxBlueprint != null ? vfxBlueprint : throw new ArgumentNullException(nameof(vfxBlueprint));

            ResetToBlueprints();
        }

        public void ResetToBlueprints()
        {
            _wolfBalance = _wolfBlueprint.Balance;
            ApplyMissingWolfDefaults(ref _wolfBalance);
            ValidateWolfBalance(in _wolfBalance);

            _steeringBalance = _steeringBlueprint.Balance;
            ApplyMissingSteeringDefaults(ref _steeringBalance);
            ValidateSteeringBalance(in _steeringBalance);

            _groupBalance = _groupBlueprint.Balance;
            ValidateGroupBalance(in _groupBalance);

            _environmentBalance = _environmentBlueprint.Balance;
            _vfxBalance = _vfxBlueprint.Balance;
            ValidateVfxBalance(in _vfxBalance);

            OnBalanceChanged?.Invoke();
        }

        private static void ValidateWolfBalance(in WolfBalanceData data)
        {
            if (data.MaxHealth <= 0f)
                throw new InvalidOperationException($"{nameof(WolfUnitConfig)} has invalid MaxHealth ({data.MaxHealth}).");
            if (data.SprintRunSpeed <= 0f || data.PatrolWalkSpeed <= 0f)
                throw new InvalidOperationException($"{nameof(WolfUnitConfig)} requires positive SprintRunSpeed and PatrolWalkSpeed.");
            if (data.AlphaRankThreshold <= 0f || data.SatietyFullThreshold <= 0f)
                throw new InvalidOperationException($"{nameof(WolfUnitConfig)} requires positive AlphaRankThreshold and SatietyFullThreshold.");
        }

        private static void ValidateSteeringBalance(in CrowdSteeringBalanceData data)
        {
            if (data.MinSeparationDistance <= 0f || data.SpatialCellSize <= 0f)
                throw new InvalidOperationException($"{nameof(CrowdSteeringSettings)} requires positive MinSeparationDistance and SpatialCellSize.");
        }

        private static void ValidateGroupBalance(in GroupMovementBalanceData data)
        {
            if (data.ArrivalThreshold <= 0f)
                throw new InvalidOperationException($"{nameof(GroupMovementConfig)} requires positive ArrivalThreshold.");
        }

        private static void ValidateVfxBalance(in PackVfxBalanceData data)
        {
            if (data.MaxActiveGroundDecals <= 0)
                throw new InvalidOperationException($"{nameof(PackVfxSettings)} requires positive MaxActiveGroundDecals.");
        }

        private static void ApplyMissingWolfDefaults(ref WolfBalanceData data)
        {
            // Backfill defaults for newly introduced fields when reading older serialized .asset files
            if (data.SprintClearSpaceDistance <= 0.1f)
            {
                data.SprintClearSpaceDistance = 7.5f;
                if (data.CornerWallOffset <= 0.001f)
                {
                    data.CornerWallOffset = 0.56f;
                }
            }

            if (data.ManeuverWalkSpeedMultiplier <= 0.1f)
            {
                data.ManeuverWalkSpeedMultiplier = 1.18f;
            }

            if (data.SprintCrowdCongestionLimit <= 0.05f)
            {
                data.SprintCrowdCongestionLimit = 1.15f;
            }

            if (data.GaitHoldDuration <= 0.05f)
            {
                data.GaitHoldDuration = 0.72f;
            }

            if (data.SprintSafeTurnAngle <= 1.0f)
            {
                data.SprintSafeTurnAngle = 32f;
            }
        }

        private static void ApplyMissingSteeringDefaults(ref CrowdSteeringBalanceData data)
        {
            if (data.DynamicObstacleLookahead <= 0.5f)
            {
                data.DynamicObstacleLookahead = 6.8f;
            }
        }

        public void UpdateWolfBalance(in WolfBalanceData updated)
        {
            ValidateWolfBalance(in updated);
            _wolfBalance = updated;
            OnBalanceChanged?.Invoke();
        }

        public void UpdateSteeringBalance(in CrowdSteeringBalanceData updated)
        {
            ValidateSteeringBalance(in updated);
            _steeringBalance = updated;
            OnBalanceChanged?.Invoke();
        }

        public void UpdateGroupBalance(in GroupMovementBalanceData updated)
        {
            ValidateGroupBalance(in updated);
            _groupBalance = updated;
            OnBalanceChanged?.Invoke();
        }

        public void UpdateEnvironmentBalance(in EnvironmentBalanceData updated)
        {
            _environmentBalance = updated;
            OnBalanceChanged?.Invoke();
        }

        public void UpdateVfxBalance(in PackVfxBalanceData updated)
        {
            ValidateVfxBalance(in updated);
            _vfxBalance = updated;
            OnBalanceChanged?.Invoke();
        }

        public bool SaveToScriptableObjects()
        {
#if UNITY_EDITOR
            WriteJsonToAsset(_wolfBlueprint, JsonUtility.ToJson(new WolfBalanceWrapper { _balance = _wolfBalance }));
            WriteJsonToAsset(_steeringBlueprint, JsonUtility.ToJson(new SteeringBalanceWrapper { _balance = _steeringBalance }));
            WriteJsonToAsset(_groupBlueprint, JsonUtility.ToJson(new GroupBalanceWrapper { _balance = _groupBalance }));
            WriteJsonToAsset(_environmentBlueprint, JsonUtility.ToJson(new EnvironmentBalanceWrapper { _balance = _environmentBalance }));
            WriteJsonToAsset(_vfxBlueprint, JsonUtility.ToJson(new VfxBalanceWrapper { _balance = _vfxBalance }));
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

        [Serializable]
        private struct VfxBalanceWrapper
        {
            public PackVfxBalanceData _balance;
        }
#endif
    }
}
