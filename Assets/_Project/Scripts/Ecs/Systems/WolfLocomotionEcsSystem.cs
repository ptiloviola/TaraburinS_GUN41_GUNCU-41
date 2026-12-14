using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    public sealed class WolfLocomotionEcsSystem : IProtoRunSystem
    {
        private const float IntermediateCornerReachDist = 1.15f;
        private const float ArrivalRampDistance = 5.2f;
        private const float ArrivalDeceleration = 8.5f;
        private const float IdleBrakeRate = 18f;
        private const float SpinFuseTriggerDegrees = 320f;
        private const float SpinFuseDurationSeconds = 1.25f;
        private const float ContinuousPivotFuseSeconds = 1.35f;
        private const float RollingSpinDecayRate = 140f;
        private const float NavSampleRadius = 2.4f;
        private const float OffNavRecoveryRadius = 4.8f;
        private const float SwarmChainCheckDist = 7.5f;
        private const float WorldSpeedSmoothingRate = 14f;
        private const float GoalApproachWalkDist = 4.0f;
        private const float GoalResumeSprintDist = 5.8f;
        private const float ReversePushThreshold = 0.25f;

        private struct StoppedWolfEntry
        {
            public Vector3 Position;
            public int GroupId;
        }

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly List<ProtoEntity> _arrivedScratch = new List<ProtoEntity>(128);
        private readonly List<StoppedWolfEntry> _swarmStoppedEntries = new List<StoppedWolfEntry>(128);

        public WolfLocomotionEcsSystem(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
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

            float angularTurnSpeed = Mathf.Clamp(wolfCfg.AngularTurnSpeed > 10f ? wolfCfg.AngularTurnSpeed : 110f, 40f, 360f);
            float runTurnRateMult = Mathf.Clamp(wolfCfg.RunTurnRateMultiplier > 0.1f ? wolfCfg.RunTurnRateMultiplier : 0.65f, 0.25f, 1f);
            float turnSlowdownMax = Mathf.Clamp(wolfCfg.TurnSlowdownMax, 0f, 0.75f);
            float turnInertia = Mathf.Clamp(wolfCfg.TurnInertiaResponsiveness > 0.5f ? wolfCfg.TurnInertiaResponsiveness : 4.6f, 1.5f, 15f);
            float pivotStopAngle = Mathf.Clamp(wolfCfg.PivotStopAngleDegrees > 20f ? wolfCfg.PivotStopAngleDegrees : 78f, 35f, 130f);
            float pivotExitAngle = Mathf.Clamp(wolfCfg.PivotExitAngleDegrees > 5f ? wolfCfg.PivotExitAngleDegrees : 32f, 10f, Mathf.Max(14f, pivotStopAngle - 8f));
            float pivotTurnSpeed = Mathf.Clamp(wolfCfg.PivotInPlaceTurnSpeed > 40f ? wolfCfg.PivotInPlaceTurnSpeed : 185f, 90f, 320f);
            float moveAccel = Mathf.Clamp(wolfCfg.MoveAcceleration > 1f ? wolfCfg.MoveAcceleration : 10.5f, 3f, 25f);
            float turnAnimSens = Mathf.Clamp(wolfCfg.TurnAnimSensitivity > 0.1f ? wolfCfg.TurnAnimSensitivity : 1.0f, 0.4f, 2.0f);
            float maxRunSpeed = Mathf.Max(0.5f, wolfCfg.SprintRunSpeed);
            float patrolWalkSpeed = Mathf.Max(0.5f, wolfCfg.PatrolWalkSpeed);
            float safeTurnAngle = Mathf.Clamp(wolfCfg.SprintSafeTurnAngle > 1f ? wolfCfg.SprintSafeTurnAngle : 32f, 12f, 65f);
            float maneuverWalkMult = Mathf.Clamp(wolfCfg.ManeuverWalkSpeedMultiplier > 0.1f ? wolfCfg.ManeuverWalkSpeedMultiplier : 1.18f, 0.85f, 1.75f);
            float congestionLimit = Mathf.Clamp(wolfCfg.SprintCrowdCongestionLimit > 0.05f ? wolfCfg.SprintCrowdCongestionLimit : 1.15f, 0.3f, 2.8f);
            float gaitHoldDur = Mathf.Clamp(wolfCfg.GaitHoldDuration > 0.05f ? wolfCfg.GaitHoldDuration : 0.72f, 0.2f, 2.0f);
            float clearSpaceDist = Mathf.Clamp(wolfCfg.SprintClearSpaceDistance > 0.1f ? wolfCfg.SprintClearSpaceDistance : 7.5f, 4f, 15f);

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
                            _swarmStoppedEntries.Add(new StoppedWolfEntry
                            {
                                Position = _aspect.Position.Get(entity).Value,
                                GroupId = gid
                            });
                        }
                    }
                }
            }

            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref Velocity vel = ref _aspect.Velocity.Get(entity);
                ref SteeringState steerState = ref _aspect.SteeringState.Get(entity);
                ref SteeringOutput steerOut = ref _aspect.SteeringOutput.Get(entity);

                bool isMoving = _aspect.MovingTag.Has(entity);
                if (!isMoving)
                {
                    StepIdle(dt, groundSpeedLerpT, ref pos, in heading, ref vel, ref steerState, in steerOut);
                    continue;
                }

                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                ref PathBuffer pathBuf = ref _aspect.PathBuffer.Get(entity);

                Vector3 toGoal = intent.Destination - pos.Value;
                toGoal.y = 0f;
                float distToGoal = toGoal.magnitude;

                if (distToGoal <= intent.StoppingDistance)
                {
                    _arrivedScratch.Add(entity);
                    StepIdle(dt, groundSpeedLerpT, ref pos, in heading, ref vel, ref steerState, in steerOut);
                    continue;
                }

                if (isSwarmMode && distToGoal < SwarmChainCheckDist && _swarmStoppedEntries.Count > 0)
                {
                    bool touchedStopped = false;
                    for (int s = 0; s < _swarmStoppedEntries.Count; s++)
                    {
                        if (_swarmStoppedEntries[s].GroupId != intent.GroupId)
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
                        StepIdle(dt, groundSpeedLerpT, ref pos, in heading, ref vel, ref steerState, in steerOut);
                        continue;
                    }
                }

                if (!pathBuf.HasValidPath || pathBuf.CornerCount < 2)
                {
                    vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, IdleBrakeRate * 0.5f * dt);
                    vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, 0f, groundSpeedLerpT);
                    vel.Value = heading.Forward * vel.ForwardSpeed;
                    continue;
                }

                // Advance path corners cleanly
                while (pathBuf.CurrentCornerIndex < pathBuf.CornerCount - 1)
                {
                    Vector3 corner = pathBuf.Corners[pathBuf.CurrentCornerIndex];
                    Vector3 toCorner = corner - pos.Value;
                    toCorner.y = 0f;
                    if (toCorner.sqrMagnitude <= IntermediateCornerReachDist * IntermediateCornerReachDist)
                    {
                        pathBuf.CurrentCornerIndex++;
                    }
                    else
                    {
                        break;
                    }
                }

                int cornerIdx = Mathf.Min(pathBuf.CurrentCornerIndex, pathBuf.CornerCount - 1);
                bool hasIntermediateWaypoint = cornerIdx < pathBuf.CornerCount - 1;
                Vector3 currentWaypoint = pathBuf.Corners[cornerIdx];
                Vector3 pathDir = currentWaypoint - pos.Value;
                pathDir.y = 0f;
                float distToWaypoint = pathDir.magnitude;
                if (distToWaypoint < 0.02f)
                {
                    pathDir = distToGoal > 0.01f ? (toGoal / distToGoal) : heading.Forward;
                }
                else
                {
                    pathDir /= distToWaypoint;
                }

                // Peek upcoming corner bend angle for natural deceleration before sharp turns
                float upcomingBendDeg = 0f;
                float upcomingBendDist = 999f;
                if (hasIntermediateWaypoint)
                {
                    Vector3 nextSeg = pathBuf.Corners[cornerIdx + 1] - currentWaypoint;
                    nextSeg.y = 0f;
                    if (nextSeg.sqrMagnitude > 0.04f)
                    {
                        upcomingBendDeg = Vector3.Angle(pathDir, nextSeg.normalized);
                        upcomingBendDist = distToWaypoint;
                    }
                }

                // Spin-fuse decay
                if (steerState.SpinFuseTimer > 0f) steerState.SpinFuseTimer -= dt;
                steerState.CumulativeTurnDegrees = Mathf.Max(0f, steerState.CumulativeTurnDegrees - RollingSpinDecayRate * dt);
                if (steerState.CumulativeTurnDegrees > SpinFuseTriggerDegrees && steerState.SpinFuseTimer <= 0f)
                {
                    steerState.SpinFuseTimer = SpinFuseDurationSeconds;
                    steerState.IsPivotingInPlace = false;
                    steerState.LockedPivotSign = 0f;
                    steerState.CumulativeTurnDegrees = 0f;
                }

                float rawPathSignedAngle = Vector3.SignedAngle(heading.Forward, pathDir, Vector3.up);
                float rawPathAbsAngle = Mathf.Abs(rawPathSignedAngle);
                float speedRatio = Mathf.Clamp01(vel.ForwardSpeed / maxRunSpeed);

                // Pivot-in-place evaluation (identical hysteresis to OOP WolfLocomotionMotor)
                float standstillEnterAngle = Mathf.Max(46f, pivotStopAngle * 0.74f);
                float movingEnterAngle = Mathf.Max(pivotStopAngle, 112f);
                float enterAngle = vel.ForwardSpeed < 1.35f ? standstillEnterAngle : movingEnterAngle;
                bool canPivot = steerState.SpinFuseTimer <= 0f
                                && distToGoal > 0.55f
                                && (distToGoal > 1.05f || rawPathAbsAngle >= 68f);

                if (!canPivot)
                {
                    steerState.IsPivotingInPlace = false;
                    steerState.ContinuousPivotTimer = 0f;
                    steerState.LockedPivotSign = 0f;
                }
                else if (!steerState.IsPivotingInPlace && rawPathAbsAngle >= enterAngle)
                {
                    steerState.IsPivotingInPlace = true;
                    steerState.LockedPivotSign = rawPathSignedAngle >= 0f ? 1f : -1f;
                    steerState.ContinuousPivotTimer = 0f;
                }
                else if (steerState.IsPivotingInPlace && rawPathAbsAngle <= pivotExitAngle)
                {
                    steerState.IsPivotingInPlace = false;
                    steerState.ContinuousPivotTimer = 0f;
                    steerState.LockedPivotSign = 0f;
                }

                if (steerState.IsPivotingInPlace)
                {
                    steerState.ContinuousPivotTimer += dt;
                    if (steerState.ContinuousPivotTimer > ContinuousPivotFuseSeconds)
                    {
                        steerState.IsPivotingInPlace = false;
                        steerState.ContinuousPivotTimer = 0f;
                        steerState.LockedPivotSign = 0f;
                        steerState.SpinFuseTimer = 1.0f;
                        steerState.CumulativeTurnDegrees = 0f;
                    }
                }

                float yawDeltaDeg = 0f;
                if (steerState.IsPivotingInPlace)
                {
                    steerState.IsSprintGaitActive = false;
                    steerState.GaitHoldTimer = Mathf.Max(steerState.GaitHoldTimer, 0.65f);
                    vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, 28f * dt);

                    float turnSign = (rawPathAbsAngle >= 148f && Mathf.Abs(steerState.LockedPivotSign) > 0.5f)
                        ? steerState.LockedPivotSign
                        : (rawPathSignedAngle >= 0f ? 1f : -1f);
                    steerState.LockedPivotSign = turnSign;

                    float sprintPivotGate = Mathf.Lerp(1.0f, 0.45f, Mathf.InverseLerp(1.4f, 5.2f, vel.ForwardSpeed));
                    float desiredPivotVel = turnSign * pivotTurnSpeed * Mathf.SmoothStep(0.35f, 1f, Mathf.Clamp01(rawPathAbsAngle / 60f)) * sprintPivotGate;
                    vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, desiredPivotVel, Mathf.Clamp01(Mathf.Max(10f, turnInertia * 2.1f) * dt));

                    yawDeltaDeg = vel.AngularVelocity * dt;
                    if (Mathf.Sign(yawDeltaDeg) == Mathf.Sign(rawPathSignedAngle) && Mathf.Abs(yawDeltaDeg) > rawPathAbsAngle)
                    {
                        yawDeltaDeg = rawPathSignedAngle;
                    }

                    steerState.CumulativeTurnDegrees += Mathf.Abs(yawDeltaDeg);
                    float metricLerp = Mathf.Clamp01(14f * dt);
                    vel.TurnSharpness = Mathf.Lerp(vel.TurnSharpness, 1f, metricLerp);
                    vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, turnSign, metricLerp);
                    steerState.TurnSpeedMultiplier = 0.30f;
                }
                else
                {
                    // Blend steering offset into desired direction (with NavMesh wall guard)
                    Vector3 desiredDir = pathDir;
                    if (steerState.SpinFuseTimer <= 0f && distToGoal > 1.25f && rawPathAbsAngle < 62f && steerOut.VelocityOffset.sqrMagnitude > 0.02f)
                    {
                        float fade = Mathf.Clamp01((distToGoal - 1.25f) / 2.25f);
                        float angleFade = Mathf.InverseLerp(62f, 38f, rawPathAbsAngle);
                        Vector3 combined = pathDir * Mathf.Max(2.4f, intent.DesiredSpeed * 0.82f) + steerOut.VelocityOffset * (fade * angleFade);
                        combined.y = 0f;
                        if (combined.sqrMagnitude > 0.04f)
                        {
                            float maxOffPath = Mathf.Lerp(36f, Mathf.Clamp(safeTurnAngle * 0.78f, 18f, 32f), speedRatio);
                            float offDeg = Vector3.SignedAngle(pathDir, combined.normalized, Vector3.up);
                            float clampedOff = Mathf.Clamp(offDeg, -maxOffPath, maxOffPath);
                            Vector3 candidateDir = (Quaternion.Euler(0f, clampedOff, 0f) * pathDir).normalized;

                            float probeDist = Mathf.Lerp(1.6f, 3.2f, speedRatio);
                            if (!NavMesh.Raycast(pos.Value, pos.Value + candidateDir * probeDist, out _, NavMesh.AllAreas))
                            {
                                desiredDir = candidateDir;
                            }
                        }
                    }

                    float signedAngle = Vector3.SignedAngle(heading.Forward, desiredDir, Vector3.up);
                    float absAngle = Mathf.Abs(signedAngle);

                    float baseTurnRate = angularTurnSpeed * Mathf.Lerp(1.15f, runTurnRateMult, speedRatio);
                    float sharpBoost = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(40f, movingEnterAngle, absAngle));
                    float lowSpeedBoost = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3.5f, 1.2f, vel.ForwardSpeed));
                    float tightTurnRate = Mathf.Max(baseTurnRate, Mathf.Clamp(pivotTurnSpeed, 110f, 320f) * 0.92f);
                    float effectiveMaxTurnRate = steerState.SpinFuseTimer > 0f
                        ? Mathf.Min(angularTurnSpeed, 105f)
                        : Mathf.Lerp(baseTurnRate, tightTurnRate, Mathf.Max(sharpBoost, lowSpeedBoost * 0.75f));

                    float angleResponse = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(absAngle / 48f));
                    float desiredAngVel = Mathf.Sign(signedAngle) * angleResponse * effectiveMaxTurnRate;
                    vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, desiredAngVel, Mathf.Clamp01(Mathf.Max(5.2f, turnInertia * 1.15f) * dt));

                    if (Mathf.Abs(vel.AngularVelocity) > 0.05f)
                    {
                        yawDeltaDeg = vel.AngularVelocity * dt;
                        if (Mathf.Sign(yawDeltaDeg) == Mathf.Sign(signedAngle) && Mathf.Abs(yawDeltaDeg) > absAngle)
                        {
                            yawDeltaDeg = signedAngle;
                        }

                        if (steerState.SpinFuseTimer <= 0f)
                        {
                            steerState.CumulativeTurnDegrees += Mathf.Abs(yawDeltaDeg);
                        }
                    }

                    // Clear-space Sprint <-> Maneuver Walk gait hysteresis (pure ECS port of WolfGaitController)
                    float maxAllowedSpeed = intent.DesiredSpeed * steerOut.SpeedCapMultiplier;
                    float gaitBoundedMax = EvaluateGaitSpeed(
                        dt,
                        pos.Value,
                        heading.Forward,
                        pathDir,
                        rawPathAbsAngle,
                        upcomingBendDeg,
                        upcomingBendDist,
                        steerState.ForwardCongestion,
                        hasIntermediateWaypoint,
                        distToGoal,
                        maxAllowedSpeed,
                        patrolWalkSpeed,
                        clearSpaceDist,
                        safeTurnAngle,
                        maneuverWalkMult,
                        congestionLimit,
                        gaitHoldDur,
                        ref steerState);

                    // Turn speed slowdown + turn animation severity (exact OOP WolfLocomotionMotor curves)
                    bool sprintActive = steerState.IsSprintGaitActive;
                    float angleDeadzone = sprintActive ? Mathf.Clamp(safeTurnAngle, 12f, 65f) : 18f;
                    float rateDeadzone = sprintActive ? Mathf.Max(42f, angleDeadzone * 1.65f) : 32f;
                    float headingGate = steerState.SpinFuseTimer > 0f
                        ? 0.85f
                        : Mathf.SmoothStep(0.18f, 1f, Mathf.InverseLerp(movingEnterAngle, angleDeadzone, absAngle));
                    float angleFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((absAngle - angleDeadzone) / 60f));
                    float rateFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Mathf.Abs(vel.AngularVelocity) - rateDeadzone) / Mathf.Max(24f, effectiveMaxTurnRate - rateDeadzone)));
                    float turnSeverity = Mathf.Max(angleFactor * 0.75f, rateFactor * 0.80f);

                    float minFloor = sprintActive ? 0.76f : Mathf.Lerp(0.48f, 0.36f, speedRatio);
                    float effSlowdown = sprintActive ? turnSlowdownMax * 0.38f : turnSlowdownMax;
                    float targetTurnMult = Mathf.Clamp(Mathf.Min(headingGate, Mathf.Max(minFloor, 1f - effSlowdown * turnSeverity)), 0.18f, 1f);
                    float multRate = targetTurnMult < steerState.TurnSpeedMultiplier ? 9.5f : 5.0f;
                    steerState.TurnSpeedMultiplier = Mathf.Lerp(steerState.TurnSpeedMultiplier, targetTurnMult, Mathf.Clamp01(multRate * dt));

                    float targetSpeed = gaitBoundedMax * steerState.TurnSpeedMultiplier;

                    // Slow down smoothly before sharp upcoming corner
                    if (hasIntermediateWaypoint && upcomingBendDeg > 30f && upcomingBendDist < 4.5f)
                    {
                        float bendFactor = Mathf.Clamp01((upcomingBendDeg - 30f) / 80f);
                        float cornerCap = Mathf.Lerp(maxAllowedSpeed, patrolWalkSpeed * 1.05f, bendFactor * (1f - upcomingBendDist / 4.5f));
                        targetSpeed = Mathf.Min(targetSpeed, cornerCap);
                    }

                    // Arrival deceleration ramp
                    if (!hasIntermediateWaypoint && distToGoal < ArrivalRampDistance)
                    {
                        float remDist = Mathf.Max(0f, distToGoal - intent.StoppingDistance * 0.85f);
                        float safeArrive = Mathf.Sqrt(2f * ArrivalDeceleration * remDist) + 0.35f;
                        if (distToGoal < 1.35f)
                        {
                            float align = Mathf.Clamp01(Vector3.Dot(heading.Forward, desiredDir));
                            safeArrive *= Mathf.Lerp(0.18f, 1f, align * align);
                        }

                        targetSpeed = Mathf.Min(targetSpeed, safeArrive);
                    }

                    float accelRate = targetSpeed >= vel.ForwardSpeed ? moveAccel : Mathf.Max(IdleBrakeRate, moveAccel * 1.85f);
                    vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, targetSpeed, accelRate * dt);

                    // Update turn animation metrics (feeds Move_Walk/Trot/Run_Curve_L/R blend tree!)
                    bool isActuallyMoving = vel.ForwardSpeed > 0.15f || vel.SignedForwardGroundSpeed > 0.15f;
                    float targetSharpness = isActuallyMoving ? Mathf.Clamp01(turnSeverity) : 0f;
                    vel.TurnSharpness = Mathf.Lerp(vel.TurnSharpness, targetSharpness, Mathf.Clamp01(6.5f * dt));

                    if (!isActuallyMoving && absAngle < 14f)
                    {
                        vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, Mathf.Clamp01(8f * dt));
                    }
                    else
                    {
                        float turnRef = Mathf.Max(28f, baseTurnRate * 0.78f);
                        float normFromRate = Mathf.Clamp((vel.AngularVelocity / turnRef) * turnAnimSens, -1f, 1f);
                        float normFromAngle = Mathf.Clamp((signedAngle / 55f) * turnAnimSens, -1f, 1f);
                        float rawTurn = Mathf.Clamp(normFromRate * 0.85f + normFromAngle * 0.15f, -1f, 1f);
                        float smoothMag = Mathf.SmoothStep(0f, 1f, Mathf.Abs(rawTurn));
                        vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, Mathf.Sign(rawTurn) * smoothMag, Mathf.Clamp01(8f * dt));
                    }
                }

                // Integrate heading
                if (Mathf.Abs(yawDeltaDeg) > 0.0001f)
                {
                    heading.YawDeg = (heading.YawDeg + yawDeltaDeg) % 360f;
                    float rad = heading.YawDeg * Mathf.Deg2Rad;
                    heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                }

                // Move & clamp strictly onto NavMesh (with ground Y snapping every frame!)
                Vector3 prevPos = pos.Value;
                Vector3 desiredMove = heading.Forward * (vel.ForwardSpeed * dt) + steerOut.HardDepenetration;
                desiredMove.y = 0f;

                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + desiredMove, out bool hitWall);

                Vector3 actualDelta = pos.Value - prevPos;
                actualDelta.y = 0f;
                Vector3 actualVel = actualDelta / dt;
                vel.Value = actualVel;

                float signedFwd = Vector3.Dot(actualVel, heading.Forward);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, signedFwd, groundSpeedLerpT);

                if (hitWall && signedFwd < vel.ForwardSpeed * 0.55f)
                {
                    vel.ForwardSpeed = Mathf.Lerp(vel.ForwardSpeed, Mathf.Max(0f, signedFwd), Mathf.Clamp01(14f * dt));
                }

                UpdateReverseStepMetrics(dt, steerState.IsPivotingInPlace, ref vel);
            }

            // Remove MovingTag after iteration finishes
            for (int i = 0; i < _arrivedScratch.Count; i++)
            {
                _aspect.MovingTag.Del(_arrivedScratch[i]);
            }

            _arrivedScratch.Clear();
        }

        private static float EvaluateGaitSpeed(
            float dt,
            Vector3 posNow,
            Vector3 currentFwd,
            Vector3 pathDir,
            float rawPathAbsAngle,
            float upcomingBendDeg,
            float upcomingBendDist,
            float forwardCongestion,
            bool hasIntermediateWaypoint,
            float distToGoal,
            float maxAllowedSpeed,
            float patrolWalkSpeed,
            float clearSpaceDist,
            float safeTurnAngle,
            float maneuverWalkMult,
            float congestionLimit,
            float gaitHoldDur,
            ref SteeringState state)
        {
            float maneuverWalkCap = Mathf.Min(maxAllowedSpeed, Mathf.Max(2.6f, patrolWalkSpeed * maneuverWalkMult));
            if (maxAllowedSpeed <= maneuverWalkCap + 0.55f)
            {
                state.IsSprintGaitActive = false;
                state.GaitHoldTimer = 0f;
                state.GaitSpeedCap = maxAllowedSpeed;
                return maxAllowedSpeed;
            }

            if (state.GaitHoldTimer > 0f)
            {
                state.GaitHoldTimer = Mathf.Max(0f, state.GaitHoldTimer - dt);
            }

            float dropClearDist = Mathf.Max(3.0f, clearSpaceDist * 0.70f);
            Vector3 probeDir = rawPathAbsAngle < safeTurnAngle ? pathDir : currentFwd;
            float probeDist = state.IsSprintGaitActive ? dropClearDist : clearSpaceDist;
            bool fwdBlocked = NavMesh.Raycast(posNow, posNow + probeDir * probeDist, out NavMeshHit hit, NavMesh.AllAreas);

            bool emergencyManeuver = (fwdBlocked && hit.distance < 3.0f)
                                     || rawPathAbsAngle > Mathf.Max(46f, safeTurnAngle + 16f)
                                     || (upcomingBendDeg > Mathf.Max(36f, safeTurnAngle + 8f) && upcomingBendDist < Mathf.Min(5.0f, dropClearDist));

            bool nearGoalDrop = !hasIntermediateWaypoint && distToGoal < GoalApproachWalkDist;
            bool nearGoalResumeBlocked = !hasIntermediateWaypoint && distToGoal < GoalResumeSprintDist;

            if (state.IsSprintGaitActive)
            {
                bool shouldDrop = emergencyManeuver
                                  || nearGoalDrop
                                  || (state.GaitHoldTimer <= 0f && (fwdBlocked
                                      || rawPathAbsAngle > safeTurnAngle + 6f
                                      || forwardCongestion > congestionLimit
                                      || (upcomingBendDeg > safeTurnAngle && upcomingBendDist < dropClearDist * 1.15f)));
                if (shouldDrop)
                {
                    state.IsSprintGaitActive = false;
                    state.GaitHoldTimer = gaitHoldDur;
                }
            }
            else if (state.GaitHoldTimer <= 0f && !emergencyManeuver && !nearGoalResumeBlocked)
            {
                bool clearToSprint = !fwdBlocked
                                     && rawPathAbsAngle <= safeTurnAngle * 0.72f
                                     && forwardCongestion <= congestionLimit * 0.48f
                                     && (upcomingBendDeg <= safeTurnAngle * 0.80f || upcomingBendDist >= clearSpaceDist);
                if (clearToSprint)
                {
                    state.IsSprintGaitActive = true;
                    state.GaitHoldTimer = Mathf.Max(0.2f, gaitHoldDur * 0.76f);
                }
            }

            float targetCap = state.IsSprintGaitActive ? maxAllowedSpeed : maneuverWalkCap;
            if (state.GaitSpeedCap <= 0.1f)
            {
                state.GaitSpeedCap = targetCap;
            }
            else
            {
                float rate = targetCap < state.GaitSpeedCap ? 11.5f : 6.2f;
                state.GaitSpeedCap = Mathf.MoveTowards(state.GaitSpeedCap, targetCap, rate * dt);
            }

            return state.GaitSpeedCap;
        }

        private static void StepIdle(
            float dt,
            float groundSpeedLerpT,
            ref Position pos,
            in Heading heading,
            ref Velocity vel,
            ref SteeringState steerState,
            in SteeringOutput steerOut)
        {
            steerState.IsPivotingInPlace = false;
            steerState.ContinuousPivotTimer = 0f;
            steerState.LockedPivotSign = 0f;
            steerState.IsSprintGaitActive = false;
            steerState.GaitHoldTimer = 0f;
            steerState.CumulativeTurnDegrees = Mathf.Max(0f, steerState.CumulativeTurnDegrees - RollingSpinDecayRate * dt);

            vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, IdleBrakeRate * dt);
            float decayT = Mathf.Clamp01(8f * dt);
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, decayT);
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, decayT);
            vel.TurnSharpness = Mathf.Lerp(vel.TurnSharpness, 0f, decayT);
            steerState.TurnSpeedMultiplier = Mathf.Lerp(steerState.TurnSpeedMultiplier, 1f, decayT);

            if (steerOut.HardDepenetration.sqrMagnitude > 0.000025f)
            {
                Vector3 prevPos = pos.Value;
                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + steerOut.HardDepenetration, out _);
                Vector3 actualVel = (pos.Value - prevPos) / dt;
                actualVel.y = 0f;
                vel.Value = actualVel;
                float signedFwd = Vector3.Dot(actualVel, heading.Forward);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, signedFwd, groundSpeedLerpT);
            }
            else
            {
                vel.Value = Vector3.zero;
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, 0f, groundSpeedLerpT);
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
                    Vector3 slidTarget = wallHit.position + normal * 0.04f + tangent * 0.65f;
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

            // Always snap Y strictly to the NavMesh surface so wolves NEVER float over hills or flat snow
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
