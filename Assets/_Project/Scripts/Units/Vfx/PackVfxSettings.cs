using System;
using UnityEngine;

namespace WolfPack.Units.Vfx
{
    [Serializable]
    public struct PackVfxBalanceData
    {
        [Header("3D Flakes & Spray Bursts")]
        [Range(0.2f, 3.0f)] public float BurstIntensityMultiplier;
        [Range(0.3f, 3.0f)] public float SprayForceMultiplier;
        [Range(15f, 90f)] public float SpraySpreadAngle;
        [Range(0.4f, 3.0f)] public float ChunkSizeMultiplier;
        [Range(1.5f, 30f)] public float ChunkGroundLifetimeSeconds;

        [Header("Ground Puddles & Stains")]
        [Range(0.5f, 5.0f)] public float BloodPuddleScale;
        [Range(1.0f, 8.0f)] public float DeathPoolScale;
        [Range(1.0f, 15.0f)] public float DeathPoolSpreadSeconds;
        [Range(0.4f, 4.0f)] public float FoodStainScale;
        [Range(0.2f, 3.0f)] public float StainDensityMultiplier;
        [Range(0.3f, 4.0f)] public float StainScatterRadius;
        [Range(0.2f, 1.0f)] public float BloodColorDepth;
        [Range(0.2f, 1.0f)] public float StainOpacity;
        [Range(10f, 600f)] public float StainLifetimeSeconds;
        [Range(60, 600)] public int MaxActiveGroundDecals;

        [Header("Moving Obstacle Blood Smearing")]
        [Range(0f, 2.0f)] public float ObstacleSmearStrength;
        [Range(1f, 18f)] public float ObstacleSmearDistanceMeters;
        [Range(0.5f, 4.0f)] public float ObstacleSmearScale;
        [Range(0.25f, 2.0f)] public float ObstacleSmearStepSpacing;

        [Header("Wolf Shader & GPU LOD")]
        [Range(0, 4)] public int WolfShaderStyleIndex;
        [Range(0f, 32f)] public float WolfFurLodDistanceMeters;
        [Range(0, 40)] public int WolfMaxHeroFurCount;
        [Range(8f, 45f)] public float WolfEyeCullDistanceMeters;
        [Range(0f, 1f)] public float WolfFrostAmount;

        public static PackVfxBalanceData CreateDefault()
        {
            return new PackVfxBalanceData
            {
                BurstIntensityMultiplier = 1.85f,
                SprayForceMultiplier = 1.65f,
                SpraySpreadAngle = 72f,
                ChunkSizeMultiplier = 1.75f,
                ChunkGroundLifetimeSeconds = 14.0f,
                BloodPuddleScale = 2.15f,
                DeathPoolScale = 4.60f,
                DeathPoolSpreadSeconds = 6.2f,
                FoodStainScale = 1.65f,
                StainDensityMultiplier = 1.60f,
                StainScatterRadius = 1.85f,
                BloodColorDepth = 0.88f,
                StainOpacity = 0.94f,
                StainLifetimeSeconds = 150f,
                MaxActiveGroundDecals = 360,
                ObstacleSmearStrength = 1.0f,
                ObstacleSmearDistanceMeters = 7.5f,
                ObstacleSmearScale = 1.85f,
                ObstacleSmearStepSpacing = 0.62f,
                WolfShaderStyleIndex = 0,
                WolfFurLodDistanceMeters = 13.5f,
                WolfMaxHeroFurCount = 18,
                WolfEyeCullDistanceMeters = 22.0f,
                WolfFrostAmount = 0.24f
            };
        }
    }

    [CreateAssetMenu(fileName = "PackVfxSettings", menuName = "WolfPack/Pack VFX Settings")]
    public sealed class PackVfxSettings : ScriptableObject
    {
        [SerializeField] private PackVfxBalanceData _balance = PackVfxBalanceData.CreateDefault();

        public PackVfxBalanceData Balance => _balance;
    }
}
