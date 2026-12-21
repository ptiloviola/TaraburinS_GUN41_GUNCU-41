using System;
using Leopotam.EcsProto;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.UI.Views;
using WolfPack.Units.Vfx;

namespace WolfPack.Ecs
{
    /// <summary>
    /// EcsProto feature module: Tiled Flow Field, PathDirection, 36-ray Crowd Steering,
    /// non-holonomic Wolf Locomotion, OBB Obstacle Collision &amp; bloody paw trails.
    /// </summary>
    public sealed class MovementEcsModule : IProtoModule
    {
        private readonly FlowFieldEcsSystem _flowFieldSystem;
        private readonly PathDirectionEcsSystem _pathDirectionSystem;
        private readonly CrowdSteeringEcsSystem _crowdSteeringSystem;
        private readonly WolfLocomotionEcsSystem _locomotionSystem;
        private readonly ObstacleCollisionEcsSystem _obstacleCollisionSystem;
        private readonly WolfBloodSmearEcsSystem _bloodSmearSystem;

        public MovementEcsModule(
            WolfPackAspect aspect,
            FlowFieldCache flowFieldCache,
            DynamicObstacleRegistry obstacleRegistry,
            RuntimeBalanceService balanceService,
            PackVfxService vfxService,
            IInputService inputService,
            FlowFieldDebugView flowFieldDebugView)
        {
            _flowFieldSystem = new FlowFieldEcsSystem(aspect, flowFieldCache, obstacleRegistry, inputService, flowFieldDebugView);
            _pathDirectionSystem = new PathDirectionEcsSystem(aspect, flowFieldCache, balanceService);
            _crowdSteeringSystem = new CrowdSteeringEcsSystem(aspect, balanceService, obstacleRegistry);
            _locomotionSystem = new WolfLocomotionEcsSystem(aspect, balanceService, flowFieldCache.Map);
            _obstacleCollisionSystem = new ObstacleCollisionEcsSystem(aspect, obstacleRegistry, flowFieldCache.Map, vfxService, balanceService);
            _bloodSmearSystem = new WolfBloodSmearEcsSystem(aspect, vfxService, balanceService);
        }

        public void Init(IProtoSystems systems)
        {
            systems
                .AddSystem(_flowFieldSystem)
                .AddSystem(_pathDirectionSystem)
                .AddSystem(_crowdSteeringSystem)
                .AddSystem(_locomotionSystem)
                .AddSystem(_obstacleCollisionSystem)
                .AddSystem(_bloodSmearSystem);
        }

        public IProtoAspect[] Aspects() => null;
        public Type[] Dependencies() => new[] { typeof(SquadEcsModule) };

        public void RunPathfinding()
        {
            _flowFieldSystem.Run();
            _pathDirectionSystem.Run();
        }

        public void RunCrowdSteering()
        {
            _crowdSteeringSystem.Run();
        }

        public void RunLocomotionAndCollision()
        {
            _locomotionSystem.Run();
            _obstacleCollisionSystem.Run();
            _bloodSmearSystem.Run();
        }
    }
}
