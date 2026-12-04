using System;
using UnityEngine;

namespace WolfPack.Movement
{
    [Serializable]
    public struct GroupMovementBalanceData
    {
        [Min(0.1f)] public float ArrivalThreshold;
        [Min(0.1f)] public float SwarmChainContactMultiplier;
        [Min(0.1f)] public float CornerRoundingOffset;
        [Min(0.5f)] public float CornerWaypointReachDistance;
        [Min(0.5f)] public float MaxPlatoonOffsetRadius;
        [Min(0.5f)] public float ObstacleProbeDistance;
        [Min(0.5f)] public float ObstacleDetourOffset;
        [Min(0.1f)] public float DefaultMoveSpeed;
        [Header("Crowd Separation & Formations")]
        [Min(0.5f)] public float MinWolfSeparationDistance;
        [Min(0.5f)] public float CrowdSeparationStrength;
        [Min(0.8f)] public float FormationUnitSpacing;
        [Min(1.5f)] public float CircleFormationBaseRadius;
    }

    [CreateAssetMenu(fileName = "GroupMovementSettings", menuName = "WolfPack/Settings/Group Movement Settings")]
    public sealed class GroupMovementConfig : ScriptableObject
    {
        [SerializeField] private string _configId = "default_group_movement";
        [SerializeField] private GroupMovementBalanceData _balance = new GroupMovementBalanceData
        {
            ArrivalThreshold = 0.65f,
            SwarmChainContactMultiplier = 2.6f,
            CornerRoundingOffset = 1.25f,
            CornerWaypointReachDistance = 1.6f,
            MaxPlatoonOffsetRadius = 7f,
            ObstacleProbeDistance = 2.5f,
            ObstacleDetourOffset = 2.0f,
            DefaultMoveSpeed = 5.5f,
            MinWolfSeparationDistance = 1.55f,
            CrowdSeparationStrength = 5.5f,
            FormationUnitSpacing = 2.0f,
            CircleFormationBaseRadius = 2.6f
        };

        public string ConfigId => _configId;
        public GroupMovementBalanceData Balance => _balance;
    }
}
