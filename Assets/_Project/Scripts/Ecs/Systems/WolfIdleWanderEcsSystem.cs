using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.Vfx;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Pure idiomatic ECS Idle &amp; Free-Wander system (Layer 4, 1-to-1 feel with OOP WolfIdleState &amp; WolfPatrolState).
    /// - NewlyStoppedWolves (Exc&lt;MovingTag, IdleState, RestState&gt;): transitions stopped wolves cleanly into IdleState,
    ///   updating HomeAnchor on MoveOrder arrival and keeping PostCommandWait timing.
    /// - IdleWolves (Inc&lt;IdleState&gt;.Exc&lt;MovingTag&gt;): drives staggered ambient poses via AmbientAnimState
    ///   (Wait, Wait_Random_A..D, Notice*, Wait_Random_E_St/Loop/Ed) and transitions into WanderState or RestState.
    /// - WanderingWolves (Inc&lt;WanderState, MovingTag&gt;): enforces wander timeout so obstructed wolves return calmly to Idle.
    /// Zero GC allocations; all structural Add/Del happen strictly outside ProtoIt iteration loops.
    /// </summary>
    public sealed class WolfIdleWanderEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float AlphaBaseYieldResistance = 0.35f;
        private const float IdleRestChanceFactor = 0.60f; // Reliable visible rest/sleep around pack edges until Stage 3 Satiety
        private const float LieDownChance = 0.22f;
        private const float LieDownMinRemainingIdle = 3.6f;
        private const float PostCommandMinVarietyChance = 0.78f;
        private const int WanderCandidateAttempts = 6;
        private const float MinWanderDistSqr = 2.25f; // 1.5 m
        private const float DefaultWanderForwardConeDeg = 65f;
        private const float DigSnowCycleDuration = 1.066667f;
        private const float DigSnowRakeLeftTime = 0.37f;
        private const float DigSnowRakeRightTime = 0.90f;
        private const float ShakeOffSnowDuration = 1.467f;

        // WaitRandomD (curl-up sleep) is reserved EXCLUSIVELY for deep sleep in WolfRestEcsSystem
        private static readonly int[] OneShotWaitHashes =
        {
            GameConstants.AnimatorStates.WaitRandomA,
            GameConstants.AnimatorStates.WaitRandomB,
            GameConstants.AnimatorStates.WaitRandomC,
            GameConstants.AnimatorStates.NoticeLook,
            GameConstants.AnimatorStates.NoticeHearing,
            GameConstants.AnimatorStates.Notice
        };

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PackVfxService _vfxService;

        // Pre-allocated scratch buffers so structural Add/Del never mutate active ProtoIt iterators (0 GC)
        private readonly List<ProtoEntity> _enterIdleScratch = new List<ProtoEntity>(256);
        private readonly List<ProtoEntity> _toWanderScratch = new List<ProtoEntity>(128);
        private readonly List<ProtoEntity> _toRestScratch = new List<ProtoEntity>(128);
        private readonly List<ProtoEntity> _stopWanderScratch = new List<ProtoEntity>(64);

        public WolfIdleWanderEcsSystem(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            PackVfxService vfxService = null)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _vfxService = vfxService;
        }

        public void Run()
        {
            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            System.Random rng = _worldState.Rng;

            // 1. Tick Wander timeouts (collect timed-out entities before removing MovingTag)
            _stopWanderScratch.Clear();
            foreach (ProtoEntity entity in _aspect.WanderingWolves)
            {
                ref WanderState wander = ref _aspect.WanderState.Get(entity);
                wander.Timeout -= dt;
                if (wander.Timeout <= 0f)
                {
                    _stopWanderScratch.Add(entity);
                }
            }

            for (int i = 0; i < _stopWanderScratch.Count; i++)
            {
                ProtoEntity entity = _stopWanderScratch[i];
                if (_aspect.MovingTag.Has(entity))
                {
                    _aspect.MovingTag.Del(entity);
                }
            }

            // 2. Enter IdleState for any wolf that just finished MoveOrder / Wander / Dodge / Rest
            _enterIdleScratch.Clear();
            foreach (ProtoEntity entity in _aspect.NewlyStoppedWolves)
            {
                _enterIdleScratch.Add(entity);
            }

            for (int i = 0; i < _enterIdleScratch.Count; i++)
            {
                EnterIdle(rng, in balance, _enterIdleScratch[i]);
            }

            // 3. Tick ambient Idle animations and schedule next autonomous activity (Wander or Rest)
            _toWanderScratch.Clear();
            _toRestScratch.Clear();
            float restChance = Mathf.Clamp01(balance.SatiatedIdleRestChance * IdleRestChanceFactor);

            foreach (ProtoEntity entity in _aspect.IdleWolves)
            {
                ref IdleState idle = ref _aspect.IdleState.Get(entity);
                TickIdleAmbientAnimation(entity, ref idle, dt, in balance, rng);

                idle.TimeUntilNextActivity -= dt;
                if (idle.TimeUntilNextActivity <= 0f)
                {
                    if (rng.NextDouble() < restChance)
                    {
                        _toRestScratch.Add(entity);
                    }
                    else
                    {
                        _toWanderScratch.Add(entity);
                    }
                }
            }

            // 4. Apply Idle -> Rest transitions outside iteration
            for (int i = 0; i < _toRestScratch.Count; i++)
            {
                ProtoEntity entity = _toRestScratch[i];
                WolfLocomotionEcsSystem.TryBeginStandUpIfLying(_aspect, entity);
            if (_aspect.IdleState.Has(entity)) _aspect.IdleState.Del(entity);

                ref RestState rest = ref _aspect.RestState.GetOrAdd(entity);
                rest.Phase = RestState.PhaseInitializing;
                rest.PhaseTimer = 0f;
                rest.RestTimer = NextRange(rng, Mathf.Max(2f, balance.RestDurationMin), Mathf.Max(4f, balance.RestDurationMax));
                rest.IsLyingDown = false;
                rest.RetreatPoint = _aspect.Position.Get(entity).Value;

                SetAmbientAnim(entity, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false);
            }

            // 5. Apply Idle -> Wander transitions outside iteration
            for (int i = 0; i < _toWanderScratch.Count; i++)
            {
                StartFreeWander(_toWanderScratch[i], in balance, rng);
            }
        }

        private void EnterIdle(System.Random rng, in WolfBalanceData balance, ProtoEntity entity)
        {
            bool wasMoveOrder = _aspect.MoveOrderTag.Has(entity);
            if (wasMoveOrder) _aspect.MoveOrderTag.Del(entity);
            if (_aspect.AttackMoveOrder.Has(entity)) _aspect.AttackMoveOrder.Del(entity);
            if (_aspect.WanderState.Has(entity)) _aspect.WanderState.Del(entity);
            if (_aspect.ObstacleDodgeTag.Has(entity)) _aspect.ObstacleDodgeTag.Del(entity);

            Vector3 currentPos = _aspect.Position.Get(entity).Value;
            if (wasMoveOrder || !_aspect.HomeAnchor.Has(entity))
            {
                ref HomeAnchor home = ref _aspect.HomeAnchor.GetOrAdd(entity);
                home.Origin = currentPos;
            }

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
            identity.PersonalSpaceScale = 1.0f;
            identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

            ref IdleState idle = ref _aspect.IdleState.Add(entity);
            idle.IsPostCommand = wasMoveOrder;
            idle.AnimPhase = IdleState.PhaseBaseWait;
            idle.LastVariantIndex = -1;

            if (wasMoveOrder)
            {
                float minDur = balance.PostCommandIdleMinDuration > 0.1f ? balance.PostCommandIdleMinDuration : 3.5f;
                float maxDur = Mathf.Max(minDur, balance.PostCommandIdleMaxDuration > 0.1f ? balance.PostCommandIdleMaxDuration : 8.5f);
                idle.TimeUntilNextActivity = NextRange(rng, minDur, maxDur);
                idle.AnimPhaseTimer = NextRange(rng, 0.35f, 2.25f);
            }
            else
            {
                float minDur = Mathf.Max(0.5f, balance.IdleMinDuration);
                float maxDur = Mathf.Max(minDur, balance.IdleMaxDuration);
                idle.TimeUntilNextActivity = NextRange(rng, minDur, maxDur);
                idle.AnimPhaseTimer = NextRange(rng, 0.55f, 2.85f);
            }

            SetAmbientAnim(entity, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false);
        }

        private void TickIdleAmbientAnimation(
            ProtoEntity entity,
            ref IdleState idle,
            float dt,
            in WolfBalanceData balance,
            System.Random rng)
        {
            // Reactive Alert-Stance hook (Phase 1.5b+):
            // When WolfLookAtEcsSystem detects a nearby threat (hunter / moving block / turnstile),
            // standing idle wolves lift smoothly from relaxed A Wait into Alert Notice so Aim-IK
            // tracks the threat naturally at full anatomical range without over-arching the neck.
            bool wantsAlert = false;
            WolfAttentionStimulus stimulus = WolfAttentionStimulus.None;
            if (_aspect.WolfLookState.Has(entity))
            {
                ref WolfLookState look = ref _aspect.WolfLookState.Get(entity);
                wantsAlert = look.WantsAlertStance;
                stimulus = look.StimulusKind;
            }

            bool isLying = idle.AnimPhase == IdleState.PhaseLieDownStart
                           || idle.AnimPhase == IdleState.PhaseLieDownLoop
                           || idle.AnimPhase == IdleState.PhaseLieDownEnd;

            if (wantsAlert && !isLying)
            {
                if (idle.AnimPhase != IdleState.PhaseAlertStance)
                {
                    idle.AnimPhase = IdleState.PhaseAlertStance;
                    idle.AnimPhaseTimer = 1.4f;
                    idle.TimeUntilNextActivity = Mathf.Max(idle.TimeUntilNextActivity, 1.8f);
                    int alertHash = stimulus == WolfAttentionStimulus.ThreatEnemy
                        ? GameConstants.AnimatorStates.Notice
                        : (rng.NextDouble() < 0.65 ? GameConstants.AnimatorStates.Notice : GameConstants.AnimatorStates.NoticeHearing);
                    SetAmbientAnim(entity, alertHash, 0.16f, true, false);
                }
                else
                {
                    idle.TimeUntilNextActivity = Mathf.Max(idle.TimeUntilNextActivity, 1.0f);
                }

                return;
            }

            if (idle.AnimPhase == IdleState.PhaseAlertStance)
            {
                idle.AnimPhase = IdleState.PhaseBaseWait;
                idle.AnimPhaseTimer = NextRange(rng, 1.0f, 2.5f);
                SetAmbientAnim(entity, GameConstants.AnimatorStates.Wait, 0.22f, false, false);
                return;
            }

            idle.AnimPhaseTimer -= dt;
            if (idle.AnimPhase == IdleState.PhaseDigSnow && _vfxService != null)
            {
                float prevT = idle.VfxElapsed % DigSnowCycleDuration;
                idle.VfxElapsed += dt;
                float currT = idle.VfxElapsed % DigSnowCycleDuration;
                bool hitLeftRake = prevT < DigSnowRakeLeftTime && currT >= DigSnowRakeLeftTime;
                bool hitRightRake = prevT < DigSnowRakeRightTime && currT >= DigSnowRakeRightTime;
                if (hitLeftRake || hitRightRake)
                {
                    Vector3 pos = _aspect.Position.Get(entity).Value;
                    Vector3 fwd = _aspect.Heading.Has(entity) ? _aspect.Heading.Get(entity).Forward : Vector3.forward;
                    Vector3 spray = (-fwd * 0.72f + Vector3.up * 0.68f).normalized;
                    _vfxService.SpawnSnowDustPuff(pos + fwd * 0.56f + Vector3.up * 0.14f, spray, 0.80f);
                }
            }

            if (idle.AnimPhaseTimer > 0f)
            {
                return;
            }

            if (idle.AnimPhase == IdleState.PhaseBaseWait)
            {
                float varietyChance = idle.IsPostCommand
                    ? Mathf.Max(PostCommandMinVarietyChance, balance.RandomIdleVariantChance)
                    : balance.RandomIdleVariantChance;

                if (rng.NextDouble() < varietyChance)
                {
                    // Phase 4: Winter snow digging (T4_Dig_Snow loop) & spontaneous snow shake (T3_ShakeOff_Snow)
                    float digChance = Mathf.Clamp01(balance.IdleDigSnowChance);
                    float minDig = balance.IdleDigSnowDurationMin > 0.2f ? balance.IdleDigSnowDurationMin : 2.15f;
                    float maxDig = Mathf.Max(minDig + 0.3f, balance.IdleDigSnowDurationMax > 0.2f ? balance.IdleDigSnowDurationMax : 3.30f);
                    if (digChance > 0.001f && idle.TimeUntilNextActivity > minDig + 0.55f && rng.NextDouble() < digChance)
                    {
                        idle.AnimPhase = IdleState.PhaseDigSnow;
                        idle.AnimPhaseTimer = NextRange(rng, minDig, maxDig);
                        idle.VfxElapsed = 0f;
                        SetAmbientAnim(entity, GameConstants.AnimatorStates.T4DigSnow, 0.16f, true, false);
                        return;
                    }

                    float shakeChance = Mathf.Clamp01(balance.IdleShakeOffSnowChance);
                    if (shakeChance > 0.001f && idle.TimeUntilNextActivity > ShakeOffSnowDuration + 0.35f && rng.NextDouble() < shakeChance)
                    {
                        idle.AnimPhase = IdleState.PhaseShakeSnow;
                        idle.AnimPhaseTimer = ShakeOffSnowDuration;
                        idle.VfxElapsed = 0f;
                        SetAmbientAnim(entity, GameConstants.AnimatorStates.T3ShakeOffSnow, 0.12f, true, false);
                        return;
                    }

                    if (idle.TimeUntilNextActivity > LieDownMinRemainingIdle && rng.NextDouble() < LieDownChance)
                    {
                        idle.AnimPhase = IdleState.PhaseLieDownStart;
                        idle.AnimPhaseTimer = NextRange(rng, 0.85f, 1.15f);
                        SetAmbientAnim(entity, GameConstants.AnimatorStates.WaitRandomEStart, balance.DefaultCrossFadeDuration, true, true);
                        return;
                    }

                    int nextIdx = PickNextVariantIndex(rng, idle.LastVariantIndex);
                    idle.LastVariantIndex = (sbyte)nextIdx;
                    idle.AnimPhase = IdleState.PhaseOneShotVariant;
                    idle.AnimPhaseTimer = NextRange(rng, 2.1f, 3.8f);
                    SetAmbientAnim(entity, OneShotWaitHashes[nextIdx], balance.DefaultCrossFadeDuration, true, false);
                    return;
                }

                idle.AnimPhaseTimer = NextRange(rng, 1.4f, 3.2f);
                return;
            }

            if (idle.AnimPhase == IdleState.PhaseLieDownStart)
            {
                idle.AnimPhase = IdleState.PhaseLieDownLoop;
                idle.AnimPhaseTimer = NextRange(rng, 2.2f, 4.8f);
                SetAmbientAnim(entity, GameConstants.AnimatorStates.WaitRandomELoop, balance.DefaultCrossFadeDuration, false, true);
                return;
            }

            if (idle.AnimPhase == IdleState.PhaseLieDownLoop)
            {
                idle.AnimPhase = IdleState.PhaseLieDownEnd;
                idle.AnimPhaseTimer = NextRange(rng, 0.85f, 1.15f);
                SetAmbientAnim(entity, GameConstants.AnimatorStates.WaitRandomEEnd, balance.DefaultCrossFadeDuration, true, false);
                return;
            }

            // Return to base Wait after OneShotVariant or LieDownEnd
            idle.AnimPhase = IdleState.PhaseBaseWait;
            idle.AnimPhaseTimer = NextRange(rng, 0.8f, 2.6f);
            SetAmbientAnim(entity, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false);
        }

        private void StartFreeWander(ProtoEntity entity, in WolfBalanceData balance, System.Random rng)
        {
            Vector3 selfPos = _aspect.Position.Get(entity).Value;
            Vector3 selfForward = _aspect.Heading.Has(entity) ? _aspect.Heading.Get(entity).Forward : Vector3.forward;
            selfForward.y = 0f;
            if (selfForward.sqrMagnitude < 0.01f)
            {
                selfForward = Vector3.forward;
            }
            else
            {
                selfForward.Normalize();
            }

            Vector3 anchor = _aspect.HomeAnchor.Has(entity) ? _aspect.HomeAnchor.Get(entity).Origin : selfPos;
            float patrolRadius = Mathf.Max(2.5f, balance.PatrolRadius);

            Vector3 toAnchor = anchor - selfPos;
            toAnchor.y = 0f;
            float distFromAnchor = toAnchor.magnitude;
            bool farFromAnchor = distFromAnchor > patrolRadius * 0.78f;

            // Natural forward-biased wandering: wolves stroll toward what is in front of their eyes
            // instead of randomly snapping 180 deg behind themselves every few seconds!
            Vector3 preferredDir = selfForward;
            if (farFromAnchor && distFromAnchor > 0.1f)
            {
                Vector3 homeDir = toAnchor / distFromAnchor;
                // Blend gently toward HomeAnchor while still favoring forward arc
                Vector3 blended = selfForward * 0.45f + homeDir * 0.55f;
                preferredDir = blended.sqrMagnitude > 0.01f ? blended.normalized : homeDir;
            }

            float baseYawRad = Mathf.Atan2(preferredDir.x, preferredDir.z);
            float coneDeg = Mathf.Clamp(
                balance.WanderForwardConeDeg > 5f ? balance.WanderForwardConeDeg : DefaultWanderForwardConeDeg,
                25f,
                180f);
            float forwardConeHalfRad = coneDeg * Mathf.Deg2Rad;
            float wideConeHalfRad = Mathf.Min(180f, coneDeg + 30f) * Mathf.Deg2Rad;
            Vector3 chosenPoint = selfPos;
            bool found = false;

            for (int attempt = 0; attempt < WanderCandidateAttempts; attempt++)
            {
                float candidateYaw;
                if (attempt < 3)
                {
                    // First 3 attempts: calm forward cone (+/- WanderForwardConeDeg)
                    candidateYaw = baseYawRad + ((float)rng.NextDouble() * 2f - 1f) * forwardConeHalfRad;
                }
                else if (attempt < 5)
                {
                    // Next 2 attempts: wider side cone if facing a wall
                    candidateYaw = baseYawRad + ((float)rng.NextDouble() * 2f - 1f) * wideConeHalfRad;
                }
                else
                {
                    // Last fallback only if boxed into a dead-end corner
                    candidateYaw = (float)(rng.NextDouble() * Math.PI * 2.0);
                }

                float minStep = Mathf.Min(patrolRadius * 0.35f, 3.0f);
                float maxStep = Mathf.Min(patrolRadius * 0.85f, 9.5f);
                float dist = NextRange(rng, Mathf.Max(2.0f, minStep), Mathf.Max(3.5f, maxStep));
                Vector3 candidate = selfPos + new Vector3(Mathf.Sin(candidateYaw) * dist, 0f, Mathf.Cos(candidateYaw) * dist);

                // Keep candidate inside soft patrol radius around HomeAnchor
                Vector3 fromAnchor = candidate - anchor;
                fromAnchor.y = 0f;
                if (fromAnchor.magnitude > patrolRadius)
                {
                    candidate = anchor + fromAnchor.normalized * (patrolRadius * 0.88f);
                }

                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 3.0f, NavMesh.AllAreas))
                {
                    continue;
                }

                Vector3 snapped = NavMeshQueryHelper.PullAwayFromNavMeshEdge(hit.position, 0.75f);
                // Keep free wander strictly along clean line-of-sight so wolves never bump maze walls while strolling
                if (NavMesh.Raycast(selfPos, snapped, out NavMeshHit wallHit, NavMesh.AllAreas))
                {
                    snapped = Vector3.Lerp(selfPos, wallHit.position, 0.75f);
                    if (!NavMesh.SamplePosition(snapped, out NavMeshHit safeHit, 1.5f, NavMesh.AllAreas))
                    {
                        continue;
                    }

                    snapped = safeHit.position;
                }

                Vector3 delta = snapped - selfPos;
                delta.y = 0f;
                if (delta.sqrMagnitude >= MinWanderDistSqr)
                {
                    chosenPoint = snapped;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                // Nowhere clean to stroll right now -> stay in Idle for another short interval
                ref IdleState idle = ref _aspect.IdleState.Get(entity);
                idle.TimeUntilNextActivity = NextRange(rng, 1.5f, 3.5f);
                return;
            }

            WolfLocomotionEcsSystem.TryBeginStandUpIfLying(_aspect, entity);
            if (_aspect.IdleState.Has(entity)) _aspect.IdleState.Del(entity);

            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
            float walkSpeed = Mathf.Max(0.8f, balance.PatrolWalkSpeed) * identity.SpeedMultiplier;
            float travelDist = Vector3.Distance(selfPos, chosenPoint);

            ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
            intent.Destination = chosenPoint;
            intent.GroupTargetCenter = chosenPoint;
            intent.StoppingDistance = Mathf.Max(0.35f, balance.PatrolArrivalThreshold * 0.65f);
            intent.DesiredSpeed = walkSpeed;
            intent.FlowFieldId = FlowFieldCache.InvalidFieldId; // Local stroll: never pollutes global 8-slot FlowFieldCache!
            intent.IsSprint = false;
            intent.ClosestDistToGoal = float.MaxValue;
            intent.ReactionDelay = 0f;

            ref SteeringState steer = ref _aspect.SteeringState.Get(entity);
            steer.IsPivotingInPlace = false;
            steer.LockedPivotSign = 0f;
            steer.SmoothedPathDir = Vector3.zero;
            steer.EscapeTimer = 0f;
            steer.StuckProgressTimer = 0f;
            steer.LastProgressPos = selfPos;

            SetAmbientAnim(entity, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false);

            ref WanderState wander = ref _aspect.WanderState.GetOrAdd(entity);
            wander.Timeout = Mathf.Max(7.0f, (travelDist / walkSpeed) * 2.5f + 3.0f);
            _aspect.MovingTag.GetOrAdd(entity);
        }

        private void SetAmbientAnim(ProtoEntity entity, int stateHash, float fadeDuration, bool forceRestart, bool isLyingPose)
        {
            ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(entity);
            amb.StateHash = stateHash;
            amb.CrossFadeDuration = fadeDuration;
            amb.StartTimeOffsetSeconds = 0f;
            amb.ForceRestart = forceRestart;
            amb.IsLyingPose = isLyingPose;
            amb.ClampHorizontalMotion = false;
            amb.Revision++;
        }

        private static int PickNextVariantIndex(System.Random rng, sbyte lastIndex)
        {
            int count = OneShotWaitHashes.Length;
            int idx = rng.Next(count);
            if (idx == lastIndex && count > 1)
            {
                idx = (idx + 1 + rng.Next(count - 1)) % count;
            }

            return idx;
        }

        private static float NextRange(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * Mathf.Max(0f, max - min);
        }
    }
}
