using System;
using UnityEngine;

namespace WolfPack.Movement
{
    [Serializable]
    public struct CrowdSteeringBalanceData
    {
        [Header("Spatial Hash Grid")]
        [Min(1f)] public float SpatialCellSize;

        [Header("Oriented Capsule Bounds (Nose-to-Tail)")]
        [Min(0.2f)] public float BodyLengthFront;
        [Min(0.2f)] public float BodyLengthBack;
        [Min(0.2f)] public float BodyCapsuleRadius;
        [Range(0.1f, 1f)] public float HardOverlapResolution;
        [Tooltip("Дополнительный зазор несоприкосновения морды/хвоста от стен и препятствий (м)")]
        [Range(0f, 1.2f)] public float WallClearanceMargin;

        [Header("Separation (O(N))")]
        [Min(0.5f)] public float MinSeparationDistance;
        [Min(0.5f)] public float SeparationWeight;

        [Header("Asymmetric Predictive Avoidance")]
        [Min(0.1f)] public float PredictiveLookaheadTime;
        [Min(1f)] public float AvoidanceRadius;
        [Min(0f)] public float PredictiveAvoidanceWeight;
        [Range(0f, 1f)] public float DominanceYieldBias;
        [Min(5f)] public float HighRankAvoidanceGap;
        [Min(1.5f)] public float HighRankAvoidanceRadius;
        [Min(0f)] public float HighRankAvoidanceWeight;

        [Header("Pack Alignment")]
        [Min(1f)] public float AlignmentRadius;
        [Min(0f)] public float AlignmentWeight;

        [Header("Perlin Organic Fluctuations")]
        [Min(0f)] public float LateralWanderAmplitude;
        [Min(0.05f)] public float LateralWanderFrequency;
        [Min(0.5f)] public float WanderGoalFadeDistance;
        [Range(0f, 0.35f)] public float SpeedPulseAmplitude;
        [Min(0.05f)] public float SpeedPulseFrequency;

        [Header("Stability & Damping")]
        [Min(1f)] public float SteeringResponsiveness;
        [Min(0.5f)] public float MaxSteeringSpeed;

        [Header("Density Speed & Active Overtaking")]
        [Tooltip("Радиус конуса впереди для оценки плотности толпы")]
        [Min(1.5f)] public float CrowdDensityRadius;
        [Tooltip("Макс. замедление в плотной толпе впереди (0.38 = до 0.62x скорости)")]
        [Range(0f, 0.6f)] public float CrowdSlowdownMax;
        [Tooltip("Ускорение на свободном пространстве / открытом фланге")]
        [Range(0f, 0.35f)] public float OpenSpaceSpeedBoost;
        [Tooltip("Дистанция впереди для обнаружения более медленного волка для обгона")]
        [Min(1.5f)] public float OvertakeLookaheadDistance;
        [Tooltip("Сила бокового маневра при обгоне медленного волка с менее занятой стороны")]
        [Min(0f)] public float OvertakeLateralWeight;
        [Tooltip("Ширина фланговой дуги при обходе цели атаки/еды сбоку")]
        [Range(0f, 6f)] public float FlankArcOffset;
        [Tooltip("Макс. дальность обнаружения движущихся препятствий (оранжевых блоков) для заблаговременного обхода (м)")]
        [Range(2.5f, 12f)] public float DynamicObstacleLookahead;
    }

    [CreateAssetMenu(fileName = "CrowdSteeringSettings", menuName = "WolfPack/Settings/Crowd Steering Settings")]
    public sealed class CrowdSteeringSettings : ScriptableObject
    {
        [SerializeField] private string _settingsId = "default_crowd_steering";
        [SerializeField] private CrowdSteeringBalanceData _balance = new CrowdSteeringBalanceData
        {
            SpatialCellSize = 3.5f,
            BodyLengthFront = 1.14f,
            BodyLengthBack = 1.02f,
            BodyCapsuleRadius = 0.48f,
            HardOverlapResolution = 0.70f,
            WallClearanceMargin = 0.24f,
            MinSeparationDistance = 2.15f,
            SeparationWeight = 5.5f,
            PredictiveLookaheadTime = 0.55f,
            AvoidanceRadius = 2.8f,
            PredictiveAvoidanceWeight = 2.4f,
            DominanceYieldBias = 0.75f,
            HighRankAvoidanceGap = 24f,
            HighRankAvoidanceRadius = 3.6f,
            HighRankAvoidanceWeight = 2.8f,
            AlignmentRadius = 4.2f,
            AlignmentWeight = 0.6f,
            LateralWanderAmplitude = 1.4f,
            LateralWanderFrequency = 0.55f,
            WanderGoalFadeDistance = 3.5f,
            SpeedPulseAmplitude = 0.14f,
            SpeedPulseFrequency = 0.45f,
            SteeringResponsiveness = 7.5f,
            MaxSteeringSpeed = 4.2f,
            CrowdDensityRadius = 3.8f,
            CrowdSlowdownMax = 0.38f,
            OpenSpaceSpeedBoost = 0.15f,
            OvertakeLookaheadDistance = 4.2f,
            OvertakeLateralWeight = 3.8f,
            FlankArcOffset = 3.2f,
            DynamicObstacleLookahead = 6.8f
        };

        public string SettingsId => _settingsId;
        public CrowdSteeringBalanceData Balance => _balance;
    }
}
