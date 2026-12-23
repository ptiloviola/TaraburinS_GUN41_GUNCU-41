using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Input;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    public sealed class WolfViewSyncEcsSystem : IProtoRunSystem
    {
        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldWorldMap _worldMap;
        private readonly Camera _sceneCamera;
        private readonly RtsCameraController _rtsCameraController;

        public WolfViewSyncEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService,
            FlowFieldWorldMap worldMap,
            Camera sceneCamera)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _worldMap = worldMap;
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
            _rtsCameraController = _sceneCamera.GetComponent<RtsCameraController>();
        }

        public void Run()
        {
            float dt = Time.deltaTime;
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            float slopeStrength = Mathf.Clamp01(balance.SlopeAlignmentStrength);
            float slopeMaxDeg = Mathf.Clamp(balance.SlopeAlignmentMaxDeg > 0.5f ? balance.SlopeAlignmentMaxDeg : 28f, 0f, 35f);
            bool useSlopeAlignment = slopeStrength > 0.01f && slopeMaxDeg > 0.5f && _worldMap != null && _worldMap.IsBaked;

            foreach (ProtoEntity entity in _aspect.WolvesWithView)
            {
                WolfEcsView view = _aspect.WolfViewRef.Get(entity).View;
                if (view == null)
                {
                    continue;
                }

                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref Velocity vel = ref _aspect.Velocity.Get(entity);
                ref SteeringState steer = ref _aspect.SteeringState.Get(entity);

                if (useSlopeAlignment)
                {
                    Vector3 groundNormal = _worldMap.SampleSurfaceNormal(pos.Value, slopeMaxDeg);
                    if (slopeStrength < 0.999f && groundNormal.y < 0.9999f)
                    {
                        groundNormal = Vector3.Slerp(Vector3.up, groundNormal, slopeStrength);
                    }

                    view.SyncTransformWithSlope(pos.Value, heading.YawDeg, groundNormal, dt);
                }
                else
                {
                    view.SyncTransform(pos.Value, Quaternion.Euler(0f, heading.YawDeg, 0f));
                }
                view.SetSelected(_aspect.SelectedTag.Has(entity));
                view.SetPatrolling(_aspect.PatrolRouteState.Has(entity));

                bool isDying = _aspect.DeadWolfState.Has(entity);
                bool isWaitingStandingReaction = !isDying
                    && _aspect.MovingTag.Has(entity)
                    && _aspect.MoveIntent.Has(entity)
                    && _aspect.MoveIntent.Get(entity).ReactionDelay > 0f
                    && vel.ForwardSpeed <= 0.35f;
                bool isDragSurveyPause = !isDying
                    && _aspect.ReturningToBaseState.Has(entity)
                    && _aspect.ReturningToBaseState.Get(entity).CarryStrategy == CarryStrategyKind.HeavyDrag
                    && _aspect.ReturningToBaseState.Get(entity).DragPausePhase == ReturningToBaseState.DragPauseSurveying;
                bool isMoving = !isDying && _aspect.MovingTag.Has(entity) && !isWaitingStandingReaction && !isDragSurveyPause;
                int ambientHash = 0;
                float ambientFade = balance.DefaultCrossFadeDuration;
                float ambientStartOffset = -1f;
                bool ambientForceRestart = false;
                bool isLyingPose = false;
                bool clampHorizontal = false;
                float maxHorizontalOffset = balance.MaxAttackLungeDistance;
                uint ambientRevision = 0;
                if (_aspect.AmbientAnimState.Has(entity))
                {
                    ref AmbientAnimState amb = ref _aspect.AmbientAnimState.Get(entity);
                    ambientHash = amb.StateHash;
                    ambientFade = amb.CrossFadeDuration;
                    ambientStartOffset = amb.StartTimeOffsetSeconds > 0.001f ? amb.StartTimeOffsetSeconds : -1f;
                    ambientForceRestart = amb.ForceRestart;
                    isLyingPose = amb.IsLyingPose;
                    clampHorizontal = amb.ClampHorizontalMotion;
                    maxHorizontalOffset = amb.MaxHorizontalOffset;
                    ambientRevision = amb.Revision;
                }

                int motionOverrideHash = 0;
                float motionOverrideFade = 0.10f;
                float motionOverrideSpeed = 1f;
                bool motionOverrideForceRestart = false;
                bool motionOverrideExactStart = false;
                uint motionOverrideRevision = 0;
                float motionOverrideStartOffset = -1f;

                // Phase 3 CarryStrategy animation overrides (data-driven CarryMouth & DragHeavy sequences)
                if (!isDying)
                {
                    if (_aspect.HarvestingResourceState.Has(entity))
                    {
                        ref HarvestingResourceState harv = ref _aspect.HarvestingResourceState.Get(entity);
                        CarryProfile profile = CarryStrategyResolver.GetProfile(harv.CarryStrategy);
                        motionOverrideHash = profile.PickupAnimHash;
                        motionOverrideFade = 0.10f;
                        motionOverrideSpeed = 1f;
                        motionOverrideForceRestart = true;
                        motionOverrideExactStart = true;
                        motionOverrideRevision = 100000u + harv.AnimRevision;
                    }
                    else if (_aspect.ReturningToBaseState.Has(entity))
                    {
                        ref ReturningToBaseState ret = ref _aspect.ReturningToBaseState.Get(entity);
                        CarryProfile profile = CarryStrategyResolver.GetProfile(ret.CarryStrategy);
                        if (ret.CarryStrategy == CarryStrategyKind.HeavyDrag)
                        {
                            if (ret.DragPausePhase == ReturningToBaseState.DragPauseReleasing)
                            {
                                motionOverrideHash = profile.DropAnimHash;
                                motionOverrideFade = 0.08f;
                                motionOverrideSpeed = 1f;
                                motionOverrideForceRestart = true;
                                motionOverrideExactStart = true;
                                motionOverrideRevision = 210000u + ret.AnimRevision;
                            }
                            else if (ret.DragPausePhase == ReturningToBaseState.DragPausePivotToLair
                                     || ret.DragPausePhase == ReturningToBaseState.DragPausePivotToCarcass)
                            {
                                // Real paw-stepping Pivot_180_L/R or Pivot_90_L/R turn-in-place (zero foot sliding!)
                                motionOverrideHash = ret.DragPivotAnimHash != 0
                                    ? ret.DragPivotAnimHash
                                    : GameConstants.AnimatorStates.T1Pivot180R;
                                motionOverrideFade = 0.08f;
                                motionOverrideSpeed = 1f;
                                motionOverrideForceRestart = true;
                                motionOverrideExactStart = true;
                                motionOverrideRevision = 215000u + ret.AnimRevision;
                            }
                            else if (ret.DragPausePhase == ReturningToBaseState.DragPauseSurveying)
                            {
                                // Upright alert stance (Notice) so the wolf scans left->right->Lair with True Aim-IK!
                                motionOverrideHash = 0;
                                ambientHash = GameConstants.AnimatorStates.Notice;
                                ambientFade = 0.16f;
                                ambientForceRestart = false;
                                ambientRevision = 220000u + ret.AnimRevision;
                            }
                            else if (ret.DragPausePhase == ReturningToBaseState.DragPauseRegrabbing)
                            {
                                motionOverrideHash = profile.PickupAnimHash;
                                motionOverrideFade = 0.10f;
                                motionOverrideSpeed = 1f;
                                motionOverrideForceRestart = true;
                                motionOverrideExactStart = true;
                                motionOverrideRevision = 230000u + ret.AnimRevision;
                            }
                            else
                            {
                                // Phase-locked to ReturningToBaseState.DragCyclePhase so physical heave surges match T2_DragHeavy_Loop steps
                                motionOverrideHash = profile.CarryLoopAnimHash;
                                motionOverrideFade = 0.08f;
                                motionOverrideSpeed = ret.DragAnimSpeed > 0.1f ? ret.DragAnimSpeed : 1.42f;
                                motionOverrideForceRestart = false;
                                motionOverrideExactStart = true;
                                motionOverrideRevision = 200000u + ret.AnimRevision;
                            }
                        }
                        else
                        {
                            motionOverrideHash = profile.CarryLoopAnimHash;
                            motionOverrideFade = 0.08f;
                            float natSpd = Mathf.Max(0.15f, profile.NaturalCarrySpeed);
                            motionOverrideSpeed = Mathf.Clamp(vel.RealWorldSpeed / natSpd, 0.70f, 1.85f);
                            motionOverrideForceRestart = false;
                            motionOverrideExactStart = false;
                            motionOverrideRevision = 200000u + ret.AnimRevision;
                        }
                    }
                    else if (_aspect.DepositingResourceState.Has(entity))
                    {
                        ref DepositingResourceState dep = ref _aspect.DepositingResourceState.Get(entity);
                        CarryProfile profile = CarryStrategyResolver.GetProfile(dep.CarryStrategy);
                        motionOverrideHash = profile.DropAnimHash;
                        motionOverrideFade = 0.08f;
                        motionOverrideSpeed = 1f;
                        motionOverrideForceRestart = true;
                        motionOverrideExactStart = true;
                        motionOverrideRevision = 300000u + dep.AnimRevision;
                    }
                }

                if (motionOverrideHash == 0 && !isDying && _aspect.LocomotionManeuverState.Has(entity))
                {
                    ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                    switch (maneuver.Mode)
                    {
                        case LocomotionManeuverState.ModeRunStopSkid:
                            motionOverrideHash = GameConstants.AnimatorStates.T1RunStopSkid;
                            motionOverrideFade = 0.08f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeRunBrakeToWalk:
                            motionOverrideHash = GameConstants.AnimatorStates.T1RunBrakeToWalk;
                            motionOverrideFade = 0.07f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModePivot90R:
                            motionOverrideHash = GameConstants.AnimatorStates.T1Pivot90R;
                            motionOverrideFade = 0.08f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModePivot90L:
                            motionOverrideHash = GameConstants.AnimatorStates.T1Pivot90L;
                            motionOverrideFade = 0.08f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModePivot180R:
                            motionOverrideHash = GameConstants.AnimatorStates.T1Pivot180R;
                            motionOverrideFade = 0.10f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModePivot180L:
                            motionOverrideHash = GameConstants.AnimatorStates.T1Pivot180L;
                            // Honest 0.12s crossfade (no excessive masking) so REQ-M5 can be evaluated cleanly
                            motionOverrideFade = 0.12f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeSideHopL:
                            motionOverrideHash = GameConstants.AnimatorStates.T1SideHopL;
                            motionOverrideFade = 0.06f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeSideHopR:
                            motionOverrideHash = GameConstants.AnimatorStates.T1SideHopR;
                            motionOverrideFade = 0.06f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeSideStepL:
                            motionOverrideHash = GameConstants.AnimatorStates.T1SideStepL;
                            motionOverrideFade = 0.09f;
                            // REQ-M4: calibrated to SideStep r03 natural ground speed (0.69 m/s)
                            motionOverrideSpeed = Mathf.Clamp(Mathf.Abs(vel.SignedLateralGroundSpeed) / 0.69f, 0.70f, 1.85f);
                            motionOverrideExactStart = false;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeSideStepR:
                            motionOverrideHash = GameConstants.AnimatorStates.T1SideStepR;
                            motionOverrideFade = 0.09f;
                            // REQ-M4: calibrated to SideStep r03 natural ground speed (0.69 m/s)
                            motionOverrideSpeed = Mathf.Clamp(Mathf.Abs(vel.SignedLateralGroundSpeed) / 0.69f, 0.70f, 1.85f);
                            motionOverrideExactStart = false;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeSniffWalk:
                            motionOverrideHash = GameConstants.AnimatorStates.T3SniffWalk;
                            motionOverrideFade = 0.24f;
                            motionOverrideSpeed = Mathf.Clamp(vel.RealWorldSpeed / 1.283f, 0.75f, 1.65f);
                            motionOverrideExactStart = false;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeBulletStagger:
                            motionOverrideHash = GameConstants.AnimatorStates.T3StaggerBulletHit;
                            motionOverrideFade = 0.05f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModePounceLunge:
                            motionOverrideHash = GameConstants.AnimatorStates.T2PounceLunge;
                            motionOverrideFade = 0.07f;
                            motionOverrideSpeed = 1f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeStandUpCurl:
                            // Start T3_Stretch_AfterSleep directly at 0.52s (immediate head-lift -> support -> plant@1.47s)
                            // so the wolf begins unfolding immediately with zero static shift in the curled pose!
                            motionOverrideHash = GameConstants.AnimatorStates.T3StretchAfterSleep;
                            motionOverrideFade = 0.20f;
                            motionOverrideSpeed = 1.40f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideStartOffset = 0.52f;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeStandUpChest:
                            motionOverrideHash = GameConstants.AnimatorStates.WaitRandomEEnd;
                            motionOverrideFade = 0.18f;
                            motionOverrideSpeed = 1.55f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideStartOffset = 0.18f;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                        case LocomotionManeuverState.ModeStandUpStartled:
                            // Rare startled scramble from sleep on sudden sprint/combat alarm
                            motionOverrideHash = GameConstants.AnimatorStates.Standup;
                            motionOverrideFade = 0.10f;
                            motionOverrideSpeed = 1.75f;
                            motionOverrideForceRestart = true;
                            motionOverrideExactStart = true;
                            motionOverrideRevision = maneuver.Revision;
                            break;
                    }
                }

                // Ensure Waist offset on SoloInPlace maneuvers (Pivot_180 Waist=0.22m) is never pulled back by tight 0.05m clamps
                if (motionOverrideHash != 0)
                {
                    clampHorizontal = false;
                    maxHorizontalOffset = Mathf.Max(maxHorizontalOffset, 0.28f);
                }

                view.SetClampHorizontalMotion(clampHorizontal, maxHorizontalOffset);

                if (_aspect.WolfVitals.Has(entity))
                {
                    ref WolfVitals vitals = ref _aspect.WolfVitals.Get(entity);
                    float hpNorm = vitals.MaxHealth > 0.01f ? Mathf.Clamp01(vitals.Health / vitals.MaxHealth) : 1f;
                    view.SetHealthNormalized(hpNorm);
                }

                view.SyncLocomotionAnimation(
                    isMoving,
                    isDying ? 0f : vel.ForwardSpeed,
                    isDying ? 0f : vel.SignedForwardGroundSpeed,
                    isDying ? 0f : vel.RealWorldSpeed,
                    isDying ? 0f : vel.AngularVelocity,
                    isDying ? 0f : vel.TurnNormalized,
                    isDying ? 0f : vel.TurnSharpness,
                    !isDying && steer.IsPivotingInPlace,
                    isDying ? 0f : vel.ReverseStepIntensity,
                    isDying ? 0f : vel.BackwardPushSpeed,
                    ambientHash,
                    ambientFade,
                    ambientForceRestart,
                    isLyingPose,
                    ambientRevision,
                    in balance,
                    dt,
                    motionOverrideHash,
                    motionOverrideFade,
                    motionOverrideSpeed,
                    motionOverrideForceRestart,
                    motionOverrideExactStart,
                    motionOverrideRevision,
                    isDying ? 0f : vel.LinearAcceleration,
                    ambientStartOffset,
                    motionOverrideStartOffset);
            }
        }

        public void LateRun()
        {
            float dt = Time.deltaTime;
            Transform camTransform = _sceneCamera.transform;
            Quaternion cameraRot = camTransform.rotation;
            Vector3 cameraPos = camTransform.position;

            ref readonly PackVfxBalanceData vfx = ref _balanceService.Vfx;
            WolfShaderStyle shaderStyle = (WolfShaderStyle)Mathf.Clamp(vfx.WolfShaderStyleIndex, 0, 4);
            bool allowHeroFur = shaderStyle == WolfShaderStyle.AutoLodAnisoAndFur
                || shaderStyle == WolfShaderStyle.AutoLodStylizedAndFur;
            float furLodDistSq = vfx.WolfFurLodDistanceMeters > 0.01f
                ? vfx.WolfFurLodDistanceMeters * vfx.WolfFurLodDistanceMeters
                : -1f;
            int maxHeroFur = Mathf.Max(0, vfx.WolfMaxHeroFurCount);
            float eyeCullDistSq = vfx.WolfEyeCullDistanceMeters > 0.01f
                ? vfx.WolfEyeCullDistanceMeters * vfx.WolfEyeCullDistanceMeters
                : 0f;
            float frostAmount = Mathf.Clamp01(vfx.WolfFrostAmount);

            int heroFurUsed = 0;
            Transform firstSelectedTransform = null;

            foreach (ProtoEntity entity in _aspect.WolvesWithView)
            {
                WolfEcsView view = _aspect.WolfViewRef.Get(entity).View;
                if (view == null)
                {
                    continue;
                }

                if (firstSelectedTransform == null && _aspect.SelectedTag.Has(entity))
                {
                    firstSelectedTransform = view.transform;
                }

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);

                float normalizedDominance = Mathf.Clamp01(identity.Dominance / 100f);
                float satietyNorm = 1f;
                bool isDesperate = false;
                float bloodAmount = 0f;
                float bloodFreshness = 1f;
                float hitFlash = 0f;
                float darkStressNorm = 0f;
                if (_aspect.WolfVitals.Has(entity))
                {
                    ref WolfVitals vitals = ref _aspect.WolfVitals.Get(entity);
                    satietyNorm = Mathf.Clamp01(vitals.Satiety / 100f);
                    isDesperate = vitals.Satiety <= _balanceService.Wolf.DesperateHungerThreshold;
                    bloodAmount = vitals.CoatBloodAmount;
                    bloodFreshness = vitals.CoatBloodFreshness;
                    hitFlash = vitals.HitFlash;
                    darkStressNorm = Mathf.Clamp01(vitals.DarkStress / 100f);
                }

                float dx = pos.Value.x - cameraPos.x;
                float dy = pos.Value.y - cameraPos.y;
                float dz = pos.Value.z - cameraPos.z;
                float distSq = dx * dx + dy * dy + dz * dz;

                bool useHeroFur = false;
                if (allowHeroFur && heroFurUsed < maxHeroFur && distSq <= furLodDistSq)
                {
                    useHeroFur = true;
                    heroFurUsed++;
                }

                bool showEyes = distSq <= eyeCullDistSq;
                Vector3 worldBackDir = -heading.Forward;

                view.SyncCoatAndShaderLod(
                    shaderStyle,
                    useHeroFur,
                    showEyes,
                    identity.IsAlpha,
                    bloodAmount,
                    bloodFreshness,
                    hitFlash,
                    darkStressNorm,
                    frostAmount,
                    worldBackDir);

                float lookYaw = 0f;
                float lookPitch = 0f;
                float lookWeight = 0f;
                float maxPitchLiftDeg = 38f;
                if (_aspect.WolfLookState.Has(entity))
                {
                    ref WolfLookState look = ref _aspect.WolfLookState.Get(entity);
                    lookYaw = look.CurrentYawDeg;
                    lookPitch = look.CurrentPitchDeg;
                    lookWeight = look.CurrentWeight;
                    if (look.CurrentMaxLiftDeg > 0.1f)
                    {
                        maxPitchLiftDeg = look.CurrentMaxLiftDeg;
                    }
                }

                ref readonly WolfBalanceData wolfCfg = ref _balanceService.Wolf;
                float plasticityLodFade = 0f;
                float lookLodDist = wolfCfg.HeadLookLodDistanceMeters > 1f ? wolfCfg.HeadLookLodDistanceMeters : 55f;
                if (distSq < lookLodDist * lookLodDist)
                {
                    float dist = Mathf.Sqrt(distSq);
                    float inner = lookLodDist * 0.72f;
                    plasticityLodFade = dist <= inner ? 1f : Mathf.Clamp01((lookLodDist - dist) / Mathf.Max(0.5f, lookLodDist - inner));
                }

                // Compute smooth mood/rank tail scalar (-1 = stressed/wounded/omega tucked, +1 = proud healthy Alpha)
                float hpRatio = 1f;
                if (_aspect.WolfVitals.Has(entity))
                {
                    ref WolfVitals v = ref _aspect.WolfVitals.Get(entity);
                    if (v.MaxHealth > 0.01f) hpRatio = Mathf.Clamp01(v.Health / v.MaxHealth);
                }
                float tailMood = identity.IsAlpha
                    ? 0.90f
                    : Mathf.Lerp(-0.55f, 0.55f, normalizedDominance);
                tailMood -= darkStressNorm * 0.75f;
                if (hpRatio < 0.50f) tailMood -= (0.50f - hpRatio) * 1.4f;
                if (isDesperate) tailMood -= 0.30f;
                tailMood = Mathf.Clamp(tailMood, -1f, 1f);

                ref Velocity lateVel = ref _aspect.Velocity.Get(entity);
                bool isDeadWolf = _aspect.DeadWolfState.Has(entity);

                view.ApplyPostAnimatorAndBillboards(
                    dt,
                    cameraRot,
                    normalizedDominance,
                    identity.IsAlpha,
                    satietyNorm,
                    isDesperate,
                    lookYaw,
                    lookPitch,
                    lookWeight,
                    wolfCfg.HeadLookNeckShare,
                    maxPitchLiftDeg,
                    isDeadWolf ? 0f : wolfCfg.SpineBendStrength,
                    wolfCfg.SpineBendMaxYawDeg > 0.5f ? wolfCfg.SpineBendMaxYawDeg : 10f,
                    isDeadWolf ? 0f : wolfCfg.TailPlasticityStrength,
                    isDeadWolf ? 0f : lateVel.TurnNormalized,
                    isDeadWolf ? 0f : lateVel.ForwardSpeed,
                    tailMood,
                    isDeadWolf ? 0f : plasticityLodFade);
            }

            if (_rtsCameraController != null)
            {
                _rtsCameraController.SetInspectTarget(firstSelectedTransform);
            }
        }
    }
}
