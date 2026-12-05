using System;
using UnityEngine;

namespace WolfPack.Movement
{
    [Serializable]
    public struct EnvironmentBalanceData
    {
        [Tooltip("Скорость вращения турникета (°/сек). 0 — остановлен, отрицательные значения — вращение в обратную сторону.")]
        [Range(-90f, 90f)] public float TurnstileRotationSpeedDegPerSec;

        [Tooltip("Множитель скорости катающихся оранжевых препятствий (0 — остановлены).")]
        [Range(0f, 3f)] public float MovingObstacleSpeedMultiplier;
    }

    [CreateAssetMenu(fileName = "EnvironmentSettings", menuName = "WolfPack/Settings/Environment Settings")]
    public sealed class EnvironmentSettings : ScriptableObject
    {
        [SerializeField] private string _settingsId = "default_environment";
        [SerializeField] private EnvironmentBalanceData _balance = new EnvironmentBalanceData
        {
            TurnstileRotationSpeedDegPerSec = 20f,
            MovingObstacleSpeedMultiplier = 1f
        };

        public string SettingsId => _settingsId;
        public EnvironmentBalanceData Balance => _balance;
    }
}
