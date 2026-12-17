using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Smart ranged Cowboy Hunter AI &amp; shooting system in pure zero-GC ECS (P0.1):
    /// - Uses NavMeshAgent on HunterEcsView (only 1-6 individual hunters) so they cleanly navigate around carved
    ///   moving blocks, rotating turnstile blades, and maze walls without getting stuck!
    /// - Explicit stationary Aim-then-Shoot phase (ModeAiming): stops moving, turns face-to-target (&lt;= 10 deg),
    ///   locks aim briefly (0.16 s), syncs rotation BEFORE firing so muzzle flash &amp; tracer align 100% with the rifle barrel,
    ///   then performs a crisp recoil step-back (Run_Back)! Never shoots from the back or on the run.
    /// </summary>
    public sealed class HunterAiAndCombatEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float CorneredRadiusMeters = 3.6f;
        private const float ChaseThreatRadiusMeters = 11.5f;
        private const float PortalEscapeRadiusMeters = 2.4f;
        private const float FleeHpThresholdRatio = 0.45f;
        private const int FleeChaseWolfCount = 3;
        private const float FacingTurnSpeedDegPerSec = 540f;
        private const float AimLockMinSeconds = 0.16f;
        private const float AimMaxDurationSeconds = 0.75f;
        private const float AimAlignedAngleDeg = 10f;
        private const float RecoilStepDurationSeconds = 0.20f;
        private const float RecoilStepBackSpeed = 2.15f;
        private const float BaseRunAnimRefSpeed = 4.4f;
        private const float BaseBackpedalAnimRefSpeed = 2.6f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldWorldMap _worldMap;
        private readonly List<ProtoEntity> _escapedHuntersScratch = new List<ProtoEntity>(16);

        private ProtoWorld _world;

        public HunterAiAndCombatEcsSystem(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldWorldMap worldMap)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _worldMap = worldMap ?? throw new ArgumentNullException(nameof(worldMap));
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            if (_aspect.EnemyTag.Len() == 0)
            {
                return;
            }

            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            ref readonly WorldTargetsBalanceData cfg = ref _balanceService.WorldTargets;

            float moveSpeed = Mathf.Max(1.5f, cfg.HunterMoveSpeed);
            float backpedalSpeed = Mathf.Max(1.0f, cfg.HunterBackpedalSpeed);
            float shootRange = Mathf.Max(5.0f, cfg.HunterShootRange);
            float kiteDist = Mathf.Clamp(cfg.HunterKiteDistance, 4.0f, shootRange - 1.0f);
            float fireCooldown = Mathf.Max(0.25f, cfg.HunterFireCooldown);

            _escapedHuntersScratch.Clear();

            foreach (ProtoEntity hunter in _aspect.LivingHunters)
            {
                ref Position pos = ref _aspect.Position.Get(hunter);
                ref Heading heading = ref _aspect.Heading.Get(hunter);
                ref EnemyHealth health = ref _aspect.EnemyHealth.Get(hunter);
                ref HunterAiState ai = ref _aspect.HunterAiState.Get(hunter);
                AttackTargetView baseView = _aspect.EnemyViewRef.Get(hunter).View;
                HunterEcsView hunterView = baseView as HunterEcsView;

                // Read authoritative NavMeshAgent position back into ECS Position component
                if (hunterView != null && hunterView.HasActiveNavAgent)
                {
                    pos.Value = hunterView.transform.position;
                }

                if (ai.FireCooldown > 0f) ai.FireCooldown -= dt;
                if (ai.DamageFlinchTimer > 0f) ai.DamageFlinchTimer -= dt;
                if (ai.RecoilStepTimer > 0f) ai.RecoilStepTimer -= dt;

                // 1. Scan living wolves (0 allocations)
                bool foundWolf = FindWolfThreats(
                    pos.Value,
                    out ProtoEntity nearestWolf,
                    out Vector3 nearestWolfPos,
                    out float nearestDist,
                    out int wolvesChasing,
                    out int wolvesCornering);

                float hpRatio = health.Max > 0.01f ? (health.Current / health.Max) : 1f;
                int desiredAnim = HunterEcsView.AnimIdleGun;
                float animSpeed = 1.0f;

                // 2. Stationary Recoil Step-Back right after firing (short crisp Run_Back)
                if (ai.RecoilStepTimer > 0f)
                {
                    if (hunterView != null)
                    {
                        hunterView.StopNav();
                        hunterView.ApplyNavRecoilOffset(-heading.Forward * (RecoilStepBackSpeed * dt));
                        pos.Value = hunterView.transform.position;
                    }

                    desiredAnim = HunterEcsView.AnimRunBack;
                    animSpeed = RecoilStepBackSpeed / BaseBackpedalAnimRefSpeed;
                    PushViewState(hunterView, baseView, ref pos, in heading, ref ai, desiredAnim, animSpeed);
                    continue;
                }

                // 3. Dedicated Stationary Aim-then-Shoot Phase (NEVER fires from back or on the run!)
                if (ai.Mode == HunterAiState.ModeAiming)
                {
                    if (hunterView != null) hunterView.StopNav();
                    ai.AimTimer += dt;

                    bool targetValid = ai.AimTarget.TryUnpack(_world, out ProtoEntity aimedWolf)
                        && _aspect.WolfTag.Has(aimedWolf)
                        && !_aspect.DeadWolfState.Has(aimedWolf);

                    if (!targetValid || ai.AimTimer > AimMaxDurationSeconds)
                    {
                        ai.Mode = HunterAiState.ModeHunting;
                    }
                    else
                    {
                        Vector3 aimedPos = _aspect.Position.Get(aimedWolf).Value;
                        Vector3 toAimed = aimedPos - pos.Value;
                        toAimed.y = 0f;
                        float aimedDist = toAimed.magnitude;

                        if (aimedDist > shootRange + 2.0f || !HasCleanShotLine(pos.Value, aimedPos))
                        {
                            ai.Mode = HunterAiState.ModeHunting;
                        }
                        else
                        {
                            RotateHeadingTowards(ref heading, toAimed, dt);
                            if (hunterView != null)
                            {
                                // Sync rotation BEFORE checking alignment & firing so MuzzleWorldPosition is 100% exact!
                                hunterView.SyncRotationOnly(Quaternion.Euler(0f, heading.YawDeg, 0f));
                            }

                            float angleToTarget = toAimed.sqrMagnitude > 0.001f
                                ? Vector3.Angle(heading.Forward, toAimed.normalized)
                                : 0f;

                            if (angleToTarget <= AimAlignedAngleDeg && ai.AimTimer >= AimLockMinSeconds)
                            {
                                FireAtWolf(hunter, aimedWolf, pos.Value, aimedPos, hunterView, in cfg);
                                ai.FireCooldown = wolvesCornering >= 1 ? fireCooldown * 0.78f : fireCooldown;
                                ai.RecoilStepTimer = RecoilStepDurationSeconds;
                                ai.Mode = HunterAiState.ModeHunting;
                                desiredAnim = HunterEcsView.AnimRunBack;
                            }
                            else
                            {
                                desiredAnim = HunterEcsView.AnimIdleGun;
                            }

                            PushViewState(hunterView, baseView, ref pos, in heading, ref ai, desiredAnim, 1.0f);
                            continue;
                        }
                    }
                }

                // 4. Decide tactical mode cleanly
                if (!foundWolf)
                {
                    ai.Mode = HunterAiState.ModeHunting;
                }
                else if (wolvesCornering >= 1)
                {
                    ai.Mode = HunterAiState.ModeCornered;
                }
                else if (hpRatio < FleeHpThresholdRatio || wolvesChasing >= FleeChaseWolfCount)
                {
                    ai.Mode = HunterAiState.ModeFleeingToPortal;
                }
                else if (nearestDist < kiteDist)
                {
                    ai.Mode = HunterAiState.ModeKiting;
                }
                else
                {
                    ai.Mode = HunterAiState.ModeHunting;
                }

                // 5. Enter Stationary Aiming when ready to fire (in Hunting, Kiting, or Cornered!)
                if (foundWolf
                    && ai.Mode != HunterAiState.ModeFleeingToPortal
                    && ai.FireCooldown <= 0f
                    && nearestDist <= shootRange
                    && HasCleanShotLine(pos.Value, nearestWolfPos))
                {
                    if (hunterView != null) hunterView.StopNav();
                    ai.Mode = HunterAiState.ModeAiming;
                    ai.AimTarget = _world.PackEntity(nearestWolf);
                    ai.AimTimer = 0f;
                    Vector3 toTarget = nearestWolfPos - pos.Value;
                    toTarget.y = 0f;
                    RotateHeadingTowards(ref heading, toTarget, dt);
                    PushViewState(hunterView, baseView, ref pos, in heading, ref ai, HunterEcsView.AnimIdleGun, 1.0f);
                    continue;
                }

                // 6. Execute tactical movement via NavMeshAgent (smartly routes through turnstiles & around blocks!)
                if (ai.Mode == HunterAiState.ModeFleeingToPortal)
                {
                    Vector3 nearestPortal = FindNearestPortal(pos.Value);
                    ai.PortalPosition = nearestPortal;
                    Vector3 toPortal = nearestPortal - pos.Value;
                    toPortal.y = 0f;
                    if (toPortal.sqrMagnitude <= PortalEscapeRadiusMeters * PortalEscapeRadiusMeters)
                    {
                        _escapedHuntersScratch.Add(hunter);
                        continue;
                    }

                    float fleeSpeed = moveSpeed * 1.15f;
                    if (hunterView != null && hunterView.HasActiveNavAgent)
                    {
                        hunterView.CommandNavMove(nearestPortal, fleeSpeed, dt);
                        Vector3 navVel = hunterView.GetNavVelocity();
                        navVel.y = 0f;
                        if (navVel.sqrMagnitude > 0.09f)
                        {
                            RotateHeadingTowards(ref heading, navVel, dt);
                            desiredAnim = HunterEcsView.AnimRunFront;
                            animSpeed = Mathf.Clamp(navVel.magnitude / BaseRunAnimRefSpeed, 0.50f, 1.85f);
                        }
                    }
                }
                else if (ai.Mode == HunterAiState.ModeCornered && foundWolf)
                {
                    if (hunterView != null) hunterView.StopNav();
                    Vector3 toWolf = nearestWolfPos - pos.Value;
                    toWolf.y = 0f;
                    RotateHeadingTowards(ref heading, toWolf, dt);
                    desiredAnim = HunterEcsView.AnimIdleGun;
                }
                else if (ai.Mode == HunterAiState.ModeKiting && foundWolf)
                {
                    Vector3 toWolf = nearestWolfPos - pos.Value;
                    toWolf.y = 0f;
                    RotateHeadingTowards(ref heading, toWolf, dt);

                    Vector3 nearestPortal = FindNearestPortal(pos.Value);
                    Vector3 awayFromWolf = toWolf.sqrMagnitude > 0.001f ? -toWolf.normalized : -heading.Forward;
                    Vector3 toPortal = nearestPortal - pos.Value;
                    toPortal.y = 0f;
                    Vector3 kiteDir = toPortal.sqrMagnitude > 1.0f
                        ? (awayFromWolf * 0.72f + toPortal.normalized * 0.28f).normalized
                        : awayFromWolf;

                    Vector3 kiteTarget = pos.Value + kiteDir * 4.5f;
                    if (NavMesh.SamplePosition(kiteTarget, out NavMeshHit hit, 3.5f, NavMesh.AllAreas))
                    {
                        kiteTarget = hit.position;
                    }

                    if (hunterView != null && hunterView.HasActiveNavAgent)
                    {
                        hunterView.CommandNavMove(kiteTarget, backpedalSpeed, dt);
                        Vector3 navVel = hunterView.GetNavVelocity();
                        navVel.y = 0f;
                        if (navVel.sqrMagnitude > 0.09f)
                        {
                            desiredAnim = HunterEcsView.AnimRunBack;
                            animSpeed = Mathf.Clamp(navVel.magnitude / BaseBackpedalAnimRefSpeed, 0.50f, 1.75f);
                        }
                    }
                }
                else if (foundWolf)
                {
                    // ModeHunting: approach until comfortably inside shoot range, then stand ready in Idle_Gun
                    Vector3 toWolf = nearestWolfPos - pos.Value;
                    toWolf.y = 0f;
                    bool inRange = nearestDist <= shootRange && HasCleanShotLine(pos.Value, nearestWolfPos);

                    if (!inRange || nearestDist > shootRange * 0.86f)
                    {
                        if (hunterView != null && hunterView.HasActiveNavAgent)
                        {
                            hunterView.CommandNavMove(nearestWolfPos, moveSpeed, dt);
                            Vector3 navVel = hunterView.GetNavVelocity();
                            navVel.y = 0f;
                            if (navVel.sqrMagnitude > 0.09f)
                            {
                                RotateHeadingTowards(ref heading, navVel, dt);
                                desiredAnim = HunterEcsView.AnimRunFront;
                                animSpeed = Mathf.Clamp(navVel.magnitude / BaseRunAnimRefSpeed, 0.50f, 1.85f);
                            }
                        }
                    }
                    else
                    {
                        if (hunterView != null) hunterView.StopNav();
                        RotateHeadingTowards(ref heading, toWolf, dt);
                        desiredAnim = HunterEcsView.AnimIdleGun;
                    }
                }
                else
                {
                    if (hunterView != null) hunterView.StopNav();
                    desiredAnim = HunterEcsView.AnimIdleGun;
                }

                PushViewState(hunterView, baseView, ref pos, in heading, ref ai, desiredAnim, animSpeed);
            }

            // Despawn hunters that safely escaped through the nearest portal
            for (int i = 0; i < _escapedHuntersScratch.Count; i++)
            {
                ProtoEntity hunter = _escapedHuntersScratch[i];
                if (_aspect.EnemyViewRef.Has(hunter))
                {
                    ref EnemyViewRef viewRef = ref _aspect.EnemyViewRef.Get(hunter);
                    if (viewRef.View != null)
                    {
                        _worldState.AttackTargetPool.Despawn(viewRef.View);
                        viewRef.View = null;
                    }
                }

                _world.DelEntity(hunter);
            }

            if (_escapedHuntersScratch.Count > 0)
            {
                _worldState.ActiveEnemies = _aspect.EnemyTag.Len() - _aspect.DeadEnemyState.Len();
            }
        }

        private static void PushViewState(
            HunterEcsView hunterView,
            AttackTargetView baseView,
            ref Position pos,
            in Heading heading,
            ref HunterAiState ai,
            int desiredAnim,
            float animSpeed)
        {
            if (ai.DamageFlinchTimer > 0f && ai.Mode != HunterAiState.ModeAiming)
            {
                desiredAnim = HunterEcsView.AnimRunDamage;
                animSpeed = 1.0f;
            }

            if (desiredAnim != ai.AnimHash)
            {
                ai.AnimHash = desiredAnim;
                ai.AnimForceRestart = false;
                ai.AnimRevision++;
            }

            if (hunterView != null)
            {
                hunterView.SyncRotationOnly(Quaternion.Euler(0f, heading.YawDeg, 0f));
                hunterView.SyncAnimation(ai.AnimHash, 0.12f, ai.AnimForceRestart, ai.AnimRevision, animSpeed);
                pos.Value = hunterView.transform.position;
            }
            else if (baseView != null)
            {
                baseView.transform.SetPositionAndRotation(pos.Value, Quaternion.Euler(0f, heading.YawDeg, 0f));
            }
        }

        private void FireAtWolf(
            ProtoEntity hunter,
            ProtoEntity targetWolf,
            Vector3 hunterPos,
            Vector3 wolfPos,
            HunterEcsView hunterView,
            in WorldTargetsBalanceData cfg)
        {
            Vector3 impactPos = wolfPos + Vector3.up * 0.72f;
            Vector3 shotDir = wolfPos - hunterPos;
            shotDir.y = 0f;
            if (shotDir.sqrMagnitude > 0.0004f)
            {
                shotDir.Normalize();
            }
            else
            {
                shotDir = Vector3.forward;
            }

            if (hunterView != null)
            {
                hunterView.TriggerShotVfx(impactPos);
            }

            _aspect.HunterShotEvent.NewEntity(out ProtoEntity evEnt);
            ref HunterShotEvent ev = ref _aspect.HunterShotEvent.Get(evEnt);
            ev.Shooter = _world.PackEntity(hunter);
            ev.TargetWolf = _world.PackEntity(targetWolf);
            ev.ImpactPoint = impactPos;
            ev.ShotDirection = shotDir;
            ev.Damage = Mathf.Max(1f, cfg.HunterShotDamage);
            ev.Knockback = Mathf.Max(0f, cfg.HunterKnockbackForce);
        }

        private bool FindWolfThreats(
            Vector3 hunterPos,
            out ProtoEntity nearestWolf,
            out Vector3 nearestWolfPos,
            out float nearestDist,
            out int wolvesChasing,
            out int wolvesCornering)
        {
            nearestWolf = default;
            nearestWolfPos = Vector3.zero;
            float bestDistSqr = float.PositiveInfinity;
            bool found = false;
            wolvesChasing = 0;
            wolvesCornering = 0;

            float chaseSqr = ChaseThreatRadiusMeters * ChaseThreatRadiusMeters;
            float cornerSqr = CorneredRadiusMeters * CorneredRadiusMeters;

            foreach (ProtoEntity wolf in _aspect.AllWolves)
            {
                if (_aspect.DeadWolfState.Has(wolf))
                {
                    continue;
                }

                Vector3 wp = _aspect.Position.Get(wolf).Value;
                Vector3 delta = wp - hunterPos;
                delta.y = 0f;
                float dSqr = delta.sqrMagnitude;

                if (dSqr <= chaseSqr)
                {
                    wolvesChasing++;
                    if (dSqr <= cornerSqr)
                    {
                        wolvesCornering++;
                    }
                }

                if (dSqr < bestDistSqr)
                {
                    bestDistSqr = dSqr;
                    nearestWolf = wolf;
                    nearestWolfPos = wp;
                    found = true;
                }
            }

            nearestDist = found ? Mathf.Sqrt(bestDistSqr) : float.MaxValue;
            return found;
        }

        private Vector3 FindNearestPortal(Vector3 fromPos)
        {
            Vector3[] portals = _worldState.HunterPortalPositions;
            Vector3 best = portals[0];
            float bestSqr = float.PositiveInfinity;

            for (int i = 0; i < portals.Length; i++)
            {
                Vector3 d = portals[i] - fromPos;
                d.y = 0f;
                float s = d.sqrMagnitude;
                if (s < bestSqr)
                {
                    bestSqr = s;
                    best = portals[i];
                }
            }

            return best;
        }

        private static bool HasCleanShotLine(Vector3 fromPos, Vector3 toPos)
        {
            return !NavMesh.Raycast(fromPos, toPos, out _, NavMesh.AllAreas);
        }

        private static void RotateHeadingTowards(ref Heading heading, Vector3 dir, float dt)
        {
            if (dir.sqrMagnitude < 0.0004f)
            {
                return;
            }

            float targetYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            heading.YawDeg = Mathf.MoveTowardsAngle(heading.YawDeg, targetYaw, FacingTurnSpeedDegPerSec * dt);
            float rad = heading.YawDeg * Mathf.Deg2Rad;
            heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }
    }
}
