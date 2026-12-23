using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Extensible ECS Attention, Posture-Tier &amp; Procedural Head/Neck Look-At system (Phase 1.5b+, 0 GC, camera LOD budget).
    /// Cleanly decouples three stages so future Utility AI / social states / hunting behaviors plug in directly:
    /// 1. Stimulus Perception: ThreatEnemy (hunter) &gt; ThreatHazard (moving block / turnstile) &gt; OrderAnticipation &gt; LivingInterest &gt; AmbientCuriosity.
    /// 2. Behavioral Posture Signal: drives WolfLookState.WantsAlertStance (with hold hysteresis) for WolfIdleWanderEcsSystem
    ///    and exposes StimulusKind so WolfLocomotionEcsSystem cancels Sniff_Walk on approaching threats.
    /// 3. Posture-Tiered Asymmetric Aim-IK Limits:
    ///    - AlertLevel (Notice*, Move_Run, SideStep, BrakeToWalk): full anatomical cone (±MaxYaw, PitchUp, PitchDown, full Lift).
    ///    - LowHead (A Wait, Wait_Random_A..C, Move_Walk, Move_Trot): conservative yaw &amp; gentle upward lift cap (HeadLookLowPoseMaxLiftDeg).
    ///    - Suppressed (lying, sleeping, howling, biting, dueling, carrying, Sniff_Walk, Pivot_180, Skid, SideHop): smooth fade to Weight = 0.
    /// </summary>
    public sealed class WolfLookAtEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float EyeHeightMeters = 0.90f;
        private const float EyeForwardOffset = 0.55f;
        private const float MaxTargetArcDeg = 115f;
        private const float BlockThreatRange = 7.2f;
        private const float TurnstileThreatMargin = 3.6f;
        private const float HunterThreatRange = 14.5f;
        private const float InterestRange = 7.5f;
        private const float AlphaInterestRange = 6.5f;
        private const float WeightFadeRate = 6.5f;
        private const float LiftCapLerpRate = 7.0f;
        private const float LodFadeInnerRatio = 0.80f;
        private const float AlertHoldDurationSeconds = 1.60f;
        private const float FullAlertMaxLiftDeg = 38f;
        private const float LowHeadMaxYawCapDeg = 38f;
        private const float LowHeadMaxPitchUpCapDeg = 12f;

        private struct LookCandidate
        {
            public ProtoEntity Entity;
            public float DistSq;
        }

        private sealed class CandidateDistComparer : IComparer<LookCandidate>
        {
            public int Compare(LookCandidate a, LookCandidate b)
            {
                return a.DistSq.CompareTo(b.DistSq);
            }
        }

        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly DynamicObstacleRegistry _obstacleRegistry;
        private readonly Camera _sceneCamera;
        private readonly LookCandidate[] _candidates = new LookCandidate[640];
        private readonly Vector3[] _alphaPositions = new Vector3[64];
        private readonly CandidateDistComparer _distComparer = new CandidateDistComparer();

        public WolfLookAtEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService,
            DynamicObstacleRegistry obstacleRegistry,
            Camera sceneCamera)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
        }

        public void Run()
        {
            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WolfBalanceData cfg = ref _balanceService.Wolf;

            float maxYaw = Mathf.Clamp(cfg.HeadLookMaxYawDeg, 0f, 65f);
            float maxPitchUp = Mathf.Clamp(cfg.HeadLookMaxPitchUpDeg > 0.1f ? cfg.HeadLookMaxPitchUpDeg : 20f, 0f, 35f);
            float maxPitchDown = Mathf.Clamp(cfg.HeadLookMaxPitchDownDeg > 0.1f ? cfg.HeadLookMaxPitchDownDeg : 30f, 0f, 45f);
            float lowPoseMaxLift = Mathf.Clamp(cfg.HeadLookLowPoseMaxLiftDeg, 0f, 35f);
            float responsiveness = Mathf.Clamp(cfg.HeadLookResponsiveness > 0.5f ? cfg.HeadLookResponsiveness : 8.0f, 2f, 16f);
            float lodDist = Mathf.Clamp(cfg.HeadLookLodDistanceMeters, 0f, 90f);
            int maxActive = Mathf.Clamp(cfg.HeadLookMaxActiveWolves, 0, 120);

            float angleExpT = 1f - Mathf.Exp(-responsiveness * dt);
            float weightExpT = 1f - Mathf.Exp(-WeightFadeRate * dt);
            float liftExpT = 1f - Mathf.Exp(-LiftCapLerpRate * dt);
            bool globallyDisabled = maxYaw < 0.5f || lodDist < 0.5f || maxActive <= 0;

            Vector3 camPos = _sceneCamera.transform.position;
            float lodDistSq = lodDist * lodDist;
            float innerFadeDist = lodDist * LodFadeInnerRatio;

            // Collect Alpha positions once (0 GC) for subordinate glances
            int alphaCount = 0;
            if (!globallyDisabled)
            {
                foreach (ProtoEntity entity in _aspect.WolvesWithView)
                {
                    if (alphaCount >= _alphaPositions.Length) break;
                    if (_aspect.DeadWolfState.Has(entity)) continue;
                    if (_aspect.WolfIdentity.Get(entity).IsAlpha)
                    {
                        _alphaPositions[alphaCount++] = _aspect.Position.Get(entity).Value;
                    }
                }
            }

            // Pass 1: Distance-cull wolves against camera LOD radius; fade distant wolves cleanly to 0
            int candidateCount = 0;
            foreach (ProtoEntity entity in _aspect.WolvesWithView)
            {
                if (!_aspect.WolfLookState.Has(entity))
                {
                    continue;
                }

                if (globallyDisabled)
                {
                    FadeOutLookState(entity, dt, weightExpT, angleExpT, liftExpT);
                    continue;
                }

                Vector3 pos = _aspect.Position.Get(entity).Value;
                float dx = pos.x - camPos.x;
                float dy = pos.y - camPos.y;
                float dz = pos.z - camPos.z;
                float distSq = dx * dx + dy * dy + dz * dz;

                if (distSq <= lodDistSq && candidateCount < _candidates.Length)
                {
                    _candidates[candidateCount].Entity = entity;
                    _candidates[candidateCount].DistSq = distSq;
                    candidateCount++;
                }
                else
                {
                    FadeOutLookState(entity, dt, weightExpT, angleExpT, liftExpT);
                }
            }

            if (candidateCount == 0)
            {
                return;
            }

            // If more wolves are inside LOD distance than the budget, pick the strictly closest ones to the camera
            if (candidateCount > maxActive)
            {
                Array.Sort(_candidates, 0, candidateCount, _distComparer);
                for (int i = maxActive; i < candidateCount; i++)
                {
                    FadeOutLookState(_candidates[i].Entity, dt, weightExpT, angleExpT, liftExpT);
                }

                candidateCount = maxActive;
            }

            IReadOnlyList<MovingObstacle> blocks = _obstacleRegistry.MovingObstacles;
            IReadOnlyList<RotatingTurnstile> turnstiles = _obstacleRegistry.Turnstiles;
            float simTime = Time.time;

            // Pass 2: Evaluate attention stimulus, posture tier & anatomical aim targets for active wolves
            for (int i = 0; i < candidateCount; i++)
            {
                ProtoEntity entity = _candidates[i].Entity;
                ref WolfLookState look = ref _aspect.WolfLookState.Get(entity);

                bool isHardBlocked = IsHardSuppressedState(entity);
                if (isHardBlocked)
                {
                    look.PostureTier = WolfLookPostureTier.Suppressed;
                    look.StimulusKind = WolfAttentionStimulus.None;
                    look.AlertHoldTimer = 0f;
                    look.WantsAlertStance = false;
                    look.TargetYawDeg = 0f;
                    look.TargetPitchDeg = 0f;
                    look.TargetWeight = 0f;
                    look.TargetMaxLiftDeg = FullAlertMaxLiftDeg;
                    SmoothStepLook(ref look, angleExpT, weightExpT, liftExpT);
                    continue;
                }

                Vector3 wolfPos = _aspect.Position.Get(entity).Value;
                Vector3 forward = _aspect.Heading.Get(entity).Forward;
                WolfEcsView wolfView = _aspect.WolfViewRef.Get(entity).View;
                Vector3 eyePos = wolfView != null
                    ? wolfView.HeadWorldPosition
                    : (wolfPos + Vector3.up * EyeHeightMeters + forward * EyeForwardOffset);

                // 1. Evaluate Posture Tier (AlertLevel / LowHead / Suppressed maneuver such as Sniff_Walk)
                WolfLookPostureTier tier = EvaluatePostureTier(entity, in cfg);
                look.PostureTier = tier;

                // 2. Always detect threat stimuli even during Sniff_Walk or LowHead so behavioral reactions wake up!
                bool hasThreat = TryFindThreatLookTarget(
                    wolfPos,
                    forward,
                    blocks,
                    turnstiles,
                    out Vector3 threatPoint,
                    out WolfAttentionStimulus threatKind);

                if (hasThreat)
                {
                    look.AlertHoldTimer = AlertHoldDurationSeconds;
                    look.WantsAlertStance = true;
                }
                else
                {
                    look.AlertHoldTimer = Mathf.Max(0f, look.AlertHoldTimer - dt);
                    look.WantsAlertStance = look.AlertHoldTimer > 0f;
                }

                if (tier == WolfLookPostureTier.Suppressed)
                {
                    // Expose threat stimulus (e.g. so WolfLocomotionEcsSystem interrupts ModeSniffWalk),
                    // while keeping head Aim-IK faded out during the suppressed clip itself.
                    look.StimulusKind = hasThreat ? threatKind : WolfAttentionStimulus.None;
                    look.TargetYawDeg = 0f;
                    look.TargetPitchDeg = 0f;
                    look.TargetWeight = 0f;
                    look.TargetMaxLiftDeg = lowPoseMaxLift;
                    SmoothStepLook(ref look, angleExpT, weightExpT, liftExpT);
                    continue;
                }

                // 3. Apply Posture-Tier asymmetric anatomical limits
                float tierMaxYaw = tier == WolfLookPostureTier.AlertLevel
                    ? maxYaw
                    : Mathf.Min(maxYaw, LowHeadMaxYawCapDeg);
                float tierMaxPitchUp = tier == WolfLookPostureTier.AlertLevel
                    ? maxPitchUp
                    : Mathf.Min(maxPitchUp, LowHeadMaxPitchUpCapDeg);
                float tierMaxPitchDown = maxPitchDown;
                float targetMaxLift = tier == WolfLookPostureTier.AlertLevel
                    ? FullAlertMaxLiftDeg
                    : lowPoseMaxLift;

                float dist = Mathf.Sqrt(_candidates[i].DistSq);
                float lodFade = dist <= innerFadeDist
                    ? 1f
                    : Mathf.Clamp01((lodDist - dist) / Mathf.Max(0.5f, lodDist - innerFadeDist));

                float desiredYaw = 0f;
                float desiredPitch = 0f;
                float desiredWeight = 0f;
                WolfAttentionStimulus stimulus = WolfAttentionStimulus.None;

                // Priority 5 (HeavyDrag Route Check): wolf pivots toward Lair & scans left->right->lock with a searching head pendulum!
                if (_aspect.ReturningToBaseState.Has(entity))
                {
                    ref ReturningToBaseState retLook = ref _aspect.ReturningToBaseState.Get(entity);
                    if (retLook.CarryStrategy == WolfPack.Units.WorldTargets.CarryStrategyKind.HeavyDrag
                        && (retLook.DragPausePhase == ReturningToBaseState.DragPausePivotToLair
                            || retLook.DragPausePhase == ReturningToBaseState.DragPauseSurveying))
                    {
                        float scanSign = retLook.DragSurveyTurnSign != 0f ? retLook.DragSurveyTurnSign : 1f;
                        ComputeClampedLookAngles(
                            eyePos,
                            forward,
                            retLook.DragSurveyLookTarget,
                            tierMaxYaw,
                            tierMaxPitchUp,
                            tierMaxPitchDown,
                            out _,
                            out float basePitch,
                            out _);

                        if (retLook.DragPausePhase == ReturningToBaseState.DragPausePivotToLair)
                        {
                            // While executing Pivot_180/90 toward Lair, lead eagerly with head/neck in turn direction
                            // with a gentle searching arc so eyes scan ahead of the turning shoulders!
                            float pivotT = Mathf.Clamp01(retLook.DragPauseElapsed / Mathf.Max(0.1f, retLook.DragPauseDuration));
                            float leadYaw = scanSign * Mathf.Lerp(0.88f, 0.42f, pivotT) * tierMaxYaw;
                            desiredYaw = Mathf.Clamp(leadYaw, -tierMaxYaw, tierMaxYaw);
                            desiredPitch = Mathf.Clamp(basePitch + 4f, -tierMaxPitchDown, tierMaxPitchUp);
                            desiredWeight = 0.92f;
                        }
                        else
                        {
                            // Standing in Notice facing the Lair: searching pendulum (overshoot side A -> scan side B -> lock on Lair!)
                            float surveyT = Mathf.Clamp01(retLook.DragPauseElapsed / Mathf.Max(0.25f, retLook.DragPauseDuration));
                            float pendulumOffsetDeg;
                            float pitchSwayDeg;
                            if (surveyT < 0.34f)
                            {
                                // Beat 1: glance slightly past side A (+34 deg)
                                float s = Mathf.SmoothStep(0f, 1f, surveyT / 0.34f);
                                pendulumOffsetDeg = Mathf.Lerp(scanSign * 14f, scanSign * 36f, s);
                                pitchSwayDeg = 3.5f * s;
                            }
                            else if (surveyT < 0.72f)
                            {
                                // Beat 2: sweep across to side B (-32 deg) checking the opposite flank
                                float s = Mathf.SmoothStep(0f, 1f, (surveyT - 0.34f) / 0.38f);
                                pendulumOffsetDeg = Mathf.Lerp(scanSign * 36f, -scanSign * 32f, s);
                                pitchSwayDeg = 2.0f + 3.0f * Mathf.Sin(s * Mathf.PI);
                            }
                            else
                            {
                                // Beat 3: settle cleanly dead-on onto LairPosition ("spotted the Lair!")
                                float s = Mathf.SmoothStep(0f, 1f, (surveyT - 0.72f) / 0.28f);
                                pendulumOffsetDeg = Mathf.Lerp(-scanSign * 32f, 0f, s);
                                pitchSwayDeg = Mathf.Lerp(2.0f, 0f, s);
                            }

                            Vector3 toSurvey = retLook.DragSurveyLookTarget - eyePos;
                            toSurvey.y = 0f;
                            float baseLairYaw = toSurvey.sqrMagnitude > 0.04f
                                ? Vector3.SignedAngle(forward, toSurvey.normalized, Vector3.up)
                                : 0f;

                            desiredYaw = Mathf.Clamp(baseLairYaw + pendulumOffsetDeg, -tierMaxYaw, tierMaxYaw);
                            desiredPitch = Mathf.Clamp(basePitch + pitchSwayDeg, -tierMaxPitchDown, tierMaxPitchUp);
                            desiredWeight = 1.0f;
                        }

                        stimulus = WolfAttentionStimulus.OrderAnticipation;
                    }
                }

                // Priority 4-5: Immediate physical threat (hunter, moving block, rotating turnstile)
                if (stimulus == WolfAttentionStimulus.None && hasThreat)
                {
                    ComputeClampedLookAngles(
                        eyePos,
                        forward,
                        threatPoint,
                        tierMaxYaw,
                        tierMaxPitchUp,
                        tierMaxPitchDown,
                        out desiredYaw,
                        out desiredPitch,
                        out bool inArc);
                    if (inArc)
                    {
                        desiredWeight = 1.0f;
                        stimulus = threatKind;
                    }
                }

                // Priority 3: Anticipation during ReactionDelay or leading into a turn/curve
                if (stimulus == WolfAttentionStimulus.None && _aspect.MovingTag.Has(entity) && _aspect.MoveIntent.Has(entity))
                {
                    ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                    ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);

                    Vector3 courseDir = guidance.RawTargetPathDir.sqrMagnitude > 0.25f
                        ? guidance.RawTargetPathDir
                        : (intent.Destination - wolfPos);
                    courseDir.y = 0f;

                    if (courseDir.sqrMagnitude > 0.04f)
                    {
                        float signedCourseAngle = Vector3.SignedAngle(forward, courseDir.normalized, Vector3.up);
                        float absAngle = Mathf.Abs(signedCourseAngle);
                        if (absAngle >= 10f && absAngle <= 125f)
                        {
                            float strength = intent.ReactionDelay > 0.001f ? 1.0f : 0.85f;
                            desiredYaw = Mathf.Clamp(signedCourseAngle * strength, -tierMaxYaw, tierMaxYaw);
                            desiredPitch = 0f;
                            desiredWeight = intent.ReactionDelay > 0.001f
                                ? 0.95f
                                : Mathf.SmoothStep(0f, 0.85f, Mathf.InverseLerp(10f, 45f, absAngle));
                            stimulus = WolfAttentionStimulus.OrderAnticipation;
                        }
                    }
                }

                // Priority 1-2: Living interest (passing sheep, burger, nearby Alpha) or calm idle curiosity
                if (stimulus == WolfAttentionStimulus.None)
                {
                    ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
                    bool isCalmState = !_aspect.MovingTag.Has(entity)
                                       || _aspect.WanderState.Has(entity)
                                       || _aspect.Velocity.Get(entity).ForwardSpeed < 3.5f;

                    if (isCalmState && TryFindInterestLookTarget(wolfPos, forward, identity.IsAlpha, alphaCount, out Vector3 interestPoint))
                    {
                        ComputeClampedLookAngles(
                            eyePos,
                            forward,
                            interestPoint,
                            tierMaxYaw * 0.88f,
                            tierMaxPitchUp,
                            tierMaxPitchDown,
                            out desiredYaw,
                            out desiredPitch,
                            out bool inArc);
                        if (inArc)
                        {
                            desiredWeight = 0.80f;
                            stimulus = WolfAttentionStimulus.LivingInterest;
                        }
                    }
                    else if (!_aspect.MovingTag.Has(entity)
                             && _aspect.IdleState.Has(entity)
                             && _aspect.IdleState.Get(entity).AnimPhase != IdleState.PhaseAlertStance)
                    {
                        // Subtle organic idle curiosity sway so standing wolves feel alive without over-lifting neck
                        float phase = simTime * 0.52f + identity.WanderSeed;
                        float wave = Mathf.Sin(phase) * 0.65f + Mathf.Sin(phase * 0.41f + 1.7f) * 0.35f;
                        desiredYaw = wave * Mathf.Min(18f, tierMaxYaw * 0.48f);
                        desiredPitch = 14f + Mathf.Sin(phase * 0.73f) * 4.5f;
                        desiredWeight = 0.55f;
                        stimulus = WolfAttentionStimulus.AmbientCuriosity;
                    }
                }

                look.TargetYawDeg = desiredYaw;
                look.TargetPitchDeg = desiredPitch;
                look.TargetWeight = desiredWeight * lodFade;
                look.TargetMaxLiftDeg = targetMaxLift;
                look.StimulusKind = stimulus;
                SmoothStepLook(ref look, angleExpT, weightExpT, liftExpT);
            }
        }

        private bool IsHardSuppressedState(ProtoEntity entity)
        {
            if (_aspect.DeadWolfState.Has(entity)
                || _aspect.HowlState.Has(entity)
                || _aspect.DuelState.Has(entity)
                || _aspect.SocialActionState.Has(entity)
                || _aspect.HarvestingResourceState.Has(entity)
                || _aspect.DepositingResourceState.Has(entity))
            {
                return true;
            }

            if (_aspect.IdleState.Has(entity))
            {
                byte idlePhase = _aspect.IdleState.Get(entity).AnimPhase;
                if (idlePhase == IdleState.PhaseDigSnow || idlePhase == IdleState.PhaseShakeSnow)
                {
                    return true;
                }
            }

            if (_aspect.ReturningToBaseState.Has(entity))
            {
                ref ReturningToBaseState ret = ref _aspect.ReturningToBaseState.Get(entity);
                bool isSurveyingOrPivoting = ret.CarryStrategy == WolfPack.Units.WorldTargets.CarryStrategyKind.HeavyDrag
                                             && (ret.DragPausePhase == ReturningToBaseState.DragPausePivotToLair
                                                 || ret.DragPausePhase == ReturningToBaseState.DragPauseSurveying);
                if (!isSurveyingOrPivoting)
                {
                    return true;
                }
            }

            if (_aspect.AttackTargetRef.Has(entity)
                && _aspect.AttackTargetRef.Get(entity).Phase >= AttackTargetRef.PhaseWindUp)
            {
                return true;
            }

            if (_aspect.EatTargetRef.Has(entity)
                && _aspect.EatTargetRef.Get(entity).Phase >= EatTargetRef.PhaseStarting)
            {
                return true;
            }

            if (_aspect.EatCorpseRef.Has(entity)
                && _aspect.EatCorpseRef.Get(entity).Phase >= EatCorpseRef.PhaseStarting)
            {
                return true;
            }

            if (_aspect.RestState.Has(entity)
                && _aspect.RestState.Get(entity).Phase >= RestState.PhaseSettling)
            {
                return true;
            }

            if (_aspect.AmbientAnimState.Has(entity)
                && _aspect.AmbientAnimState.Get(entity).IsLyingPose)
            {
                return true;
            }

            return false;
        }

        private WolfLookPostureTier EvaluatePostureTier(ProtoEntity entity, in WolfBalanceData cfg)
        {
            if (_aspect.ReturningToBaseState.Has(entity))
            {
                ref ReturningToBaseState ret = ref _aspect.ReturningToBaseState.Get(entity);
                if (ret.CarryStrategy == WolfPack.Units.WorldTargets.CarryStrategyKind.HeavyDrag
                    && (ret.DragPausePhase == ReturningToBaseState.DragPausePivotToLair
                        || ret.DragPausePhase == ReturningToBaseState.DragPauseSurveying))
                {
                    return WolfLookPostureTier.AlertLevel;
                }
            }

            if (_aspect.LocomotionManeuverState.Has(entity))
            {
                byte mode = _aspect.LocomotionManeuverState.Get(entity).Mode;
                if (mode == LocomotionManeuverState.ModeSniffWalk
                    || mode == LocomotionManeuverState.ModePivot180L
                    || mode == LocomotionManeuverState.ModePivot180R
                    || mode == LocomotionManeuverState.ModeRunStopSkid
                    || mode == LocomotionManeuverState.ModeSideHopL
                    || mode == LocomotionManeuverState.ModeSideHopR
                    || mode == LocomotionManeuverState.ModeBulletStagger
                    || mode == LocomotionManeuverState.ModePounceLunge
                    || mode == LocomotionManeuverState.ModeStandUpCurl
                    || mode == LocomotionManeuverState.ModeStandUpChest
                    || mode == LocomotionManeuverState.ModeStandUpStartled)
                {
                    return WolfLookPostureTier.Suppressed;
                }

                if (mode == LocomotionManeuverState.ModeSideStepL
                    || mode == LocomotionManeuverState.ModeSideStepR
                    || mode == LocomotionManeuverState.ModeRunBrakeToWalk)
                {
                    return WolfLookPostureTier.AlertLevel;
                }
            }

            if (!_aspect.MovingTag.Has(entity))
            {
                if (_aspect.IdleState.Has(entity)
                    && _aspect.IdleState.Get(entity).AnimPhase == IdleState.PhaseAlertStance)
                {
                    return WolfLookPostureTier.AlertLevel;
                }

                if (_aspect.AmbientAnimState.Has(entity))
                {
                    int hash = _aspect.AmbientAnimState.Get(entity).StateHash;
                    if (hash == GameConstants.AnimatorStates.Notice
                        || hash == GameConstants.AnimatorStates.NoticeLook
                        || hash == GameConstants.AnimatorStates.NoticeHearing)
                    {
                        return WolfLookPostureTier.AlertLevel;
                    }
                }

                return WolfLookPostureTier.LowHead;
            }

            // Moving wolf: Move_Run carries a naturally level head (AlertLevel),
            // whereas Move_Walk and Move_Trot bow the head ~30 deg downward (LowHead).
            float runThreshold = Mathf.Max(5.2f, cfg.PatrolWalkSpeed * 1.48f);
            if (_aspect.Velocity.Get(entity).ForwardSpeed >= runThreshold)
            {
                return WolfLookPostureTier.AlertLevel;
            }

            return WolfLookPostureTier.LowHead;
        }

        private bool TryFindThreatLookTarget(
            Vector3 wolfPos,
            Vector3 forward,
            IReadOnlyList<MovingObstacle> blocks,
            IReadOnlyList<RotatingTurnstile> turnstiles,
            out Vector3 bestPoint,
            out WolfAttentionStimulus threatKind)
        {
            bestPoint = Vector3.zero;
            threatKind = WolfAttentionStimulus.None;
            float bestScore = float.MaxValue;
            float cosMinArc = Mathf.Cos(MaxTargetArcDeg * Mathf.Deg2Rad);

            // 1. Moving orange blocks
            float blockRangeSq = BlockThreatRange * BlockThreatRange;
            for (int k = 0; k < blocks.Count; k++)
            {
                MovingObstacle block = blocks[k];
                if (block == null || !block.isActiveAndEnabled) continue;

                Vector3 p = block.transform.position;
                float dx = p.x - wolfPos.x;
                float dz = p.z - wolfPos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq > blockRangeSq || dSq < 0.04f) continue;

                float invD = 1f / Mathf.Sqrt(dSq);
                float dot = (dx * forward.x + dz * forward.z) * invD;
                if (dot < cosMinArc) continue;

                float dist = Mathf.Sqrt(dSq);
                if (dist < bestScore)
                {
                    bestScore = dist;
                    bestPoint = new Vector3(p.x, wolfPos.y + 0.85f, p.z);
                    threatKind = WolfAttentionStimulus.ThreatHazard;
                }
            }

            // 2. Rotating blue turnstiles
            for (int t = 0; t < turnstiles.Count; t++)
            {
                RotatingTurnstile ts = turnstiles[t];
                if (ts == null || !ts.isActiveAndEnabled || ts.RotorTransform == null) continue;

                Vector3 hub = ts.RotorTransform.position;
                float maxR = ts.MaxBladeRadius + TurnstileThreatMargin;
                float dx = hub.x - wolfPos.x;
                float dz = hub.z - wolfPos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq > maxR * maxR || dSq < 0.04f) continue;

                float dist = Mathf.Sqrt(dSq);
                float dot = (dx * forward.x + dz * forward.z) / dist;
                if (dot < cosMinArc) continue;

                float edgeDist = Mathf.Max(0.5f, dist - ts.MaxBladeRadius * 0.5f);
                if (edgeDist < bestScore)
                {
                    bestScore = edgeDist;
                    bestPoint = new Vector3(hub.x, wolfPos.y + 0.80f, hub.z);
                    threatKind = WolfAttentionStimulus.ThreatHazard;
                }
            }

            // 3. Active hunters (highest threat priority)
            if (_aspect.EnemyTag.Len() > 0)
            {
                float hunterRangeSq = HunterThreatRange * HunterThreatRange;
                foreach (ProtoEntity enemy in _aspect.ActiveEnemies)
                {
                    Vector3 p = _aspect.Position.Get(enemy).Value;
                    float dx = p.x - wolfPos.x;
                    float dz = p.z - wolfPos.z;
                    float dSq = dx * dx + dz * dz;
                    if (dSq > hunterRangeSq || dSq < 0.04f) continue;

                    float dist = Mathf.Sqrt(dSq);
                    float dot = (dx * forward.x + dz * forward.z) / dist;
                    if (dot < cosMinArc) continue;

                    float score = dist * 0.65f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestPoint = new Vector3(p.x, p.y + 1.25f, p.z);
                        threatKind = WolfAttentionStimulus.ThreatEnemy;
                    }
                }
            }

            return threatKind != WolfAttentionStimulus.None;
        }

        private bool TryFindInterestLookTarget(
            Vector3 wolfPos,
            Vector3 forward,
            bool selfIsAlpha,
            int alphaCount,
            out Vector3 bestPoint)
        {
            bestPoint = Vector3.zero;
            float bestDistSq = InterestRange * InterestRange;
            float cosMinArc = Mathf.Cos(108f * Mathf.Deg2Rad);
            bool found = false;

            // 1. Living sheep & burgers
            if (_aspect.FoodTag.Len() > 0)
            {
                foreach (ProtoEntity food in _aspect.ActiveFoods)
                {
                    if (_aspect.SheepAiState.Has(food))
                    {
                        byte mode = _aspect.SheepAiState.Get(food).Mode;
                        if (mode == SheepAiState.ModeCarried || mode == SheepAiState.ModeDead) continue;
                    }

                    Vector3 p = _aspect.Position.Get(food).Value;
                    float dx = p.x - wolfPos.x;
                    float dz = p.z - wolfPos.z;
                    float dSq = dx * dx + dz * dz;
                    if (dSq >= bestDistSq || dSq < 0.25f) continue;

                    float dot = (dx * forward.x + dz * forward.z) / Mathf.Sqrt(dSq);
                    if (dot < cosMinArc) continue;

                    bestDistSq = dSq;
                    bestPoint = new Vector3(p.x, p.y + 0.50f, p.z);
                    found = true;
                }
            }

            // 2. Subordinate wolves glance respectfully toward nearby Alphas
            if (!selfIsAlpha && alphaCount > 0)
            {
                float alphaCapSq = Mathf.Min(bestDistSq, AlphaInterestRange * AlphaInterestRange);
                for (int a = 0; a < alphaCount; a++)
                {
                    Vector3 p = _alphaPositions[a];
                    float dx = p.x - wolfPos.x;
                    float dz = p.z - wolfPos.z;
                    float dSq = dx * dx + dz * dz;
                    if (dSq >= alphaCapSq || dSq < 0.80f) continue;

                    float dot = (dx * forward.x + dz * forward.z) / Mathf.Sqrt(dSq);
                    if (dot < cosMinArc) continue;

                    alphaCapSq = dSq;
                    bestPoint = new Vector3(p.x, p.y + 0.82f, p.z);
                    found = true;
                }
            }

            return found;
        }

        private static void ComputeClampedLookAngles(
            Vector3 eyePos,
            Vector3 forward,
            Vector3 targetPoint,
            float maxYawDeg,
            float maxPitchUpDeg,
            float maxPitchDownDeg,
            out float yawDeg,
            out float pitchDeg,
            out bool inArc)
        {
            Vector3 toTarget = targetPoint - eyePos;
            Vector3 flatToTarget = new Vector3(toTarget.x, 0f, toTarget.z);
            float flatDist = flatToTarget.magnitude;
            if (flatDist < 0.15f)
            {
                yawDeg = 0f;
                pitchDeg = 0f;
                inArc = false;
                return;
            }

            float rawYaw = Vector3.SignedAngle(forward, flatToTarget / flatDist, Vector3.up);
            if (Mathf.Abs(rawYaw) > MaxTargetArcDeg)
            {
                yawDeg = 0f;
                pitchDeg = 0f;
                inArc = false;
                return;
            }

            // Positive pitchDeg = snout DOWN, negative pitchDeg = snout UP (matches Unity left-handed +X axis)
            float rawPitch = -Mathf.Atan2(toTarget.y, flatDist) * Mathf.Rad2Deg;

            // Smoothly taper yaw/pitch near the rear blind spot (95..115 deg) instead of hard-snapping
            float arcTaper = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(95f, MaxTargetArcDeg, Mathf.Abs(rawYaw)));
            yawDeg = Mathf.Clamp(rawYaw, -maxYawDeg, maxYawDeg) * arcTaper;
            pitchDeg = Mathf.Clamp(rawPitch, -maxPitchUpDeg, maxPitchDownDeg) * arcTaper;
            inArc = arcTaper > 0.05f;
        }

        private void FadeOutLookState(ProtoEntity entity, float dt, float weightExpT, float angleExpT, float liftExpT)
        {
            ref WolfLookState look = ref _aspect.WolfLookState.Get(entity);
            look.StimulusKind = WolfAttentionStimulus.None;
            look.PostureTier = WolfLookPostureTier.Suppressed;
            look.AlertHoldTimer = Mathf.Max(0f, look.AlertHoldTimer - dt);
            look.WantsAlertStance = false;

            if (look.CurrentWeight <= 0.001f && look.TargetWeight <= 0.001f)
            {
                look.CurrentWeight = 0f;
                look.CurrentYawDeg = 0f;
                look.CurrentPitchDeg = 0f;
                return;
            }

            look.TargetYawDeg = 0f;
            look.TargetPitchDeg = 0f;
            look.TargetWeight = 0f;
            look.TargetMaxLiftDeg = FullAlertMaxLiftDeg;
            SmoothStepLook(ref look, angleExpT, weightExpT, liftExpT);
        }

        private static void SmoothStepLook(ref WolfLookState look, float angleExpT, float weightExpT, float liftExpT)
        {
            look.CurrentYawDeg = Mathf.Lerp(look.CurrentYawDeg, look.TargetYawDeg, angleExpT);
            look.CurrentPitchDeg = Mathf.Lerp(look.CurrentPitchDeg, look.TargetPitchDeg, angleExpT);
            look.CurrentWeight = Mathf.Lerp(look.CurrentWeight, look.TargetWeight, weightExpT);
            if (look.CurrentMaxLiftDeg <= 0.1f)
            {
                look.CurrentMaxLiftDeg = look.TargetMaxLiftDeg > 0.1f ? look.TargetMaxLiftDeg : FullAlertMaxLiftDeg;
            }
            else
            {
                look.CurrentMaxLiftDeg = Mathf.Lerp(look.CurrentMaxLiftDeg, look.TargetMaxLiftDeg, liftExpT);
            }

            if (look.CurrentWeight < 0.001f && look.TargetWeight < 0.001f)
            {
                look.CurrentWeight = 0f;
                look.CurrentYawDeg = 0f;
                look.CurrentPitchDeg = 0f;
            }
        }
    }
}
