using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;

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
        private const float MinMoveStepSqrMagnitude = 1e-10f;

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

        // Extended locomotion maneuvers (WolfPack_Animations_v1 / v1.1 Stage 1.4 — F1/SO tuned)
        // Calibrated against WolfUnitSettings (PatrolWalkSpeed ~3.8 m/s, SprintRunSpeed ~9.8 m/s)
        // and exact PATCH_MANIFEST.json profiles + F3 telemetry c01..c12.
        private const float SkidTotalDuration = 0.967f;
        private const float SkidSlideDuration = 0.367f;
        private const float SkidMinTriggerSpeed = 5.50f;
        private const float SkidMinTriggerRealSpeed = 4.60f;
        private const float SkidMaxEntrySlideSpeed = 7.20f;
        private const float SkidCloseStopMargin = 1.25f;
        private const float SkidFrontalWallTriggerDist = 2.25f;
        private const float SkidEarlyChainTime = 0.50f;
        private const float SkidEarlyWalkExitTime = 0.52f;
        private const float SkidCooldownSeconds = 0.60f;
        private const float PostSkidSoftAccelDuration = 0.28f;
        private const float PostSkidSoftMaxAccel = 4.80f;

        // REQ-M2: Run_BrakeToWalk (0.767s clip; decel duration/exit speed/approach distance tuned in F1/SO)
        private const float BrakeToWalkDuration = 0.767f;
        private const float BrakeToWalkMinAngleDeg = 55f;
        private const float BrakeToWalkUpcomingBendDeg = 55f;
        private const float BrakeToWalkUpcomingBendDist = 5.0f;
        private const float BrakeToWalkCooldownSeconds = 0.55f;

        // REQ-M1: Pivot_90_L/R (0.600s, SmoothStep over [0.0667..0.5333]s) & Pivot_180_L/R (0.900s, [0.09..0.81]s)
        private const float Pivot90TotalDuration = 0.600f;
        private const float Pivot90TurnStartTime = 0.066667f;
        private const float Pivot90TurnSpanTime = 0.466667f;
        private const float Pivot90MovingExitTime = 0.545f;
        private const float Pivot90MaxDeltaDeg = 115f;

        private const float Pivot180TotalDuration = 0.900f;
        private const float Pivot180TurnStartTime = 0.090f;
        private const float Pivot180TurnSpanTime = 0.720f;
        private const float Pivot180MovingExitTime = 0.825f;

        // Strict open-space gate prevents turret-spinning in dense packs (c01/c02) and calm wander (c11/c12)
        private const float PivotMinTrafficCap = 2.20f;
        private const float PivotMaxLateralPush = 0.35f;
        private const float PivotEarlyAbortTime = 0.22f;
        private const float PivotEarlyAbortAngleDeg = 55f;

        // REQ-M3: SideHop_L/R (0.500s: 0..0.10s prep, 0.10..0.3667s impact-scaled leap, 0.44..0.50s handoff -> SideStep r03)
        private const float SideHopDuration = 0.500f;
        private const float SideHopActiveStartTime = 0.100f;
        private const float SideHopActiveEndTime = 0.366667f;
        private const float SideHopHandoffTime = 0.440f;
        private const float SideHopMinLeapSpeed = 2.40f;
        private const float SideHopMaxLeapSpeed = 4.40f;

        // Phase 2: T3_Stagger_BulletHit (0.633s) & T2_Pounce_Lunge (0.933s, 3.0m base profile)
        private const float BulletStaggerDuration = 0.633f;
        private const float PounceLungeDuration = 0.933f;
        private const float PounceExitEarlyTime = 0.860f;
        private const float PounceCooldownSeconds = 3.50f;
        private const float PounceManifestBaseDistance = 3.00f;
        private const float PounceManifestCruiseSpeed = 6.00f;

        // REQ-M4: SideStep_L/R r03 (Loop, 0.69 m/s, seam 0.11 m/s)
        private const float SideStepMaxFwdSpeed = 0.65f;
        private const float SideStepMaxMotorSpeed = 1.05f;

        private const float SniffEnterTurnMax = 0.28f;
        private const float SniffExitTurnMax = 0.40f;
        private const float SniffMinSpeed = 0.45f;
        private const float SniffWanderSpeedCap = 2.15f;
        private const float SniffReenterCooldownSeconds = 2.0f;

        private readonly struct ManeuverTuning
        {
            public readonly float Pivot90MinAngleDeg;
            public readonly float Pivot180MinAngleDeg;
            public readonly float PivotMaxEntrySpeed;
            public readonly float PivotMaxEntryRealSpeed;
            public readonly float PivotCooldownSeconds;
            public readonly float PivotMaxCongestion;
            public readonly float BrakeToWalkMinSpeed;
            public readonly float BrakeToWalkMinRealSpeed;
            public readonly float BrakeToWalkApproachDist;
            public readonly float BrakeToWalkDecelDuration;
            public readonly float BrakeToWalkExitSpeed;
            public readonly float SkidReversalAngleDeg;
            public readonly float SideHopLeapScale;
            public readonly float SideHopCooldownSeconds;
            public readonly float SideStepEnterLatSpeed;
            public readonly float SideStepExitLatSpeed;
            public readonly float SideStepHoldDuration;
            public readonly float SniffWalkChance;

            public ManeuverTuning(in WolfBalanceData cfg)
            {
                Pivot90MinAngleDeg = Mathf.Clamp(cfg.Pivot90MinAngleDeg > 1f ? cfg.Pivot90MinAngleDeg : 65f, 40f, 115f);
                Pivot180MinAngleDeg = Mathf.Clamp(
                    cfg.Pivot180MinAngleDeg > 1f ? cfg.Pivot180MinAngleDeg : 132f,
                    Mathf.Max(110f, Pivot90MinAngleDeg + 15f),
                    165f);
                PivotMaxEntrySpeed = Mathf.Clamp(cfg.PivotMaxEntrySpeed > 0.05f ? cfg.PivotMaxEntrySpeed : 1.15f, 0.3f, 3.0f);
                PivotMaxEntryRealSpeed = PivotMaxEntrySpeed + 0.20f;
                PivotCooldownSeconds = Mathf.Clamp(cfg.PivotCooldownSeconds > 0.05f ? cfg.PivotCooldownSeconds : 1.25f, 0.2f, 4.0f);
                PivotMaxCongestion = Mathf.Clamp(cfg.PivotMaxCongestion > 0.01f ? cfg.PivotMaxCongestion : 0.35f, 0.05f, 1.5f);
                BrakeToWalkMinSpeed = Mathf.Clamp(cfg.BrakeToWalkMinSpeed > 0.5f ? cfg.BrakeToWalkMinSpeed : 6.20f, 4.0f, 9.5f);
                BrakeToWalkMinRealSpeed = BrakeToWalkMinSpeed * 0.85f;
                BrakeToWalkApproachDist = Mathf.Clamp(cfg.BrakeToWalkApproachDistance > 0.5f ? cfg.BrakeToWalkApproachDistance : 3.85f, 1.8f, 7.0f);
                BrakeToWalkDecelDuration = Mathf.Clamp(cfg.BrakeToWalkDecelDuration > 0.05f ? cfg.BrakeToWalkDecelDuration : 0.56f, 0.25f, 0.72f);
                BrakeToWalkExitSpeed = Mathf.Clamp(cfg.BrakeToWalkExitSpeed > 0.5f ? cfg.BrakeToWalkExitSpeed : 2.35f, 1.4f, 3.6f);
                SkidReversalAngleDeg = Mathf.Clamp(cfg.SkidReversalAngleDeg > 10f ? cfg.SkidReversalAngleDeg : 135f, 95f, 175f);
                SideHopLeapScale = Mathf.Clamp(cfg.SideHopLeapScale > 0.1f ? cfg.SideHopLeapScale : 1.0f, 0.4f, 2.2f);
                SideHopCooldownSeconds = Mathf.Clamp(cfg.SideHopCooldownSeconds > 0.05f ? cfg.SideHopCooldownSeconds : 0.65f, 0.2f, 2.5f);
                SideStepEnterLatSpeed = Mathf.Clamp(cfg.SideStepEnterSpeed > 0.02f ? cfg.SideStepEnterSpeed : 0.22f, 0.10f, 0.80f);
                SideStepExitLatSpeed = SideStepEnterLatSpeed * 0.60f;
                SideStepHoldDuration = Mathf.Clamp(cfg.SideStepHoldDuration > 0.05f ? cfg.SideStepHoldDuration : 0.40f, 0.15f, 1.0f);
                SniffWalkChance = Mathf.Clamp01(cfg.SniffWalkChance);
            }
        }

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
            ManeuverTuning mt = new ManeuverTuning(in wolfCfg);

            _arrivedScratch.Clear();

            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref Velocity vel = ref _aspect.Velocity.Get(entity);
                ref ExternalPhysics extPhys = ref _aspect.ExternalPhysics.Get(entity);
                ref SteeringState steerState = ref _aspect.SteeringState.Get(entity);
                ref SteeringOutput steerOut = ref _aspect.SteeringOutput.Get(entity);
                bool hasManeuver = _aspect.LocomotionManeuverState.Has(entity);

                if (extPhys.StaggerTimer > 0f)
                {
                    extPhys.StaggerTimer = Mathf.Max(0f, extPhys.StaggerTimer - dt);
                }

                bool isDead = _aspect.DeadWolfState.Has(entity);
                bool isManeuverBlocked = isDead
                    || extPhys.StaggerTimer > 0f
                    || _aspect.DuelState.Has(entity)
                    || _aspect.HowlState.Has(entity)
                    || _aspect.SocialActionState.Has(entity)
                    || _aspect.HarvestingResourceState.Has(entity)
                    || _aspect.ReturningToBaseState.Has(entity)
                    || _aspect.DepositingResourceState.Has(entity);
                bool isMoving = !isDead && _aspect.MovingTag.Has(entity);

                if (hasManeuver)
                {
                    ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                    if (maneuver.Cooldown > 0f)
                    {
                        maneuver.Cooldown = Mathf.Max(0f, maneuver.Cooldown - dt);
                    }

                    if (maneuver.SniffCooldown > 0f)
                    {
                        maneuver.SniffCooldown = Mathf.Max(0f, maneuver.SniffCooldown - dt);
                    }

                    if (maneuver.PounceCooldown > 0f)
                    {
                        maneuver.PounceCooldown = Mathf.Max(0f, maneuver.PounceCooldown - dt);
                    }

                    if (isMoving && _aspect.MoveIntent.Has(entity))
                    {
                        ref MoveIntent activeIntent = ref _aspect.MoveIntent.Get(entity);
                        if (activeIntent.ReactionDelay > 0f && maneuver.Mode != LocomotionManeuverState.ModeNone)
                        {
                            activeIntent.ReactionDelay = Mathf.Max(0f, activeIntent.ReactionDelay - dt);
                        }
                    }

                    // Bullet-hit stagger has top priority over locomotion/maneuvers (except death)
                    if (!isDead && maneuver.Mode == LocomotionManeuverState.ModeBulletStagger)
                    {
                        if (StepBulletStagger(dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver))
                        {
                            continue;
                        }
                    }

                    // Stand-up from lying/curled sleep BEFORE starting horizontal locomotion (no belly-sliding!)
                    if (!isDead
                        && (maneuver.Mode == LocomotionManeuverState.ModeStandUpCurl
                            || maneuver.Mode == LocomotionManeuverState.ModeStandUpChest
                            || maneuver.Mode == LocomotionManeuverState.ModeStandUpStartled))
                    {
                        if (StepStandUp(entity, dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver))
                        {
                            continue;
                        }
                    }

                    if (isManeuverBlocked)
                    {
                        maneuver.Mode = LocomotionManeuverState.ModeNone;
                        maneuver.SideStepHoldTimer = 0f;
                        maneuver.PostBrakeSpeedCap = 0f;
                    }
                    else if (maneuver.Mode == LocomotionManeuverState.ModePounceLunge)
                    {
                        if (StepPounceLunge(dt, groundSpeedExpT, idleDecayExpT, ref pos, ref heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver))
                        {
                            continue;
                        }
                    }
                    else if (maneuver.Mode == LocomotionManeuverState.ModeRunStopSkid)
                    {
                        if (StepRunStopSkid(entity, dt, groundSpeedExpT, idleDecayExpT, isMoving, in mt, ref pos, ref heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver))
                        {
                            continue;
                        }
                    }
                    else if (maneuver.Mode == LocomotionManeuverState.ModeRunBrakeToWalk)
                    {
                        if (StepRunBrakeToWalk(entity, dt, groundSpeedExpT, idleDecayExpT, isMoving, in mt, ref pos, ref heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver))
                        {
                            continue;
                        }
                    }
                    else if (maneuver.Mode == LocomotionManeuverState.ModePivot90R
                             || maneuver.Mode == LocomotionManeuverState.ModePivot90L
                             || maneuver.Mode == LocomotionManeuverState.ModePivot180R
                             || maneuver.Mode == LocomotionManeuverState.ModePivot180L)
                    {
                        if (StepPivotInPlace(entity, dt, groundSpeedExpT, idleDecayExpT, isMoving, in mt, ref pos, ref heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver))
                        {
                            continue;
                        }
                    }
                    else if (maneuver.Mode == LocomotionManeuverState.ModeSideHopL
                             || maneuver.Mode == LocomotionManeuverState.ModeSideHopR)
                    {
                        if (StepSideHop(dt, groundSpeedExpT, idleDecayExpT, in mt, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver))
                        {
                            continue;
                        }
                    }
                }

                if (!isMoving || extPhys.StaggerTimer > 0f)
                {
                    if (_aspect.MoveIntent.Has(entity))
                    {
                        _aspect.MoveIntent.Get(entity).ReactionDelay = 0f;
                    }
                    StepIdleOrStaggered(dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                    if (hasManeuver)
                    {
                        ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                        maneuver.PostBrakeSpeedCap = 0f;
                        if (!isManeuverBlocked)
                        {
                            UpdateContextualLoopManeuver(entity, dt, isMoving: false, in mt, in vel, ref maneuver);
                        }
                    }
                    continue;
                }

                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);

                // Organic order-reaction wave (Phase 1.5):
                // - Standing wolf holds cleanly in Idle/Wait until its wave slot arrives
                // - Already-running wolf coasts naturally along its current heading for ~0.05..0.25s before banking
                if (intent.ReactionDelay > 0f)
                {
                    intent.ReactionDelay = Mathf.Max(0f, intent.ReactionDelay - dt);
                    if (vel.ForwardSpeed <= 0.35f)
                    {
                        StepIdleOrStaggered(dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                        if (hasManeuver && !isManeuverBlocked)
                        {
                            ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                            UpdateContextualLoopManeuver(entity, dt, isMoving: false, in mt, in vel, ref maneuver);
                        }
                    }
                    else
                    {
                        StepReactionDelayCoast(dt, groundSpeedExpT, idleDecayExpT, wallBlockExpT, ref pos, in heading, ref vel, ref extPhys, in steerOut);
                    }

                    continue;
                }

                Vector3 toGoal = intent.Destination - pos.Value;
                toGoal.y = 0f;
                float distToGoal = toGoal.magnitude;

                if (distToGoal <= intent.StoppingDistance)
                {
                    intent.ReactionDelay = 0f;
                    steerState.StuckProgressTimer = 0f;
                    _arrivedScratch.Add(entity);
                    if (hasManeuver)
                    {
                        ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                        maneuver.PostBrakeSpeedCap = 0f;
                        if (!isManeuverBlocked
                            && vel.ForwardSpeed >= mt.BrakeToWalkMinSpeed
                            && vel.RealWorldSpeed >= mt.BrakeToWalkMinRealSpeed
                            && maneuver.Cooldown <= 0f)
                        {
                            BeginRunStopSkid(in vel, ref maneuver);
                            StepRunStopSkid(entity, dt, groundSpeedExpT, idleDecayExpT, false, in mt, ref pos, ref heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver);
                            continue;
                        }
                    }

                    StepIdleOrStaggered(dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);
                    if (hasManeuver && !isManeuverBlocked)
                    {
                        ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                        UpdateContextualLoopManeuver(entity, dt, isMoving: false, in mt, in vel, ref maneuver);
                    }
                    continue;
                }

                // Phase 3 HeavyDrag backward locomotion: wolf faces the dragged carcass (-travelDir)
                // while pulling backward in uneven, animation-synced heaves along the FlowField toward the Lair!
                if (_aspect.ReturningToBaseState.Has(entity))
                {
                    ref ReturningToBaseState retState = ref _aspect.ReturningToBaseState.Get(entity);
                    if (retState.CarryStrategy == CarryStrategyKind.HeavyDrag)
                    {
                        ref WolfIdentity dragIdentity = ref _aspect.WolfIdentity.Get(entity);
                        StepHeavyDragReturn(dt, groundSpeedExpT, idleDecayExpT, in dragIdentity, in intent, in guidance, ref retState, ref pos, ref heading, ref vel, ref extPhys, ref steerState, in steerOut);
                        continue;
                    }
                }

                // Soft crowded-finish & dodge-stuck settle:
                // 1) MoveOrder inside a packed arrival ring settles cleanly instead of scraping backs endlessly.
                // 2) ObstacleDodgeTag that cannot make net progress (e.g. destination blocked by a corpse or pack wall)
                //    settles cleanly into Idle instead of moonwalking/shuffling forever!
                bool isMoveOrderCrowdedFinish = _aspect.MoveOrderTag.Has(entity)
                    && distToGoal <= intent.StoppingDistance + CrowdedFinishMarginMeters
                    && vel.SignedForwardGroundSpeed < CrowdedFinishMaxFwdSpeed;
                bool isDodgeStalled = _aspect.ObstacleDodgeTag.Has(entity)
                    && (pos.Value - steerState.LastProgressPos).sqrMagnitude < 0.35f * 0.35f;

                if (isMoveOrderCrowdedFinish || isDodgeStalled)
                {
                    steerState.StuckProgressTimer += dt;
                    float settleLimit = isDodgeStalled ? 1.10f : CrowdedFinishSettleSeconds;
                    if (steerState.StuckProgressTimer >= settleLimit)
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
                    if (_aspect.ObstacleDodgeTag.Has(entity))
                    {
                        steerState.LastProgressPos = pos.Value;
                    }
                }

                // 1. Fresh steering direction (PathDirection -> CrowdSteering -> Locomotion)
                Vector3 desiredDir = steerOut.ContextSteerDir.sqrMagnitude > MinDirSqrMagnitude
                    ? steerOut.ContextSteerDir
                    : (guidance.DesiredPathDir.sqrMagnitude > MinDirSqrMagnitude ? guidance.DesiredPathDir : heading.Forward);

                float signedAngle = Vector3.SignedAngle(heading.Forward, desiredDir, Vector3.up);
                float absAngle = Mathf.Abs(signedAngle);

                // Unsmoothed true target path direction: eliminates the 0.6s SmoothedPathDir lag seen in c01/c02
                // so standstill Pivot_90/180 and gallop Skid/BrakeToWalk fire cleanly on frame 0 of an order!
                Vector3 rawTargetDir = guidance.RawTargetPathDir.sqrMagnitude > MinDirSqrMagnitude
                    ? guidance.RawTargetPathDir
                    : desiredDir;
                float rawSignedAngle = Vector3.SignedAngle(heading.Forward, rawTargetDir, Vector3.up);
                float rawAbsAngle = Mathf.Abs(rawSignedAngle);

                // Phase-locked maneuver entry triggers:
                // - Gallop full stop / 180 reversal -> Run_Stop_Skid (exits to A Wait / chains to Pivot_180)
                // - Gallop side turn / sharp upcoming bend -> Run_BrakeToWalk (exits directly to Move_Walk frame 5)
                // - Standstill sharp turn [65..132) -> Pivot_90_L/R; [132..180] -> Pivot_180_L/R
                if (hasManeuver && !isManeuverBlocked)
                {
                    ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                    if (maneuver.Cooldown <= 0f)
                    {
                        bool canEmergencySkid = vel.ForwardSpeed >= SkidMinTriggerSpeed
                                                && vel.RealWorldSpeed >= SkidMinTriggerRealSpeed;
                        bool canBrakeToWalk = vel.ForwardSpeed >= mt.BrakeToWalkMinSpeed
                                              && vel.RealWorldSpeed >= mt.BrakeToWalkMinRealSpeed;

                        if (canEmergencySkid)
                        {
                            bool skidOnHardReversal = rawAbsAngle >= mt.SkidReversalAngleDeg;
                            bool skidOnEmergencyCloseStop = canBrakeToWalk
                                                            && distToGoal <= intent.StoppingDistance + SkidCloseStopMargin
                                                            && rawAbsAngle < 65f;
                            bool skidOnSuddenWall = guidance.FrontalWallDist < SkidFrontalWallTriggerDist;

                            if (skidOnHardReversal || skidOnEmergencyCloseStop || skidOnSuddenWall)
                            {
                                steerState.SmoothedPathDir = rawTargetDir;
                                BeginRunStopSkid(in vel, ref maneuver);
                                StepRunStopSkid(entity, dt, groundSpeedExpT, idleDecayExpT, true, in mt, ref pos, ref heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver);
                                continue;
                            }
                        }

                        if (canBrakeToWalk)
                        {
                            bool brakeToWalkOnArrivalApproach = distToGoal > intent.StoppingDistance + SkidCloseStopMargin
                                                                && distToGoal <= intent.StoppingDistance + mt.BrakeToWalkApproachDist
                                                                && rawAbsAngle < BrakeToWalkMinAngleDeg;
                            bool brakeToWalkOnSideTurn = rawAbsAngle >= BrakeToWalkMinAngleDeg
                                                         && rawAbsAngle < mt.SkidReversalAngleDeg
                                                         && distToGoal > intent.StoppingDistance + SkidCloseStopMargin;
                            bool brakeToWalkOnUpcomingBend = guidance.UpcomingBendDeg >= BrakeToWalkUpcomingBendDeg
                                                             && guidance.UpcomingBendDist < BrakeToWalkUpcomingBendDist;
                            if (brakeToWalkOnArrivalApproach || brakeToWalkOnSideTurn || brakeToWalkOnUpcomingBend)
                            {
                                float walkExitSpeed = Mathf.Clamp(mt.BrakeToWalkExitSpeed, 1.4f, Mathf.Min(3.6f, patrolWalkSpeed * 0.90f));
                                BeginRunBrakeToWalk(
                                    in vel,
                                    walkExitSpeed,
                                    lockArrivalCap: brakeToWalkOnArrivalApproach,
                                    intent.Destination,
                                    ref maneuver);
                                StepRunBrakeToWalk(entity, dt, groundSpeedExpT, idleDecayExpT, true, in mt, ref pos, ref heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver);
                                continue;
                            }
                        }

                        // Reserve crisp in-place pivots for open-space orders & reactive stimuli
                        // (never turret-spin jammed interior pack wolves or calmly wandering wolves!)
                        bool isCalmWanderOrRest = (_aspect.WanderState.Has(entity) || _aspect.RestState.Has(entity))
                                                  && !_aspect.MoveOrderTag.Has(entity)
                                                  && !_aspect.AttackTargetRef.Has(entity)
                                                  && !_aspect.EatTargetRef.Has(entity)
                                                  && !_aspect.EatCorpseRef.Has(entity)
                                                  && !_aspect.ObstacleDodgeTag.Has(entity)
                                                  && !_aspect.PatrolRouteState.Has(entity);
                        bool hasRoomForPivot = !isCalmWanderOrRest
                                               && steerState.ForwardCongestion < mt.PivotMaxCongestion
                                               && steerOut.TrafficSpeedCap >= PivotMinTrafficCap
                                               && vel.LateralGroundSpeed < PivotMaxLateralPush
                                               && vel.ReverseStepIntensity < 0.12f;

                        bool canPivotFromStandstill = hasRoomForPivot
                                                      && vel.ForwardSpeed <= mt.PivotMaxEntrySpeed
                                                      && vel.RealWorldSpeed <= mt.PivotMaxEntryRealSpeed
                                                      && rawAbsAngle >= mt.Pivot90MinAngleDeg
                                                      && distToGoal > intent.StoppingDistance + 0.35f;
                        if (canPivotFromStandstill)
                        {
                            float pivotSign = Mathf.Abs(steerState.LockedPivotSign) > 0.5f && rawAbsAngle >= mt.Pivot180MinAngleDeg
                                ? steerState.LockedPivotSign
                                : (rawSignedAngle >= 0f ? 1f : -1f);
                            steerState.SmoothedPathDir = rawTargetDir;
                            if (rawAbsAngle >= mt.Pivot180MinAngleDeg)
                            {
                                BeginPivot180(in heading, pivotSign, rawAbsAngle, vel.ForwardSpeed, mt.Pivot180MinAngleDeg, ref maneuver);
                            }
                            else
                            {
                                BeginPivot90(in heading, pivotSign, rawAbsAngle, vel.ForwardSpeed, mt.Pivot90MinAngleDeg, ref maneuver);
                            }

                            StepPivotInPlace(entity, dt, groundSpeedExpT, idleDecayExpT, true, in mt, ref pos, ref heading, ref vel, ref extPhys, ref steerState, in steerOut, ref maneuver);
                            continue;
                        }
                    }
                }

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
                if (hasManeuver)
                {
                    ref LocomotionManeuverState mCap = ref _aspect.LocomotionManeuverState.Get(entity);
                    if (mCap.Mode == LocomotionManeuverState.ModeSniffWalk)
                    {
                        targetSpeed = Mathf.Min(targetSpeed, SniffWanderSpeedCap);
                    }

                    // Prevent post-BrakeToWalk speed surge back up from ~2.35 -> 3.8 m/s right before stopping!
                    if (mCap.PostBrakeSpeedCap > 0.01f)
                    {
                        Vector3 goalDelta = intent.Destination - mCap.PostBrakeGoalSnapshot;
                        goalDelta.y = 0f;
                        if (goalDelta.sqrMagnitude > 0.36f)
                        {
                            mCap.PostBrakeSpeedCap = 0f;
                        }
                        else
                        {
                            targetSpeed = Mathf.Min(targetSpeed, mCap.PostBrakeSpeedCap);
                        }
                    }
                }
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
                    if (hasManeuver)
                    {
                        ref LocomotionManeuverState m = ref _aspect.LocomotionManeuverState.Get(entity);
                        // Gentle acceleration ramp right after exiting a Run_Stop_Skid so walk launch is never harsh
                        if (m.Cooldown > SkidCooldownSeconds - PostSkidSoftAccelDuration && m.ExitSpeed <= 0.01f && vel.ForwardSpeed < patrolWalkSpeed)
                        {
                            maxAccel = Mathf.Min(maxAccel, PostSkidSoftMaxAccel);
                        }
                    }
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
                float signedLat = Vector3.Dot(actualVel, rightFwd);
                float latSpd = Mathf.Abs(signedLat);
                vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, actualVel.magnitude, groundSpeedExpT);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, signedFwd, groundSpeedExpT);
                vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, latSpd, groundSpeedExpT);
                vel.SignedLateralGroundSpeed = Mathf.Lerp(vel.SignedLateralGroundSpeed, signedLat, groundSpeedExpT);

                if (hitWall && signedFwd < vel.ForwardSpeed * WallBlockSpeedRatio)
                {
                    vel.ForwardSpeed = Mathf.Lerp(vel.ForwardSpeed, Mathf.Max(0f, signedFwd), wallBlockExpT);
                    vel.LinearAcceleration = 0f;
                }

                UpdateReverseStepMetrics(dt, ref vel);

                if (hasManeuver && !isManeuverBlocked)
                {
                    ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                    UpdateContextualLoopManeuver(entity, dt, isMoving: true, in mt, in vel, ref maneuver);
                }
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
            if (move.sqrMagnitude > MinMoveStepSqrMagnitude)
            {
                Vector3 prevPos = pos.Value;
                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + move, out _);
                Vector3 actualVel = (pos.Value - prevPos) / dt;
                actualVel.y = 0f;
                vel.Value = actualVel;

                Vector3 rightFwd = new Vector3(heading.Forward.z, 0f, -heading.Forward.x);
                float signedLat = Vector3.Dot(actualVel, rightFwd);
                vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, actualVel.magnitude, groundSpeedExpT);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, Vector3.Dot(actualVel, heading.Forward), groundSpeedExpT);
                vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, Mathf.Abs(signedLat), groundSpeedExpT);
                vel.SignedLateralGroundSpeed = Mathf.Lerp(vel.SignedLateralGroundSpeed, signedLat, groundSpeedExpT);
            }
            else
            {
                vel.Value = Vector3.zero;
                vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, 0f, groundSpeedExpT);
                vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, 0f, groundSpeedExpT);
                vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, 0f, groundSpeedExpT);
                vel.SignedLateralGroundSpeed = Mathf.Lerp(vel.SignedLateralGroundSpeed, 0f, groundSpeedExpT);
            }

            DecayExternalVelocity(dt, ref extPhys);
            UpdateReverseStepMetrics(dt, ref vel);
        }

        private void StepReactionDelayCoast(
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            float wallBlockExpT,
            ref Position pos,
            in Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            in SteeringOutput steerOut)
        {
            vel.LinearAcceleration = 0f;
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, idleDecayExpT);
            vel.TurnSharpness = Mathf.Lerp(vel.TurnSharpness, 0f, idleDecayExpT);

            Vector3 prevPos = pos.Value;
            Vector3 desiredMove = (heading.Forward * vel.ForwardSpeed + extPhys.ExternalVelocity) * dt + steerOut.HardDepenetration;
            desiredMove.y = 0f;
            pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + desiredMove, out bool hitWall);

            DecayExternalVelocity(dt, ref extPhys);
            UpdateGroundVelocityMetrics(dt, groundSpeedExpT, prevPos, pos.Value, in heading, ref vel);

            if (hitWall && vel.SignedForwardGroundSpeed < vel.ForwardSpeed * WallBlockSpeedRatio)
            {
                vel.ForwardSpeed = Mathf.Lerp(vel.ForwardSpeed, Mathf.Max(0f, vel.SignedForwardGroundSpeed), wallBlockExpT);
            }

            UpdateReverseStepMetrics(dt, ref vel);
        }

        private static void BeginRunStopSkid(in Velocity vel, ref LocomotionManeuverState maneuver)
        {
            maneuver.Mode = LocomotionManeuverState.ModeRunStopSkid;
            maneuver.Elapsed = 0f;
            maneuver.Duration = SkidTotalDuration;
            maneuver.EntrySpeed = Mathf.Clamp(vel.ForwardSpeed, 4.2f, SkidMaxEntrySlideSpeed);
            maneuver.ExitSpeed = 0f;
            maneuver.PostBrakeSpeedCap = 0f;
            maneuver.SideStepHoldTimer = 0f;
            maneuver.Revision++;
        }

        private static void BeginRunBrakeToWalk(
            in Velocity vel,
            float walkExitSpeed,
            bool lockArrivalCap,
            Vector3 destination,
            ref LocomotionManeuverState maneuver)
        {
            maneuver.Mode = LocomotionManeuverState.ModeRunBrakeToWalk;
            maneuver.Elapsed = 0f;
            maneuver.Duration = BrakeToWalkDuration;
            maneuver.EntrySpeed = Mathf.Max(vel.ForwardSpeed, walkExitSpeed + 1.2f);
            maneuver.ExitSpeed = walkExitSpeed;
            maneuver.PostBrakeSpeedCap = lockArrivalCap ? walkExitSpeed : 0f;
            maneuver.PostBrakeGoalSnapshot = destination;
            maneuver.SideStepHoldTimer = 0f;
            maneuver.Revision++;
        }

        private static void BeginPivot90(
            in Heading heading,
            float turnSign,
            float absAngle,
            float entrySpeed,
            float pivot90MinAngleDeg,
            ref LocomotionManeuverState maneuver)
        {
            maneuver.Mode = turnSign >= 0f
                ? LocomotionManeuverState.ModePivot90R
                : LocomotionManeuverState.ModePivot90L;
            maneuver.Elapsed = 0f;
            maneuver.Duration = Pivot90TotalDuration;
            maneuver.StartYawDeg = heading.YawDeg;
            maneuver.TargetDeltaYawDeg = (turnSign >= 0f ? 1f : -1f) * Mathf.Clamp(absAngle, pivot90MinAngleDeg, Pivot90MaxDeltaDeg);
            maneuver.EntrySpeed = entrySpeed;
            maneuver.SideStepHoldTimer = 0f;
            maneuver.Revision++;
        }

        private static void BeginPivot180(
            in Heading heading,
            float turnSign,
            float absAngle,
            float entrySpeed,
            float pivot180MinAngleDeg,
            ref LocomotionManeuverState maneuver)
        {
            maneuver.Mode = turnSign >= 0f
                ? LocomotionManeuverState.ModePivot180R
                : LocomotionManeuverState.ModePivot180L;
            maneuver.Elapsed = 0f;
            maneuver.Duration = Pivot180TotalDuration;
            maneuver.StartYawDeg = heading.YawDeg;
            maneuver.TargetDeltaYawDeg = (turnSign >= 0f ? 1f : -1f) * Mathf.Clamp(absAngle, pivot180MinAngleDeg, 180f);
            maneuver.EntrySpeed = entrySpeed;
            maneuver.SideStepHoldTimer = 0f;
            maneuver.Revision++;
        }

        private bool StepRunStopSkid(
            ProtoEntity entity,
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            bool isMoving,
            in ManeuverTuning mt,
            ref Position pos,
            ref Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut,
            ref LocomotionManeuverState maneuver)
        {
            maneuver.Elapsed += dt;
            steerState.IsPivotingInPlace = false;
            steerState.LockedPivotSign = 0f;
            steerState.TurnEntrySpeed = 0f;

            // Exact manifest profile: linear deceleration to 0 over 0.00..0.367s, then stationary paw recovery to A Wait
            float slideSpeed = maneuver.Elapsed < SkidSlideDuration
                ? maneuver.EntrySpeed * (1f - maneuver.Elapsed / SkidSlideDuration)
                : 0f;

            vel.ForwardSpeed = slideSpeed;
            vel.LinearAcceleration = maneuver.Elapsed < SkidSlideDuration ? -(maneuver.EntrySpeed / SkidSlideDuration) : 0f;
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, idleDecayExpT);
            vel.TurnSharpness = 0f;

            Vector3 prevPos = pos.Value;
            Vector3 desiredMove = (heading.Forward * slideSpeed + extPhys.ExternalVelocity) * dt + steerOut.HardDepenetration;
            desiredMove.y = 0f;
            pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + desiredMove, out bool hitWall);
            if (hitWall)
            {
                vel.ForwardSpeed = 0f;
            }

            DecayExternalVelocity(dt, ref extPhys);
            UpdateGroundVelocityMetrics(dt, groundSpeedExpT, prevPos, pos.Value, in heading, ref vel);
            UpdateReverseStepMetrics(dt, ref vel);

            // Once paws have recovered near A Wait (~0.50s), settle arrival or chain cleanly into Pivot_180 / Pivot_90
            if (isMoving && maneuver.Elapsed >= SkidEarlyChainTime)
            {
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
                Vector3 toGoal = intent.Destination - pos.Value;
                toGoal.y = 0f;
                float distToGoal = toGoal.magnitude;

                if (distToGoal <= intent.StoppingDistance + 0.85f)
                {
                    _arrivedScratch.Add(entity);
                }
                else
                {
                    Vector3 rawTargetDir = guidance.RawTargetPathDir.sqrMagnitude > MinDirSqrMagnitude
                        ? guidance.RawTargetPathDir
                        : (guidance.DesiredPathDir.sqrMagnitude > MinDirSqrMagnitude ? guidance.DesiredPathDir : heading.Forward);
                    float rawSignedAngle = Vector3.SignedAngle(heading.Forward, rawTargetDir, Vector3.up);
                    float rawAbsAngle = Mathf.Abs(rawSignedAngle);
                    steerState.SmoothedPathDir = rawTargetDir;

                    if (rawAbsAngle >= mt.Pivot180MinAngleDeg)
                    {
                        maneuver.Cooldown = 0f;
                        BeginPivot180(in heading, rawSignedAngle >= 0f ? 1f : -1f, rawAbsAngle, 0f, mt.Pivot180MinAngleDeg, ref maneuver);
                        return true;
                    }

                    if (rawAbsAngle >= mt.Pivot90MinAngleDeg)
                    {
                        maneuver.Cooldown = 0f;
                        BeginPivot90(in heading, rawSignedAngle >= 0f ? 1f : -1f, rawAbsAngle, 0f, mt.Pivot90MinAngleDeg, ref maneuver);
                        return true;
                    }

                    // Non-turning new move order -> smooth early exit once skid halt stabilizes (>= 0.52s)
                    if (maneuver.Elapsed >= SkidEarlyWalkExitTime)
                    {
                        maneuver.Mode = LocomotionManeuverState.ModeNone;
                        maneuver.ExitSpeed = 0f;
                        maneuver.Cooldown = SkidCooldownSeconds;
                        return true;
                    }
                }
            }

            if (maneuver.Elapsed >= maneuver.Duration)
            {
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.Cooldown = SkidCooldownSeconds;
            }

            return true;
        }

        private bool StepRunBrakeToWalk(
            ProtoEntity entity,
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            bool isMoving,
            in ManeuverTuning mt,
            ref Position pos,
            ref Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut,
            ref LocomotionManeuverState maneuver)
        {
            if (!isMoving)
            {
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.Cooldown = BrakeToWalkCooldownSeconds;
                maneuver.PostBrakeSpeedCap = 0f;
                return false;
            }

            maneuver.Elapsed += dt;
            steerState.IsPivotingInPlace = false;
            steerState.LockedPivotSign = 0f;
            steerState.TurnEntrySpeed = maneuver.ExitSpeed;

            ref MoveIntent brakeIntent = ref _aspect.MoveIntent.Get(entity);
            Vector3 toBrakeGoal = brakeIntent.Destination - pos.Value;
            toBrakeGoal.y = 0f;
            float distBeforeMove = toBrakeGoal.magnitude;

            // Smooth C1 deceleration over configurable BrakeToWalkDecelDuration -> steady walk (Move_Walk frame 5),
            // clamped smoothly by arrival ramp near goal so speed decays monotonically without any kink!
            float decelDur = mt.BrakeToWalkDecelDuration;
            float currentSpeed;
            if (maneuver.Elapsed < decelDur)
            {
                float t = Mathf.Clamp01(maneuver.Elapsed / decelDur);
                float smoothT = t * t * (3f - 2f * t);
                currentSpeed = Mathf.Lerp(maneuver.EntrySpeed, maneuver.ExitSpeed, smoothT);
            }
            else
            {
                currentSpeed = maneuver.ExitSpeed;
            }

            if (maneuver.PostBrakeSpeedCap > 0.01f && distBeforeMove < brakeIntent.StoppingDistance + 1.85f)
            {
                float remDist = Mathf.Max(0f, distBeforeMove - brakeIntent.StoppingDistance * 0.85f);
                float safeArrive = Mathf.Sqrt(2f * MaxArrivalDeceleration * remDist) + ArrivalCrawlFloor;
                currentSpeed = Mathf.Min(currentSpeed, safeArrive);
            }

            float prevFwdSpeed = vel.ForwardSpeed;
            vel.ForwardSpeed = currentSpeed;
            vel.LinearAcceleration = (currentSpeed - prevFwdSpeed) / dt;
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, idleDecayExpT);
            vel.TurnSharpness = 0f;

            Vector3 prevPos = pos.Value;
            Vector3 desiredMove = (heading.Forward * currentSpeed + extPhys.ExternalVelocity) * dt + steerOut.HardDepenetration;
            desiredMove.y = 0f;
            pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + desiredMove, out bool hitWall);

            DecayExternalVelocity(dt, ref extPhys);
            UpdateGroundVelocityMetrics(dt, groundSpeedExpT, prevPos, pos.Value, in heading, ref vel);
            UpdateReverseStepMetrics(dt, ref vel);

            toBrakeGoal = brakeIntent.Destination - pos.Value;
            toBrakeGoal.y = 0f;
            bool reachedGoalDuringBrake = toBrakeGoal.sqrMagnitude <= brakeIntent.StoppingDistance * brakeIntent.StoppingDistance;
            if (reachedGoalDuringBrake)
            {
                _arrivedScratch.Add(entity);
                maneuver.PostBrakeSpeedCap = 0f;
            }

            if (hitWall || reachedGoalDuringBrake || maneuver.Elapsed >= maneuver.Duration)
            {
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
                if (guidance.RawTargetPathDir.sqrMagnitude > MinDirSqrMagnitude)
                {
                    steerState.SmoothedPathDir = guidance.RawTargetPathDir;
                }

                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.Cooldown = BrakeToWalkCooldownSeconds;
            }

            return true;
        }

        private bool StepPivotInPlace(
            ProtoEntity entity,
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            bool isMoving,
            in ManeuverTuning mt,
            ref Position pos,
            ref Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut,
            ref LocomotionManeuverState maneuver)
        {
            if (!isMoving)
            {
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.Cooldown = mt.PivotCooldownSeconds;
                steerState.IsPivotingInPlace = false;
                return false;
            }

            bool isPivot90 = maneuver.Mode == LocomotionManeuverState.ModePivot90R
                             || maneuver.Mode == LocomotionManeuverState.ModePivot90L;
            float turnStart = isPivot90 ? Pivot90TurnStartTime : Pivot180TurnStartTime;
            float turnSpan = isPivot90 ? Pivot90TurnSpanTime : Pivot180TurnSpanTime;
            float exitTime = isPivot90 ? Pivot90MovingExitTime : Pivot180MovingExitTime;

            ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
            ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
            Vector3 rawTargetDir = guidance.RawTargetPathDir.sqrMagnitude > MinDirSqrMagnitude
                ? guidance.RawTargetPathDir
                : (guidance.DesiredPathDir.sqrMagnitude > MinDirSqrMagnitude ? guidance.DesiredPathDir : heading.Forward);
            float currentAbsAngle = Mathf.Abs(Vector3.SignedAngle(heading.Forward, rawTargetDir, Vector3.up));

            // Safe early abort ONLY if player genuinely redirected the destination mid-pivot
            float targetFinalYaw = (maneuver.StartYawDeg + maneuver.TargetDeltaYawDeg) % 360f;
            float targetFinalRad = targetFinalYaw * Mathf.Deg2Rad;
            Vector3 originalPivotTargetDir = new Vector3(Mathf.Sin(targetFinalRad), 0f, Mathf.Cos(targetFinalRad));
            float targetShiftDeg = Mathf.Abs(Vector3.SignedAngle(originalPivotTargetDir, rawTargetDir, Vector3.up));
            if (maneuver.Elapsed >= PivotEarlyAbortTime && targetShiftDeg > 75f && currentAbsAngle < PivotEarlyAbortAngleDeg)
            {
                steerState.SmoothedPathDir = rawTargetDir;
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.Cooldown = mt.PivotCooldownSeconds;
                steerState.IsPivotingInPlace = false;
                return false;
            }

            maneuver.Elapsed += dt;
            steerState.IsPivotingInPlace = true;
            steerState.LockedPivotSign = maneuver.TargetDeltaYawDeg >= 0f ? 1f : -1f;
            steerState.TurnEntrySpeed = 0f;

            // Exact manifest SmoothStep yaw curve:
            // - Pivot_90:  t in [0.0667, 0.5333]s, +/-90 * u^2*(3 - 2u)
            // - Pivot_180: t in [0.0900, 0.8100]s, +/-180 * u^2*(3 - 2u)
            float u = Mathf.Clamp01((maneuver.Elapsed - turnStart) / turnSpan);
            float smoothU = u * u * (3f - 2f * u);
            float targetYaw = (maneuver.StartYawDeg + maneuver.TargetDeltaYawDeg * smoothU) % 360f;
            float deltaYaw = Mathf.DeltaAngle(heading.YawDeg, targetYaw);

            heading.YawDeg = targetYaw;
            float rad = heading.YawDeg * Mathf.Deg2Rad;
            heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));

            vel.AngularVelocity = deltaYaw / dt;
            vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, 12.0f * dt);
            vel.LinearAcceleration = 0f;
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, idleDecayExpT);
            vel.TurnSharpness = 0f;
            intent.LastSteerAngleDeg = currentAbsAngle * (maneuver.TargetDeltaYawDeg >= 0f ? 1f : -1f);

            Vector3 prevPos = pos.Value;
            Vector3 move = extPhys.ExternalVelocity * dt + steerOut.HardDepenetration;
            move.y = 0f;
            if (move.sqrMagnitude > MinMoveStepSqrMagnitude)
            {
                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + move, out _);
            }

            DecayExternalVelocity(dt, ref extPhys);
            UpdateGroundVelocityMetrics(dt, groundSpeedExpT, prevPos, pos.Value, in heading, ref vel);
            UpdateReverseStepMetrics(dt, ref vel);

            if (maneuver.Elapsed >= exitTime)
            {
                steerState.SmoothedPathDir = rawTargetDir;
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.Cooldown = mt.PivotCooldownSeconds;
                steerState.IsPivotingInPlace = false;
                steerState.LockedPivotSign = 0f;
                vel.AngularVelocity = 0f;
            }

            return true;
        }

        private bool StepSideHop(
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            in ManeuverTuning mt,
            ref Position pos,
            in Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut,
            ref LocomotionManeuverState maneuver)
        {
            maneuver.Elapsed += dt;
            steerState.IsPivotingInPlace = false;
            steerState.LockedPivotSign = 0f;

            vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, 12.0f * dt);
            vel.LinearAcceleration = 0f;
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, idleDecayExpT);
            vel.TurnSharpness = 0f;

            // Active hop leap window (frames 4..12 -> 0.10..0.3667s):
            // Scale sideways leap distance with real collision impact speed (~0.65..1.20m) * F1 SideHopLeapScale
            Vector3 hopMove = Vector3.zero;
            if (maneuver.Elapsed >= SideHopActiveStartTime
                && maneuver.Elapsed <= SideHopActiveEndTime
                && maneuver.HopDir.sqrMagnitude > 0.25f)
            {
                float impactT = Mathf.InverseLerp(1.5f, 4.2f, maneuver.EntrySpeed);
                float targetHopSpeed = Mathf.Lerp(SideHopMinLeapSpeed, SideHopMaxLeapSpeed, impactT) * mt.SideHopLeapScale;
                float currentLatAlongHop = Mathf.Abs(vel.SignedLateralGroundSpeed);
                float effectiveLeapSpeed = Mathf.Clamp(
                    Mathf.Max(targetHopSpeed * 0.60f, targetHopSpeed - currentLatAlongHop * 0.50f),
                    0f,
                    targetHopSpeed);
                hopMove = maneuver.HopDir * (effectiveLeapSpeed * dt);
            }

            Vector3 prevPos = pos.Value;
            Vector3 move = hopMove + extPhys.ExternalVelocity * dt + steerOut.HardDepenetration;
            move.y = 0f;
            if (move.sqrMagnitude > MinMoveStepSqrMagnitude)
            {
                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + move, out _);
            }

            DecayExternalVelocity(dt, ref extPhys);
            UpdateGroundVelocityMetrics(dt, groundSpeedExpT, prevPos, pos.Value, in heading, ref vel);
            UpdateReverseStepMetrics(dt, ref vel);

            // Smooth landing handoff: if lateral displacement/pressure persists near the end of the hop,
            // blend directly into calm SideStep r03 instead of chaining awkward repeated hops in place!
            if (maneuver.Elapsed >= SideHopHandoffTime && Mathf.Abs(vel.SignedLateralGroundSpeed) >= mt.SideStepEnterLatSpeed)
            {
                maneuver.Mode = maneuver.Mode == LocomotionManeuverState.ModeSideHopR
                    ? LocomotionManeuverState.ModeSideStepR
                    : LocomotionManeuverState.ModeSideStepL;
                maneuver.Cooldown = mt.SideHopCooldownSeconds;
                maneuver.SideStepHoldTimer = 0f;
                maneuver.Revision++;
                return true;
            }

            if (maneuver.Elapsed >= SideHopDuration)
            {
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.Cooldown = mt.SideHopCooldownSeconds;
            }

            return true;
        }

        private bool StepBulletStagger(
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            ref Position pos,
            in Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut,
            ref LocomotionManeuverState maneuver)
        {
            maneuver.Elapsed += dt;
            float duration = maneuver.Duration > 0.1f ? maneuver.Duration : BulletStaggerDuration;

            // Let bullet ExternalVelocity carry physical knockback smoothly across NavMesh during recoil
            StepIdleOrStaggered(dt, groundSpeedExpT, idleDecayExpT, ref pos, in heading, ref vel, ref extPhys, ref steerState, in steerOut);

            if (maneuver.Elapsed >= duration)
            {
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                return false;
            }

            return true;
        }

        private bool StepPounceLunge(
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            ref Position pos,
            ref Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut,
            ref LocomotionManeuverState maneuver)
        {
            maneuver.Elapsed += dt;
            float t = maneuver.Elapsed;

            Vector3 pounceDir = maneuver.HopDir.sqrMagnitude > 0.01f ? maneuver.HopDir.normalized : heading.Forward;
            float targetYaw = Mathf.Atan2(pounceDir.x, pounceDir.z) * Mathf.Rad2Deg;
            float yawRate = t < 0.30f ? 420f : 140f;
            heading.YawDeg = Mathf.MoveTowardsAngle(heading.YawDeg, targetYaw, yawRate * dt);
            float rad = heading.YawDeg * Mathf.Deg2Rad;
            heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));

            // Exact ANIMATION_MANIFEST speed profile for T2_Pounce_Lunge (base distance 3.0 m, scaled by EntrySpeed)
            float distScale = Mathf.Clamp(
                (maneuver.EntrySpeed > 0.2f ? maneuver.EntrySpeed : PounceManifestBaseDistance) / PounceManifestBaseDistance,
                0.35f,
                1.05f);
            float baseSpeed;
            if (t < 0.167f)
            {
                baseSpeed = 0f;
            }
            else if (t < 0.300f)
            {
                baseSpeed = Mathf.Lerp(0f, PounceManifestCruiseSpeed, (t - 0.167f) / 0.133f);
            }
            else if (t < 0.633f)
            {
                baseSpeed = PounceManifestCruiseSpeed;
            }
            else if (t < 0.833f)
            {
                baseSpeed = Mathf.Lerp(PounceManifestCruiseSpeed, 0f, (t - 0.633f) / 0.200f);
            }
            else
            {
                baseSpeed = 0f;
            }

            float pounceSpeed = baseSpeed * distScale;
            vel.ForwardSpeed = pounceSpeed;
            vel.LinearAcceleration = 0f;
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, idleDecayExpT);
            vel.TurnSharpness = 0f;
            steerState.IsPivotingInPlace = false;
            steerState.LockedPivotSign = 0f;

            Vector3 prevPos = pos.Value;
            Vector3 move = pounceDir * (pounceSpeed * dt) + extPhys.ExternalVelocity * dt + steerOut.HardDepenetration;
            move.y = 0f;
            if (move.sqrMagnitude > MinMoveStepSqrMagnitude)
            {
                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + move, out bool hitWall);
                if (hitWall && t >= 0.30f)
                {
                    maneuver.EntrySpeed = 0.25f;
                }
            }

            DecayExternalVelocity(dt, ref extPhys);
            UpdateGroundVelocityMetrics(dt, groundSpeedExpT, prevPos, pos.Value, in heading, ref vel);
            vel.ReverseStepIntensity = 0f;
            vel.BackwardPushSpeed = 0f;

            if (t >= PounceExitEarlyTime || t >= PounceLungeDuration)
            {
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.PounceCooldown = PounceCooldownSeconds;
                maneuver.Cooldown = 0.25f;
                return false;
            }

            return true;
        }

        private void UpdateContextualLoopManeuver(
            ProtoEntity entity,
            float dt,
            bool isMoving,
            in ManeuverTuning mt,
            in Velocity vel,
            ref LocomotionManeuverState maneuver)
        {
            if (maneuver.Mode == LocomotionManeuverState.ModeRunStopSkid
                || maneuver.Mode == LocomotionManeuverState.ModeRunBrakeToWalk
                || maneuver.Mode == LocomotionManeuverState.ModePivot90R
                || maneuver.Mode == LocomotionManeuverState.ModePivot90L
                || maneuver.Mode == LocomotionManeuverState.ModePivot180R
                || maneuver.Mode == LocomotionManeuverState.ModePivot180L
                || maneuver.Mode == LocomotionManeuverState.ModeSideHopL
                || maneuver.Mode == LocomotionManeuverState.ModeSideHopR
                || maneuver.Mode == LocomotionManeuverState.ModeBulletStagger
                || maneuver.Mode == LocomotionManeuverState.ModePounceLunge)
            {
                return;
            }

            bool isStationaryLocked = false;
            if (_aspect.AmbientAnimState.Has(entity))
            {
                ref AmbientAnimState amb = ref _aspect.AmbientAnimState.Get(entity);
                isStationaryLocked = amb.IsLyingPose || amb.ClampHorizontalMotion;
            }

            // 1. Directional crowd/obstacle SideStep_L / SideStep_R with configurable anti-flicker hold
            float absLat = Mathf.Abs(vel.SignedLateralGroundSpeed);
            float absFwd = Mathf.Abs(vel.SignedForwardGroundSpeed);
            bool inSideStep = maneuver.Mode == LocomotionManeuverState.ModeSideStepL
                              || maneuver.Mode == LocomotionManeuverState.ModeSideStepR;

            if (!isStationaryLocked
                && vel.ReverseStepIntensity < 0.20f
                && vel.ForwardSpeed < (inSideStep ? 1.10f : SideStepMaxMotorSpeed)
                && absFwd < (inSideStep ? 0.55f : SideStepMaxFwdSpeed))
            {
                if (inSideStep)
                {
                    maneuver.SideStepHoldTimer += dt;
                    if (absLat < mt.SideStepExitLatSpeed && maneuver.SideStepHoldTimer >= mt.SideStepHoldDuration)
                    {
                        maneuver.Mode = LocomotionManeuverState.ModeNone;
                        maneuver.SideStepHoldTimer = 0f;
                    }
                    else if (maneuver.SideStepHoldTimer >= mt.SideStepHoldDuration && absLat >= mt.SideStepEnterLatSpeed * 1.35f)
                    {
                        byte desiredSide = vel.SignedLateralGroundSpeed >= 0f
                            ? LocomotionManeuverState.ModeSideStepR
                            : LocomotionManeuverState.ModeSideStepL;
                        if (desiredSide != maneuver.Mode)
                        {
                            maneuver.Mode = desiredSide;
                            maneuver.SideStepHoldTimer = 0f;
                            maneuver.Revision++;
                        }
                    }

                    if (maneuver.Mode == LocomotionManeuverState.ModeSideStepL
                        || maneuver.Mode == LocomotionManeuverState.ModeSideStepR)
                    {
                        return;
                    }
                }
                else if (absLat >= mt.SideStepEnterLatSpeed)
                {
                    maneuver.Mode = vel.SignedLateralGroundSpeed >= 0f
                        ? LocomotionManeuverState.ModeSideStepR
                        : LocomotionManeuverState.ModeSideStepL;
                    maneuver.SideStepHoldTimer = 0f;
                    maneuver.Revision++;
                    return;
                }
            }
            else if (inSideStep)
            {
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.SideStepHoldTimer = 0f;
            }

            // 2. Calm straight wandering Sniff_Walk (configurable SniffWalkChance in F1;
            // automatically interrupted whenever attention detects a nearby threat so the wolf lifts its head!)
            bool hasAttentionThreat = _aspect.WolfLookState.Has(entity)
                && _aspect.WolfLookState.Get(entity).StimulusKind >= WolfAttentionStimulus.ThreatHazard;
            bool isAutonomousWander = isMoving
                && !hasAttentionThreat
                && mt.SniffWalkChance > 0.005f
                && _aspect.WanderState.Has(entity)
                && !_aspect.MoveOrderTag.Has(entity)
                && !_aspect.AttackTargetRef.Has(entity)
                && !_aspect.EatTargetRef.Has(entity)
                && !_aspect.EatCorpseRef.Has(entity)
                && !_aspect.MovingToResourceState.Has(entity)
                && !_aspect.PatrolRouteState.Has(entity)
                && vel.ReverseStepIntensity < 0.05f;

            if (isAutonomousWander)
            {
                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                int legHash = Mathf.FloorToInt(identity.WanderSeed * 17.3f + intent.Destination.x * 13.1f + intent.Destination.z * 29.7f);
                int bucket = (legHash & 0x7FFFFFFF) % 100;
                bool sniffEligibleLeg = bucket < Mathf.RoundToInt(mt.SniffWalkChance * 100f);
                bool inSniff = maneuver.Mode == LocomotionManeuverState.ModeSniffWalk;
                float turnLimit = inSniff ? SniffExitTurnMax : SniffEnterTurnMax;
                bool speedOk = vel.RealWorldSpeed >= (inSniff ? 0.25f : SniffMinSpeed)
                               && vel.RealWorldSpeed <= 5.20f;

                if (sniffEligibleLeg && speedOk && Mathf.Abs(vel.TurnNormalized) <= turnLimit)
                {
                    if (!inSniff && maneuver.SniffCooldown <= 0f)
                    {
                        maneuver.Mode = LocomotionManeuverState.ModeSniffWalk;
                        maneuver.Revision++;
                    }
                    if (maneuver.Mode == LocomotionManeuverState.ModeSniffWalk)
                    {
                        return;
                    }
                }
            }

            if (maneuver.Mode == LocomotionManeuverState.ModeSniffWalk)
            {
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                maneuver.SniffCooldown = SniffReenterCooldownSeconds;
            }
        }

        /// <summary>
        /// Call BEFORE deleting RestState / IdleState / IsLyingPose when issuing a movement/combat/gather order
        /// so a lying or sleeping wolf gets cleanly onto all four paws before running:
        /// - Curled sleep -> clean early stand-up phase of T3_Stretch_AfterSleep (0..1.48s @ 1.45x = 1.02s, stops at plant@1.47s!)
        /// - Chest rest -> Wait_Random_E_Ed (@ 1.55x = 1.05s)
        /// - Rare startled scramble (~15% on sudden urgent sprint/combat orders) -> factory Standup (@ 1.75x = 0.95s)
        /// </summary>
        public static bool TryBeginStandUpIfLying(WolfPackAspect aspect, ProtoEntity wolf, bool isUrgentThreatOrSprint = false)
        {
            if (aspect.DeadWolfState.Has(wolf))
            {
                return false;
            }

            bool fromChestRest = false;
            bool isLying = false;

            if (aspect.RestState.Has(wolf))
            {
                ref RestState rest = ref aspect.RestState.Get(wolf);
                if (rest.Phase == RestState.PhaseLyingDown || (rest.Phase == RestState.PhaseResting && rest.IsLyingDown))
                {
                    isLying = true;
                }
            }

            if (!isLying && aspect.IdleState.Has(wolf))
            {
                byte idlePhase = aspect.IdleState.Get(wolf).AnimPhase;
                if (idlePhase == IdleState.PhaseLieDownStart || idlePhase == IdleState.PhaseLieDownLoop)
                {
                    isLying = true;
                    fromChestRest = true;
                }
            }

            if (!isLying && aspect.AmbientAnimState.Has(wolf))
            {
                ref AmbientAnimState amb = ref aspect.AmbientAnimState.Get(wolf);
                if (amb.IsLyingPose)
                {
                    isLying = true;
                    fromChestRest = amb.StateHash == GameConstants.AnimatorStates.WaitRandomEStart
                                    || amb.StateHash == GameConstants.AnimatorStates.WaitRandomELoop;
                }
            }

            if (!isLying)
            {
                return false;
            }

            ref LocomotionManeuverState maneuver = ref aspect.LocomotionManeuverState.GetOrAdd(wolf);
            // If already standing up, keep current stand-up timer intact instead of restarting from frame 0
            if (maneuver.Mode == LocomotionManeuverState.ModeStandUpCurl
                || maneuver.Mode == LocomotionManeuverState.ModeStandUpChest
                || maneuver.Mode == LocomotionManeuverState.ModeStandUpStartled)
            {
                return true;
            }

            if (fromChestRest)
            {
                maneuver.Mode = LocomotionManeuverState.ModeStandUpChest;
                maneuver.Duration = 0.90f;
            }
            else if (isUrgentThreatOrSprint && (((int)wolf * 31 + Mathf.FloorToInt(Time.time * 13f)) & 7) == 0)
            {
                // Rare (~12.5%) startled clumsy scramble on sudden sprint/combat alarm!
                maneuver.Mode = LocomotionManeuverState.ModeStandUpStartled;
                maneuver.Duration = 0.95f;
            }
            else
            {
                // Clean curled-sleep stand-up: T3_Stretch_AfterSleep starts at 0.52s -> finishes at 1.53s @ 1.40x (0.72s)
                maneuver.Mode = LocomotionManeuverState.ModeStandUpCurl;
                maneuver.Duration = 0.72f;
            }

            maneuver.Elapsed = 0f;
            maneuver.Revision++;
            return true;
        }

        private bool StepStandUp(
            ProtoEntity entity,
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            ref Position pos,
            in Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut,
            ref LocomotionManeuverState maneuver)
        {
            maneuver.Elapsed += dt;
            if (_aspect.MoveIntent.Has(entity))
            {
                _aspect.MoveIntent.Get(entity).ReactionDelay = 0f;
            }

            // Hold horizontal movement at zero while rising onto all four paws
            vel.ForwardSpeed = 0f;
            vel.LinearAcceleration = 0f;
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
            vel.TurnNormalized = Mathf.Lerp(vel.TurnNormalized, 0f, idleDecayExpT);
            vel.TurnSharpness = 0f;
            steerState.IsPivotingInPlace = false;
            steerState.LockedPivotSign = 0f;
            steerState.StuckProgressTimer = 0f;
            steerState.LastProgressPos = pos.Value;

            Vector3 prevPos = pos.Value;
            Vector3 move = extPhys.ExternalVelocity * dt + steerOut.HardDepenetration;
            move.y = 0f;
            if (move.sqrMagnitude > MinMoveStepSqrMagnitude)
            {
                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + move, out _);
            }

            DecayExternalVelocity(dt, ref extPhys);
            UpdateGroundVelocityMetrics(dt, groundSpeedExpT, prevPos, pos.Value, in heading, ref vel);
            vel.ReverseStepIntensity = 0f;
            vel.BackwardPushSpeed = 0f;

            if (maneuver.Elapsed >= maneuver.Duration)
            {
                maneuver.Mode = LocomotionManeuverState.ModeNone;
                return false;
            }

            return true;
        }

        private void StepHeavyDragReturn(
            float dt,
            float groundSpeedExpT,
            float idleDecayExpT,
            in WolfIdentity identity,
            in MoveIntent intent,
            in PathGuidance guidance,
            ref ReturningToBaseState ret,
            ref Position pos,
            ref Heading heading,
            ref Velocity vel,
            ref ExternalPhysics extPhys,
            ref SteeringState steerState,
            in SteeringOutput steerOut)
        {
            // Handle mid-drag rest & route-survey pause subphases with authentic paw animations:
            // 1) Releasing (T2_DragHeavy_End): brake smoothly to a stop while releasing the carcass
            // 2) PivotToLair (T1_Pivot_180_L/R or T1_Pivot_90_L/R): SmoothStep paw-stepping turn straight toward Lair
            // 3) Surveying (Notice + procedural searching head pendulum): feet planted, head scans left->right->Lair
            // 4) PivotToCarcass (T1_Pivot_180_L/R or T1_Pivot_90_L/R): SmoothStep paw-stepping turn back to carcass
            // 5) Regrabbing (T2_DragHeavy_Start): tiny facing micro-trim, bite (0.70s), initial pull (0.80..1.267s)
            if (ret.DragPausePhase != ReturningToBaseState.DragPauseNone)
            {
                CarryProfile dragProfile = CarryStrategyResolver.GetProfile(CarryStrategyKind.HeavyDrag);
                Vector3 pausePrevPos = pos.Value;
                Vector3 pauseMove = extPhys.ExternalVelocity * dt + steerOut.HardDepenetration;

                if (ret.DragPausePhase == ReturningToBaseState.DragPauseReleasing)
                {
                    vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, 3.4f * dt);
                    if (ret.DragPauseElapsed < dragProfile.DropBrakeEndTime && vel.ForwardSpeed > 0.02f)
                    {
                        pauseMove += (-heading.Forward) * (vel.ForwardSpeed * dt);
                    }
                    vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
                }
                else if (ret.DragPausePhase == ReturningToBaseState.DragPausePivotToLair
                         || ret.DragPausePhase == ReturningToBaseState.DragPausePivotToCarcass)
                {
                    // Exact manifest SmoothStep yaw_delta_deg(t) matching T1_Pivot_180 (0.09..0.81s) / T1_Pivot_90 (0.067..0.533s)
                    vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, 8.0f * dt);
                    bool is180 = ret.DragPauseDuration > 0.75f;
                    float rotStart = is180 ? Pivot180TurnStartTime : Pivot90TurnStartTime;
                    float rotSpan = is180 ? Pivot180TurnSpanTime : Pivot90TurnSpanTime;
                    float u = Mathf.Clamp01((ret.DragPauseElapsed - rotStart) / rotSpan);
                    float smoothT = u * u * (3f - 2f * u);
                    float targetYaw = (ret.DragPivotStartYawDeg + ret.DragPivotDeltaYawDeg * smoothT + 360f) % 360f;
                    float appliedDelta = Mathf.DeltaAngle(heading.YawDeg, targetYaw);
                    heading.YawDeg = targetYaw;
                    float pRad = heading.YawDeg * Mathf.Deg2Rad;
                    heading.Forward = new Vector3(Mathf.Sin(pRad), 0f, Mathf.Cos(pRad));
                    vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, appliedDelta / Mathf.Max(0.001f, dt), idleDecayExpT);
                }
                else if (ret.DragPausePhase == ReturningToBaseState.DragPauseSurveying)
                {
                    // Feet stay firmly planted in Notice while the head/neck runs its searching pendulum!
                    vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, 6.0f * dt);
                    vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
                }
                else if (ret.DragPausePhase == ReturningToBaseState.DragPauseRegrabbing)
                {
                    if (ret.DragPauseElapsed < dragProfile.GripAttachTime)
                    {
                        vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, 6.0f * dt);
                        Vector3 toCarcass = ret.DraggedItemWorldPos - pos.Value;
                        toCarcass.y = 0f;
                        if (toCarcass.sqrMagnitude > 0.001f)
                        {
                            // Gentle micro-alignment only (already turned via PivotToCarcass!)
                            float targetYaw = Mathf.Atan2(toCarcass.x, toCarcass.z) * Mathf.Rad2Deg;
                            float regrabDelta = Mathf.DeltaAngle(heading.YawDeg, targetYaw);
                            float regrabStep = Mathf.Clamp(regrabDelta, -65f * dt, 65f * dt);
                            heading.YawDeg = (heading.YawDeg + regrabStep + 360f) % 360f;
                            float rRad = heading.YawDeg * Mathf.Deg2Rad;
                            heading.Forward = new Vector3(Mathf.Sin(rRad), 0f, Mathf.Cos(rRad));
                            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, regrabStep / Mathf.Max(0.001f, dt), idleDecayExpT);
                        }
                    }
                    else if (ret.DragPauseElapsed >= dragProfile.PickupPullStartTime)
                    {
                        float pullT = Mathf.Clamp01((ret.DragPauseElapsed - dragProfile.PickupPullStartTime) / 0.42f);
                        float initPullSpd = Mathf.Lerp(0f, dragProfile.NaturalCarrySpeed * 1.15f, pullT);
                        vel.ForwardSpeed = Mathf.Lerp(vel.ForwardSpeed, initPullSpd, 1f - Mathf.Exp(-8.0f * dt));
                        pauseMove += (-heading.Forward) * (vel.ForwardSpeed * dt);
                        vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
                    }
                    else
                    {
                        vel.ForwardSpeed = Mathf.MoveTowards(vel.ForwardSpeed, 0f, 6.0f * dt);
                        vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, 0f, idleDecayExpT);
                    }
                }

                vel.LinearAcceleration = 0f;
                vel.TurnNormalized = Mathf.Clamp(vel.AngularVelocity / 95f, -1f, 1f);
                vel.TurnSharpness = 0f;
                steerState.IsPivotingInPlace = false;
                steerState.LockedPivotSign = 0f;

                pauseMove.y = 0f;
                if (pauseMove.sqrMagnitude > MinMoveStepSqrMagnitude)
                {
                    pos.Value = ResolveGroundedNavMeshMove(pausePrevPos, pausePrevPos + pauseMove, out _);
                }

                DecayExternalVelocity(dt, ref extPhys);
                UpdateGroundVelocityMetrics(dt, groundSpeedExpT, pausePrevPos, pos.Value, in heading, ref vel);
                vel.ReverseStepIntensity = 0f;
                vel.BackwardPushSpeed = 0f;
                return;
            }

            Vector3 travelDir = steerOut.ContextSteerDir.sqrMagnitude > MinDirSqrMagnitude
                ? steerOut.ContextSteerDir
                : (guidance.DesiredPathDir.sqrMagnitude > MinDirSqrMagnitude ? guidance.DesiredPathDir : -heading.Forward);
            travelDir.y = 0f;
            if (travelDir.sqrMagnitude > 0.0004f)
            {
                travelDir.Normalize();
            }
            else
            {
                travelDir = -heading.Forward;
            }

            // Wolf faces BACKWARD toward the heavy load (-travelDir) while pulling backward along +travelDir!
            // Advance T2_DragHeavy_Loop phase strictly synced with DragAnimSpeed so heave surges match hind-paw pushes.
            float baseAvgSpeed = Mathf.Clamp(intent.DesiredSpeed, 0.45f, 1.55f);
            float baseAnimSpeed = Mathf.Clamp((baseAvgSpeed / 0.45f) * 0.68f, 0.90f, 1.58f);

            Vector3 desiredFacing = -travelDir;
            float baseSignedTurn = Vector3.SignedAngle(heading.Forward, desiredFacing, Vector3.up);
            float absTurn = Mathf.Abs(baseSignedTurn);
            float alignFactor = Mathf.Lerp(1.0f, 0.30f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(22f, 95f, absTurn)));

            ret.DragAnimSpeed = Mathf.Lerp(
                ret.DragAnimSpeed > 0.1f ? ret.DragAnimSpeed : baseAnimSpeed,
                baseAnimSpeed * Mathf.Lerp(0.78f, 1.0f, alignFactor),
                1f - Mathf.Exp(-5.0f * dt));
            ret.DragCyclePhase += (dt * ret.DragAnimSpeed) / CarryStrategyResolver.HeavyDragLoopDurationSeconds;

            float pulse = CarryStrategyResolver.EvaluateHeavyDragPulse(ret.DragCyclePhase, identity.WanderSeed, out float swayDeg);
            ret.DragSwayDeg = swayDeg;

            // Add subtle left/right shoulder-heave yaw sway on straight drags so each pull reads as physical effort
            float swayBlend = 1f - Mathf.Clamp01((absTurn - 12f) / 30f);
            float desiredYawWithSway = Mathf.Atan2(desiredFacing.x, desiredFacing.z) * Mathf.Rad2Deg + swayDeg * swayBlend;
            float signedTurn = Mathf.DeltaAngle(heading.YawDeg, desiredYawWithSway);

            // Turn faster during replant pauses, slightly stiffer at peak heave tension
            float maxDragTurnRate = Mathf.Lerp(135f, 90f, Mathf.InverseLerp(0.4f, 1.5f, pulse));
            float yawStep = Mathf.Clamp(signedTurn, -maxDragTurnRate * dt, maxDragTurnRate * dt);
            heading.YawDeg = (heading.YawDeg + yawStep + 360f) % 360f;
            float rad = heading.YawDeg * Mathf.Deg2Rad;
            heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));

            float targetDragSpeed = baseAvgSpeed * alignFactor * pulse;
            // Fast response on surges & troughs (10 Hz) so the uneven heave-and-brace rhythm is clearly visible!
            vel.ForwardSpeed = Mathf.Lerp(vel.ForwardSpeed, targetDragSpeed, 1f - Mathf.Exp(-10.5f * dt));
            vel.LinearAcceleration = 0f;
            vel.AngularVelocity = Mathf.Lerp(vel.AngularVelocity, yawStep / Mathf.Max(0.001f, dt), idleDecayExpT);
            vel.TurnNormalized = Mathf.Clamp(vel.AngularVelocity / 95f, -1f, 1f);
            vel.TurnSharpness = 0f;
            steerState.IsPivotingInPlace = false;
            steerState.LockedPivotSign = 0f;

            Vector3 pullDir = -heading.Forward;
            Vector3 prevPos = pos.Value;
            Vector3 move = pullDir * (vel.ForwardSpeed * dt) + extPhys.ExternalVelocity * dt + steerOut.HardDepenetration;
            move.y = 0f;
            if (move.sqrMagnitude > MinMoveStepSqrMagnitude)
            {
                pos.Value = ResolveGroundedNavMeshMove(prevPos, prevPos + move, out _);
            }

            DecayExternalVelocity(dt, ref extPhys);
            UpdateGroundVelocityMetrics(dt, groundSpeedExpT, prevPos, pos.Value, in heading, ref vel);
            // ReverseStepIntensity stays 0 because T2_DragHeavy_Loop is driven via explicit carry override
            vel.ReverseStepIntensity = 0f;
            vel.BackwardPushSpeed = 0f;
        }

        private static void UpdateGroundVelocityMetrics(
            float dt,
            float groundSpeedExpT,
            Vector3 prevPos,
            Vector3 currentPos,
            in Heading heading,
            ref Velocity vel)
        {
            Vector3 actualVel = (currentPos - prevPos) / dt;
            actualVel.y = 0f;
            vel.Value = actualVel;

            Vector3 rightFwd = new Vector3(heading.Forward.z, 0f, -heading.Forward.x);
            float signedLat = Vector3.Dot(actualVel, rightFwd);
            vel.RealWorldSpeed = Mathf.Lerp(vel.RealWorldSpeed, actualVel.magnitude, groundSpeedExpT);
            vel.SignedForwardGroundSpeed = Mathf.Lerp(vel.SignedForwardGroundSpeed, Vector3.Dot(actualVel, heading.Forward), groundSpeedExpT);
            vel.LateralGroundSpeed = Mathf.Lerp(vel.LateralGroundSpeed, Mathf.Abs(signedLat), groundSpeedExpT);
            vel.SignedLateralGroundSpeed = Mathf.Lerp(vel.SignedLateralGroundSpeed, signedLat, groundSpeedExpT);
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
