using System;
using UnityEngine;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;
using Zenject;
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
        private readonly WorldTargetsSettings _worldTargetsBlueprint;

        private WolfBalanceData _wolfBalance;
        private CrowdSteeringBalanceData _steeringBalance;
        private GroupMovementBalanceData _groupBalance;
        private EnvironmentBalanceData _environmentBalance;
        private PackVfxBalanceData _vfxBalance;
        private WorldTargetsBalanceData _worldTargetsBalance;

        public event Action OnBalanceChanged;

        public ref readonly WolfBalanceData Wolf => ref _wolfBalance;
        public ref readonly CrowdSteeringBalanceData Steering => ref _steeringBalance;
        public ref readonly GroupMovementBalanceData Group => ref _groupBalance;
        public ref readonly EnvironmentBalanceData Environment => ref _environmentBalance;
        public ref readonly PackVfxBalanceData Vfx => ref _vfxBalance;
        public ref readonly WorldTargetsBalanceData WorldTargets => ref _worldTargetsBalance;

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
            PackVfxSettings vfxBlueprint,
            [Inject(Optional = true)] WorldTargetsSettings worldTargetsBlueprint = null)
        {
            _wolfBlueprint = wolfBlueprint != null ? wolfBlueprint : throw new ArgumentNullException(nameof(wolfBlueprint));
            _steeringBlueprint = steeringBlueprint != null ? steeringBlueprint : throw new ArgumentNullException(nameof(steeringBlueprint));
            _groupBlueprint = groupBlueprint != null ? groupBlueprint : throw new ArgumentNullException(nameof(groupBlueprint));
            _environmentBlueprint = environmentBlueprint != null ? environmentBlueprint : throw new ArgumentNullException(nameof(environmentBlueprint));
            _vfxBlueprint = vfxBlueprint != null ? vfxBlueprint : throw new ArgumentNullException(nameof(vfxBlueprint));
            _worldTargetsBlueprint = worldTargetsBlueprint;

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
            ApplyMissingVfxDefaults(ref _vfxBalance);
            ValidateVfxBalance(in _vfxBalance);

            _worldTargetsBalance = _worldTargetsBlueprint != null
                ? _worldTargetsBlueprint.Balance
                : new WorldTargetsBalanceData
                {
                    SpawnAreaHalfExtents = new Vector2(48f, 48f),
                    InitialAttackTargets = 4,
                    InitialResourcePoints = 4,
                    TargetPrewarmCount = 10,
                    AttackTargetMaxHealth = 500f,
                    AttackTargetInteractionRadius = 2.4f,
                    ResourcePointMaxHealth = 650f,
                    ResourcePointInteractionRadius = 2.55f
                };
            ApplyMissingWorldTargetsDefaults(ref _worldTargetsBalance);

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

            // Phase 4: Sleep, Winter Idle & Social Animations defaults for older serialized .asset files
            if (data.SleepCurlDurationMin <= 0.5f) data.SleepCurlDurationMin = 10.0f;
            if (data.SleepCurlDurationMax <= data.SleepCurlDurationMin) data.SleepCurlDurationMax = Mathf.Max(15.0f, data.SleepCurlDurationMin + 4.0f);
            if (data.PostSleepShakeChance <= 0.0001f && data.IdleDigSnowDurationMin <= 0.1f)
            {
                data.PostSleepShakeChance = 0.60f;
                data.IdleDigSnowChance = 0.28f;
                data.IdleDigSnowDurationMin = 2.15f;
                data.IdleDigSnowDurationMax = 3.30f;
                data.IdleShakeOffSnowChance = 0.18f;
            }
            if (data.IdleDigSnowDurationMin <= 0.2f) data.IdleDigSnowDurationMin = 2.15f;
            if (data.IdleDigSnowDurationMax <= data.IdleDigSnowDurationMin) data.IdleDigSnowDurationMax = Mathf.Max(3.30f, data.IdleDigSnowDurationMin + 1.0f);
            if (data.SocialCheckInterval <= 0.1f)
            {
                data.SocialCheckInterval = 1.6f;
                data.SocialTriggerDistance = 3.8f;
                data.SocialCooldown = 7.0f;
                data.SocialRankDiffThreshold = 22f;
                data.SocialIntimidateChance = 0.38f;
                data.SocialTrembleRankDiff = 40f;
                data.SocialPlayBowChance = 0.28f;
                data.ChorusHowlChance = 0.72f;
                data.ChorusHowlRadius = 15.0f;
                data.ChorusHowlMaxResponders = 4;
                data.AmbientAlphaHowlChance = 0.08f;
            }

            // Phase 1.5d: Whitelist-safe Spine_1 Yaw & Tail_1/2 plasticity defaults for older .asset files
            if (data.SpineBendMaxYawDeg <= 0.1f)
            {
                data.SpineBendStrength = 0.75f;
                data.SpineBendMaxYawDeg = 10.0f;
                data.TailPlasticityStrength = 0.85f;
            }
        }

        private static void ApplyMissingSteeringDefaults(ref CrowdSteeringBalanceData data)
        {
            if (data.DynamicObstacleLookahead <= 0.5f)
            {
                data.DynamicObstacleLookahead = 6.8f;
            }
        }

        private static void ApplyMissingVfxDefaults(ref PackVfxBalanceData data)
        {
            if (data.WolfFurLodDistanceMeters <= 0.1f)
            {
                data.WolfFurLodDistanceMeters = 13.5f;
            }

            if (data.WolfMaxHeroFurCount <= 0)
            {
                data.WolfMaxHeroFurCount = 18;
            }

            if (data.WolfEyeCullDistanceMeters <= 1.0f)
            {
                data.WolfEyeCullDistanceMeters = 22.0f;
            }

            if (data.WolfFrostAmount <= 0.001f && data.WolfShaderStyleIndex == 0)
            {
                data.WolfFrostAmount = 0.24f;
            }
        }

        private static void ApplyMissingWorldTargetsDefaults(ref WorldTargetsBalanceData data)
        {
            if (data.HunterMoveSpeed <= 0.5f) data.HunterMoveSpeed = 4.4f;
            if (data.HunterBackpedalSpeed <= 0.5f) data.HunterBackpedalSpeed = 2.6f;
            if (data.HunterShootRange <= 1.0f) data.HunterShootRange = 15.5f;
            if (data.HunterKiteDistance <= 1.0f) data.HunterKiteDistance = 9.5f;
            if (data.HunterShotDamage <= 0.5f) data.HunterShotDamage = 24f;
            if (data.HunterFireCooldown <= 0.1f) data.HunterFireCooldown = 1.15f;
            if (data.HunterKnockbackForce <= 0.01f) data.HunterKnockbackForce = 9.0f;
            if (data.HunterDeathDuration <= 0.2f) data.HunterDeathDuration = 2.1f;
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

        public void UpdateWorldTargetsBalance(in WorldTargetsBalanceData updated)
        {
            _worldTargetsBalance = updated;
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
            if (_worldTargetsBlueprint != null)
            {
                WriteJsonToAsset(_worldTargetsBlueprint, JsonUtility.ToJson(new WorldTargetsBalanceWrapper { _balance = _worldTargetsBalance }));
            }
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

        [Serializable]
        private struct WorldTargetsBalanceWrapper
        {
            public WorldTargetsBalanceData _balance;
        }
#endif
    }
}
