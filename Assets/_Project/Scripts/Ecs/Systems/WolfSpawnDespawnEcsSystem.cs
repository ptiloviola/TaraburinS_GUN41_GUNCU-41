using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    public sealed class WolfSpawnDespawnEcsSystem : IProtoInitSystem, IProtoRunSystem, IProtoDestroySystem
    {
        private const float DefaultBodyRadius = 0.48f;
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
            _worldState.PathCornerPool.Prewarm(Mathf.Max(64, spawnCfg.PrewarmCount));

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
                velocity.Value = Vector3.zero;
                velocity.ForwardSpeed = 0f;
                velocity.AngularVelocity = 0f;
                velocity.TurnNormalized = 0f;
                velocity.TurnSharpness = 0f;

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

                ref MoveIntent moveIntent = ref _aspect.MoveIntent.Add(entity);
                moveIntent.Destination = spawnPos;
                moveIntent.StoppingDistance = _balanceService.Group.ArrivalThreshold;
                moveIntent.DesiredSpeed = wolfBalance.SprintRunSpeed * speedMult;
                moveIntent.IsSprint = true;
                moveIntent.NeedsRepath = false;
                moveIntent.RepathCooldown = 0f;
                moveIntent.GroupId = 0;

                ref PathBuffer pathBuffer = ref _aspect.PathBuffer.Add(entity);
                pathBuffer.Corners = _worldState.PathCornerPool.Rent();
                pathBuffer.CornerCount = 0;
                pathBuffer.CurrentCornerIndex = 0;
                pathBuffer.HasValidPath = false;
                pathBuffer.PathIncomplete = false;

                ref SteeringState steerState = ref _aspect.SteeringState.Add(entity);
                steerState.SmoothedSteering = Vector3.zero;
                steerState.ForwardCongestion = 0f;
                steerState.IsPivotingInPlace = false;
                steerState.LockedPivotSign = 0f;
                steerState.ContinuousPivotTimer = 0f;
                steerState.CumulativeTurnDegrees = 0f;
                steerState.SpinFuseTimer = 0f;
                steerState.TurnSpeedMultiplier = 1f;

                ref SteeringOutput steerOut = ref _aspect.SteeringOutput.Add(entity);
                steerOut.VelocityOffset = Vector3.zero;
                steerOut.HardDepenetration = Vector3.zero;
                steerOut.SpeedCapMultiplier = 1f;

                WolfEcsView view = _worldState.WolfViewPool.Spawn(spawnPos, rot);
                view.BindEntity((int)entity, visualScale, rng);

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

            for (int i = 0; i < _despawnScratch.Count; i++)
            {
                ProtoEntity entity = _despawnScratch[i];

                if (_aspect.PathBuffer.Has(entity))
                {
                    ref PathBuffer pb = ref _aspect.PathBuffer.Get(entity);
                    _worldState.PathCornerPool.Return(pb.Corners);
                    pb.Corners = null;
                }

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
        }

        private void SyncCounts()
        {
            _worldState.ActiveWolves = _aspect.WolfTag.Len();
            _worldState.SelectedWolves = _aspect.SelectedTag.Len();
        }
    }
}
