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
    public sealed class WolfSpawnDespawnEcsSystem : IProtoInitSystem, IProtoRunSystem, IProtoDestroySystem
    {
        private const float DefaultBodyRadius = 0.48f;
        private const float DefaultGroundFriction = 7.5f;
        private const float UnlimitedContactCap = 999f;
        private const float MinDominance = 15f;
        private const float MaxNonAlphaDominance = 72f;
        private const float AlphaMinDominance = 82f;
        private const float AlphaMaxDominance = 100f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly PackSpawnSettings _spawnSettings;
        private readonly List<ProtoEntity> _despawnScratch = new List<ProtoEntity>(600);

        private ProtoWorld _world;

        public WolfSpawnDespawnEcsSystem(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            PackSpawnSettings spawnSettings)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _spawnSettings = spawnSettings != null ? spawnSettings : throw new ArgumentNullException(nameof(spawnSettings));
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
            PackSpawnBalanceData spawnCfg = _spawnSettings.Balance;

            _worldState.WolfViewPool.Prewarm(Mathf.Max(spawnCfg.PrewarmCount, spawnCfg.InitialPackSize));
            _worldState.OrderMarkerPool.Prewarm(spawnCfg.MarkerPrewarmCount);

            if (spawnCfg.InitialPackSize > 0)
            {
                SpawnWolves(spawnCfg.InitialPackSize);
            }

            SyncCounts();
        }

        public void Run()
        {
            bool changed = false;

            if (_inputBuffer.TryConsumeResetPack())
            {
                DespawnAllWolves();
                int initialCount = _spawnSettings.Balance.InitialPackSize;
                if (initialCount > 0)
                {
                    SpawnWolves(initialCount);
                }

                changed = true;
            }

            if (_inputBuffer.TryConsumeDismissSelected())
            {
                if (DespawnSelectedWolves() > 0)
                {
                    changed = true;
                }
            }

            if (_inputBuffer.TryConsumeTestDamageSelected())
            {
                ApplyTestDamageToSelectedWolves();
                changed = true;
            }

            int spawnCount = _inputBuffer.ConsumeSpawnCount();
            if (spawnCount > 0)
            {
                SpawnWolves(spawnCount);
                changed = true;
            }

            if (changed)
            {
                SyncCounts();
            }
        }

        public void Destroy()
        {
            if (_world != null && _world.IsAlive())
            {
                DespawnAllWolves();
            }
        }

        private void SpawnWolves(int count)
        {
            ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;
            ref readonly CrowdSteeringBalanceData steerBalance = ref _balanceService.Steering;
            PackSpawnBalanceData spawnCfg = _spawnSettings.Balance;
            System.Random rng = _worldState.Rng;

            float spreadRadius = Mathf.Max(2f, spawnCfg.SpawnSpreadRadius + Mathf.Sqrt(_worldState.ActiveWolves + count) * 0.45f);

            for (int i = 0; i < count; i++)
            {
                float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
                float dist = Mathf.Sqrt((float)rng.NextDouble()) * spreadRadius;
                Vector3 candidate = _worldState.SpawnCenter + new Vector3(Mathf.Cos(angle) * dist, 0f, Mathf.Sin(angle) * dist);
                Vector3 spawnPos = NavMeshQueryHelper.SampleNavMeshOrFallback(candidate, _worldState.SpawnCenter);

                float yawDeg = (float)(rng.NextDouble() * 360.0);
                Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
                Vector3 forward = rot * Vector3.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
                else forward.Normalize();

                bool isAlpha = rng.NextDouble() < wolfBalance.AlphaChance;
                float dominance = isAlpha
                    ? Mathf.Lerp(AlphaMinDominance, AlphaMaxDominance, (float)rng.NextDouble())
                    : Mathf.Lerp(MinDominance, MaxNonAlphaDominance, (float)rng.NextDouble());

                float spread = wolfBalance.IndividualSpeedSpread;
                float speedMult = 1f + ((float)rng.NextDouble() * 2f - 1f) * spread;
                float rankBonus = (dominance / 100f) * wolfBalance.RankSpeedBonusMax;
                speedMult *= (1f + rankBonus * 0.35f);

                float visualScale = isAlpha ? 1f + wolfBalance.AlphaVisualScaleBonus : 1f;

                _aspect.WolfTag.NewEntity(out ProtoEntity entity);

                ref Position pos = ref _aspect.Position.Add(entity);
                pos.Value = spawnPos;

                ref Heading heading = ref _aspect.Heading.Add(entity);
                heading.Forward = forward;
                heading.YawDeg = yawDeg;

                ref Velocity velocity = ref _aspect.Velocity.Add(entity);
                velocity = default;

                ref ExternalPhysics extPhys = ref _aspect.ExternalPhysics.Add(entity);
                extPhys.ExternalVelocity = Vector3.zero;
                extPhys.GroundFriction = DefaultGroundFriction;
                extPhys.StaggerTimer = 0f;

                ref BodyCapsule capsule = ref _aspect.BodyCapsule.Add(entity);
                capsule.Radius = Mathf.Max(0.25f, steerBalance.BodyCapsuleRadius > 0.1f ? steerBalance.BodyCapsuleRadius : DefaultBodyRadius);
                capsule.LengthFront = Mathf.Max(0.3f, steerBalance.BodyLengthFront);
                capsule.LengthBack = Mathf.Max(0.3f, steerBalance.BodyLengthBack);
                capsule.VisualScale = visualScale;

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Add(entity);
                identity.Dominance = dominance;
                identity.SpeedMultiplier = speedMult;
                identity.IsAlpha = isAlpha;
                identity.WanderSeed = (float)(rng.NextDouble() * 1000.0);
                identity.CadenceTrait = (float)(rng.NextDouble() * 2.0 - 1.0);
                identity.GaitPhaseOffset = (float)rng.NextDouble();
                identity.PersonalSpaceScale = 1.0f;
                identity.YieldResistance = isAlpha ? 0.35f : 0.0f;

                ref WolfVitals vitals = ref _aspect.WolfVitals.Add(entity);
                vitals.MaxHealth = Mathf.Max(10f, wolfBalance.MaxHealth);
                vitals.Health = vitals.MaxHealth;
                vitals.Satiety = Mathf.Lerp(62f, 82f, (float)rng.NextDouble());
                vitals.DuelCooldown = 0f;
                vitals.CoatBloodAmount = 0f;
                vitals.CoatBloodFreshness = 1f;
                vitals.HitFlash = 0f;
                vitals.CoatVariation = (float)(rng.NextDouble() * 2.0 - 1.0);

                ref TeamId team = ref _aspect.TeamId.Add(entity);
                team.Value = TeamId.TeamPlayer;

                ref AggroSensor sensor = ref _aspect.AggroSensor.Add(entity);
                sensor.ScanTimer = (float)rng.NextDouble() * 0.22f;

                ref BloodPawSmear bloodSmear = ref _aspect.BloodPawSmear.Add(entity);
                bloodSmear = default;

                ref HomeAnchor home = ref _aspect.HomeAnchor.Add(entity);
                home.Origin = spawnPos;

                ref AmbientAnimState ambAnim = ref _aspect.AmbientAnimState.Add(entity);
                ambAnim.StateHash = GameConstants.AnimatorStates.Wait;
                ambAnim.CrossFadeDuration = wolfBalance.DefaultCrossFadeDuration;
                ambAnim.ForceRestart = false;
                ambAnim.IsLyingPose = false;
                ambAnim.ClampHorizontalMotion = false;
                ambAnim.MaxHorizontalOffset = wolfBalance.MaxAttackLungeDistance;
                ambAnim.Revision = 1;

                float idleMin = Mathf.Max(0.8f, wolfBalance.IdleMinDuration);
                float idleMax = Mathf.Max(idleMin + 0.5f, wolfBalance.IdleMaxDuration);
                ref IdleState idle = ref _aspect.IdleState.Add(entity);
                idle.TimeUntilNextActivity = Mathf.Lerp(idleMin, idleMax, (float)rng.NextDouble());
                idle.AnimPhaseTimer = Mathf.Lerp(0.45f, 2.85f, (float)rng.NextDouble());
                idle.AnimPhase = IdleState.PhaseBaseWait;
                idle.LastVariantIndex = -1;
                idle.IsPostCommand = false;

                ref MoveIntent moveIntent = ref _aspect.MoveIntent.Add(entity);
                moveIntent.Destination = spawnPos;
                moveIntent.GroupTargetCenter = spawnPos;
                moveIntent.StoppingDistance = _balanceService.Group.ArrivalThreshold;
                moveIntent.DesiredSpeed = wolfBalance.SprintRunSpeed * speedMult;
                moveIntent.FlowFieldId = FlowFieldCache.InvalidFieldId;
                moveIntent.GroupId = 0;
                moveIntent.IsSprint = true;
                moveIntent.LastSteerAngleDeg = 0f;
                moveIntent.ClosestDistToGoal = float.MaxValue;
                moveIntent.ReactionDelay = 0f;

                ref PathGuidance guidance = ref _aspect.PathGuidance.Add(entity);
                guidance.DesiredPathDir = forward;
                guidance.RawTargetPathDir = forward;
                guidance.UpcomingBendDeg = 0f;
                guidance.UpcomingBendDist = UnlimitedContactCap;
                guidance.FrontalWallDist = UnlimitedContactCap;
                guidance.HasDirectLineOfSight = true;

                ref SteeringState steerState = ref _aspect.SteeringState.Add(entity);
                steerState = default;
                steerState.CorridorSteerScale = 1f;
                steerState.TurnSpeedMultiplier = 1f;
                steerState.GaitSpeedCap = UnlimitedContactCap;

                ref SteeringOutput steerOut = ref _aspect.SteeringOutput.Add(entity);
                steerOut = default;
                steerOut.SpeedCapMultiplier = 1f;
                steerOut.ForwardContactSpeedCap = UnlimitedContactCap;

                ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Add(entity);
                maneuver = default;

                ref WolfLookState lookState = ref _aspect.WolfLookState.Add(entity);
                lookState = default;
                lookState.CurrentMaxLiftDeg = 38f;
                lookState.TargetMaxLiftDeg = 38f;

                WolfEcsView view = _worldState.WolfViewPool.Spawn(spawnPos, rot);
                view.BindEntity((int)entity, visualScale, rng, vitals.CoatVariation, identity.CadenceTrait, identity.GaitPhaseOffset);

                ref WolfViewRef viewRef = ref _aspect.WolfViewRef.Add(entity);
                viewRef.View = view;
            }
        }

        private void DespawnAllWolves()
        {
            _despawnScratch.Clear();
            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                _despawnScratch.Add(entity);
            }

            foreach (ProtoEntity corpse in _aspect.Corpses)
            {
                _despawnScratch.Add(corpse);
            }

            foreach (ProtoEntity hunterCorpse in _aspect.HunterCorpses)
            {
                _despawnScratch.Add(hunterCorpse);
            }

            for (int i = 0; i < _despawnScratch.Count; i++)
            {
                ProtoEntity entity = _despawnScratch[i];

                if (_aspect.WolfViewRef.Has(entity))
                {
                    ref WolfViewRef viewRef = ref _aspect.WolfViewRef.Get(entity);
                    if (viewRef.View != null)
                    {
                        _worldState.WolfViewPool.Despawn(viewRef.View);
                        viewRef.View = null;
                    }
                }

                if (_aspect.EnemyViewRef.Has(entity))
                {
                    ref EnemyViewRef enemyViewRef = ref _aspect.EnemyViewRef.Get(entity);
                    if (enemyViewRef.View != null)
                    {
                        _worldState.AttackTargetPool.Despawn(enemyViewRef.View);
                        enemyViewRef.View = null;
                    }
                }

                _world.DelEntity(entity);
            }

            _despawnScratch.Clear();
        }

        private int DespawnSelectedWolves()
        {
            _despawnScratch.Clear();
            foreach (ProtoEntity entity in _aspect.SelectedWolves)
            {
                _despawnScratch.Add(entity);
            }

            int count = _despawnScratch.Count;
            for (int i = 0; i < count; i++)
            {
                ProtoEntity entity = _despawnScratch[i];
                if (_aspect.WolfViewRef.Has(entity))
                {
                    ref WolfViewRef viewRef = ref _aspect.WolfViewRef.Get(entity);
                    if (viewRef.View != null)
                    {
                        _worldState.WolfViewPool.Despawn(viewRef.View);
                        viewRef.View = null;
                    }
                }

                _world.DelEntity(entity);
            }

            _despawnScratch.Clear();
            return count;
        }

        private void ApplyTestDamageToSelectedWolves()
        {
            _despawnScratch.Clear();
            foreach (ProtoEntity entity in _aspect.SelectedWolves)
            {
                if (_aspect.DeadWolfState.Has(entity) || !_aspect.WolfVitals.Has(entity))
                {
                    continue;
                }

                ref WolfVitals vitals = ref _aspect.WolfVitals.Get(entity);
                vitals.Health = Mathf.Max(0f, vitals.Health - 55f);
                if (vitals.Health <= 0f)
                {
                    _despawnScratch.Add(entity);
                }
            }

            float deathDur = _balanceService.Wolf.DeathAnimationDuration > 0.2f
                ? _balanceService.Wolf.DeathAnimationDuration
                : 2.0f;

            for (int i = 0; i < _despawnScratch.Count; i++)
            {
                ProtoEntity entity = _despawnScratch[i];
                if (_aspect.SelectedTag.Has(entity)) _aspect.SelectedTag.Del(entity);
                if (_aspect.MovingTag.Has(entity)) _aspect.MovingTag.Del(entity);
                if (_aspect.MoveOrderTag.Has(entity)) _aspect.MoveOrderTag.Del(entity);
                if (_aspect.AttackTargetRef.Has(entity)) _aspect.AttackTargetRef.Del(entity);
                if (_aspect.EatTargetRef.Has(entity)) _aspect.EatTargetRef.Del(entity);
                if (_aspect.DuelState.Has(entity)) _aspect.DuelState.Del(entity);

                if (_aspect.LocomotionManeuverState.Has(entity))
                {
                    _aspect.LocomotionManeuverState.Get(entity).Mode = LocomotionManeuverState.ModeNone;
                }

                ref DeadWolfState dead = ref _aspect.DeadWolfState.GetOrAdd(entity);
                dead.DespawnTimer = Mathf.Max(1.25f, deathDur);
                dead.IsCorpseFrozen = false;

                // Rotate across all 3 death animations on K test-kill so every corpse pose can be verified quickly
                int variant = i % 3;
                int deathHash = variant == 0
                    ? GameConstants.AnimatorStates.T2DeathShotKnockback
                    : (variant == 1 ? GameConstants.AnimatorStates.T2DeathSideB : GameConstants.AnimatorStates.Dead);
                ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(entity);
                amb.StateHash = deathHash;
                amb.CrossFadeDuration = 0.09f;
                amb.ForceRestart = true;
                amb.IsLyingPose = true;
                amb.ClampHorizontalMotion = true;
                amb.MaxHorizontalOffset = variant < 2 ? 0.28f : 0.0f;
                amb.Revision++;
            }

            _despawnScratch.Clear();
        }

        private void SyncCounts()
        {
            _worldState.ActiveWolves = _aspect.WolfTag.Len();
            _worldState.SelectedWolves = _aspect.SelectedTag.Len();
        }
    }
}
