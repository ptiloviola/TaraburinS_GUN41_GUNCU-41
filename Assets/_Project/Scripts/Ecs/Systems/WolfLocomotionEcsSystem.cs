using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Clean Quadruped Kinematics System (Layer 1.2 — Geometrically Coupled 180-deg Turn + Clothoid Physics).
    /// - Law 1 (Centripetal Lateral Grip): w_max(v) = min(w_angle, a_lat_max / v) -> graceful wide gallop curves,
    ///   tightening smoothly into a clothoid spiral as speed brakes down.
    /// - Law 2 (Exact Circle Geometry for 180-deg Turn): dynamic radius R(v_entry) interpolates from
    ///   StandstillUturnRadius to MovingUturnRadius; arc linear speed is locked geometrically via v = w_rad * R.
    /// - Law 3 (Critically-Damped C2-Smooth Linear & Angular Control, zeta = 1.05): jerk-limited acceleration
    ///   and angle+speed-coupled braking -> 0% overshoot, no double-click lurch, no long braking tail.
    /// - Single-lag TurnNormalized calibrated to current maxTurnRate so Run_Curve/Trot_Curve/Walk_Curve engage
    ///   immediately and stay 100% in phase with body rotation. Zero GC allocations.
    /// </summary>
    public sealed class WolfLocomotionEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;

        // Balance fallbacks & safety bounds
        private const float DefaultMoveAcceleration = 10.5f;
        private const float MinMoveAcceleration = 3.0f;
        private const float MaxMoveAcceleration = 25.0f;

        // Walk angular rate & lateral grip
        private const float DefaultAngularTurnSpeed = 95f;
        private const float MinWalkTurnRate = 45f;
        private const float MaxWalkTurnRate = 115f;
        private const float DefaultRunTurnRateMultiplier = 0.65f;
        private const float MinRunTurnRateMultiplier = 0.25f;
        private const float MinLateralGripAccel = 2.8f;
        private const float MaxLateralGripAccel = 6.2f;
        private const float GripMinSpeedDenominator = 0.5f;
        private const float MaxTurnSlowdown = 0.75f;
        private const float MildCurveStartDeg = 5f;
        private const float MildCurveSlowdownWeight = 0.55f;
        private const float MidTurnSlowdownWeight = 0.35f;

        // Brake-first phase on sharp turns from gallop: shed speed nearly straight before entering clean Walk turn
        private const float SharpTurnBrakeSpanDeg = 20f;
        private const float BrakePhaseExcessLowMult = 1.05f;
        private const float BrakePhaseExcessHighMult = 1.85f;
        private const float BrakePhaseTurnRateScale = 0.32f;

        // 180-deg U-turn geometry (dynamic radius from entry speed -> exact v = w_rad * R)
        private const float DefaultStandstillUturnRadius = 0.90f;
        private const float MinStandstillUturnRadius = 0.25f;
        private const float MaxStandstillUturnRadius = 1.60f;
        private const float DefaultMovingUturnRadius = 1.40f;
        private const float MinMovingUturnRadius = 0.50f;
        private const float MaxMovingUturnRadius = 2.80f;
        private const float DefaultUturnAngularSpeed = 90f;
        private const float MinUturnAngularSpeed = 60f;
        private const float MaxUturnAngularSpeed = 155f;
        private const float UturnEntryStandstillSpeed = 0.5f;
        private const float UturnEntryMovingSpeed = 4.5f;
        private const float TurnEntryTrackMaxAngleDeg = 75f;
        private const float UturnAngBlendStartDeg = 75f;
        private const float UturnAngBlendFullDeg = 120f;
        private const float MinComputedArcSpeed = 0.45f;
        private const float MaxComputedArcSpeed = 3.40f;

        // Critically-damped 2nd-order angular controller (zeta = 1.05 -> 0% overshoot)
        private const float DefaultTurnInertia = 4.6f;
        private const float MinTurnInertia = 1.5f;
        private const float MaxTurnInertia = 12.0f;
        private const float InertiaToLambdaScale = 2.2f;
        private const float TargetDampingRatio = 1.05f;
        private const float AngleDeadzoneDeg = 0.25f;

        // Critically-damped 2nd-order C2-smooth linear speed controller (jerk-limited, crisp tail, zeta = 1.05)
        private const float LinearAccelLambda = 22.0f;
        private const float LinearSpeedKp = LinearAccelLambda / (4f * TargetDampingRatio * TargetDampingRatio);

        // Single-lag animation turn metrics (WolfAnimatorView applies the single BlendTree damper)
        private const float MinTurnAnimSens = 0.4f;
        private const float MaxTurnAnimSens = 2.0f;
        private const float MinTurnAnimRefDegPerSec = 36f;
        private const float MovingSharpnessSpeedThreshold = 0.15f;

        // Speed-vs-Angle curve & braking coupling
        private const float DefaultSafeTurnAngle = 28f;
        private const float MinSafeTurnAngle = 12f;
        private const float MaxSafeTurnAngle = 65f;
        private const float WalkAlignTransitionSpanDeg = 14f;
        private const float UturnAngleDeg = 110f;

        private const float DefaultManeuverWalkMult = 1.18f;
        private const float MinManeuverWalkMult = 0.85f;
        private const float MaxManeuverWalkMult = 1.75f;
        private const float MinManeuverWalkSpeed = 1.6f;

        private const float DefaultCornerBrakeDecel = 8.0f;
        private const float MinCornerBrakeDecel = 3.0f;
        private const float MaxCornerBrakeDecel = 18.0f;
        private const float EmergencyBrakeMultiplier = 2.5f;
        private const float MinEmergencyBrakeDecel = 12.0f;
        private const float MaxEmergencyBrakeDecel = 28.0f;
        private const float BrakeAngleStartDeg = 30f;
        private const float BrakeAngleFullDeg = 125f;
        private const float BrakeExcessLowSpeed = 1.2f;
        private const float BrakeExcessHighSpeed = 5.0f;

        private const float TurnAccelMinScale = 0.35f;
        private const float TurnAccelSlowAngleDeg = 100f;
        private const float TurnAccelFullAngleDeg = 22f;

        private const float DefaultSprintTransitionRate = 4.0f;
        private const float MinSprintTransitionRate = 2.0f;
        private const float MaxSprintTransitionRate = 15.0f;

        // Close-range anti-orbit scaling (tightens arc cleanly for clicks right behind the wolf)
        private const float CloseTurnScaleStartDist = 2.8f;
        private const float CloseTurnScaleMinDist = 0.8f;
        private const float CloseTurnMinSpeedRatio = 0.32f;
        private const float CloseTurnMinAngleDeg = 55f;

        // Rear-180 ambiguity lock strictly inside [142..180 deg] -> never forces a 360-deg wrong-way spin!
        private const float RearDeadzoneEnterDeg = 150f;
        private const float RearDeadzoneExitDeg = 142f;

        // Anticipatory corner & head-on wall braking (Layer 2A)
        private const float DefaultObstacleBrakeDist = 6.5f;
        private const float MinObstacleBrakeDist = 3.0f;
        private const float MaxObstacleBrakeDist = 12.0f;
        private const float CornerBrakeMarginMeters = 0.85f;
        private const float FrontalWallBrakeMarginMeters = 0.90f;

        // Arrival ramp & safe overshoot guard (dynamic stopping distance prevents 4.5 m/s brick-wall stops!)
        private const float ArrivalRampMargin = 2.0f;
        private const float MaxArrivalDeceleration = 4.8f;
        private const float ArrivalCrawlFloor = 0.30f;
        private const float OvershootApproachMargin = 0.45f;
        private const float OvershootRecedeEpsilon = 0.05f;
        private const float OvershootMaxAngleDeg = 120f;
        private const float OvershootMinSpeed = 0.25f;
        private const float CrowdedFinishMarginMeters = 4.5f;
        private const float CrowdedFinishMaxFwdSpeed = 0.35f;
        private const float CrowdedFinishSettleSeconds = 0.85f;

        // Idle & grounded NavMesh movement
        private const float IdleBrakeRate = 16.0f;
        private const float IdleAngularDecayRate = 8.0f;
        private const float WorldSpeedSmoothRate = 14.0f;
        private const float WallBlockSpeedBlendRate = 12.0f;
        private const float WallBlockSpeedRatio = 0.55f;
        private const float ReversePushThreshold = 0.25f;
        private const float ReverseIntensityRampSpan = 1.4f;
        private const float ReverseIntensityLerpRate = 10.0f;
        private const float ReverseIntensityDecayRate = 3.2f;
        private const float NavSampleRadius = 2.4f;
        private const float OffNavRecoveryRadius = 4.8f;
        private const float WallSlideOffset = 0.04f;
        private const float WallSlideTangentScale = 0.75f;
        private const float MinDirSqrMagnitude = 0.25f;

        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldWorldMap _worldMap;
        private readonly List<ProtoEntity> _arrivedScratch = new List<ProtoEntity>(128);

        public WolfLocomotionEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService,
            FlowFieldWorldMap worldMap)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _worldMap = worldMap ?? throw new ArgumentNullException(nameof(worldMap));
        }

        public void Run()
        {
            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WolfBalanceData wolfCfg = ref _balanceService.Wolf;

            float patrolWalkSpeed = Mathf.Max(0.5f, wolfCfg.PatrolWalkSpeed);
            float moveAccel = Mathf.Clamp(
                wolfCfg.MoveAcceleration > 1f ? wolfCfg.MoveAcceleration : DefaultMoveAcceleration,
                MinMoveAcceleration,
                MaxMoveAcceleration);

            float walkTurnRate = Mathf.Clamp(
                wolfCfg.AngularTurnSpeed > 10f ? wolfCfg.AngularTurnSpeed : DefaultAngularTurnSpeed,
                MinWalkTurnRate,
                MaxWalkTurnRate);
            float runTurnMult = Mathf.Clamp(
                wolfCfg.RunTurnRateMultiplier > 0.1f ? wolfCfg.RunTurnRateMultiplier : DefaultRunTurnRateMultiplier,
                MinRunTurnRateMultiplier,
                1f);
            float gripT = Mathf.InverseLerp(MinRunTurnRateMultiplier, 1f, runTurnMult);
            float maxLateralGripAccel = Mathf.Lerp(MinLateralGripAccel, MaxLateralGripAccel, gripT);
            float turnSlowdownMax = Mathf.Clamp(wolfCfg.TurnSlowdownMax, 0f, MaxTurnSlowdown);

            // 180-deg U-turn geometry sliders (F1 dedicated block)
            float standstillUturnRadius = Mathf.Clamp(
                wolfCfg.StandstillUturnRadius > 0.05f ? wolfCfg.StandstillUturnRadius : DefaultStandstillUturnRadius,
                MinStandstillUturnRadius,
                MaxStandstillUturnRadius);
            float movingUturnRadius = Mathf.Max(
                standstillUturnRadius,
                Mathf.Clamp(
                    wolfCfg.MovingUturnRadius > 0.05f ? wolfCfg.MovingUturnRadius : DefaultMovingUturnRadius,
                    MinMovingUturnRadius,
                    MaxMovingUturnRadius));
            float uturnAngularSpeed = Mathf.Clamp(
                wolfCfg.UturnAngularSpeed > 10f ? wolfCfg.UturnAngularSpeed : DefaultUturnAngularSpeed,
                MinUturnAngularSpeed,
                MaxUturnAngularSpeed);

            // Critically-damped angular controller: zeta = 1.05 -> Kp = lambda / (4 * zeta^2) -> 0% overshoot
            float turnInertia = Mathf.Clamp(
                wolfCfg.TurnInertiaResponsiveness > 0.5f ? wolfCfg.TurnInertiaResponsiveness : DefaultTurnInertia,
                MinTurnInertia,
                MaxTurnInertia);
            float angularLambda = turnInertia * InertiaToLambdaScale;
            float angularKp = angularLambda / (4f * TargetDampingRatio * TargetDampingRatio);

            float turnAnimSens = Mathf.Clamp(
                wolfCfg.TurnAnimSensitivity > 0.1f ? wolfCfg.TurnAnimSensitivity : 1.0f,
                MinTurnAnimSens,
                MaxTurnAnimSens);
            float safeTurnAngle = Mathf.Clamp(
                wolfCfg.SprintSafeTurnAngle > 5f ? wolfCfg.SprintSafeTurnAngle : DefaultSafeTurnAngle,
                MinSafeTurnAngle,
                MaxSafeTurnAngle);
            float maneuverWalkMult = Mathf.Clamp(
                wolfCfg.ManeuverWalkSpeedMultiplier > 0.1f ? wolfCfg.ManeuverWalkSpeedMultiplier : DefaultManeuverWalkMult,
                MinManeuverWalkMult,
                MaxManeuverWalkMult);
            float maneuverWalkSpeed = Mathf.Max(MinManeuverWalkSpeed, patrolWalkSpeed * maneuverWalkMult);

            float cornerBrakeDecel = Mathf.Clamp(
                wolfCfg.CornerBrakeDeceleration > 0.5f ? wolfCfg.CornerBrakeDeceleration : DefaultCornerBrakeDecel,
                MinCornerBrakeDecel,
                MaxCornerBrakeDecel);
            float obstacleBrakeDist = Mathf.Clamp(
                wolfCfg.ObstacleBrakeDistance > 0.5f ? wolfCfg.ObstacleBrakeDistance : DefaultObstacleBrakeDist,
                MinObstacleBrakeDist,
                MaxObstacleBrakeDist);
            float emergencyBrakeDecel = Mathf.Clamp(
                cornerBrakeDecel * EmergencyBrakeMultiplier,
                MinEmergencyBrakeDecel,
                MaxEmergencyBrakeDecel);
            float sprintTransitionRate = Mathf.Clamp(
                wolfCfg.SprintTransitionRate > 0.5f ? wolfCfg.SprintTransitionRate : DefaultSprintTransitionRate,
                MinSprintTransitionRate,
                MaxSprintTransitionRate);

            // Exact FPS-independent exponential smoothing factors
            float angularExpT = 1f - Mathf.Exp(-angularLambda * dt);
            float linearAccelExpT = 1f - Mathf.Exp(-LinearAccelLambda * dt);
            float groundSpeedExpT = 1f - Mathf.Exp(-WorldSpeedSmoothRate * dt);
            float idleDecayExpT = 1f - Mathf.Exp(-IdleAngularDecayRate * dt);
            float wallBlockExpT = 1f - Mathf.Exp(-WallBlockSpeedBlendRate * dt);

            _arrivedScratch.Clear();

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
                    StepIdleOrStaggered(dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                    continue;
                }

                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);

                Vector3 toGoal = intent.Destination - pos.Value;
                toGoal.y = 0f;
                float distToGoal = toGoal.magnitude;

                if (distToGoal <= intent.StoppingDistance)
                {
                    steerState.StuckProgressTimer = 0f;
                    _arrivedScratch.Add(entity);
                    StepIdleOrStaggered(dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                    continue;
                }

                // Soft crowded-finish settle: if a wolf on a move order is already close to its arrival slot
                // (e.g. inside a tight maze room packed with 150 packmates) and blocked from advancing further,
                // let it settle cleanly at comfortable pack spacing instead of scraping backs endlessly!
                if (_aspect.MoveOrderTag.Has(entity)
                    && distToGoal <= intent.StoppingDistance + CrowdedFinishMarginMeters
                    && vel.SignedForwardGroundSpeed < CrowdedFinishMaxFwdSpeed)
                {
                    steerState.StuckProgressTimer += dt;
                    if (steerState.StuckProgressTimer >= CrowdedFinishSettleSeconds)
                    {
                        steerState.StuckProgressTimer = 0f;
                        _arrivedScratch.Add(entity);
                        StepIdleOrStaggered(dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                        continue;
                    }
                }
                else
                {
                    steerState.StuckProgressTimer = 0f;
                }

                // 1. Fresh steering direction (PathDirection -> CrowdSteering -> Locomotion)
                Vector3 desiredDir = steerOut.ContextSteerDir.sqrMagnitude > MinDirSqrMagnitude
                    ? steerOut.ContextSteerDir
                    : (guidance.DesiredPathDir.sqrMagnitude > MinDirSqrMagnitude ? guidance.DesiredPathDir : heading.Forward);

                float signedAngle = Vector3.SignedAngle(heading.Forward, desiredDir, Vector3.up);
                float absAngle = Mathf.Abs(signedAngle);

                // Safe overshoot guard: only fires after actually approaching close and then receding
                if (distToGoal < intent.ClosestDistToGoal)
                {
                    intent.ClosestDistToGoal = distToGoal;
                }
                else if (intent.ClosestDistToGoal <= intent.StoppingDistance + OvershootApproachMargin
                         && distToGoal > intent.ClosestDistToGoal + OvershootRecedeEpsilon
                         && vel.ForwardSpeed > OvershootMinSpeed
                         && absAngle < OvershootMaxAngleDeg)
                {
                    _arrivedScratch.Add(entity);
                    StepIdleOrStaggered(dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                    continue;
                }

                // Track entry speed before sharp turns so dynamic U-turn radius stays steady during the arc
                if (absAngle < TurnEntryTrackMaxAngleDeg)
                {
                    steerState.TurnEntrySpeed = vel.ForwardSpeed;
                }

                // 2. Rear-180 ambiguity lock strictly inside [142..180 deg]
                if (absAngle >= RearDeadzoneEnterDeg)
                {
                    if (Mathf.Abs(steerState.LockedPivotSign) < 0.5f)
                    {
                        steerState.LockedPivotSign = signedAngle >= 0f ? 1f : -1f;
                    }
                }
                else if (absAngle <= RearDeadzoneExitDeg)
                {
                    steerState.LockedPivotSign = 0f;
                }

                bool inRearDeadzone = Mathf.Abs(steerState.LockedPivotSign) > 0.5f;
                float turnSign = inRearDeadzone
                    ? steerState.LockedPivotSign
                    : (signedAngle >= 0f ? 1f : -1f);

                steerState.IsPivotingInPlace = false;
                intent.LastSteerAngleDeg = inRearDeadzone ? turnSign * absAngle : signedAngle;

                // 3. LAW 1 + Brake-First High-Speed Turn Coupling + Centripetal Lateral Grip Limit
                float uturnAngT = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(UturnAngBlendStartDeg, UturnAngBlendFullDeg, absAngle));
                float angleMaxTurnRate = Mathf.Lerp(walkTurnRate, uturnAngularSpeed, uturnAngT);
                float gripMaxTurnRateDeg = (maxLateralGripAccel / Mathf.Max(vel.ForwardSpeed, GripMinSpeedDenominator)) * Mathf.Rad2Deg;

                // When ordered to make a sharp turn (> safeTurnAngle) while galloping (> maneuverWalkSpeed),
                // prioritize braking nearly straight first, then open up full turn rate once down at Walk speed.
                float sharpTurnT = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(safeTurnAngle, safeTurnAngle + SharpTurnBrakeSpanDeg, absAngle));
                float excessGallopT = Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.InverseLerp(maneuverWalkSpeed * BrakePhaseExcessLowMult, maneuverWalkSpeed * BrakePhaseExcessHighMult, vel.ForwardSpeed));
                float brakePhaseTurnScale = Mathf.Lerp(1f, BrakePhaseTurnRateScale, sharpTurnT * excessGallopT);

                float maxTurnRate = Mathf.Min(angleMaxTurnRate, gripMaxTurnRateDeg) * brakePhaseTurnScale;

                float desiredAngVel = absAngle <= AngleDeadzoneDeg
                    ? 0f
                    : turnSign * Mathf.Min(maxTurnRate, absAngle * angularKp);

                vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, desiredAngVel, angularExpT);

                float yawDeltaDeg = vel.AngularVelocity * dt;
                if (!inRearDeadzone
                    && Mathf.Sign(yawDeltaDeg) == Mathf.Sign(signedAngle)
                    && Mathf.Abs(yawDeltaDeg) > absAngle)
                {
                    yawDeltaDeg = signedAngle;
                }

                // 4. LAW 2: Exact Circle Geometry v_arc = w_rad * R(v_entry) + Order-Independent Speed Curve
                float entryT = Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.InverseLerp(UturnEntryStandstillSpeed, UturnEntryMovingSpeed, steerState.TurnEntrySpeed));
                float dynamicUturnRadius = Mathf.Lerp(standstillUturnRadius, movingUturnRadius, entryT);
                float uturnArcSpeed = Mathf.Clamp(
                    uturnAngularSpeed * Mathf.Deg2Rad * dynamicUturnRadius,
                    MinComputedArcSpeed,
                    MaxComputedArcSpeed);

                float baseDesiredSpeed = intent.DesiredSpeed * Mathf.Clamp(steerOut.SpeedCapMultiplier, 0.75f, 1.15f);
                float turnSpeedCap = ComputeTurnAngleSpeedCap(
                    absAngle,
                    distToGoal,
                    baseDesiredSpeed,
                    safeTurnAngle,
                    maneuverWalkSpeed,
                    turnSlowdownMax,
                    uturnArcSpeed);

                float targetSpeed = Mathf.Min(baseDesiredSpeed, turnSpeedCap);
                targetSpeed = Mathf.Min(targetSpeed, steerOut.TrafficSpeedCap);
                if (steerOut.HasForwardContact)
                {
                    targetSpeed = Mathf.Min(targetSpeed, steerOut.ForwardContactSpeedCap);
                }

                // Anticipatory maze-corner & head-on wall braking (Layer 2A):
                // uses exact kinematic stopping curve v = sqrt(v_corner^2 + 2 * a * d) so straight corridors
                // preserve full gallop while upcoming 90-deg turns slow smoothly before entering the corner!
                if (guidance.UpcomingBendDeg > safeTurnAngle && guidance.UpcomingBendDist < obstacleBrakeDist)
                {
                    float cornerTargetSpeed = ComputeTurnAngleSpeedCap(
                        guidance.UpcomingBendDeg,
                        distToGoal,
                        baseDesiredSpeed,
                        safeTurnAngle,
                        maneuverWalkSpeed,
                        turnSlowdownMax,
                        uturnArcSpeed);
                    float remCornerDist = Mathf.Max(0f, guidance.UpcomingBendDist - CornerBrakeMarginMeters);
                    float safeApproachSpeed = Mathf.Sqrt(cornerTargetSpeed * cornerTargetSpeed + 2f * cornerBrakeDecel * remCornerDist);
                    targetSpeed = Mathf.Min(targetSpeed, safeApproachSpeed);
                }

                if (guidance.FrontalWallDist < obstacleBrakeDist)
                {
                    float remWallDist = Mathf.Max(0f, guidance.FrontalWallDist - FrontalWallBrakeMarginMeters);
                    float safeWallSpeed = Mathf.Sqrt(uturnArcSpeed * uturnArcSpeed + 2f * cornerBrakeDecel * remWallDist);
                    targetSpeed = Mathf.Min(targetSpeed, safeWallSpeed);
                }

                float arrivalDecel = Mathf.Min(cornerBrakeDecel, MaxArrivalDeceleration);
                float dynamicRampDist = (vel.ForwardSpeed * vel.ForwardSpeed) / (2f * Mathf.Max(1.0f, arrivalDecel))
                                        + intent.StoppingDistance
                                        + ArrivalRampMargin;
                if (distToGoal < dynamicRampDist)
                {
                    float remDist = Mathf.Max(0f, distToGoal - intent.StoppingDistance * 0.85f);
                    float safeArrive = Mathf.Sqrt(2f * arrivalDecel * remDist) + ArrivalCrawlFloor;
                    targetSpeed = Mathf.Min(targetSpeed, safeArrive);
                }

                // 5. LAW 3: Angle + Speed-Excess Dependent Braking & C2-Smooth (Jerk-Limited) Speed Controller
                float speedError = targetSpeed - vel.ForwardSpeed;
                float desiredLinearAccel;
                if (speedError >= 0f)
                {
                    // Smoothly hand off from launch moveAccel (0 -> walk) to gentle sprintTransitionRate (walk -> gallop)
                    // so exiting a turn never produces a sudden +7 m/s^2 forward lunge at 3.0 -> 3.6 m/s.
                    float sprintAccelBlend = targetSpeed > maneuverWalkSpeed
                        ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(patrolWalkSpeed * 0.55f, patrolWalkSpeed * 0.95f, vel.ForwardSpeed))
                        : 0f;
                    float baseAccel = Mathf.Lerp(moveAccel, sprintTransitionRate, sprintAccelBlend);
                    float turnAccelScale = Mathf.Lerp(
                        TurnAccelMinScale,
                        1f,
                        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TurnAccelSlowAngleDeg, TurnAccelFullAngleDeg, absAngle)));
                    float maxAccel = baseAccel * turnAccelScale;
                    desiredLinearAccel = Mathf.Min(maxAccel, speedError * LinearSpeedKp);
                }
                else
                {
                    float speedExcess = -speedError;
                    float excessFactor = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BrakeExcessLowSpeed, BrakeExcessHighSpeed, speedExcess));
                    float angleFactor = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BrakeAngleStartDeg, BrakeAngleFullDeg, absAngle));
                    float maxBrake = Mathf.Lerp(cornerBrakeDecel, emergencyBrakeDecel, angleFactor * excessFactor);
                    desiredLinearAccel = Mathf.Max(-maxBrake, speedError * LinearSpeedKp);
                }

                vel.LinearAcceleration = Mathf.Lerp(vel.LinearAcceleration, desiredLinearAccel, linearAccelExpT);
                vel.ForwardSpeed = Mathf.Max(0f, vel.ForwardSpeed + vel.LinearAcceleration * dt);

                // 6. Single-lag animation turn metrics calibrated to physical walk/uturn rate (angleMaxTurnRate):
                //    - On Walk turns: full ±1.0 blend (identical to verified Walk turns)
                //    - On mild gallop curves: gentle proportional blend (~0.25..0.40) into Move_Run_Curve
                //    - During sharp gallop braking: stays near 0 (~0.12) so Run -> Trot -> Walk blends cleanly along straight axis!
                float turnRefRate = Mathf.Max(MinTurnAnimRefDegPerSec, angleMaxTurnRate);
                vel.TurnNormalized = Mathf.Clamp((vel.AngularVelocity / turnRefRate) * turnAnimSens, -1f, 1f);
                vel.TurnSharpness = vel.ForwardSpeed > MovingSharpnessSpeedThreshold
                    ? Mathf.Clamp01(Mathf.Abs(vel.AngularVelocity) / turnRefRate)
                    : 0f;

                // 7. Integrate heading & grounded NavMesh translation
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

                DecayExternalVelocity(dt, ref extPhys);

                Vector3 actualDelta = pos.Value - prevPos;
                actualDelta.y = 0f;
                Vector3 actualVel = actualDelta / dt;
                vel.Value = actualVel;

                Vector3 rightFwd = new Vector3(heading.Forward.z, 0f, -heading.Forward.x);
                float signedFwd = Vector3.Dot(actualVel, heading.Forward);
                float latSpd = Mathf.Abs(Vector3.Dot(actualVel, rightFwd));
                vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, actualVel.magnitude, groundSpeedExpT);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, signedFwd, groundSpeedExpT);
                vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, latSpd, groundSpeedExpT);

                if (hitWall && signedFwd < vel.ForwardSpeed * WallBlockSpeedRatio)
                {
                    vel.ForwardSpeed = Mathf.Lerp(vel.ForwardSpeed, Mathf.Max(0f, signedFwd), wallBlockExpT);
                    vel.LinearAcceleration = 0f;
                }

                UpdateReverseStepMetrics(dt, ref vel);
            }

            for (int i = 0; i < _arrivedScratch.Count; i++)
            {
                _aspect.MovingTag.Del(_arrivedScratch[i]);
            }

            _arrivedScratch.Clear();
        }

        private static float ComputeTurnAngleSpeedCap(
            float absAngle,
            float distToGoal,
            float baseDesiredSpeed,
            float safeTurnAngle,
            float maneuverWalkSpeed,
            float turnSlowdownMax,
            float uturnArcSpeed)
        {
            // Mild course adjustment (<= safeTurnAngle): proportional slowdown on high-speed curves
            // controlled by TurnSlowdownMax, while keeping straight sprints at 100% and Walk turns untouched.
            float mildCurveT = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(MildCurveStartDeg, safeTurnAngle, absAngle));
            float mildSpeedAtSafe = baseDesiredSpeed > maneuverWalkSpeed
                ? Mathf.Max(maneuverWalkSpeed, baseDesiredSpeed * (1f - turnSlowdownMax * MildCurveSlowdownWeight))
                : baseDesiredSpeed;

            if (absAngle <= safeTurnAngle)
            {
                return Mathf.Lerp(baseDesiredSpeed, mildSpeedAtSafe, mildCurveT);
            }

            // Sharp turn (> safeTurnAngle): drop smoothly to pure Walk (midTurnSpeed) so the wolf finishes
            // turning cleanly on Walk before straightening and ramping Walk -> Trot -> Run.
            float maneuverCornerCap = maneuverWalkSpeed * (1f - turnSlowdownMax * MidTurnSlowdownWeight);
            float midTurnSpeed = Mathf.Min(baseDesiredSpeed, Mathf.Max(uturnArcSpeed, maneuverCornerCap));
            float midDeg = safeTurnAngle + WalkAlignTransitionSpanDeg;

            float cap;
            if (absAngle <= midDeg)
            {
                float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(safeTurnAngle, midDeg, absAngle));
                cap = Mathf.Lerp(mildSpeedAtSafe, midTurnSpeed, t);
            }
            else
            {
                float uturnSpeed = Mathf.Min(midTurnSpeed, uturnArcSpeed);
                if (absAngle <= UturnAngleDeg)
                {
                    float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(midDeg, UturnAngleDeg, absAngle));
                    cap = Mathf.Lerp(midTurnSpeed, uturnSpeed, t);
                }
                else
                {
                    cap = uturnSpeed;
                }
            }

            // Anti-orbit scaling for very close clicks behind the wolf
            if (distToGoal < CloseTurnScaleStartDist && absAngle > CloseTurnMinAngleDeg)
            {
                float closeRatio = Mathf.SmoothStep(
                    CloseTurnMinSpeedRatio,
                    1f,
                    Mathf.InverseLerp(CloseTurnScaleMinDist, CloseTurnScaleStartDist, distToGoal));
                cap *= closeRatio;
            }

            return cap;
        }

        private void StepIdleOrStaggered(
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            ref Position pos,
            in Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut)
        {
            steerState.IsPivotingInPlace = false;
            steerState.LockedPivotSign = 0f;
            steerState.TurnEntrySpeed = 0f;
            steerState.LockedTurnTimer = 0f;
            steerState.LockedTurnTargetDir = Vector3.zero;

            vel.LinearAcceleration = 0f;
            vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, IdleBrakeRate * dt);
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, idleDecayExpT);
            vel.TurnSharpness = Mathf.Lerp(vel.TurnSharpness, 0f, idleDecayExpT);

            // Smoothly coast any remaining arrival momentum to 0 instead of freezing position in 1 frame
            Vector3 coastMove = vel.ForwardSpeed > 0.05f ? heading.Forward * (vel.ForwardSpeed * dt) : Vector3.zero;
            Vector3 move = coastMove + extPhys.ExternalVelocity * dt + steerOut.HardDepenetration;
            move.y = 0f;
            if (move.sqrMagnitude > 0.00001f)
            {
                Vector3 prevPos = pos.Value;
                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + move, out _);
                Vector3 actualVel = (pos.Value - prevPos) / dt;
                actualVel.y = 0f;
                vel.Value = actualVel;

                Vector3 rightFwd = new Vector3(heading.Forward.z, 0f, -heading.Forward.x);
                vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, actualVel.magnitude, groundSpeedExpT);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, Vector3.Dot(actualVel, heading.Forward), groundSpeedExpT);
                vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, Mathf.Abs(Vector3.Dot(actualVel, rightFwd)), groundSpeedExpT);
            }
            else
            {
                vel.Value = Vector3.zero;
                vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, 0f, groundSpeedExpT);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, 0f, groundSpeedExpT);
                vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, 0f, groundSpeedExpT);
            }

            DecayExternalVelocity(dt, ref extPhys);
            UpdateReverseStepMetrics(dt, ref vel);
        }

        private static void DecayExternalVelocity(float dt, ref ExternalPhysics extPhys)
        {
            float friction = Mathf.Max(0.5f, extPhys.GroundFriction);
            float frictionExpT = 1f - Mathf.Exp(-friction * dt);
            extPhys.ExternalVelocity = Vector3.Lerp(extPhys.ExternalVelocity, Vector3.zero, frictionExpT);
            if (extPhys.ExternalVelocity.sqrMagnitude < 0.0004f)
            {
                extPhys.ExternalVelocity = Vector3.zero;
            }
        }

        private static void UpdateReverseStepMetrics(float dt, ref Velocity vel)
        {
            float backwardSpeed = Mathf.Max(0f, -vel.SignedForwardGroundSpeed);
            vel.BackwardPushSpeed = backwardSpeed;

            if (backwardSpeed > ReversePushThreshold)
            {
                float target = Mathf.Clamp01((backwardSpeed - ReversePushThreshold) / ReverseIntensityRampSpan);
                float lerpT = 1f - Mathf.Exp(-ReverseIntensityLerpRate * dt);
                vel.ReverseStepIntensity = Mathf.Lerp(vel.ReverseStepIntensity, target, lerpT);
            }
            else
            {
                vel.ReverseStepIntensity = Mathf.MoveTowards(vel.ReverseStepIntensity, 0f, ReverseIntensityDecayRate * dt);
            }
        }

        private Vector3 ResolveGroundedNavMeshMove(Vector3 prevPos, Vector3 candidatePos, out bool hitWall)
        {
            hitWall = false;

            // Hint Y from the top walkable surface (0 raycasts on flat ground; exact continuous slope Y on Hill_*)
            // so NavMesh.SamplePosition never snaps to the floor buried underneath a tilted hill cube!
            float topY = _worldMap.SampleExactWalkableTopY(candidatePos, prevPos.y);
            bool climbableStep = (topY - prevPos.y) <= 0.65f;
            if (climbableStep)
            {
                candidatePos.y = topY;
            }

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
                    Vector3 slidTarget = wallHit.position + normal * WallSlideOffset + tangent * WallSlideTangentScale;
                    float slidTopY = _worldMap.SampleExactWalkableTopY(slidTarget, prevPos.y);
                    if (slidTopY - prevPos.y <= 0.65f)
                    {
                        slidTarget.y = slidTopY;
                    }

                    if (!NavMesh.Raycast(prevPos, slidTarget, out _, NavMesh.AllAreas)
                        && NavMesh.SamplePosition(slidTarget, out NavMeshHit slidGround, NavSampleRadius, NavMesh.AllAreas))
                    {
                        Vector3 slidPos = slidGround.position;
                        if (slidTopY - prevPos.y <= 0.65f && slidPos.y < slidTopY)
                        {
                            slidPos.y = slidTopY;
                        }

                        return slidPos;
                    }
                }

                Vector3 clamped = wallHit.position + normal * WallSlideOffset;
                float clampTopY = _worldMap.SampleExactWalkableTopY(clamped, prevPos.y);
                if (clampTopY - prevPos.y <= 0.65f)
                {
                    clamped.y = clampTopY;
                }

                if (NavMesh.SamplePosition(clamped, out NavMeshHit wallGround, NavSampleRadius, NavMesh.AllAreas))
                {
                    Vector3 wallPos = wallGround.position;
                    if (clampTopY - prevPos.y <= 0.65f && wallPos.y < clampTopY)
                    {
                        wallPos.y = clampTopY;
                    }

                    return wallPos;
                }

                return clamped;
            }

            if (NavMesh.SamplePosition(candidatePos, out NavMeshHit groundHit, NavSampleRadius, NavMesh.AllAreas))
            {
                Vector3 groundPos = groundHit.position;
                if (climbableStep && groundPos.y < topY)
                {
                    groundPos.y = topY;
                }

                return groundPos;
            }

            if (NavMesh.SamplePosition(prevPos, out NavMeshHit recoverHit, OffNavRecoveryRadius, NavMesh.AllAreas))
            {
                return recoverHit.position;
            }

            return prevPos;
        }
    }
}
