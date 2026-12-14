using System;
using Leopotam.EcsProto;
using UnityEngine;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Single source of truth for each moving wolf's fresh global path direction on the current frame.
    /// Runs BEFORE CrowdSteeringEcsSystem and WolfLocomotionEcsSystem so local steering and locomotion
    /// always operate on the exact same up-to-date heading target.
    /// Layer 1 (open-field isolation): pure direct vector to personal destination, zero FlowField/Raycast jumps.
    /// </summary>
    public sealed class PathDirectionEcsSystem : IProtoRunSystem
    {
        private const float MinDirectionSqrMagnitude = 0.0004f;
        private const float UnlimitedDistance = 999f;

        private readonly WolfPackAspect _aspect;

        public PathDirectionEcsSystem(WolfPackAspect aspect)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
        }

        public void Run()
        {
            foreach (ProtoEntity entity in _aspect.MovingWolves)
            {
                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
                ref SteeringState steer = ref _aspect.SteeringState.Get(entity);

                Vector3 toGoal = intent.Destination - pos.Value;
                toGoal.y = 0f;
                float sqrMag = toGoal.sqrMagnitude;

                Vector3 dir = sqrMag > MinDirectionSqrMagnitude
                    ? toGoal / Mathf.Sqrt(sqrMag)
                    : heading.Forward;

                guidance.DesiredPathDir = dir;
                guidance.UpcomingBendDeg = 0f;
                guidance.UpcomingBendDist = UnlimitedDistance;
                guidance.FrontalWallDist = UnlimitedDistance;
                guidance.HasDirectLineOfSight = true;

                steer.SmoothedPathDir = dir;
            }
        }
    }
}
