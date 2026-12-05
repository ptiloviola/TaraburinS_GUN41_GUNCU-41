using System;
using UnityEngine;

namespace WolfPack.Input
{
    [Serializable]
    public struct RtsCameraBalanceData
    {
        [Min(1f)] public float PanSpeed;
        [Min(0.005f)] public float DragPanSpeed;
        [Min(0.01f)] public float ZoomSpeed;
        [Min(2f)] public float MinHeight;
        [Min(5f)] public float MaxHeight;
        public Vector2 BoundsX;
        public Vector2 BoundsZ;
    }

    [CreateAssetMenu(fileName = "RtsCameraSettings", menuName = "WolfPack/Settings/RTS Camera Settings")]
    public sealed class RtsCameraSettings : ScriptableObject
    {
        [SerializeField] private string _settingsId = "default_rts_camera";
        [SerializeField] private RtsCameraBalanceData _balance = new RtsCameraBalanceData
        {
            PanSpeed = 18f,
            DragPanSpeed = 0.055f,
            ZoomSpeed = 0.08f,
            MinHeight = 8f,
            MaxHeight = 42f,
            BoundsX = new Vector2(-42f, 42f),
            BoundsZ = new Vector2(-56f, 28f)
        };

        public string SettingsId => _settingsId;
        public RtsCameraBalanceData Balance => _balance;
    }
}
