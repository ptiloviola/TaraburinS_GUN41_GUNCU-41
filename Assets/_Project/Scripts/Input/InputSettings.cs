using System;
using UnityEngine;

namespace WolfPack.Input
{
    [Serializable]
    public struct InputBalanceData
    {
        [Min(0.1f)] public float DoubleClickWindowSeconds;
        [Min(2f)] public float DragThresholdPixels;
        [Min(50f)] public float RaycastMaxDistance;
    }

    [CreateAssetMenu(fileName = "InputSettings", menuName = "WolfPack/Settings/Input Settings")]
    public sealed class InputSettings : ScriptableObject
    {
        [SerializeField] private string _settingsId = "default_input";
        [SerializeField] private InputBalanceData _balance = new InputBalanceData
        {
            DoubleClickWindowSeconds = 0.4f,
            DragThresholdPixels = 10f,
            RaycastMaxDistance = 500f
        };

        public string SettingsId => _settingsId;
        public InputBalanceData Balance => _balance;
    }
}
