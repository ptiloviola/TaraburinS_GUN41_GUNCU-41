using System;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Single source of truth for each moving wolf's fresh global path direction on the current frame (Layer 2A).
    /// Runs BEFORE CrowdSteeringEcsSystem and WolfLocomotionEcsSystem so local steering and locomotion
    /// always operate on the exact same up-to-date heading target.
    /// - Uses Tiled Flow Field string-pulling (TrySampleFunneledDirection) in mazes and around walls.
    /// - Grants direct line-of-sight to personal Destination ONLY when both center and left/right shoulder
    ///   rays are clear of NavMesh walls (eliminates corner-scraping Raycast <-> FlowField flicker!).
    /// - Smoothly rotates SmoothedPathDir via RotateTowards (zero >90 deg instant snaps).
    /// - Probes ahead for head-on walls (Dot >= 0.55) so straight corridors preserve full gallop while
    ///   upcoming maze corners and frontal walls trigger smooth anticipatory braking. Zero GC allocations.
    /// </summary>
    public sealed class PathDirectionEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float MinDirectionSqrMagnitude = 0.0004f;
        private const float UnlimitedDistance = 999f;

        // Shoulder-safe Direct Line-Of-Sight checks (prevents corner-edge Raycast <-> FlowField flicker)
        private const float NearGoalDirectLosDist = 2.2f;
        private const float DefaultShoulderOffset = 0.35f;
        private const float MinShoulderOffset = 0.15f;
        private const float MaxShoulderOffset = 0.90f;
        private const float MaxDirectLosCheckDist = 45f;

        // Continuous angular-rate smoothing of path direction (no >90 deg hard snaps!)
        private const float PathDirSmoothDegPerSec = 300f;
        private const float DefaultObstacleBrakeDist = 6.5f;
        private const float MinObstacleBrakeDist = 3.0f;
        private const float MaxObstacleBrakeDist = 12.0f;

        // Head-on wall normal threshold: Dot(forward, -wallNormal) >= 0.55 ignores side corridor walls
        private const float FrontalWallMinHeadOnDot = 0.55f;

        private readonly WolfPackAspect _aspect;
        private readonly FlowFieldCache _flowFieldCache;
        private readonly RuntimeBalanceService _balanceService;

        public PathDirectionEcsSystem(
            WolfPackAspect aspect,
            FlowFieldCache flowFieldCache,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void Run()
        {
            float rawDt = Time.deltaTime;
            float dt = rawDt > 0.0001f ? Mathf.Min(rawDt, MaxSimDeltaTime) : 0.016f;
            float maxPathRotateRad = PathDirSmoothDegPerSec * Mathf.Deg2Rad * dt;

            ref readonly WolfBalanceData wolfCfg = ref _balanceService.Wolf;
            float brakeLookaheadDist = Mathf.Clamp(
                wolfCfg.ObstacleBrakeDistance > 0.5f ? wolfCfg.ObstacleBrakeDistance : DefaultObstacleBrakeDist,
                MinObstacleBrakeDist,
                MaxObstacleBrakeDist);
            float shoulderOffset = Mathf.Clamp(
                wolfCfg.CornerWallOffset > 0.05f ? wolfCfg.CornerWallOffset : DefaultShoulderOffset,
                MinShoulderOffset,
                MaxShoulderOffset);

            foreach (ProtoEntity entity in _aspect.MovingWolves)
            {
                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
                ref SteeringState steer = ref _aspect.SteeringState.Get(entity);

                Vector3 wolfPos = pos.Value;
                Vector3 goalPos = intent.Destination;
                Vector3 toGoal = goalPos - wolfPos;
                toGoal.y = 0f;
                float sqrDist = toGoal.sqrMagnitude;
                float distToGoal = sqrDist > MinDirectionSqrMagnitude ? Mathf.Sqrt(sqrDist) : 0f;
                Vector3 toGoalDir = distToGoal > 0.02f ? toGoal / distToGoal : heading.Forward;

                bool hasDirectLos = HasShoulderClearDirectLineOfSight(wolfPos, goalPos, toGoalDir, distToGoal, shoulderOffset);

                Vector3 rawTargetDir = toGoalDir;
                float upcomingBendDeg = 0f;
                float upcomingBendDist = UnlimitedDistance;

                if (!hasDirectLos && intent.FlowFieldId != FlowFieldCache.InvalidFieldId)
                {
                    if (_flowFieldCache.TrySampleFunneledDirection(
                            intent.FlowFieldId,
                            wolfPos,
                            out Vector3 funneledDir,
                            out upcomingBendDeg,
                            out upcomingBendDist)
                        && funneledDir.sqrMagnitude > MinDirectionSqrMagnitude)
                    {
                        rawTargetDir = funneledDir;
                    }
                    else if (_flowFieldCache.TrySampleDirection(intent.FlowFieldId, wolfPos, out Vector3 bilinearDir)
                             && bilinearDir.sqrMagnitude > MinDirectionSqrMagnitude)
                    {
                        rawTargetDir = bilinearDir;
                    }
                }

                // Smoothly rotate SmoothedPathDir toward rawTargetDir — NEVER instant-snap on >90 deg
                Vector3 smoothedDir;
                if (steer.SmoothedPathDir.sqrMagnitude < MinDirectionSqrMagnitude)
                {
                    smoothedDir = rawTargetDir;
                }
                else
                {
                    smoothedDir = Vector3.RotateTowards(steer.SmoothedPathDir, rawTargetDir, maxPathRotateRad, 0f);
                    smoothedDir.y = 0f;
                    smoothedDir = smoothedDir.sqrMagnitude > MinDirectionSqrMagnitude ? smoothedDir.normalized : rawTargetDir;
                }

                // Head-on frontal wall probe (ignores parallel corridor walls where Dot < 0.55)
                float frontalWallDist = UnlimitedDistance;
                Vector3 probeEnd = wolfPos + heading.Forward * brakeLookaheadDist;
                if (NavMesh.Raycast(wolfPos, probeEnd, out NavMeshHit wallHit, NavMesh.AllAreas))
                {
                    Vector3 wallNormal = wallHit.normal;
                    wallNormal.y = 0f;
                    if (wallNormal.sqrMagnitude > 0.001f)
                    {
                        wallNormal.Normalize();
                        float headOnDot = Vector3.Dot(heading.Forward, -wallNormal);
                        if (headOnDot >= FrontalWallMinHeadOnDot)
                        {
                            frontalWallDist = wallHit.distance;
                        }
                    }
                }

                guidance.DesiredPathDir = smoothedDir;
                guidance.RawTargetPathDir = rawTargetDir;
                guidance.UpcomingBendDeg = upcomingBendDeg;
                guidance.UpcomingBendDist = upcomingBendDist;
                guidance.FrontalWallDist = frontalWallDist;
                guidance.HasDirectLineOfSight = hasDirectLos;

                steer.SmoothedPathDir = smoothedDir;
            }
        }

        private static bool HasShoulderClearDirectLineOfSight(
            Vector3 wolfPos,
            Vector3 goalPos,
            Vector3 toGoalDir,
            float distToGoal,
            float shoulderOffset)
        {
            if (distToGoal <= 0.05f)
            {
                return true;
            }

            if (distToGoal > MaxDirectLosCheckDist)
            {
                return false;
            }

            if (NavMesh.Raycast(wolfPos, goalPos, out _, NavMesh.AllAreas))
            {
                return false;
            }

            // Inside final arrival zone, center line-of-sight is sufficient to land on exact personal slot
            if (distToGoal <= NearGoalDirectLosDist)
            {
                return true;
            }

            // Check left & right shoulder offsets so grazing a maze corner does NOT flip off the Flow Field
            Vector3 right = new Vector3(toGoalDir.z, 0f, -toGoalDir.x) * shoulderOffset;
            if (NavMesh.Raycast(wolfPos + right, goalPos + right, out _, NavMesh.AllAreas))
            {
                return false;
            }

            if (NavMesh.Raycast(wolfPos - right, goalPos - right, out _, NavMesh.AllAreas))
            {
                return false;
            }

            return true;
        }
    }
}
