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
                MaxActiveGroundDecals = 360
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
