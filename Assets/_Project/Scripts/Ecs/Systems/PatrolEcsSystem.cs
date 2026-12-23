using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Pure zero-GC ECS Patrol System (P0.3):
    /// - Assigns selected wolves to patrol the 5 perimeter flags (starting from nearest flag).
    /// - Cancels patrol ONLY on patrolling wolves among the selection, leaving non-patrollers untouched!
    /// - Patrols cyclically (0 -> 1 -> 2 -> 3 -> 4 -> 0) and reacts immediately when a flag is relocated at runtime.
    /// - On spotting a Hunter within AggroSensor range, stops, howls (Ex_Howl), charges to attack,
    ///   and automatically resumes patrolling once the threat is eliminated or escaped!
    /// </summary>
    public sealed class PatrolEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float WaypointArrivalDistMeters = 2.65f;
        private const float AlertHowlDurationSeconds = 0.85f;
        private const float ScanIntervalSeconds = 0.18f;
        private const float PatrolSpeedMult = 1.25f;
        private const float AlphaBaseYieldResistance = 0.35f;

        private struct EnemySnapshot
        {
            public ProtoEntity Entity;
            public Vector3 Position;
            public float RingRadius;
        }

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldCache _flowFieldCache;

        private readonly List<ProtoEntity> _selectedScratch = new List<ProtoEntity>(256);
        private readonly List<ProtoEntity> _stopMoveScratch = new List<ProtoEntity>(64);
        private readonly List<ProtoEntity> _startMoveScratch = new List<ProtoEntity>(64);
        private readonly List<ProtoEntity> _engageScratch = new List<ProtoEntity>(64);
        private readonly List<EnemySnapshot> _enemies = new List<EnemySnapshot>(32);
        private readonly bool[] _sourceTileMask;

        private ProtoWorld _world;

        public PatrolEcsSystem(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldCache flowFieldCache)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
            _sourceTileMask = new bool[_flowFieldCache.Map.TotalTiles];
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            Vector3[] waypoints = _worldState.PatrolWaypoints;

            if (_inputBuffer.TryConsumeAssignPatrol() && waypoints != null && waypoints.Length > 0)
            {
                AssignSelectedToPatrol(waypoints, in balance);
            }

            if (_inputBuffer.TryConsumeCancelPatrol())
            {
                CancelPatrolOnSelected(in balance);
            }

            if (_aspect.PatrolRouteState.Len() == 0 || waypoints == null || waypoints.Length == 0)
            {
                return;
            }

            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            int routeRevision = _worldState.PatrolWaypointsRevision;
            float arrivalDistSqr = WaypointArrivalDistMeters * WaypointArrivalDistMeters;
            float aggroRadius = Mathf.Max(5.0f, balance.AttackMoveAggroRadius);
            float aggroRadiusSqr = aggroRadius * aggroRadius;

            CollectLivingEnemies();

            _stopMoveScratch.Clear();
            _startMoveScratch.Clear();
            _engageScratch.Clear();

            foreach (ProtoEntity wolf in _aspect.PatrollingWolves)
            {
                if (_aspect.DeadWolfState.Has(wolf))
                {
                    continue;
                }

                ref PatrolRouteState patrol = ref _aspect.PatrolRouteState.Get(wolf);
                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;

                if (patrol.CurrentWaypointIndex < 0 || patrol.CurrentWaypointIndex >= waypoints.Length)
                {
                    patrol.CurrentWaypointIndex = 0;
                }

                // Phase 2: Engaging detected Hunter -> wait for CombatExecutionEcsSystem to finish, then resume patrol!
                if (patrol.Phase == PatrolRouteState.PhaseEngaging)
                {
                    if (!_aspect.AttackTargetRef.Has(wolf))
                    {
                        patrol.Phase = PatrolRouteState.PhasePatrolling;
                        patrol.LastRouteRevision = -1; // Force fresh route to CurrentWaypointIndex
                        IssueWaypointMove(wolf, wolfPos, waypoints[patrol.CurrentWaypointIndex], in balance);
                        _startMoveScratch.Add(wolf);
                    }

                    continue;
                }

                // Phase 1: Alert Howl (Ex_Howl) facing detected Hunter, then charge to attack!
                if (patrol.Phase == PatrolRouteState.PhaseAlertHowl)
                {
                    if (_aspect.MovingTag.Has(wolf))
                    {
                        _stopMoveScratch.Add(wolf);
                    }

                    if (!patrol.AlertTarget.TryUnpack(_world, out ProtoEntity enemyEnt)
                        || !_aspect.EnemyTag.Has(enemyEnt)
                        || _aspect.DeadEnemyState.Has(enemyEnt)
                        || _aspect.EnemyHealth.Get(enemyEnt).Current <= 0f)
                    {
                        patrol.Phase = PatrolRouteState.PhasePatrolling;
                        patrol.LastRouteRevision = -1;
                        IssueWaypointMove(wolf, wolfPos, waypoints[patrol.CurrentWaypointIndex], in balance);
                        _startMoveScratch.Add(wolf);
                        continue;
                    }

                    Vector3 toEnemy = _aspect.Position.Get(enemyEnt).Value - wolfPos;
                    toEnemy.y = 0f;
                    RotateHeadingTowards(wolf, toEnemy, dt);

                    patrol.PhaseTimer -= dt;
                    if (patrol.PhaseTimer <= 0f)
                    {
                        _engageScratch.Add(wolf);
                    }

                    continue;
                }

                // Phase 0: Patrolling along perimeter flags
                // 1) Scan for Hunters via per-wolf AggroSensor
                if (_enemies.Count > 0)
                {
                    bool shouldScan = true;
                    if (_aspect.AggroSensor.Has(wolf))
                    {
                        ref AggroSensor sensor = ref _aspect.AggroSensor.Get(wolf);
                        sensor.ScanTimer -= dt;
                        if (sensor.ScanTimer > 0f)
                        {
                            shouldScan = false;
                        }
                        else
                        {
                            sensor.ScanTimer = ScanIntervalSeconds;
                        }
                    }

                    if (shouldScan && TryFindNearestEnemy(wolfPos, aggroRadiusSqr, out int enemyIdx))
                    {
                        EnemySnapshot spotted = _enemies[enemyIdx];
                        patrol.Phase = PatrolRouteState.PhaseAlertHowl;
                        patrol.PhaseTimer = AlertHowlDurationSeconds;
                        patrol.AlertTarget = _world.PackEntity(spotted.Entity);
                        if (_aspect.MovingTag.Has(wolf))
                        {
                            _stopMoveScratch.Add(wolf);
                        }

                        // Emit expanding HowlAlertWave so nearby free packmates hear the scout's howl & rally!
                        float howlRadius = balance.HowlAlertRadius > 1f ? balance.HowlAlertRadius : 26f;
                        _aspect.HowlAlertWave.NewEntity(out ProtoEntity waveEnt);
                        ref HowlAlertWave wave = ref _aspect.HowlAlertWave.Get(waveEnt);
                        wave.Origin = wolfPos;
                        wave.CurrentRadius = 0.5f;
                        wave.MaxRadius = howlRadius;
                        wave.TargetEnemy = patrol.AlertTarget;

                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.Howling, 0.12f, true);
                        continue;
                    }
                }

                // 2) Advance to next waypoint on arrival OR immediately re-route if a flag was moved at runtime!
                Vector3 targetWaypoint = waypoints[patrol.CurrentWaypointIndex];
                Vector3 toWp = targetWaypoint - wolfPos;
                toWp.y = 0f;

                if (toWp.sqrMagnitude <= arrivalDistSqr)
                {
                    patrol.CurrentWaypointIndex = (patrol.CurrentWaypointIndex + 1) % waypoints.Length;
                    patrol.LastRouteRevision = routeRevision;
                    IssueWaypointMove(wolf, wolfPos, waypoints[patrol.CurrentWaypointIndex], in balance);
                    if (!_aspect.MovingTag.Has(wolf))
                    {
                        _startMoveScratch.Add(wolf);
                    }
                }
                else if (patrol.LastRouteRevision != routeRevision || !_aspect.MovingTag.Has(wolf))
                {
                    patrol.LastRouteRevision = routeRevision;
                    IssueWaypointMove(wolf, wolfPos, targetWaypoint, in balance);
                    if (!_aspect.MovingTag.Has(wolf))
                    {
                        _startMoveScratch.Add(wolf);
                    }
                }
            }

            // Apply structural changes outside iteration
            for (int i = 0; i < _stopMoveScratch.Count; i++)
            {
                ProtoEntity wolf = _stopMoveScratch[i];
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
            }

            for (int i = 0; i < _startMoveScratch.Count; i++)
            {
                ProtoEntity wolf = _startMoveScratch[i];
                _aspect.MoveOrderTag.GetOrAdd(wolf);
                _aspect.MovingTag.GetOrAdd(wolf);
            }

            for (int i = 0; i < _engageScratch.Count; i++)
            {
                EngageSpottedEnemy(_engageScratch[i], in balance);
            }
        }

        private void AssignSelectedToPatrol(Vector3[] waypoints, in WolfBalanceData balance)
        {
            _selectedScratch.Clear();
            foreach (ProtoEntity wolf in _aspect.SelectedWolves)
            {
                if (!_aspect.DeadWolfState.Has(wolf))
                {
                    _selectedScratch.Add(wolf);
                }
            }

            int routeRevision = _worldState.PatrolWaypointsRevision;
            for (int i = 0; i < _selectedScratch.Count; i++)
            {
                ProtoEntity wolf = _selectedScratch[i];
                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                int nearestIdx = FindNearestWaypointIndex(wolfPos, waypoints);

                ClearNonPatrolStates(wolf);

                ref PatrolRouteState patrol = ref _aspect.PatrolRouteState.GetOrAdd(wolf);
                patrol.CurrentWaypointIndex = nearestIdx;
                patrol.Phase = PatrolRouteState.PhasePatrolling;
                patrol.PhaseTimer = 0f;
                patrol.LastRouteRevision = routeRevision;
                patrol.AlertTarget = default;

                IssueWaypointMove(wolf, wolfPos, waypoints[nearestIdx], in balance);
                _aspect.MoveOrderTag.GetOrAdd(wolf);
                _aspect.MovingTag.GetOrAdd(wolf);
            }

            _selectedScratch.Clear();
        }

        private void CancelPatrolOnSelected(in WolfBalanceData balance)
        {
            _selectedScratch.Clear();
            foreach (ProtoEntity wolf in _aspect.SelectedWolves)
            {
                // Strictly touch ONLY wolves currently on patrol — leave non-patrolling selected wolves undisturbed!
                if (_aspect.PatrolRouteState.Has(wolf))
                {
                    _selectedScratch.Add(wolf);
                }
            }

            for (int i = 0; i < _selectedScratch.Count; i++)
            {
                ProtoEntity wolf = _selectedScratch[i];
                _aspect.PatrolRouteState.Del(wolf);
                if (_aspect.AttackTargetRef.Has(wolf)) _aspect.AttackTargetRef.Del(wolf);
                if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
                SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false);
            }

            _selectedScratch.Clear();
        }

        private void EngageSpottedEnemy(ProtoEntity wolf, in WolfBalanceData balance)
        {
            if (!_aspect.PatrolRouteState.Has(wolf))
            {
                return;
            }

            ref PatrolRouteState patrol = ref _aspect.PatrolRouteState.Get(wolf);
            if (!patrol.AlertTarget.TryUnpack(_world, out ProtoEntity enemyEnt)
                || !_aspect.EnemyTag.Has(enemyEnt)
                || _aspect.DeadEnemyState.Has(enemyEnt)
                || _aspect.EnemyHealth.Get(enemyEnt).Current <= 0f)
            {
                patrol.Phase = PatrolRouteState.PhasePatrolling;
                patrol.LastRouteRevision = -1;
                return;
            }

            Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
            Vector3 enemyPos = _aspect.Position.Get(enemyEnt).Value;
            float ringRadius = _aspect.InteractionRing.Get(enemyEnt).Radius;
            Vector3 dirFromEnemy = wolfPos - enemyPos;
            dirFromEnemy.y = 0f;
            Vector3 dir = dirFromEnemy.sqrMagnitude > 0.01f ? dirFromEnemy.normalized : Vector3.forward;
            Vector3 slotPos = NavMeshQueryHelper.SampleNavMeshOrFallback(enemyPos + dir * ringRadius, enemyPos);

            int fieldId = AcquireField(wolfPos, enemyPos);
            ref WolfIdentity id = ref _aspect.WolfIdentity.Get(wolf);
            id.PersonalSpaceScale = 1.0f;
            id.YieldResistance = id.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

            ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
            intent.Destination = slotPos;
            intent.GroupTargetCenter = enemyPos;
            intent.StoppingDistance = 0.40f;
            intent.DesiredSpeed = balance.SprintRunSpeed * id.SpeedMultiplier;
            intent.FlowFieldId = fieldId;
            intent.IsSprint = true;
            intent.ClosestDistToGoal = float.MaxValue;

            ref AttackTargetRef atk = ref _aspect.AttackTargetRef.GetOrAdd(wolf);
            atk.TargetEntity = patrol.AlertTarget;
            atk.AssignedSlot = slotPos;
            atk.Phase = AttackTargetRef.PhaseApproaching;
            atk.PhaseTimer = 0f;
            atk.RepathTimer = 0.35f;
            atk.IsSprint = true;
            atk.UseLongNext = _worldState.Rng.Next(2) == 0;

            patrol.Phase = PatrolRouteState.PhaseEngaging;
            SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false);
            _aspect.MoveOrderTag.GetOrAdd(wolf);
            _aspect.MovingTag.GetOrAdd(wolf);
        }

        private void IssueWaypointMove(ProtoEntity wolf, Vector3 wolfPos, Vector3 waypointPos, in WolfBalanceData balance)
        {
            Vector3 sampled = NavMeshQueryHelper.SampleNavMeshOrFallback(waypointPos, waypointPos);
            int fieldId = AcquireField(wolfPos, sampled);

            ref WolfIdentity id = ref _aspect.WolfIdentity.Get(wolf);
            id.PersonalSpaceScale = 1.0f;
            id.YieldResistance = id.IsAlpha ? AlphaBaseYieldResistance : 0.0f;

            ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
            intent.Destination = sampled;
            intent.GroupTargetCenter = sampled;
            intent.StoppingDistance = 0.75f;
            intent.DesiredSpeed = Mathf.Max(1.2f, balance.PatrolWalkSpeed) * PatrolSpeedMult * id.SpeedMultiplier;
            intent.FlowFieldId = fieldId;
            intent.IsSprint = false;
            intent.ClosestDistToGoal = float.MaxValue;

            ref SteeringState steer = ref _aspect.SteeringState.Get(wolf);
            steer.IsPivotingInPlace = false;
            steer.LockedPivotSign = 0f;
            steer.SmoothedPathDir = Vector3.zero;
            steer.LockedTurnTimer = 0f;
            steer.EscapeTimer = 0f;
            steer.StuckProgressTimer = 0f;
            steer.LastProgressPos = wolfPos;

            SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false);
        }

        private void ClearNonPatrolStates(ProtoEntity wolf)
        {
            WolfLocomotionEcsSystem.TryBeginStandUpIfLying(_aspect, wolf);
            if (_aspect.IdleState.Has(wolf)) _aspect.IdleState.Del(wolf);
            if (_aspect.WanderState.Has(wolf)) _aspect.WanderState.Del(wolf);
            if (_aspect.RestState.Has(wolf)) _aspect.RestState.Del(wolf);
            if (_aspect.ObstacleDodgeTag.Has(wolf)) _aspect.ObstacleDodgeTag.Del(wolf);
            if (_aspect.AttackTargetRef.Has(wolf)) _aspect.AttackTargetRef.Del(wolf);
            if (_aspect.EatTargetRef.Has(wolf)) _aspect.EatTargetRef.Del(wolf);
            if (_aspect.EatCorpseRef.Has(wolf)) _aspect.EatCorpseRef.Del(wolf);
            if (_aspect.AttackMoveOrder.Has(wolf)) _aspect.AttackMoveOrder.Del(wolf);
            if (_aspect.DuelState.Has(wolf)) _aspect.DuelState.Del(wolf);
            if (_aspect.HowlState.Has(wolf)) _aspect.HowlState.Del(wolf);
            if (_aspect.SocialActionState.Has(wolf)) _aspect.SocialActionState.Del(wolf);
            if (_aspect.MovingToResourceState.Has(wolf)) _aspect.MovingToResourceState.Del(wolf);
            if (_aspect.HarvestingResourceState.Has(wolf)) _aspect.HarvestingResourceState.Del(wolf);
            if (_aspect.ReturningToBaseState.Has(wolf)) _aspect.ReturningToBaseState.Del(wolf);
            if (_aspect.DepositingResourceState.Has(wolf)) _aspect.DepositingResourceState.Del(wolf);
        }

        private void CollectLivingEnemies()
        {
            _enemies.Clear();
            if (_aspect.EnemyTag.Len() == 0)
            {
                return;
            }

            foreach (ProtoEntity enemy in _aspect.ActiveEnemies)
            {
                if (_aspect.EnemyHealth.Get(enemy).Current <= 0f)
                {
                    continue;
                }

                _enemies.Add(new EnemySnapshot
                {
                    Entity = enemy,
                    Position = _aspect.Position.Get(enemy).Value,
                    RingRadius = _aspect.InteractionRing.Get(enemy).Radius
                });
            }
        }

        private bool TryFindNearestEnemy(Vector3 wolfPos, float maxRadiusSqr, out int bestIndex)
        {
            bestIndex = -1;
            float bestSqr = maxRadiusSqr;
            for (int i = 0; i < _enemies.Count; i++)
            {
                Vector3 d = _enemies[i].Position - wolfPos;
                d.y = 0f;
                if (d.sqrMagnitude <= bestSqr)
                {
                    bestSqr = d.sqrMagnitude;
                    bestIndex = i;
                }
            }

            return bestIndex >= 0;
        }

        private static int FindNearestWaypointIndex(Vector3 pos, Vector3[] waypoints)
        {
            int bestIdx = 0;
            float bestSqr = float.PositiveInfinity;
            for (int i = 0; i < waypoints.Length; i++)
            {
                Vector3 d = waypoints[i] - pos;
                d.y = 0f;
                if (d.sqrMagnitude < bestSqr)
                {
                    bestSqr = d.sqrMagnitude;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }

        private int AcquireField(Vector3 fromPos, Vector3 goalPos)
        {
            Array.Clear(_sourceTileMask, 0, _sourceTileMask.Length);
            FlowFieldWorldMap map = _flowFieldCache.Map;
            map.WorldToCellClamped(fromPos, out int cx, out int cz);
            _sourceTileMask[map.CellToTileIndex(cx, cz)] = true;
            return _flowFieldCache.AcquireOrGetField(goalPos, _sourceTileMask);
        }

        private void RotateHeadingTowards(ProtoEntity wolf, Vector3 dir, float dt)
        {
            if (dir.sqrMagnitude < 0.0004f) return;
            ref Heading h = ref _aspect.Heading.Get(wolf);
            float targetYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            h.YawDeg = Mathf.MoveTowardsAngle(h.YawDeg, targetYaw, 360f * dt);
            float rad = h.YawDeg * Mathf.Deg2Rad;
            h.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private void SetAmbientAnim(ProtoEntity entity, int stateHash, float fade, bool forceRestart)
        {
            ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(entity);
            amb.StateHash = stateHash;
            amb.CrossFadeDuration = fade;
            amb.ForceRestart = forceRestart;
            amb.IsLyingPose = false;
            amb.ClampHorizontalMotion = false;
            amb.MaxHorizontalOffset = 0.05f;
            amb.Revision++;
        }
    }
}
