using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Local crowd steering & dynamic obstacle avoidance system.
    /// Runs AFTER PathDirectionEcsSystem (on fresh PathGuidance.DesiredPathDir of the current frame)
    /// and BEFORE WolfLocomotionEcsSystem.
    /// Layer 1-2 isolation: clean pass-through with zero neighbor forces, zero wander noise, and zero depenetration.
    /// Rebuilt from scratch in Layer 3 once single-wolf open-field and maze kinematics are verified.
    /// </summary>
    public sealed class CrowdSteeringEcsSystem : IProtoRunSystem
    {
        private const float UnlimitedSpeedCap = 999f;
        private const float MinDirSqrMagnitude = 0.25f;

        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly DynamicObstacleRegistry _obstacleRegistry;

        public CrowdSteeringEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService,
            DynamicObstacleRegistry obstacleRegistry)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
        }

        public void Run()
        {
            // Keep dependencies referenced for Layer 3 rebuild while maintaining strict Fail-Fast DI validation.
            _ = _balanceService;
            _ = _obstacleRegistry;

            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
                ref SteeringState state = ref _aspect.SteeringState.Get(entity);
                ref SteeringOutput output = ref _aspect.SteeringOutput.Get(entity);

                bool isMoving = _aspect.MovingTag.Has(entity);
                Vector3 desiredDir = isMoving && guidance.DesiredPathDir.sqrMagnitude > MinDirSqrMagnitude
                    ? guidance.DesiredPathDir
                    : heading.Forward;

                state.ContextChosenDir = desiredDir;
                state.ForwardCongestion = 0f;
                state.CorridorSteerScale = 1f;

                output.VelocityOffset = Vector3.zero;
                output.ContextSteerDir = desiredDir;
                output.HardDepenetration = Vector3.zero;
                output.SpeedCapMultiplier = 1f;
                output.TrafficSpeedCap = UnlimitedSpeedCap;
                output.HasDynamicObstacleThreat = false;
                output.IsOvertakingClearFlank = false;
                output.HasForwardContact = false;
                output.ForwardContactSpeedCap = UnlimitedSpeedCap;
            }
        }
    }
}
