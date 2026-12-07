using System;
using UnityEngine;

namespace WolfPack.Movement
{
    [Serializable]
    public struct EnvironmentBalanceData
    {
        [Tooltip("Скорость вращения турникета загона СВ (°/сек). 0 — остановлен, отрицательные значения — обратное вращение.")]
        [Range(-180f, 180f)] public float TurnstileRotationSpeedDegPerSec;

        [Tooltip("Скорость вращения открытого турникета 1 на Западе (°/сек).")]
        [Range(-180f, 180f)] public float OpenTurnstile1SpeedDegPerSec;

        [Tooltip("Скорость вращения открытого турникета 2 на Востоке (°/сек).")]
        [Range(-180f, 180f)] public float OpenTurnstile2SpeedDegPerSec;

        [Tooltip("Скорость вращения открытого турникета 3 на Юго-Востоке (°/сек).")]
        [Range(-180f, 180f)] public float OpenTurnstile3SpeedDegPerSec;

        [Tooltip("Множитель скорости катающихся оранжевых препятствий (0 — остановлены).")]
        [Range(0f, 3f)] public float MovingObstacleSpeedMultiplier;

        [Tooltip("Время жизни следов крови и еды на земле (сек) до плавного исчезновения.")]
        [Range(5f, 180f)] public float GroundStainLifetimeSeconds;

        public float GetTurnstileSpeed(int slotIndex)
        {
            switch (slotIndex)
            {
                case 1: return OpenTurnstile1SpeedDegPerSec;
                case 2: return OpenTurnstile2SpeedDegPerSec;
                case 3: return OpenTurnstile3SpeedDegPerSec;
                default: return TurnstileRotationSpeedDegPerSec;
            }
        }
    }

    [CreateAssetMenu(fileName = "EnvironmentSettings", menuName = "WolfPack/Settings/Environment Settings")]
    public sealed class EnvironmentSettings : ScriptableObject
    {
        [SerializeField] private string _settingsId = "default_environment";
        [SerializeField] private EnvironmentBalanceData _balance = new EnvironmentBalanceData
        {
            TurnstileRotationSpeedDegPerSec = 18f,
            OpenTurnstile1SpeedDegPerSec = -32f,
            OpenTurnstile2SpeedDegPerSec = 48f,
            OpenTurnstile3SpeedDegPerSec = -75f,
            MovingObstacleSpeedMultiplier = 1f,
            GroundStainLifetimeSeconds = 45f
        };

        public string SettingsId => _settingsId;
        public EnvironmentBalanceData Balance => _balance;
    }
}
