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
    /// Pure idiomatic ECS Rest &amp; Sleep system (Layer 4, 1-to-1 feel with OOP WolfRestState + social pack parting).
    /// Iterates strictly over It.Inc&lt;WolfTag, RestState, Position&gt;() -> 0 CPU iterations when nobody is resting!
    /// - SteppingAway: picks a quiet NavMesh spot away from the crowd (6 candidates), temporarily yields while walking there.
    /// - Settling -&gt; Resting: curls up into Wait_Random_D (sleep) and sets YieldResistance = 0.90f, PersonalSpaceScale = 1.35f
    ///   so CrowdSteeringEcsSystem automatically parts the pack politely around sleeping wolves!
    /// Zero GC allocations.
    /// </summary>
    public sealed class WolfRestEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const int RetreatCandidateSamples = 6;
        private const float RetreatArrivalStoppingDist = 0.75f;
        private const float CrowdCheckRadius = 3.0f;
        private const float CrowdCheckRadiusSqr = CrowdCheckRadius * CrowdCheckRadius;
        private const float WalkAwayYieldResistance = 0.15f;
        private const float SleepingYieldResistance = 0.90f;
        private const float SleepingPersonalSpaceScale = 1.45f;
        private const float LieDownCurlDurationSeconds = 2.333f;
        private const float SleepDStartOffsetSeconds = 18.8f; // Exact Wait_Random_D frame 471 (Sleep_D471) from manifest
        private const float StretchAfterSleepDurationSeconds = 4.200f;
        private const float ShakeOffSnowDurationSeconds = 1.467f;
        private const float AlphaBaseYieldResistance = 0.35f;
        private const int InitialPosBufferCapacity = 512;

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PackVfxService _vfxService;

        private readonly List<ProtoEntity> _startMoveScratch = new List<ProtoEntity>(64);
        private readonly List<ProtoEntity> _stopMoveScratch = new List<ProtoEntity>(64);
        private readonly List<ProtoEntity> _finishRestScratch = new List<ProtoEntity>(64);
        private Vector3[] _wolfPositions = new Vector3[InitialPosBufferCapacity];

        public WolfRestEcsSystem(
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
            if (_aspect.RestState.Len() == 0)
            {
                return;
            }

            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            System.Random rng = _worldState.Rng;

            _startMoveScratch.Clear();
            _stopMoveScratch.Clear();
            _finishRestScratch.Clear();

            int activeWolfCount = -1; // Lazily snapshotted ONLY if at least one wolf is initializing a retreat

            foreach (ProtoEntity entity in _aspect.RestingWolves)
            {
                ref RestState rest = ref _aspect.RestState.Get(entity);
                Vector3 selfPos = _aspect.Position.Get(entity).Value;

                if (rest.Phase == RestState.PhaseInitializing)
                {
                    if (activeWolfCount < 0)
                    {
                        activeWolfCount = SnapshotAllWolfPositions();
                    }

                    Vector3 retreatPoint = ChooseQuietRetreatPoint(
                        selfPos,
                        rest.HasRetreatFromPos,
                        rest.RetreatFromPos,
                        activeWolfCount,
                        in balance,
                        rng);
                    rest.RetreatPoint = retreatPoint;

                    float walkSpeed = Mathf.Max(1.0f, balance.PatrolWalkSpeed);
                    float retreatDist = Vector3.Distance(selfPos, retreatPoint);
                    rest.PhaseTimer = Mathf.Max(6.0f, (retreatDist / walkSpeed) * 2.2f + 2.5f);
                    rest.Phase = RestState.PhaseSteppingAway;

                    ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
                    identity.PersonalSpaceScale = 1.0f;
                    identity.YieldResistance = WalkAwayYieldResistance;

                    ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                    intent.Destination = retreatPoint;
                    intent.GroupTargetCenter = retreatPoint;
                    intent.StoppingDistance = RetreatArrivalStoppingDist;
                    intent.DesiredSpeed = walkSpeed * NextRange(rng, 1.04f, 1.18f) * identity.SpeedMultiplier;
                    intent.FlowFieldId = FlowFieldCache.InvalidFieldId;
                    intent.IsSprint = false;
                    intent.ClosestDistToGoal = float.MaxValue;

                    ref SteeringState steer = ref _aspect.SteeringState.Get(entity);
                    steer.IsPivotingInPlace = false;
                    steer.LockedPivotSign = 0f;
                    steer.SmoothedPathDir = Vector3.zero;
                    steer.EscapeTimer = 0f;
                    steer.StuckProgressTimer = 0f;
                    steer.LastProgressPos = selfPos;

                    _startMoveScratch.Add(entity);
                    continue;
                }

                if (rest.Phase == RestState.PhaseSteppingAway)
                {
                    rest.PhaseTimer -= dt;
                    bool isMoving = _aspect.MovingTag.Has(entity);
                    Vector3 toPoint = rest.RetreatPoint - selfPos;
                    toPoint.y = 0f;
                    bool arrived = !isMoving
                                   || toPoint.sqrMagnitude <= (RetreatArrivalStoppingDist + 0.25f) * (RetreatArrivalStoppingDist + 0.25f)
                                   || rest.PhaseTimer <= 0f;

                    if (arrived)
                    {
                        if (isMoving)
                        {
                            _stopMoveScratch.Add(entity);
                        }

                        ref HomeAnchor home = ref _aspect.HomeAnchor.GetOrAdd(entity);
                        home.Origin = selfPos;

                        rest.Phase = RestState.PhaseSettling;
                        rest.PhaseTimer = NextRange(rng, 0.20f, 0.85f);
                        SetAmbientAnim(entity, GameConstants.AnimatorStates.Wait, 0.14f, false, false);
                    }

                    continue;
                }

                if (rest.Phase == RestState.PhaseSettling)
                {
                    rest.PhaseTimer -= dt;
                    if (rest.PhaseTimer <= 0f)
                    {
                        float lieChance = Mathf.Clamp01(balance.SatiatedRestLieDownChance);
                        rest.IsLyingDown = rng.NextDouble() < lieChance;

                        // Anchor resting wolf so the pack naturally parts around them instead of trampling!
                        ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
                        identity.PersonalSpaceScale = SleepingPersonalSpaceScale;
                        identity.YieldResistance = SleepingYieldResistance;

                        if (rest.IsLyingDown)
                        {
                            // Phase 4 Step 1: T4_LieDown_Curl_St (2.333s, A Wait -> Sleep_D471)
                            rest.Phase = RestState.PhaseLyingDown;
                            rest.PhaseTimer = LieDownCurlDurationSeconds;
                            float minSleep = balance.SleepCurlDurationMin > 0.5f ? balance.SleepCurlDurationMin : 10.0f;
                            float maxSleep = Mathf.Max(minSleep + 1.0f, balance.SleepCurlDurationMax > 0.5f ? balance.SleepCurlDurationMax : 15.0f);
                            rest.RestTimer = NextRange(rng, minSleep, maxSleep);
                            SetAmbientAnim(entity, GameConstants.AnimatorStates.T4LieDownCurlStart, 0.14f, true, true, 0f, true, 0.14f);
                        }
                        else
                        {
                            rest.Phase = RestState.PhaseResting;
                            SetAmbientAnim(entity, GameConstants.AnimatorStates.Wait, 0.15f, false, false);
                        }
                    }

                    continue;
                }

                if (rest.Phase == RestState.PhaseLyingDown)
                {
                    rest.PhaseTimer -= dt;
                    if (rest.PhaseTimer <= 0f)
                    {
                        // Phase 4 Step 2: Enter Wait_Random_D directly at Sleep_D471 (18.8s) with Waist pinned
                        // so transitioning into T3_Stretch_AfterSleep (Waist ~0.02m) produces zero positional shift!
                        rest.Phase = RestState.PhaseResting;
                        SetAmbientAnim(entity, GameConstants.AnimatorStates.WaitRandomD, 0.18f, true, true, SleepDStartOffsetSeconds, true, 0.08f);
                    }

                    continue;
                }

                if (rest.Phase == RestState.PhaseResting)
                {
                    rest.RestTimer -= dt;
                    if (rest.RestTimer <= 0f)
                    {
                        if (rest.IsLyingDown)
                        {
                            // Phase 4 Step 3: T3_Stretch_AfterSleep (4.20s, Sleep_D501 -> A Wait)
                            rest.Phase = RestState.PhaseWakingUp;
                            rest.PhaseTimer = StretchAfterSleepDurationSeconds;
                            SetAmbientAnim(entity, GameConstants.AnimatorStates.T3StretchAfterSleep, 0.18f, true, false, 0f, true, 0.16f);
                        }
                        else
                        {
                            FinishRest(entity, in balance);
                        }
                    }

                    continue;
                }

                if (rest.Phase == RestState.PhaseWakingUp)
                {
                    rest.PhaseTimer -= dt;
                    if (rest.PhaseTimer <= 0f)
                    {
                        float shakeChance = Mathf.Clamp01(balance.PostSleepShakeChance);
                        if (rng.NextDouble() < shakeChance)
                        {
                            // Phase 4 Step 4: Pose-matched T3_ShakeOff_Snow (1.467s, A Wait -> A Wait) + snow puff!
                            rest.Phase = RestState.PhasePostWakeShake;
                            rest.PhaseTimer = ShakeOffSnowDurationSeconds;
                            rest.ShakeVfxSpawned = false;
                            SetAmbientAnim(entity, GameConstants.AnimatorStates.T3ShakeOffSnow, 0.10f, true, false);
                        }
                        else
                        {
                            FinishRest(entity, in balance);
                        }
                    }

                    continue;
                }

                // PhasePostWakeShake (clean fur shake animation without dirtying the snow underneath)
                rest.PhaseTimer -= dt;
                if (rest.PhaseTimer <= 0f)
                {
                    FinishRest(entity, in balance);
                }
            }

            // Apply structural changes strictly outside iteration
            for (int i = 0; i < _startMoveScratch.Count; i++)
            {
                _aspect.MovingTag.GetOrAdd(_startMoveScratch[i]);
            }

            for (int i = 0; i < _stopMoveScratch.Count; i++)
            {
                ProtoEntity entity = _stopMoveScratch[i];
                if (_aspect.MovingTag.Has(entity)) _aspect.MovingTag.Del(entity);
            }

            for (int i = 0; i < _finishRestScratch.Count; i++)
            {
                ProtoEntity entity = _finishRestScratch[i];
                if (_aspect.RestState.Has(entity)) _aspect.RestState.Del(entity);
            }
        }

        private int SnapshotAllWolfPositions()
        {
            int count = 0;
            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                if (count >= _wolfPositions.Length)
                {
                    Array.Resize(ref _wolfPositions, _wolfPositions.Length * 2);
                }

                _wolfPositions[count++] = _aspect.Position.Get(entity).Value;
            }

            return count;
        }

        private Vector3 ChooseQuietRetreatPoint(
            Vector3 selfPos,
            bool hasRetreatFromPos,
            Vector3 retreatFromPos,
            int wolfCount,
            in WolfBalanceData balance,
            System.Random rng)
        {
            float baseDistance = Mathf.Max(4.0f, balance.RestRetreatDistance);
            float baseAngle;
            if (hasRetreatFromPos)
            {
                Vector3 away = selfPos - retreatFromPos;
                away.y = 0f;
                baseAngle = away.sqrMagnitude > 0.01f
                    ? Mathf.Atan2(away.z, away.x)
                    : (float)(rng.NextDouble() * Math.PI * 2.0);
            }
            else
            {
                baseAngle = (float)(rng.NextDouble() * Math.PI * 2.0);
            }

            Vector3 bestPoint = selfPos;
            float bestScore = float.NegativeInfinity;

            for (int i = 0; i < RetreatCandidateSamples; i++)
            {
                // When retreating from food/combat, bias samples into the outward 150-deg cone away from the target!
                float angle = hasRetreatFromPos
                    ? baseAngle + NextRange(rng, -1.25f, 1.25f)
                    : baseAngle + (Mathf.PI * 2f * i) / RetreatCandidateSamples + NextRange(rng, -0.35f, 0.35f);
                float dist = baseDistance * NextRange(rng, 0.85f, 1.35f);
                Vector3 desired = selfPos + new Vector3(Mathf.Cos(angle) * dist, 0f, Mathf.Sin(angle) * dist);

                if (!NavMesh.SamplePosition(desired, out NavMeshHit hit, 3.5f, NavMesh.AllAreas))
                {
                    continue;
                }

                Vector3 candidate = NavMeshQueryHelper.PullAwayFromNavMeshEdge(hit.position, 0.95f);
                if (NavMesh.Raycast(selfPos, candidate, out NavMeshHit wallHit, NavMesh.AllAreas))
                {
                    candidate = Vector3.Lerp(selfPos, wallHit.position, 0.78f);
                    if (!NavMesh.SamplePosition(candidate, out NavMeshHit safeHit, 1.8f, NavMesh.AllAreas))
                    {
                        continue;
                    }

                    candidate = safeHit.position;
                }

                Vector3 delta = candidate - selfPos;
                delta.y = 0f;
                float movedDist = delta.magnitude;

                int crowdCount = CountNearbyWolves(candidate, wolfCount);
                float score = movedDist * 1.15f - crowdCount * 4.2f;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPoint = candidate;
                }
            }

            return bestPoint;
        }

        private int CountNearbyWolves(Vector3 point, int wolfCount)
        {
            int count = 0;
            for (int i = 0; i < wolfCount; i++)
            {
                Vector3 p = _wolfPositions[i];
                float dx = p.x - point.x;
                float dz = p.z - point.z;
                if (dx * dx + dz * dz <= CrowdCheckRadiusSqr)
                {
                    count++;
                }
            }

            return count;
        }

        private void FinishRest(ProtoEntity entity, in WolfBalanceData balance)
        {
            ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
            identity.PersonalSpaceScale = 1.0f;
            identity.YieldResistance = identity.IsAlpha ? AlphaBaseYieldResistance : 0.0f;
            SetAmbientAnim(entity, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false);
            _finishRestScratch.Add(entity);
        }

        private void SetAmbientAnim(
            ProtoEntity entity,
            int stateHash,
            float fadeDuration,
            bool forceRestart,
            bool isLyingPose,
            float startTimeOffsetSeconds = 0f,
            bool clampHorizontalMotion = false,
            float maxHorizontalOffset = 0.25f)
        {
            ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(entity);
            amb.StateHash = stateHash;
            amb.CrossFadeDuration = fadeDuration;
            amb.StartTimeOffsetSeconds = startTimeOffsetSeconds;
            amb.ForceRestart = forceRestart;
            amb.IsLyingPose = isLyingPose;
            amb.ClampHorizontalMotion = clampHorizontalMotion;
            amb.MaxHorizontalOffset = maxHorizontalOffset;
            amb.Revision++;
        }

        private static float NextRange(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * Mathf.Max(0f, max - min);
        }
    }
}
