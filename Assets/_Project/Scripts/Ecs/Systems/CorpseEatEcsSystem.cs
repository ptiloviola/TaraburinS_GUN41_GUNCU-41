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
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Allows wolves to eat fallen wolf or hunter corpses via the RMB Context Menu (P0.2, 0 GC):
    /// - Restores Satiety, sprays blood bursts, and records CannibalismCount &amp; DarkStress hooks
    ///   on WolfVitals for future pack psychology / Utility AI!
    /// - When a corpse is fully consumed, returns its view cleanly to ComponentPool.
    /// </summary>
    public sealed class CorpseEatEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float ContactRadiusMeters = 2.65f;
        private const float EatRatePerSecond = 16.0f;
        private const float DarkStressPerSecondWolf = 7.5f;
        private const float DarkStressPerSecondHunter = 3.0f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly RuntimeBalanceService _balanceService;
        private readonly FlowFieldCache _flowFieldCache;
        private readonly PackVfxService _vfxService;

        private readonly List<ProtoEntity> _selectedScratch = new List<ProtoEntity>(256);
        private readonly List<Vector3> _slotScratch = new List<Vector3>(256);
        private readonly List<ProtoEntity> _stopMoveScratch = new List<ProtoEntity>(64);
        private readonly List<ProtoEntity> _finishScratch = new List<ProtoEntity>(64);
        private readonly List<ProtoEntity> _depletedCorpsesScratch = new List<ProtoEntity>(16);
        private readonly bool[] _sourceTileMask;

        private ProtoWorld _world;

        public CorpseEatEcsSystem(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            RuntimeBalanceService balanceService,
            FlowFieldCache flowFieldCache,
            PackVfxService vfxService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
            _sourceTileMask = new bool[_flowFieldCache.Map.TotalTiles];
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            if (_inputBuffer.TryConsumeEatCorpseOrder(out EcsEatCorpseOrderRequest req))
            {
                AssignEatCorpseOrder(req);
            }

            if (_aspect.EatCorpseRef.Len() == 0)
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

            _stopMoveScratch.Clear();
            _finishScratch.Clear();
            _depletedCorpsesScratch.Clear();

            foreach (ProtoEntity wolf in _aspect.CorpseEatingWolves)
            {
                ref EatCorpseRef eat = ref _aspect.EatCorpseRef.Get(wolf);
                if (!eat.CorpseEntity.TryUnpack(_world, out ProtoEntity corpseEnt)
                    || !_aspect.CorpseMeat.Has(corpseEnt)
                    || _aspect.CorpseMeat.Get(corpseEnt).Current <= 0f)
                {
                    _finishScratch.Add(wolf);
                    continue;
                }

                Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                Vector3 corpsePos = _aspect.Position.Get(corpseEnt).Value;
                Vector3 toCorpse = corpsePos - wolfPos;
                toCorpse.y = 0f;
                bool inReach = toCorpse.sqrMagnitude <= ContactRadiusMeters * ContactRadiusMeters;

                if (eat.Phase == EatCorpseRef.PhaseApproaching)
                {
                    bool stoppedNear = !_aspect.MovingTag.Has(wolf) && toCorpse.sqrMagnitude <= 3.15f * 3.15f;
                    if (inReach || stoppedNear)
                    {
                        eat.Phase = EatCorpseRef.PhaseStarting;
                        eat.PhaseTimer = Mathf.Max(0.25f, balance.EatStartDuration);
                        if (_aspect.MovingTag.Has(wolf)) _stopMoveScratch.Add(wolf);
                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.EatStart, balance.DefaultCrossFadeDuration, true, true);
                    }

                    continue;
                }

                if (_aspect.MovingTag.Has(wolf)) _stopMoveScratch.Add(wolf);
                RotateHeadingTowards(wolf, toCorpse, dt);

                if (eat.Phase == EatCorpseRef.PhaseStarting)
                {
                    eat.PhaseTimer -= dt;
                    if (eat.PhaseTimer <= 0f)
                    {
                        eat.Phase = EatCorpseRef.PhaseEating;
                        SetAmbientAnim(wolf, GameConstants.AnimatorStates.EatLoop, balance.DefaultCrossFadeDuration, false, true);
                    }

                    continue;
                }

                // PhaseEating: consume corpse meat, restore Satiety, record psychology hooks!
                ref CorpseMeat meat = ref _aspect.CorpseMeat.Get(corpseEnt);
                float bite = EatRatePerSecond * dt;
                meat.Current = Mathf.Max(0f, meat.Current - bite);

                ref WolfVitals vitals = ref _aspect.WolfVitals.Get(wolf);
                vitals.Satiety = Mathf.Min(100f, vitals.Satiety + balance.SatietyPerEatSecond * 0.85f * dt);
                vitals.DarkStress = Mathf.Min(100f, vitals.DarkStress + (meat.IsWolfCorpse ? DarkStressPerSecondWolf : DarkStressPerSecondHunter) * dt);

                eat.BiteVfxTimer -= dt;
                if (eat.BiteVfxTimer <= 0f)
                {
                    eat.BiteVfxTimer = 0.28f + (float)rng.NextDouble() * 0.25f;
                    Vector3 chewPoint = Vector3.Lerp(wolfPos, corpsePos, 0.55f) + Vector3.up * 0.35f;
                    Vector3 spray = (wolfPos - corpsePos).normalized * 0.5f + Vector3.up * 0.85f;
                    _vfxService.SpawnBloodFleshBurst(chewPoint, spray, 0.90f);
                    vitals.CoatBloodAmount = Mathf.Clamp01(vitals.CoatBloodAmount + 0.14f);
                    vitals.CoatBloodFreshness = 1f;
                }

                if (meat.Current <= 0f)
                {
                    if (meat.IsWolfCorpse)
                    {
                        vitals.CannibalismCount++;
                    }

                    _depletedCorpsesScratch.Add(corpseEnt);
                    _finishScratch.Add(wolf);
                }
                else if (vitals.Satiety >= balance.SatietyFullThreshold)
                {
                    if (meat.IsWolfCorpse)
                    {
                        vitals.CannibalismCount++;
                    }

                    _finishScratch.Add(wolf);
                }
            }

            for (int i = 0; i < _stopMoveScratch.Count; i++)
            {
                ProtoEntity wolf = _stopMoveScratch[i];
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
            }

            for (int i = 0; i < _finishScratch.Count; i++)
            {
                ProtoEntity wolf = _finishScratch[i];
                if (_aspect.EatCorpseRef.Has(wolf)) _aspect.EatCorpseRef.Del(wolf);
                if (_aspect.MoveOrderTag.Has(wolf)) _aspect.MoveOrderTag.Del(wolf);
                if (_aspect.MovingTag.Has(wolf)) _aspect.MovingTag.Del(wolf);
                SetAmbientAnim(wolf, GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration, false, false);
            }

            for (int i = 0; i < _depletedCorpsesScratch.Count; i++)
            {
                ProtoEntity corpse = _depletedCorpsesScratch[i];
                if (!_aspect.CorpseMeat.Has(corpse)) continue;

                if (_aspect.WolfViewRef.Has(corpse))
                {
                    ref WolfViewRef vr = ref _aspect.WolfViewRef.Get(corpse);
                    if (vr.View != null)
                    {
                        _worldState.WolfViewPool.Despawn(vr.View);
                        vr.View = null;
                    }
                }
                else if (_aspect.EnemyViewRef.Has(corpse))
                {
                    ref EnemyViewRef er = ref _aspect.EnemyViewRef.Get(corpse);
                    if (er.View != null)
                    {
                        _worldState.AttackTargetPool.Despawn(er.View);
                        er.View = null;
                    }
                }
                else if (_aspect.FoodViewRef.Has(corpse))
                {
                    ref FoodViewRef fr = ref _aspect.FoodViewRef.Get(corpse);
                    if (fr.View != null)
                    {
                        ResourceType resType = _aspect.FoodAmount.Has(corpse)
                            ? _aspect.FoodAmount.Get(corpse).ResourceType
                            : ResourceType.WhiteSheep;
                        _worldState.DespawnResourceView(fr.View, resType);
                        fr.View = null;
                    }
                }

                _world.DelEntity(corpse);
            }
        }

        private void AssignEatCorpseOrder(in EcsEatCorpseOrderRequest req)
        {
            if (!TryFindCorpseEntity(req.CorpseViewComponent, out ProtoEntity corpseEnt))
            {
                return;
            }

            _selectedScratch.Clear();
            foreach (ProtoEntity wolf in _aspect.SelectedWolves)
            {
                if (!_aspect.DeadWolfState.Has(wolf)) _selectedScratch.Add(wolf);
            }

            int count = _selectedScratch.Count;
            if (count == 0) return;

            Vector3 corpsePos = _aspect.Position.Get(corpseEnt).Value;
            FormationMath.CalculateRingSlotsAroundTarget(corpsePos, count, 1.45f, 1.35f, _slotScratch, corpsePos);

            ProtoPackedEntity packedCorpse = _world.PackEntity(corpseEnt);
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;

            Array.Clear(_sourceTileMask, 0, _sourceTileMask.Length);
            FlowFieldWorldMap map = _flowFieldCache.Map;
            for (int i = 0; i < count; i++)
            {
                map.WorldToCellClamped(_aspect.Position.Get(_selectedScratch[i]).Value, out int cx, out int cz);
                _sourceTileMask[map.CellToTileIndex(cx, cz)] = true;
            }

            int fieldId = _flowFieldCache.AcquireOrGetField(corpsePos, _sourceTileMask);

            for (int i = 0; i < count; i++)
            {
                ProtoEntity wolf = _selectedScratch[i];
                WolfLocomotionEcsSystem.TryBeginStandUpIfLying(_aspect, wolf);
                if (_aspect.IdleState.Has(wolf)) _aspect.IdleState.Del(wolf);
                if (_aspect.WanderState.Has(wolf)) _aspect.WanderState.Del(wolf);
                if (_aspect.RestState.Has(wolf)) _aspect.RestState.Del(wolf);
                if (_aspect.AttackTargetRef.Has(wolf)) _aspect.AttackTargetRef.Del(wolf);
                if (_aspect.EatTargetRef.Has(wolf)) _aspect.EatTargetRef.Del(wolf);
                if (_aspect.MovingToResourceState.Has(wolf)) _aspect.MovingToResourceState.Del(wolf);
                if (_aspect.HarvestingResourceState.Has(wolf)) _aspect.HarvestingResourceState.Del(wolf);
                if (_aspect.ReturningToBaseState.Has(wolf)) _aspect.ReturningToBaseState.Del(wolf);
                if (_aspect.DepositingResourceState.Has(wolf)) _aspect.DepositingResourceState.Del(wolf);
                if (_aspect.PatrolRouteState.Has(wolf)) _aspect.PatrolRouteState.Del(wolf);
                if (_aspect.HowlState.Has(wolf)) _aspect.HowlState.Del(wolf);
                if (_aspect.SocialActionState.Has(wolf)) _aspect.SocialActionState.Del(wolf);

                Vector3 slot = i < _slotScratch.Count ? _slotScratch[i] : corpsePos;
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(wolf);
                intent.Destination = slot;
                intent.GroupTargetCenter = corpsePos;
                intent.StoppingDistance = 0.45f;
                intent.DesiredSpeed = balance.PatrolWalkSpeed * 1.35f * _aspect.WolfIdentity.Get(wolf).SpeedMultiplier;
                intent.FlowFieldId = fieldId;
                intent.IsSprint = false;
                intent.ClosestDistToGoal = float.MaxValue;

                ref EatCorpseRef eat = ref _aspect.EatCorpseRef.GetOrAdd(wolf);
                eat.CorpseEntity = packedCorpse;
                eat.AssignedSlot = slot;
                eat.Phase = EatCorpseRef.PhaseApproaching;
                eat.PhaseTimer = 0f;
                eat.BiteVfxTimer = 0.25f;

                _aspect.MoveOrderTag.GetOrAdd(wolf);
                _aspect.MovingTag.GetOrAdd(wolf);
            }
        }

        private bool TryFindCorpseEntity(Component viewComp, out ProtoEntity corpseEnt)
        {
            if (viewComp is WolfEcsView wolfView)
            {
                foreach (ProtoEntity c in _aspect.Corpses)
                {
                    if (_aspect.WolfViewRef.Get(c).View == wolfView && _aspect.CorpseMeat.Has(c))
                    {
                        corpseEnt = c;
                        return true;
                    }
                }
            }
            else if (viewComp is AttackTargetView enemyView)
            {
                foreach (ProtoEntity c in _aspect.HunterCorpses)
                {
                    if (_aspect.EnemyViewRef.Get(c).View == enemyView && _aspect.CorpseMeat.Has(c))
                    {
                        corpseEnt = c;
                        return true;
                    }
                }
            }

            else if (viewComp is SheepEcsView sheepView)
            {
                foreach (ProtoEntity c in _aspect.EdibleCorpses)
                {
                    if (_aspect.FoodViewRef.Has(c) && _aspect.FoodViewRef.Get(c).View == sheepView)
                    {
                        corpseEnt = c;
                        return true;
                    }
                }
            }

            corpseEnt = default;
            return false;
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

        private void SetAmbientAnim(ProtoEntity entity, int stateHash, float fade, bool forceRestart, bool clamp)
        {
            ref AmbientAnimState amb = ref _aspect.AmbientAnimState.GetOrAdd(entity);
            amb.StateHash = stateHash;
            amb.CrossFadeDuration = fade;
            amb.ForceRestart = forceRestart;
            amb.IsLyingPose = false;
            amb.ClampHorizontalMotion = clamp;
            amb.MaxHorizontalOffset = 0.05f;
            amb.Revision++;
        }
    }
}
