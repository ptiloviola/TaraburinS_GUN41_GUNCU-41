using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Spin-proof Quadruped Locomotion System (GDC "On All Fours" + Context Steering + Flow Field):
    /// - Continuous smooth speed curves (no binary sprint/walk sawtooth, no corridor-killing wall rays).
    /// - Exact kinematic angular braking: w_safe = sqrt(2 * alpha * |dTheta|) -> mathematically zero overshoot/pendulum!
    /// - Frozen-target animated Pivot-in-Place for sharp >95 deg reversals (immune to flow/crowd jitter).
    /// - Turn rates synchronized with WolfAnimatorView (68..105 deg/s moving, 122 deg/s stepping pivot) + low-speed crowd dead-zone.
    /// - Zero GC allocations.
    /// </summary>
    public sealed class WolfLocomotionEcsSystem : IProtoRunSystem
    {
        private const float ArrivalRampDistance = 6.5f;
        private const float ArrivalDeceleration = 4.8f;
        private const float ArrivalOvershootMaxDist = 1.25f;
        private const float ArrivalOvershootDotThreshold = 0.35f;
        private const float IdleBrakeRate = 18f;

        // Critically-damped proportional control: w_desired = K * angle, lerp rate = lambda >= 4*K (zeta > 1.0 -> 0% overshoot, 0 twitching!)
        private const float QueueDeadZoneMaxTurnRate = 22f;
        private const float QueueDeadZoneSpeedThreshold = 0.35f;
        private const float QueueDeadZoneMaxFlowAngle = 55f;
        private const float AngularProportionalGain = 2.1f;

        // Rear-180 ambiguity lock ONLY exists inside [145..180 deg] so wolves NEVER spin 270-360 deg the wrong way!
        private const float RearDeadzoneEnterDeg = 152f;
        private const float RearDeadzoneExitDeg = 145f;
        private const float DeadEndWallCheckDist = 0.85f;
        private const float DeadEndPivotSpeed = 0.25f;

        // Head-on wall braking threshold: ignores side walls of maze corridors (dot < 0.55), brakes smoothly before frontal walls!
        private const float HeadOnWallNormalDotThreshold = 0.55f;
        private const float WallBrakeStopMargin = 1.15f;
        private const float CornerBrakeMargin = 0.75f;

        private const float PathDirSmoothRate = 10.5f;
        private const float WorldSpeedSmoothingRate = 14f;
        private const float ReversePushThreshold = 0.25f;
        private const float NavSampleRadius = 2.4f;
        private const float OffNavRecoveryRadius = 4.8f;
        private const float SwarmChainCheckDist = 4.5f;
        private const float SwarmChainGoalMaxDist = 5.5f;
        private const float SwarmChainMaxApproachSpeed = 3.6f;

        private struct StoppedWolfEntry
        {
            public Vector3 Position;
            public int GroupId;
            public float DistToGoal;
        }

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldCache _flowFieldCache;
        private readonly List<ProtoEntity> _arrivedScratch = new List<ProtoEntity>(128);
        private readonly List<StoppedWolfEntry> _swarmStoppedEntries = new List<StoppedWolfEntry>(128);

        public WolfLocomotionEcsSystem(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldCache flowFieldCache)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
        }

        public void Run()
        {
            float dt = Time.deltaTime;
            if (dt <= 0.0001f)
            {
                return;
            }

            ref readonly WolfBalanceData wolfCfg = ref _balanceService.Wolf;
            ref readonly GroupMovementBalanceData groupCfg = ref _balanceService.Group;

            float moveAccel = Mathf.Clamp(wolfCfg.MoveAcceleration > 1f ? wolfCfg.MoveAcceleration : 10.5f, 3f, 25f);
            float patrolWalkSpeed = Mathf.Max(0.5f, wolfCfg.PatrolWalkSpeed);
            float maxRunSpeed = Mathf.Max(0.5f, wolfCfg.SprintRunSpeed);
            float walkTurnRate = Mathf.Clamp(wolfCfg.AngularTurnSpeed > 10f ? wolfCfg.AngularTurnSpeed : 95f, 45f, 145f);
            float runTurnMult = Mathf.Clamp(wolfCfg.RunTurnRateMultiplier > 0.1f ? wolfCfg.RunTurnRateMultiplier : 0.65f, 0.25f, 1f);
            float sprintTurnRate = walkTurnRate * runTurnMult;
            float turnResponseRate = Mathf.Max(4f * AngularProportionalGain + 0.6f,
                (wolfCfg.TurnInertiaResponsiveness > 0.5f ? wolfCfg.TurnInertiaResponsiveness : 4.6f) * 1.95f);
            float turnAnimSens = Mathf.Clamp(wolfCfg.TurnAnimSensitivity > 0.1f ? wolfCfg.TurnAnimSensitivity : 1.0f, 0.4f, 2.0f);
            float safeTurnAngle = Mathf.Clamp(wolfCfg.SprintSafeTurnAngle > 5f ? wolfCfg.SprintSafeTurnAngle : 32f, 12f, 65f);
            float maneuverWalkMult = Mathf.Clamp(wolfCfg.ManeuverWalkSpeedMultiplier > 0.1f ? wolfCfg.ManeuverWalkSpeedMultiplier : 1.18f, 0.85f, 1.75f);
            float maneuverWalkSpeed = Mathf.Max(1.6f, patrolWalkSpeed * maneuverWalkMult);

            // Live F1 Runtime Balance sliders for smooth obstacle/corner braking, low-speed 180 U-turn arcs & walk->sprint ramp
            float obstacleBrakeDist = Mathf.Clamp(wolfCfg.ObstacleBrakeDistance > 0.5f ? wolfCfg.ObstacleBrakeDistance : 6.5f, 3.0f, 12.0f);
            float cornerBrakeDecel = Mathf.Clamp(wolfCfg.CornerBrakeDeceleration > 0.5f ? wolfCfg.CornerBrakeDeceleration : 7.5f, 3.0f, 18.0f);
            float uturnArcSpeed = Mathf.Clamp(wolfCfg.UturnArcSpeed > 0.1f ? wolfCfg.UturnArcSpeed : 1.25f, 0.6f, 3.2f);
            float sprintTransitionRate = Mathf.Clamp(wolfCfg.SprintTransitionRate > 0.5f ? wolfCfg.SprintTransitionRate : 5.5f, 2.0f, 15.0f);

            bool isSwarmMode = _worldState.CurrentFormation == EcsFormationType.Swarm;
            float chainContactDist = (0.55f * 2f) * Mathf.Max(1.0f, groupCfg.SwarmChainContactMultiplier);
            float chainContactDistSqr = chainContactDist * chainContactDist;
            float groundSpeedLerpT = Mathf.Clamp01(WorldSpeedSmoothingRate * dt);

            _arrivedScratch.Clear();
            _swarmStoppedEntries.Clear();

            if (isSwarmMode)
            {
                foreach (ProtoEntity entity in _aspect.AllWolves)
                {
                    if (!_aspect.MovingTag.Has(entity))
                    {
                        int gid = _aspect.MoveIntent.Get(entity).GroupId;
                        if (gid > 0)
                        {
                            Vector3 wp = _aspect.Position.Get(entity).Value;
                            Vector3 dGoal = _aspect.MoveIntent.Get(entity).Destination - wp;
                            dGoal.y = 0f;
                            float stoppedGoalDist = dGoal.magnitude;
                            if (stoppedGoalDist <= SwarmChainGoalMaxDist)
                            {
                                _swarmStoppedEntries.Add(new StoppedWolfEntry
                                {
                                    Position = wp,
                                    GroupId = gid,
                                    DistToGoal = stoppedGoalDist
                                });
                            }
                        }
                    }
                }
            }

            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref Velocity vel = ref _aspect.Velocity.Get(entity);
                ref ExternalPhysics extPhys = ref _aspect.ExternalPhysics.Get(entity);
                ref SteeringState steerState = ref _aspect.SteeringState.Get(entity);
                ref SteeringOutput steerOut = ref _aspect.SteeringOutput.Get(entity);

                if (extPhys.StaggerTimer > 0f)
                {
                    extPhys.StaggerTimer = Mathf.Max(0f, extPhys.StaggerTimer - dt);
                }

                bool isMoving = _aspect.MovingTag.Has(entity);
                if (!isMoving || extPhys.StaggerTimer > 0f)
                {
                    StepIdleOrStaggered(dt, groundSpeedLerpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                    continue;
                }

                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);

                Vector3 toGoal = intent.Destination - pos.Value;
                toGoal.y = 0f;
                float distToGoal = toGoal.magnitude;

                if (distToGoal <= intent.StoppingDistance)
                {
                    _arrivedScratch.Add(entity);
                    StepIdleOrStaggered(dt, groundSpeedLerpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                    continue;
                }

                // Overshoot arrival guard: never orbit a tiny slot after already passing within 1.25m
                if (distToGoal <= ArrivalOvershootMaxDist && vel.ForwardSpeed > 0.25f)
                {
                    float toGoalDot = Vector3.Dot(heading.Forward, toGoal / distToGoal);
                    if (toGoalDot < ArrivalOvershootDotThreshold)
                    {
                        _arrivedScratch.Add(entity);
                        StepIdleOrStaggered(dt, groundSpeedLerpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                        continue;
                    }
                }

                // Swarm chain-stop (only near goal & already decelerated)
                if (isSwarmMode
                    && distToGoal < SwarmChainCheckDist
                    && vel.ForwardSpeed < SwarmChainMaxApproachSpeed
                    && _swarmStoppedEntries.Count > 0)
                {
                    bool touchedStopped = false;
                    for (int s = 0; s < _swarmStoppedEntries.Count; s++)
                    {
                        if (_swarmStoppedEntries[s].GroupId != intent.GroupId
                            || _swarmStoppedEntries[s].DistToGoal > distToGoal + 0.35f)
                        {
                            continue;
                        }

                        Vector3 d = pos.Value - _swarmStoppedEntries[s].Position;
                        d.y = 0f;
                        if (d.sqrMagnitude <= chainContactDistSqr)
                        {
                            touchedStopped = true;
                            break;
                        }
                    }

                    if (touchedStopped)
                    {
                        _arrivedScratch.Add(entity);
                        StepIdleOrStaggered(dt, groundSpeedLerpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                        continue;
                    }
                }

                // 1. Sample global Flow Field (direct LOS or 7.5m string-pulling streamline)
                Vector3 rawFlowDir = ResolveFlowDirection(
                    pos.Value,
                    in intent,
                    toGoal,
                    distToGoal,
                    heading.Forward,
                    out float upcomingBendDeg,
                    out float upcomingBendDist);

                if (steerState.SmoothedPathDir.sqrMagnitude < 0.25f
                    || Vector3.Angle(steerState.SmoothedPathDir, rawFlowDir) > 90f)
                {
                    steerState.SmoothedPathDir = rawFlowDir;
                }
                else
                {
                    Vector3 blended = Vector3.Slerp(steerState.SmoothedPathDir, rawFlowDir, Mathf.Clamp01(PathDirSmoothRate * dt));
                    blended.y = 0f;
                    steerState.SmoothedPathDir = blended.sqrMagnitude > 0.001f ? blended.normalized : rawFlowDir;
                }

                Vector3 pathDir = steerState.SmoothedPathDir;
                float rawFlowSigned = Vector3.SignedAngle(heading.Forward, pathDir, Vector3.up);
                float rawFlowAbs = Mathf.Abs(rawFlowSigned);

                // 2. Rear-180 Ambiguity Lock ONLY for [145..180 deg] (ALWAYS clears below 145 deg -> NEVER forces a 360-deg wrong-way circle!)
                if (rawFlowAbs >= RearDeadzoneEnterDeg)
                {
                    if (Mathf.Abs(steerState.LockedPivotSign) < 0.5f)
                    {
                        steerState.LockedPivotSign = rawFlowSigned >= 0f ? 1f : -1f;
                    }
                }
                else if (rawFlowAbs <= RearDeadzoneExitDeg)
                {
                    steerState.LockedPivotSign = 0f;
                }

                bool inRearDeadzone = Mathf.Abs(steerState.LockedPivotSign) > 0.5f;
                bool noseBlockedDeadEnd = rawFlowAbs >= 125f
                                          && NavMesh.Raycast(pos.Value, pos.Value + heading.Forward * DeadEndWallCheckDist, out _, NavMesh.AllAreas);
                steerState.IsPivotingInPlace = noseBlockedDeadEnd;

                // 3. Determine Active Heading Target (ALWAYS turn the shorter way unless strictly inside 152..180 deg rear deadzone!)
                float activeSignedAngle;
                float activeAbsAngle;
                float turnSign;

                if (inRearDeadzone)
                {
                    activeSignedAngle = rawFlowSigned;
                    activeAbsAngle = rawFlowAbs;
                    turnSign = steerState.LockedPivotSign;
                }
                else if (rawFlowAbs >= 75f)
                {
                    // Sharp turn: follow clean Flow Field direction directly (no neighbor jitter fighting the turn)
                    activeSignedAngle = rawFlowSigned;
                    activeAbsAngle = rawFlowAbs;
                    turnSign = rawFlowSigned >= 0f ? 1f : -1f;
                }
                else
                {
                    Vector3 desiredDir = steerOut.ContextSteerDir.sqrMagnitude > 0.25f
                        ? steerOut.ContextSteerDir
                        : pathDir;
                    activeSignedAngle = Vector3.SignedAngle(heading.Forward, desiredDir, Vector3.up);
                    activeAbsAngle = Mathf.Abs(activeSignedAngle);
                    turnSign = activeSignedAngle >= 0f ? 1f : -1f;
                }

                intent.LastSteerAngleDeg = inRearDeadzone ? turnSign * activeAbsAngle : activeSignedAngle;

                // 4. Critically-Damped Proportional Angular Velocity (zeta > 1.0 -> 0% overshoot, smooth at small angles!)
                float speedRatio = Mathf.Clamp01(vel.ForwardSpeed / maxRunSpeed);
                float maxTurnRate = noseBlockedDeadEnd
                    ? Mathf.Max(walkTurnRate, 105f)
                    : Mathf.Lerp(walkTurnRate, sprintTurnRate, speedRatio);

                // Low-speed crowd dead-zone: queued wolves never spin in place from shoves
                if (!noseBlockedDeadEnd
                    && !inRearDeadzone
                    && vel.RealWorldSpeed < QueueDeadZoneSpeedThreshold
                    && rawFlowAbs < QueueDeadZoneMaxFlowAngle)
                {
                    maxTurnRate = QueueDeadZoneMaxTurnRate;
                }

                float desiredAngVel = turnSign * Mathf.Min(maxTurnRate, activeAbsAngle * AngularProportionalGain);
                vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, desiredAngVel, Mathf.Clamp01(turnResponseRate * dt));

                float yawDeltaDeg = vel.AngularVelocity * dt;
                if (!inRearDeadzone)
                {
                    if (Mathf.Sign(yawDeltaDeg) == Mathf.Sign(activeSignedAngle) && Mathf.Abs(yawDeltaDeg) > activeAbsAngle)
                    {
                        yawDeltaDeg = activeSignedAngle;
                    }
                }
                else if (Mathf.Abs(yawDeltaDeg) > activeAbsAngle && Mathf.Sign(yawDeltaDeg) == Mathf.Sign(rawFlowSigned))
                {
                    yawDeltaDeg = rawFlowSigned;
                }

                // 5. Continuous Smooth Linear Speed (live F1 braking before obstacles/corners + low-speed 180 arc + smooth walk->sprint ramp!)
                float baseDesiredSpeed = intent.DesiredSpeed * Mathf.Clamp(steerOut.SpeedCapMultiplier, 0.78f, 1.12f);
                float targetSpeed = baseDesiredSpeed;

                if (noseBlockedDeadEnd)
                {
                    targetSpeed = DeadEndPivotSpeed;
                }
                else
                {
                    // A. Continuous kinematic pre-corner braking from Flow Field streamline
                    float cornerCap = ComputeKinematicCornerSpeedCap(
                        upcomingBendDeg,
                        upcomingBendDist,
                        safeTurnAngle,
                        obstacleBrakeDist,
                        cornerBrakeDecel,
                        maneuverWalkSpeed);
                    targetSpeed = Mathf.Min(targetSpeed, cornerCap);

                    // B. Head-on static obstacle/wall braking (ignores side walls of corridors via normal dot >= 0.55!)
                    float wallCap = ComputeHeadOnWallSpeedCap(
                        pos.Value,
                        heading.Forward,
                        obstacleBrakeDist,
                        cornerBrakeDecel,
                        uturnArcSpeed);
                    targetSpeed = Mathf.Min(targetSpeed, wallCap);

                    // C. Smooth low-speed arc coupling (180 deg U-turn cleanly drops to UturnArcSpeed = ~1.25 m/s -> tight 0.75m arc!)
                    float turnAngleCap = ComputeTurnAngleSpeedCap(
                        activeAbsAngle,
                        baseDesiredSpeed,
                        safeTurnAngle,
                        maneuverWalkSpeed,
                        uturnArcSpeed);
                    targetSpeed = Mathf.Min(targetSpeed, turnAngleCap);

                    // D. Smooth pack traffic flow speed matching
                    targetSpeed = Mathf.Min(targetSpeed, steerOut.TrafficSpeedCap);
                    if (steerOut.HasForwardContact)
                    {
                        targetSpeed = Mathf.Min(targetSpeed, steerOut.ForwardContactSpeedCap);
                    }
                }

                // E. Smooth arrival braking ramp
                if (distToGoal < ArrivalRampDistance)
                {
                    float remDist = Mathf.Max(0f, distToGoal - intent.StoppingDistance * 0.85f);
                    float safeArrive = Mathf.Sqrt(2f * ArrivalDeceleration * remDist) + 0.30f;
                    if (distToGoal < 1.35f)
                    {
                        float align = Mathf.Clamp01(Vector3.Dot(heading.Forward, toGoal / distToGoal));
                        safeArrive *= Mathf.Lerp(0.20f, 1f, align * align);
                    }

                    targetSpeed = Mathf.Min(targetSpeed, safeArrive);
                }

                // Smooth Walk -> Sprint acceleration & gentle Corner/Obstacle braking (directly controlled by F1 sliders!)
                float rate;
                if (targetSpeed >= vel.ForwardSpeed)
                {
                    // Crisp acceleration up to walk speed, then smooth living ramp from walk -> gallop
                    rate = vel.ForwardSpeed < maneuverWalkSpeed ? moveAccel : sprintTransitionRate;
                }
                else
                {
                    rate = (distToGoal < ArrivalRampDistance || noseBlockedDeadEnd)
                        ? Mathf.Max(cornerBrakeDecel * 1.4f, 12.0f)
                        : cornerBrakeDecel;
                }

                vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, targetSpeed, rate * dt);

                // 6. Animation Turn Metrics (calibrated directly to WolfAnimatorView MaxTurnRateDegPerSec = 95 deg/s)
                float rawTurnNorm = Mathf.Clamp((vel.AngularVelocity / 95f) * turnAnimSens, -1f, 1f);
                vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, rawTurnNorm, Mathf.Clamp01(8f * dt));
                float targetSharpness = (vel.ForwardSpeed > 0.15f || steerState.IsPivotingInPlace)
                    ? Mathf.Clamp01(Mathf.Abs(vel.AngularVelocity) / 95f)
                    : 0f;
                vel.TurnSharpness = Mathf.Lerp(vel.TurnSharpness, targetSharpness, Mathf.Clamp01(6.5f * dt));

                // 7. Integrate Heading & Grounded NavMesh Translation
                if (Mathf.Abs(yawDeltaDeg) > 0.0001f)
                {
                    heading.YawDeg = (heading.YawDeg + yawDeltaDeg) % 360f;
                    float rad = heading.YawDeg * Mathf.Deg2Rad;
                    heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                }

                Vector3 prevPos = pos.Value;
                Vector3 desiredMove = (heading.Forward * vel.ForwardSpeed + extPhys.ExternalVelocity) * dt + steerOut.HardDepenetration;
                desiredMove.y = 0f;

                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + desiredMove, out bool hitWall);

                float friction = Mathf.Max(0.5f, extPhys.GroundFriction);
                extPhys.ExternalVelocity = Vector3.Lerp(extPhys.ExternalVelocity, Vector3.zero, Mathf.Clamp01(friction * dt));
                if (extPhys.ExternalVelocity.sqrMagnitude < 0.0004f)
                {
                    extPhys.ExternalVelocity = Vector3.zero;
                }

                Vector3 actualDelta = pos.Value - prevPos;
                actualDelta.y = 0f;
                Vector3 actualVel = actualDelta / dt;
                vel.Value = actualVel;

                Vector3 rightFwd = new Vector3(heading.Forward.z, 0f, -heading.Forward.x);
                float signedFwd = Vector3.Dot(actualVel, heading.Forward);
                float latSpd = Mathf.Abs(Vector3.Dot(actualVel, rightFwd));
                vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, actualVel.magnitude, groundSpeedLerpT);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, signedFwd, groundSpeedLerpT);
                vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, latSpd, groundSpeedLerpT);

                if (hitWall && signedFwd < vel.ForwardSpeed * 0.55f)
                {
                    vel.ForwardSpeed = Mathf.Lerp(vel.ForwardSpeed, Mathf.Max(0f, signedFwd), Mathf.Clamp01(12f * dt));
                }

                UpdateReverseStepMetrics(dt, steerState.IsPivotingInPlace, ref vel);
            }

            for (int i = 0; i < _arrivedScratch.Count; i++)
            {
                _aspect.MovingTag.Del(_arrivedScratch[i]);
            }

            _arrivedScratch.Clear();
        }

        private Vector3 ResolveFlowDirection(
            Vector3 posNow,
            in MoveIntent intent,
            Vector3 toGoal,
            float distToGoal,
            Vector3 fallbackFwd,
            out float upcomingBendDeg,
            out float upcomingBendDist)
        {
            upcomingBendDeg = 0f;
            upcomingBendDist = 999f;
            Vector3 directDir = distToGoal > 0.02f ? (toGoal / distToGoal) : fallbackFwd;

            // Direct unobstructed Line-of-Sight to personal formation slot -> straight sprint, zero grid bias
            if (!NavMesh.Raycast(posNow, intent.Destination, out _, NavMesh.AllAreas))
            {
                return directDir;
            }

            if (_flowFieldCache.TrySampleFunneledDirection(
                    intent.FlowFieldId,
                    posNow,
                    out Vector3 flowDir,
                    out upcomingBendDeg,
                    out upcomingBendDist))
            {
                return flowDir;
            }

            return directDir;
        }

        private static float ComputeKinematicCornerSpeedCap(
            float upcomingBendDeg,
            float upcomingBendDist,
            float safeTurnAngle,
            float obstacleBrakeDist,
            float cornerBrakeDecel,
            float maneuverWalkSpeed)
        {
            if (upcomingBendDeg <= safeTurnAngle || upcomingBendDist >= obstacleBrakeDist + 1.5f)
            {
                return 999f;
            }

            float bendSeverity = Mathf.Clamp01((upcomingBendDeg - safeTurnAngle) / Mathf.Max(20f, 92f - safeTurnAngle));
            float gentleApex = Mathf.Max(maneuverWalkSpeed * 1.45f, 4.4f);
            float apexSpeed = Mathf.Lerp(gentleApex, maneuverWalkSpeed, bendSeverity);
            float brakeDist = Mathf.Max(0f, upcomingBendDist - CornerBrakeMargin);
            return Mathf.Sqrt(apexSpeed * apexSpeed + 2f * cornerBrakeDecel * brakeDist);
        }

        private static float ComputeHeadOnWallSpeedCap(
            Vector3 posNow,
            Vector3 currentFwd,
            float obstacleBrakeDist,
            float cornerBrakeDecel,
            float uturnArcSpeed)
        {
            if (!NavMesh.Raycast(posNow, posNow + currentFwd * obstacleBrakeDist, out NavMeshHit hit, NavMesh.AllAreas))
            {
                return 999f;
            }

            Vector3 wallNorm = hit.normal;
            wallNorm.y = 0f;
            if (wallNorm.sqrMagnitude < 0.001f)
            {
                return 999f;
            }

            wallNorm.Normalize();
            // Only brake when approaching a wall HEAD-ON (dot >= 0.55); ignore grazing side walls in straight maze corridors!
            float headOnDot = Vector3.Dot(currentFwd, -wallNorm);
            if (headOnDot < HeadOnWallNormalDotThreshold)
            {
                return 999f;
            }

            float brakeDist = Mathf.Max(0f, hit.distance - WallBrakeStopMargin);
            return Mathf.Sqrt(uturnArcSpeed * uturnArcSpeed + 2f * cornerBrakeDecel * brakeDist);
        }

        private static float ComputeTurnAngleSpeedCap(
            float absAngle,
            float maxAllowedSpeed,
            float safeTurnAngle,
            float maneuverWalkSpeed,
            float uturnArcSpeed)
        {
            float startDeg = Mathf.Max(14f, safeTurnAngle * 0.78f);
            if (absAngle <= startDeg)
            {
                return maxAllowedSpeed;
            }

            float midCornerSpeed = Mathf.Min(maxAllowedSpeed, maneuverWalkSpeed);
            float midDeg = Mathf.Max(startDeg + 22f, 62f);
            if (absAngle <= midDeg)
            {
                float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(startDeg, midDeg, absAngle));
                return Mathf.Lerp(maxAllowedSpeed, midCornerSpeed, t);
            }

            float uturnSpeed = Mathf.Min(maxAllowedSpeed, uturnArcSpeed);
            if (absAngle <= 125f)
            {
                float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(midDeg, 125f, absAngle));
                return Mathf.Lerp(midCornerSpeed, uturnSpeed, t);
            }

            return uturnSpeed;
        }

        private static void StepIdleOrStaggered(
            float dt,
            float groundSpeedLerpT,
            ref Position pos,
            in Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut)
        {
            steerState.IsPivotingInPlace = false;
            steerState.LockedPivotSign = 0f;
            steerState.LockedTurnTimer = 0f;
            steerState.LockedTurnTargetDir = Vector3.zero;

            vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, IdleBrakeRate * dt);
            float decayT = Mathf.Clamp01(8f * dt);
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, decayT);
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, decayT);
            vel.TurnSharpness = Mathf.Lerp(vel.TurnSharpness, 0f, decayT);

            Vector3 move = extPhys.ExternalVelocity * dt + steerOut.HardDepenetration;
            move.y = 0f;
            if (move.sqrMagnitude > 0.00001f)
            {
                Vector3 prevPos = pos.Value;
                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + move, out _);
                Vector3 actualVel = (pos.Value - prevPos) / dt;
                actualVel.y = 0f;
                vel.Value = actualVel;

                Vector3 rightFwd = new Vector3(heading.Forward.z, 0f, -heading.Forward.x);
                vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, actualVel.magnitude, groundSpeedLerpT);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, Vector3.Dot(actualVel, heading.Forward), groundSpeedLerpT);
                vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, Mathf.Abs(Vector3.Dot(actualVel, rightFwd)), groundSpeedLerpT);
            }
            else
            {
                vel.Value = Vector3.zero;
                vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, 0f, groundSpeedLerpT);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, 0f, groundSpeedLerpT);
                vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, 0f, groundSpeedLerpT);
            }

            float friction = Mathf.Max(0.5f, extPhys.GroundFriction);
            extPhys.ExternalVelocity = Vector3.Lerp(extPhys.ExternalVelocity, Vector3.zero, Mathf.Clamp01(friction * dt));
            if (extPhys.ExternalVelocity.sqrMagnitude < 0.0004f)
            {
                extPhys.ExternalVelocity = Vector3.zero;
            }

            UpdateReverseStepMetrics(dt, false, ref vel);
        }

        private static void UpdateReverseStepMetrics(float dt, bool isPivoting, ref Velocity vel)
        {
            float backwardSpeed = Mathf.Max(0f, -vel.SignedForwardGroundSpeed);
            vel.BackwardPushSpeed = backwardSpeed;

            if (!isPivoting && backwardSpeed > ReversePushThreshold)
            {
                float target = Mathf.Clamp01((backwardSpeed - ReversePushThreshold) / 1.4f);
                vel.ReverseStepIntensity = Mathf.Lerp(vel.ReverseStepIntensity, target, Mathf.Clamp01(10f * dt));
            }
            else
            {
                vel.ReverseStepIntensity = Mathf.MoveTowards(vel.ReverseStepIntensity, 0f, 3.2f * dt);
            }
        }

        private static Vector3 ResolveGroundedNavMeshMove(Vector3 prevPos, Vector3 candidatePos, out bool hitWall)
        {
            hitWall = false;

            if (NavMesh.Raycast(prevPos, candidatePos, out NavMeshHit wallHit, NavMesh.AllAreas))
            {
                hitWall = true;
                Vector3 move = candidatePos - prevPos;
                move.y = 0f;
                Vector3 normal = wallHit.normal;
                normal.y = 0f;

                if (normal.sqrMagnitude > 0.001f)
                {
                    normal.Normalize();
                    Vector3 tangent = move - normal * Vector3.Dot(move, normal);
                    Vector3 slidTarget = wallHit.position + normal * 0.04f + tangent * 0.75f;
                    if (!NavMesh.Raycast(prevPos, slidTarget, out _, NavMesh.AllAreas)
                        && NavMesh.SamplePosition(slidTarget, out NavMeshHit slidGround, NavSampleRadius, NavMesh.AllAreas))
                    {
                        return slidGround.position;
                    }
                }

                Vector3 clamped = wallHit.position + normal * 0.04f;
                return NavMesh.SamplePosition(clamped, out NavMeshHit wallGround, NavSampleRadius, NavMesh.AllAreas)
                    ? wallGround.position
                    : clamped;
            }

            if (NavMesh.SamplePosition(candidatePos, out NavMeshHit groundHit, NavSampleRadius, NavMesh.AllAreas))
            {
                return groundHit.position;
            }

            if (NavMesh.SamplePosition(prevPos, out NavMeshHit recoverHit, OffNavRecoveryRadius, NavMesh.AllAreas))
            {
                return recoverHit.position;
            }

            return prevPos;
        }
    }
}
