using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.Vfx;

namespace WolfPack.Ecs
{
    public sealed class ObstacleCollisionEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float DefaultBodyRadius = 0.46f;
        private const float DefaultLengthFront = 0.65f;
        private const float DefaultLengthBack = 0.55f;
        private const float CenterRadiusMargin = 0.16f;
        private const float SnoutRadiusMargin = 0.14f;
        private const float TailRadiusMargin = 0.12f;
        private const float WolfSpineBroadphaseRadius = 1.85f;
        private const float BroadPhaseMargin = 0.55f;
        private const int SpineResolveIterations = 2;
        private const float TurnstileHubExcludeRadius = 1.85f;
        private const float TurnstileTangentGuideFactor = 0.35f;
        private const float MaxPushStepPerFrame = 0.55f;
        private const float EscapeManeuverDuration = 0.45f;
        private const float EscapeManeuverDistance = 2.4f;
        private const float ReverseStepPushSpeedThreshold = 0.55f;
        private const float ReverseStepBackwardDotThreshold = -0.35f;
        private const float EnemyBodyRadius = 0.80f;
        private const float FoodBodyRadius = 0.86f;
        private const float CorpseBodyRadius = 0.72f;
        private const float CorpseSpinDegreesPerMeter = 30f;
        private const float TargetSnoutClearanceMargin = 0.34f;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        private readonly WolfPackAspect _aspect;
        private readonly DynamicObstacleRegistry _obstacleRegistry;
        private readonly FlowFieldWorldMap _worldMap;
        private readonly PackVfxService _vfxService;
        private readonly RuntimeBalanceService _balanceService;
        private float _corpseGrindVfxCooldown;

        public ObstacleCollisionEcsSystem(
            WolfPackAspect aspect,
            DynamicObstacleRegistry obstacleRegistry,
            FlowFieldWorldMap worldMap,
            PackVfxService vfxService,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
            _worldMap = worldMap ?? throw new ArgumentNullException(nameof(worldMap));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void Run()
        {
            IReadOnlyList<MovingObstacle> blocks = _obstacleRegistry.MovingObstacles;
            IReadOnlyList<RotatingTurnstile> turnstiles = _obstacleRegistry.Turnstiles;
            bool hasTargets = _aspect.EnemyTag.Len() > 0 || _aspect.FoodTag.Len() > 0 || _aspect.CorpseTag.Len() > 0 || _aspect.HunterCorpseTag.Len() > 0 || _aspect.CorpseMeat.Len() > 0;

            if (blocks.Count == 0 && turnstiles.Count == 0 && !hasTargets)
            {
                return;
            }

            float rawDt = Time.deltaTime;
            float dt = rawDt > 0.0001f ? Mathf.Min(rawDt, MaxSimDeltaTime) : 0.016f;
            if (_corpseGrindVfxCooldown > 0f)
            {
                _corpseGrindVfxCooldown -= dt;
            }

            // 1. Sliding orange blocks (MovingObstacle) — 3-point spine collision (snout, center, tail)
            for (int k = 0; k < blocks.Count; k++)
            {
                MovingObstacle block = blocks[k];
                if (block == null || !block.isActiveAndEnabled)
                {
                    continue;
                }

                Transform obsTr = block.transform;
                Vector3 obsPos = obsTr.position;
                Vector3 obsVel = block.CurrentVelocity;
                obsVel.y = 0f;

                Vector3 lossy = obsTr.lossyScale;
                float halfDiag = Mathf.Sqrt(lossy.x * lossy.x + lossy.z * lossy.z) * 0.5f;
                float broadR = halfDiag + WolfSpineBroadphaseRadius + BroadPhaseMargin;
                float broadRSqr = broadR * broadR;

                foreach (ProtoEntity entity in _aspect.AllWolves)
                {
                    ref Position pos = ref _aspect.Position.Get(entity);
                    float dx = pos.Value.x - obsPos.x;
                    float dz = pos.Value.z - obsPos.z;
                    if (dx * dx + dz * dz > broadRSqr)
                    {
                        continue;
                    }

                    ref Heading heading = ref _aspect.Heading.Get(entity);
                    ref BodyCapsule cap = ref _aspect.BodyCapsule.Get(entity);
                    float bodyR = cap.Radius > 0.05f ? cap.Radius : DefaultBodyRadius;
                    float lenFront = cap.LengthFront > 0.05f ? cap.LengthFront : DefaultLengthFront;
                    float lenBack = cap.LengthBack > 0.05f ? cap.LengthBack : DefaultLengthBack;

                    Vector3 startPos = pos.Value;
                    bool hitAny = false;

                    for (int iter = 0; iter < SpineResolveIterations; iter++)
                    {
                        if (!TryPushWolfSpineOutOfObbXZ(
                                obsTr,
                                pos.Value,
                                heading.Forward,
                                lenFront,
                                lenBack,
                                bodyR,
                                obsVel,
                                out Vector3 push))
                        {
                            break;
                        }

                        ApplyNavClampedPositionPush(ref pos, push);
                        hitAny = true;
                    }

                    if (hitAny)
                    {
                        ApplyObstacleImpactReaction(entity, pos.Value - startPos, dt);
                    }
                }
            }

            // 2. Rotating blue turnstile blades (RotatingTurnstile) — 3-point spine collision
            for (int t = 0; t < turnstiles.Count; t++)
            {
                RotatingTurnstile ts = turnstiles[t];
                if (ts == null || !ts.isActiveAndEnabled || ts.BladeTransforms == null)
                {
                    continue;
                }

                Vector3 hubPos = ts.RotorTransform.position;
                float cullR = ts.MaxBladeRadius + WolfSpineBroadphaseRadius + BroadPhaseMargin;
                float cullRSqr = cullR * cullR;
                float spinDir = Mathf.Abs(ts.CurrentSpeedDegPerSec) > 0.001f ? Mathf.Sign(ts.CurrentSpeedDegPerSec) : 1f;
                Transform[] blades = ts.BladeTransforms;

                foreach (ProtoEntity entity in _aspect.AllWolves)
                {
                    ref Position pos = ref _aspect.Position.Get(entity);
                    float hdx = pos.Value.x - hubPos.x;
                    float hdz = pos.Value.z - hubPos.z;
                    float radSqr = hdx * hdx + hdz * hdz;
                    if (radSqr > cullRSqr)
                    {
                        continue;
                    }

                    ref Heading heading = ref _aspect.Heading.Get(entity);
                    ref BodyCapsule cap = ref _aspect.BodyCapsule.Get(entity);
                    float bodyR = cap.Radius > 0.05f ? cap.Radius : DefaultBodyRadius;
                    float lenFront = cap.LengthFront > 0.05f ? cap.LengthFront : DefaultLengthFront;
                    float lenBack = cap.LengthBack > 0.05f ? cap.LengthBack : DefaultLengthBack;

                    Vector3 startPos = pos.Value;
                    bool hitAny = false;

                    // Keep wolves (including snouts) out of the central blade-cross hub so Blade_A & Blade_B never trap them
                    if (radSqr < TurnstileHubExcludeRadius * TurnstileHubExcludeRadius)
                    {
                        float r = Mathf.Sqrt(radSqr);
                        Vector3 radialOut = r > 0.001f
                            ? new Vector3(hdx / r, 0f, hdz / r)
                            : Vector3.right;
                        float radialPushDist = (TurnstileHubExcludeRadius - r) + 0.08f;
                        ApplyNavClampedPositionPush(ref pos, radialOut * radialPushDist);
                        hitAny = true;

                        hdx = pos.Value.x - hubPos.x;
                        hdz = pos.Value.z - hubPos.z;
                        radSqr = hdx * hdx + hdz * hdz;
                    }

                    Vector3 radiusVec = new Vector3(hdx, 0f, hdz);
                    Vector3 tangentHint = radSqr > 0.001f
                        ? Vector3.Cross(Vector3.up * spinDir, radiusVec).normalized
                        : Vector3.zero;

                    for (int iter = 0; iter < SpineResolveIterations; iter++)
                    {
                        bool iterHit = false;
                        for (int b = 0; b < blades.Length; b++)
                        {
                            Transform bladeTr = blades[b];
                            if (bladeTr == null || !bladeTr.gameObject.activeInHierarchy)
                            {
                                continue;
                            }

                            if (!TryPushWolfSpineOutOfObbXZ(
                                    bladeTr,
                                    pos.Value,
                                    heading.Forward,
                                    lenFront,
                                    lenBack,
                                    bodyR,
                                    tangentHint,
                                    out Vector3 push))
                            {
                                continue;
                            }

                            // Clean OBB separation + gentle tangential guide (exact OOP parity)
                            Vector3 guidedPush = push + tangentHint * (push.magnitude * TurnstileTangentGuideFactor);
                            ApplyNavClampedPositionPush(ref pos, guidedPush);
                            hitAny = true;
                            iterHit = true;
                        }

                        if (!iterHit)
                        {
                            break;
                        }
                    }

                    if (hitAny)
                    {
                        ApplyObstacleImpactReaction(entity, pos.Value - startPos, dt);
                    }
                }
            }

            // 3. Solid circular depenetration around active Enemies & Food targets (keeps wolf snouts outside bodies!)
            //    + prevent moving blocks & turnstiles from ghosting through enemies/food!
            if (_aspect.EnemyTag.Len() > 0)
            {
                foreach (ProtoEntity enemy in _aspect.ActiveEnemies)
                {
                    ref Position targetPos = ref _aspect.Position.Get(enemy);
                    WolfPack.Units.WorldTargets.AttackTargetView enemyView = _aspect.EnemyViewRef.Get(enemy).View;
                    if (enemyView != null && !(enemyView is WolfPack.Units.WorldTargets.HunterEcsView))
                    {
                        if (PushTargetOutOfDynamicObstacles(ref targetPos, EnemyBodyRadius, blocks, turnstiles))
                        {
                            enemyView.transform.position = targetPos.Value;
                        }
                    }

                    PushWolvesOutOfTargetCircle(targetPos.Value, EnemyBodyRadius, dt, allowReaction: true);
                }
            }

            if (_aspect.FoodTag.Len() > 0)
            {
                foreach (ProtoEntity food in _aspect.ActiveFoods)
                {
                    if (_aspect.SheepAiState.Has(food)
                        && _aspect.SheepAiState.Get(food).Mode == SheepAiState.ModeCarried)
                    {
                        continue;
                    }

                    if (_aspect.FoodViewRef.Has(food)
                        && _aspect.FoodViewRef.Get(food).View is WolfPack.Units.WorldTargets.BurgerMushroomView carriedBurger
                        && carriedBurger.IsCarried)
                    {
                        continue;
                    }

                    ref Position targetPos = ref _aspect.Position.Get(food);
                    if (PushTargetOutOfDynamicObstacles(ref targetPos, FoodBodyRadius, blocks, turnstiles))
                    {
                        WolfPack.Units.WorldTargets.ResourcePointView foodView = _aspect.FoodViewRef.Get(food).View;
                        if (foodView != null) foodView.transform.position = targetPos.Value;
                    }

                    PushWolvesOutOfTargetCircle(targetPos.Value, FoodBodyRadius, dt, allowReaction: true);
                }
            }

            // 4. Corpses (wolf, hunter & sheep!) as physical obstacles: living wolves step around them; blocks & turnstiles shove/spin & smear blood!
            if (_aspect.CorpseTag.Len() > 0 || _aspect.HunterCorpseTag.Len() > 0 || _aspect.CorpseMeat.Len() > 0)
            {
                ResolveCorpsesPhysics(blocks, turnstiles, dt);
            }
        }

        private void ResolveCorpsesPhysics(
            IReadOnlyList<MovingObstacle> blocks,
            IReadOnlyList<RotatingTurnstile> turnstiles,
            float dt)
        {
            foreach (ProtoEntity corpse in _aspect.Corpses)
            {
                ref Position corpsePos = ref _aspect.Position.Get(corpse);
                ref Heading corpseHeading = ref _aspect.Heading.Get(corpse);
                WolfEcsView view = _aspect.WolfViewRef.Get(corpse).View;

                bool corpseMoved = false;

                // Moving orange blocks shove & spin corpses across the snow with blood smear
                for (int k = 0; k < blocks.Count; k++)
                {
                    MovingObstacle block = blocks[k];
                    if (block == null || !block.isActiveAndEnabled)
                    {
                        continue;
                    }

                    Transform obsTr = block.transform;
                    Vector3 obsVel = block.CurrentVelocity;
                    obsVel.y = 0f;
                    if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                            obsTr,
                            UnitCubeHalfExtents,
                            corpsePos.Value,
                            CorpseBodyRadius,
                            obsVel,
                            out Vector3 push))
                    {
                        float pushDist = push.magnitude;
                        ApplyNavClampedPositionPush(ref corpsePos, push);
                        float spinSign = Vector3.Cross(obsVel, push).y >= 0f ? 1f : -1f;
                        corpseHeading.YawDeg = (corpseHeading.YawDeg + spinSign * pushDist * CorpseSpinDegreesPerMeter) % 360f;
                        corpseMoved = true;

                        EmitCorpseGrindBlood(corpsePos.Value, push, isCentrifugal: false);
                    }
                }

                // Rotating blue turnstiles shove, spin & centrifugally fling blood chunks from corpses
                for (int t = 0; t < turnstiles.Count; t++)
                {
                    RotatingTurnstile ts = turnstiles[t];
                    if (ts == null || !ts.isActiveAndEnabled || ts.BladeTransforms == null)
                    {
                        continue;
                    }

                    Vector3 hubPos = ts.RotorTransform.position;
                    float cullR = ts.MaxBladeRadius + CorpseBodyRadius + 0.6f;
                    float hdx = corpsePos.Value.x - hubPos.x;
                    float hdz = corpsePos.Value.z - hubPos.z;
                    if (hdx * hdx + hdz * hdz > cullR * cullR)
                    {
                        continue;
                    }

                    float spinDir = Mathf.Abs(ts.CurrentSpeedDegPerSec) > 0.001f ? Mathf.Sign(ts.CurrentSpeedDegPerSec) : 1f;
                    Vector3 tangent = Vector3.Cross(Vector3.up * spinDir, new Vector3(hdx, 0f, hdz)).normalized;
                    Transform[] blades = ts.BladeTransforms;

                    for (int b = 0; b < blades.Length; b++)
                    {
                        Transform bladeTr = blades[b];
                        if (bladeTr == null || !bladeTr.gameObject.activeInHierarchy)
                        {
                            continue;
                        }

                        if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                                bladeTr,
                                UnitCubeHalfExtents,
                                corpsePos.Value,
                                CorpseBodyRadius,
                                tangent,
                                out Vector3 push))
                        {
                            float pushDist = push.magnitude;
                            ApplyNavClampedPositionPush(ref corpsePos, push + tangent * (pushDist * 0.30f));
                            corpseHeading.YawDeg = (corpseHeading.YawDeg + spinDir * pushDist * CorpseSpinDegreesPerMeter) % 360f;
                            corpseMoved = true;

                            EmitCorpseGrindBlood(corpsePos.Value, tangent + Vector3.up * 0.4f, isCentrifugal: true);
                        }
                    }
                }

                if (corpseMoved && view != null)
                {
                    view.SyncTransform(corpsePos.Value, Quaternion.Euler(0f, corpseHeading.YawDeg, 0f));
                }

                // Living wolves gently step around resting corpses (compact radius so narrow maze corridors never plug)
                PushWolvesOutOfTargetCircle(corpsePos.Value, CorpseBodyRadius * 0.62f, dt, allowReaction: true);
            }

            // Hunter corpses: blocks & turnstiles shove, spin & grind them with bloody trails just like wolf corpses!
            // In Death.fbx the cowboy falls backward so his torso/head lie ~0.85m behind the root pivot at his feet;
            // we test BOTH feet (corpsePos) AND torso (corpsePos - forward * 0.85m) so blocks never clip his upper body!
            foreach (ProtoEntity hunterCorpse in _aspect.HunterCorpses)
            {
                ref Position corpsePos = ref _aspect.Position.Get(hunterCorpse);
                ref Heading corpseHeading = ref _aspect.Heading.Get(hunterCorpse);
                WolfPack.Units.WorldTargets.AttackTargetView view = _aspect.EnemyViewRef.Get(hunterCorpse).View;
                bool corpseMoved = false;

                Vector3 torsoPos = corpsePos.Value - corpseHeading.Forward * 0.85f;

                for (int k = 0; k < blocks.Count; k++)
                {
                    MovingObstacle block = blocks[k];
                    if (block == null || !block.isActiveAndEnabled) continue;

                    Vector3 obsVel = block.CurrentVelocity;
                    obsVel.y = 0f;
                    bool hitFeet = Geometry2D.PushPointOutOfOrientedBoxXZ(
                        block.transform, UnitCubeHalfExtents, corpsePos.Value, CorpseBodyRadius, obsVel, out Vector3 pushFeet);
                    bool hitTorso = Geometry2D.PushPointOutOfOrientedBoxXZ(
                        block.transform, UnitCubeHalfExtents, torsoPos, CorpseBodyRadius, obsVel, out Vector3 pushTorso);

                    if (hitFeet || hitTorso)
                    {
                        Vector3 push = (!hitTorso || (hitFeet && pushFeet.sqrMagnitude >= pushTorso.sqrMagnitude))
                            ? pushFeet
                            : pushTorso;
                        float pushDist = push.magnitude;
                        ApplyNavClampedPositionPush(ref corpsePos, push);
                        float spinSign = Vector3.Cross(obsVel, push).y >= 0f ? 1f : -1f;
                        corpseHeading.YawDeg = (corpseHeading.YawDeg + spinSign * pushDist * CorpseSpinDegreesPerMeter) % 360f;
                        float rad = corpseHeading.YawDeg * Mathf.Deg2Rad;
                        corpseHeading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                        torsoPos = corpsePos.Value - corpseHeading.Forward * 0.85f;
                        corpseMoved = true;
                        EmitCorpseGrindBlood(torsoPos, push, isCentrifugal: false);
                    }
                }

                for (int t = 0; t < turnstiles.Count; t++)
                {
                    RotatingTurnstile ts = turnstiles[t];
                    if (ts == null || !ts.isActiveAndEnabled || ts.BladeTransforms == null) continue;

                    Vector3 hubPos = ts.RotorTransform.position;
                    float cullR = ts.MaxBladeRadius + CorpseBodyRadius + 1.5f;
                    float hdx = corpsePos.Value.x - hubPos.x;
                    float hdz = corpsePos.Value.z - hubPos.z;
                    if (hdx * hdx + hdz * hdz > cullR * cullR) continue;

                    float spinDir = Mathf.Abs(ts.CurrentSpeedDegPerSec) > 0.001f ? Mathf.Sign(ts.CurrentSpeedDegPerSec) : 1f;
                    Vector3 tangent = Vector3.Cross(Vector3.up * spinDir, new Vector3(hdx, 0f, hdz)).normalized;
                    Transform[] blades = ts.BladeTransforms;

                    for (int b = 0; b < blades.Length; b++)
                    {
                        Transform bladeTr = blades[b];
                        if (bladeTr == null || !bladeTr.gameObject.activeInHierarchy) continue;

                        bool hitFeet = Geometry2D.PushPointOutOfOrientedBoxXZ(
                            bladeTr, UnitCubeHalfExtents, corpsePos.Value, CorpseBodyRadius, tangent, out Vector3 pushFeet);
                        bool hitTorso = Geometry2D.PushPointOutOfOrientedBoxXZ(
                            bladeTr, UnitCubeHalfExtents, torsoPos, CorpseBodyRadius, tangent, out Vector3 pushTorso);

                        if (hitFeet || hitTorso)
                        {
                            Vector3 push = (!hitTorso || (hitFeet && pushFeet.sqrMagnitude >= pushTorso.sqrMagnitude))
                                ? pushFeet
                                : pushTorso;
                            float pushDist = push.magnitude;
                            ApplyNavClampedPositionPush(ref corpsePos, push + tangent * (pushDist * 0.30f));
                            corpseHeading.YawDeg = (corpseHeading.YawDeg + spinDir * pushDist * CorpseSpinDegreesPerMeter) % 360f;
                            float rad = corpseHeading.YawDeg * Mathf.Deg2Rad;
                            corpseHeading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                            torsoPos = corpsePos.Value - corpseHeading.Forward * 0.85f;
                            corpseMoved = true;
                            EmitCorpseGrindBlood(torsoPos, tangent + Vector3.up * 0.4f, isCentrifugal: true);
                        }
                    }
                }

                if (corpseMoved && view != null)
                {
                    view.transform.SetPositionAndRotation(corpsePos.Value, Quaternion.Euler(0f, corpseHeading.YawDeg, 0f));
                }

                PushWolvesOutOfTargetCircle(corpsePos.Value, CorpseBodyRadius * 0.65f, dt, allowReaction: true);
                PushWolvesOutOfTargetCircle(torsoPos, CorpseBodyRadius * 0.65f, dt, allowReaction: true);
            }

            // Sheep corpses: full corpse physics (moving blocks & turnstiles shove, spin & smear blood; living wolves step around!)
            foreach (ProtoEntity sheepCorpse in _aspect.EdibleCorpses)
            {
                if (!_aspect.SheepAiState.Has(sheepCorpse)
                    || _aspect.SheepAiState.Get(sheepCorpse).Mode != SheepAiState.ModeDead
                    || !_aspect.Heading.Has(sheepCorpse)
                    || !_aspect.FoodViewRef.Has(sheepCorpse))
                {
                    continue;
                }

                ref Position corpsePos = ref _aspect.Position.Get(sheepCorpse);
                ref Heading corpseHeading = ref _aspect.Heading.Get(sheepCorpse);
                WolfPack.Units.WorldTargets.ResourcePointView view = _aspect.FoodViewRef.Get(sheepCorpse).View;
                bool corpseMoved = false;

                for (int k = 0; k < blocks.Count; k++)
                {
                    MovingObstacle block = blocks[k];
                    if (block == null || !block.isActiveAndEnabled) continue;

                    Vector3 obsVel = block.CurrentVelocity;
                    obsVel.y = 0f;
                    if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                            block.transform, UnitCubeHalfExtents, corpsePos.Value, CorpseBodyRadius, obsVel, out Vector3 push))
                    {
                        float pushDist = push.magnitude;
                        ApplyNavClampedPositionPush(ref corpsePos, push);
                        float spinSign = Vector3.Cross(obsVel, push).y >= 0f ? 1f : -1f;
                        corpseHeading.YawDeg = (corpseHeading.YawDeg + spinSign * pushDist * CorpseSpinDegreesPerMeter) % 360f;
                        corpseMoved = true;
                        EmitCorpseGrindBlood(corpsePos.Value, push, isCentrifugal: false);
                    }
                }

                for (int t = 0; t < turnstiles.Count; t++)
                {
                    RotatingTurnstile ts = turnstiles[t];
                    if (ts == null || !ts.isActiveAndEnabled || ts.BladeTransforms == null) continue;

                    Vector3 hubPos = ts.RotorTransform.position;
                    float cullR = ts.MaxBladeRadius + CorpseBodyRadius + 0.6f;
                    float hdx = corpsePos.Value.x - hubPos.x;
                    float hdz = corpsePos.Value.z - hubPos.z;
                    if (hdx * hdx + hdz * hdz > cullR * cullR) continue;

                    float spinDir = Mathf.Abs(ts.CurrentSpeedDegPerSec) > 0.001f ? Mathf.Sign(ts.CurrentSpeedDegPerSec) : 1f;
                    Vector3 tangent = Vector3.Cross(Vector3.up * spinDir, new Vector3(hdx, 0f, hdz)).normalized;
                    Transform[] blades = ts.BladeTransforms;

                    for (int b = 0; b < blades.Length; b++)
                    {
                        Transform bladeTr = blades[b];
                        if (bladeTr == null || !bladeTr.gameObject.activeInHierarchy) continue;

                        if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                                bladeTr, UnitCubeHalfExtents, corpsePos.Value, CorpseBodyRadius, tangent, out Vector3 push))
                        {
                            float pushDist = push.magnitude;
                            ApplyNavClampedPositionPush(ref corpsePos, push + tangent * (pushDist * 0.30f));
                            corpseHeading.YawDeg = (corpseHeading.YawDeg + spinDir * pushDist * CorpseSpinDegreesPerMeter) % 360f;
                            corpseMoved = true;
                            EmitCorpseGrindBlood(corpsePos.Value, tangent + Vector3.up * 0.4f, isCentrifugal: true);
                        }
                    }
                }

                if (corpseMoved && view != null)
                {
                    view.transform.SetPositionAndRotation(corpsePos.Value, Quaternion.Euler(0f, corpseHeading.YawDeg, 0f));
                }

                PushWolvesOutOfTargetCircle(corpsePos.Value, CorpseBodyRadius * 0.62f, dt, allowReaction: true);
            }
        }

        private bool PushTargetOutOfDynamicObstacles(
            ref Position targetPos,
            float targetRadius,
            IReadOnlyList<MovingObstacle> blocks,
            IReadOnlyList<RotatingTurnstile> turnstiles)
        {
            bool moved = false;

            for (int k = 0; k < blocks.Count; k++)
            {
                MovingObstacle block = blocks[k];
                if (block == null || !block.isActiveAndEnabled)
                {
                    continue;
                }

                Vector3 obsVel = block.CurrentVelocity;
                obsVel.y = 0f;
                if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                        block.transform,
                        UnitCubeHalfExtents,
                        targetPos.Value,
                        targetRadius + 0.12f,
                        obsVel,
                        out Vector3 push))
                {
                    ApplyNavClampedPositionPush(ref targetPos, push);
                    moved = true;
                }
            }

            for (int t = 0; t < turnstiles.Count; t++)
            {
                RotatingTurnstile ts = turnstiles[t];
                if (ts == null || !ts.isActiveAndEnabled || ts.BladeTransforms == null)
                {
                    continue;
                }

                Vector3 hubPos = ts.RotorTransform.position;
                float cullR = ts.MaxBladeRadius + targetRadius + 0.6f;
                float hdx = targetPos.Value.x - hubPos.x;
                float hdz = targetPos.Value.z - hubPos.z;
                if (hdx * hdx + hdz * hdz > cullR * cullR)
                {
                    continue;
                }

                float spinDir = Mathf.Abs(ts.CurrentSpeedDegPerSec) > 0.001f ? Mathf.Sign(ts.CurrentSpeedDegPerSec) : 1f;
                Vector3 tangent = Vector3.Cross(Vector3.up * spinDir, new Vector3(hdx, 0f, hdz)).normalized;
                Transform[] blades = ts.BladeTransforms;

                for (int b = 0; b < blades.Length; b++)
                {
                    Transform bladeTr = blades[b];
                    if (bladeTr == null || !bladeTr.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                            bladeTr,
                            UnitCubeHalfExtents,
                            targetPos.Value,
                            targetRadius + 0.12f,
                            tangent,
                            out Vector3 push))
                    {
                        ApplyNavClampedPositionPush(ref targetPos, push + tangent * (push.magnitude * 0.25f));
                        moved = true;
                    }
                }
            }

            return moved;
        }

        private void EmitCorpseGrindBlood(Vector3 pos, Vector3 dir, bool isCentrifugal)
        {
            if (_corpseGrindVfxCooldown > 0f)
            {
                return;
            }

            _corpseGrindVfxCooldown = 0.14f;
            Color bloodColor = _vfxService.GetCurrentBloodColor();
            _vfxService.SpawnSmearTrailDecal(pos, dir, bloodColor, 0.90f);
            if (isCentrifugal)
            {
                _vfxService.SpawnCentrifugalBloodSpray(pos + Vector3.up * 0.35f, dir, bloodColor, 0.85f, 0.75f, includeChunks: true);
            }
        }

        private void PushWolvesOutOfTargetCircle(Vector3 targetPos, float targetRadius, float dt, bool allowReaction)
        {
            float broadR = targetRadius + WolfSpineBroadphaseRadius + 0.35f;
            float broadRSqr = broadR * broadR;

            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                ref Position pos = ref _aspect.Position.Get(entity);
                float dx = pos.Value.x - targetPos.x;
                float dz = pos.Value.z - targetPos.z;
                if (dx * dx + dz * dz > broadRSqr)
                {
                    continue;
                }

                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref BodyCapsule cap = ref _aspect.BodyCapsule.Get(entity);
                float bodyR = cap.Radius > 0.05f ? cap.Radius : DefaultBodyRadius;
                float lenFront = cap.LengthFront > 0.05f ? cap.LengthFront : DefaultLengthFront;

                // Check both body center AND protruding snout point against target cylinder
                Vector3 bestPush = Vector3.zero;
                float bestPushSqr = 0f;

                float centerMinDist = targetRadius + bodyR + CenterRadiusMargin;
                float cDistSqr = dx * dx + dz * dz;
                if (cDistSqr < centerMinDist * centerMinDist)
                {
                    float cDist = Mathf.Sqrt(cDistSqr);
                    Vector3 dir = cDist > 0.001f ? new Vector3(dx / cDist, 0f, dz / cDist) : -heading.Forward;
                    Vector3 push = dir * (centerMinDist - cDist);
                    float pSqr = push.sqrMagnitude;
                    if (pSqr > bestPushSqr)
                    {
                        bestPushSqr = pSqr;
                        bestPush = push;
                    }
                }

                Vector3 snoutPos = pos.Value + heading.Forward * lenFront;
                float sdx = snoutPos.x - targetPos.x;
                float sdz = snoutPos.z - targetPos.z;
                float snoutMinDist = targetRadius + bodyR + TargetSnoutClearanceMargin;
                float sDistSqr = sdx * sdx + sdz * sdz;
                if (sDistSqr < snoutMinDist * snoutMinDist)
                {
                    float sDist = Mathf.Sqrt(sDistSqr);
                    Vector3 dir = sDist > 0.001f ? new Vector3(sdx / sDist, 0f, sdz / sDist) : -heading.Forward;
                    Vector3 push = dir * (snoutMinDist - sDist);
                    float pSqr = push.sqrMagnitude;
                    if (pSqr > bestPushSqr)
                    {
                        bestPushSqr = pSqr;
                        bestPush = push;
                    }
                }

                if (bestPushSqr > 0.000001f)
                {
                    Vector3 startPos = pos.Value;
                    ApplyNavClampedPositionPush(ref pos, bestPush);
                    if (allowReaction)
                    {
                        ApplySoftTargetPushReaction(entity, pos.Value - startPos, dt);
                    }
                }
            }
        }

        private void ApplySoftTargetPushReaction(ProtoEntity entity, Vector3 actualPush, float dt)
        {
            actualPush.y = 0f;
            float actualDist = actualPush.magnitude;
            if (actualDist < 0.0005f)
            {
                return;
            }

            if (_aspect.DeadWolfState.Has(entity)
                || _aspect.DuelState.Has(entity)
                || _aspect.HowlState.Has(entity)
                || _aspect.ReturningToBaseState.Has(entity))
            {
                return;
            }

            // Do not override active biting / eating animations around a target ring
            if (_aspect.AttackTargetRef.Has(entity)
                && _aspect.AttackTargetRef.Get(entity).Phase >= AttackTargetRef.PhaseWindUp)
            {
                return;
            }

            if (_aspect.EatTargetRef.Has(entity)
                && _aspect.EatTargetRef.Get(entity).Phase >= EatTargetRef.PhaseStarting)
            {
                return;
            }

            if (_aspect.EatCorpseRef.Has(entity)
                && _aspect.EatCorpseRef.Get(entity).Phase >= EatCorpseRef.PhaseStarting)
            {
                return;
            }

            bool isStationaryLocked = false;
            if (_aspect.AmbientAnimState.Has(entity))
            {
                ref AmbientAnimState amb = ref _aspect.AmbientAnimState.Get(entity);
                isStationaryLocked = amb.IsLyingPose || amb.ClampHorizontalMotion;
            }

            if (isStationaryLocked)
            {
                return;
            }

            ref readonly WolfBalanceData wolfCfg = ref _balanceService.Wolf;
            float sideStepEnter = Mathf.Clamp(
                wolfCfg.SideStepEnterSpeed > 0.02f ? wolfCfg.SideStepEnterSpeed : 0.22f,
                0.10f,
                0.80f);
            float sideStepHold = Mathf.Clamp(
                wolfCfg.SideStepHoldDuration > 0.05f ? wolfCfg.SideStepHoldDuration : 0.40f,
                0.15f,
                1.00f);

            Vector3 pushDir = actualPush / actualDist;
            float pushSpeed = actualDist / dt;

            ref Velocity vel = ref _aspect.Velocity.Get(entity);
            ref Heading heading = ref _aspect.Heading.Get(entity);
            Vector3 rightFwd = new Vector3(heading.Forward.z, 0f, -heading.Forward.x);
            float fwdDotPush = Vector3.Dot(heading.Forward, pushDir);
            float latDotPush = Vector3.Dot(rightFwd, pushDir);
            float signedPushSpeed = pushSpeed * fwdDotPush;
            float signedLatPushSpeed = Mathf.Clamp(pushSpeed * latDotPush, -2.4f, 2.4f);
            float latSmoothT = 1f - Mathf.Exp(-10.0f * dt);

            vel.RealWorldSpeed = Mathf.Max(vel.RealWorldSpeed, Mathf.Min(pushSpeed, 2.6f));
            vel.SignedLateralGroundSpeed = Mathf.Lerp(vel.SignedLateralGroundSpeed, signedLatPushSpeed, latSmoothT);
            vel.LateralGroundSpeed = Mathf.Max(vel.LateralGroundSpeed, Mathf.Abs(vel.SignedLateralGroundSpeed));

            bool isPredominantlySideways = Mathf.Abs(latDotPush) >= 0.42f
                                           && Mathf.Abs(latDotPush) >= Mathf.Abs(fwdDotPush);

            if (!isPredominantlySideways && fwdDotPush < ReverseStepBackwardDotThreshold)
            {
                float backSpd = Mathf.Min(-signedPushSpeed, 2.4f);
                vel.SignedForwardGroundSpeed = Mathf.Min(vel.SignedForwardGroundSpeed, -backSpd);
                vel.BackwardPushSpeed = Mathf.Max(vel.BackwardPushSpeed, backSpd);
                if (backSpd > ReverseStepPushSpeedThreshold)
                {
                    float targetRev = Mathf.Clamp01((backSpd - ReverseStepPushSpeedThreshold) / 1.4f);
                    vel.ReverseStepIntensity = Mathf.Max(vel.ReverseStepIntensity, targetRev);
                }
            }
            else if (isPredominantlySideways
                     && pushSpeed >= sideStepEnter
                     && vel.ForwardSpeed < 1.25f
                     && _aspect.LocomotionManeuverState.Has(entity))
            {
                ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                bool inLockedPhase = maneuver.Mode == LocomotionManeuverState.ModeRunStopSkid
                                     || maneuver.Mode == LocomotionManeuverState.ModeRunBrakeToWalk
                                     || maneuver.Mode == LocomotionManeuverState.ModePivot90R
                                     || maneuver.Mode == LocomotionManeuverState.ModePivot90L
                                     || maneuver.Mode == LocomotionManeuverState.ModePivot180R
                                     || maneuver.Mode == LocomotionManeuverState.ModePivot180L
                                     || maneuver.Mode == LocomotionManeuverState.ModeSideHopL
                                     || maneuver.Mode == LocomotionManeuverState.ModeSideHopR;
                if (!inLockedPhase)
                {
                    byte targetSide = signedLatPushSpeed >= 0f
                        ? LocomotionManeuverState.ModeSideStepR
                        : LocomotionManeuverState.ModeSideStepL;
                    bool inSideStep = maneuver.Mode == LocomotionManeuverState.ModeSideStepL
                                      || maneuver.Mode == LocomotionManeuverState.ModeSideStepR;
                    if (!inSideStep)
                    {
                        maneuver.Mode = targetSide;
                        maneuver.SideStepHoldTimer = 0f;
                        maneuver.Revision++;
                    }
                    else if (maneuver.Mode != targetSide && maneuver.SideStepHoldTimer >= sideStepHold)
                    {
                        maneuver.Mode = targetSide;
                        maneuver.SideStepHoldTimer = 0f;
                        maneuver.Revision++;
                    }
                }
            }
        }

        private static bool TryPushWolfSpineOutOfObbXZ(
            Transform obbTr,
            Vector3 centerPos,
            Vector3 forward,
            float lenFront,
            float lenBack,
            float bodyRadius,
            Vector3 pushHint,
            out Vector3 deepestPush)
        {
            deepestPush = Vector3.zero;
            float bestSqr = 0f;

            // 1) Center capsule core
            if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                    obbTr,
                    UnitCubeHalfExtents,
                    centerPos,
                    bodyRadius + CenterRadiusMargin,
                    pushHint,
                    out Vector3 centerPush))
            {
                float sqr = centerPush.sqrMagnitude;
                if (sqr > bestSqr)
                {
                    bestSqr = sqr;
                    deepestPush = centerPush;
                }
            }

            // 2) Head / snout point — prevents noses & chests clipping through blocks and blades!
            Vector3 snoutPos = centerPos + forward * lenFront;
            if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                    obbTr,
                    UnitCubeHalfExtents,
                    snoutPos,
                    bodyRadius + SnoutRadiusMargin,
                    pushHint,
                    out Vector3 snoutPush))
            {
                float sqr = snoutPush.sqrMagnitude;
                if (sqr > bestSqr)
                {
                    bestSqr = sqr;
                    deepestPush = snoutPush;
                }
            }

            // 3) Hindquarters / tail point — prevents rear legs & tails clipping through rotating blades!
            Vector3 tailPos = centerPos - forward * lenBack;
            if (Geometry2D.PushPointOutOfOrientedBoxXZ(
                    obbTr,
                    UnitCubeHalfExtents,
                    tailPos,
                    bodyRadius + TailRadiusMargin,
                    pushHint,
                    out Vector3 tailPush))
            {
                float sqr = tailPush.sqrMagnitude;
                if (sqr > bestSqr)
                {
                    bestSqr = sqr;
                    deepestPush = tailPush;
                }
            }

            return bestSqr > 0.000001f;
        }

        private void ApplyNavClampedPositionPush(ref Position pos, Vector3 push)
        {
            push.y = 0f;
            float magSqr = push.sqrMagnitude;
            if (magSqr < 0.000001f)
            {
                return;
            }

            if (magSqr > MaxPushStepPerFrame * MaxPushStepPerFrame)
            {
                push = push * (MaxPushStepPerFrame / Mathf.Sqrt(magSqr));
            }

            Vector3 nextPos = pos.Value + push;
            float topY = _worldMap.SampleExactWalkableTopY(nextPos, pos.Value.y);
            if (topY - pos.Value.y <= 0.65f)
            {
                nextPos.y = topY;
            }

            if (NavMesh.SamplePosition(nextPos, out NavMeshHit hit, 2.2f, NavMesh.AllAreas))
            {
                Vector3 resolved = hit.position;
                if (topY - pos.Value.y <= 0.65f && resolved.y < topY)
                {
                    resolved.y = topY;
                }

                pos.Value = resolved;
            }
            else
            {
                pos.Value = nextPos;
            }
        }

        private void ApplyObstacleImpactReaction(ProtoEntity entity, Vector3 actualPush, float dt)
        {
            actualPush.y = 0f;
            float actualDist = actualPush.magnitude;
            if (actualDist < 0.0005f)
            {
                return;
            }

            Vector3 pushDir = actualPush / actualDist;
            float pushSpeed = actualDist / dt;

            ref Position pos = ref _aspect.Position.Get(entity);
            ref Velocity vel = ref _aspect.Velocity.Get(entity);
            ref Heading heading = ref _aspect.Heading.Get(entity);
            ref SteeringState steer = ref _aspect.SteeringState.Get(entity);
            steer.IsSprintGaitActive = false;
            steer.GaitHoldTimer = Mathf.Max(steer.GaitHoldTimer, 0.35f);

            // Feed real impact push into animator metrics so wolves react organically with paws:
            // - predominantly head-on backward push -> T1_Walk_Reverse_Clean (reverse step)
            // - predominantly sideways fast shove (>= 1.35 m/s) -> T1_SideHop_L / T1_SideHop_R (REQ-M3)
            // - predominantly sideways moderate shove -> T1_SideStep_L / T1_SideStep_R r03 (REQ-M4, 0.69 m/s)
            // Game physics (OBB depenetration) is NOT modified for animation.
            Vector3 rightFwd = new Vector3(heading.Forward.z, 0f, -heading.Forward.x);
            float fwdDotPush = Vector3.Dot(heading.Forward, pushDir);
            float latDotPush = Vector3.Dot(rightFwd, pushDir);
            float signedPushSpeed = pushSpeed * fwdDotPush;
            float signedLatPushSpeed = Mathf.Clamp(pushSpeed * latDotPush, -4.0f, 4.0f);
            float latSmoothT = 1f - Mathf.Exp(-12.0f * dt);

            vel.RealWorldSpeed = Mathf.Max(vel.RealWorldSpeed, Mathf.Min(pushSpeed, 4.0f));
            vel.SignedLateralGroundSpeed = Mathf.Lerp(vel.SignedLateralGroundSpeed, signedLatPushSpeed, latSmoothT);
            vel.LateralGroundSpeed = Mathf.Max(vel.LateralGroundSpeed, Mathf.Abs(vel.SignedLateralGroundSpeed));

            bool isPredominantlySideways = Mathf.Abs(latDotPush) >= 0.45f
                                           && Mathf.Abs(latDotPush) >= Mathf.Abs(fwdDotPush);

            if (!isPredominantlySideways && fwdDotPush < ReverseStepBackwardDotThreshold)
            {
                float backSpd = Mathf.Min(-signedPushSpeed, 3.8f);
                vel.SignedForwardGroundSpeed = Mathf.Min(vel.SignedForwardGroundSpeed, -backSpd);
                vel.BackwardPushSpeed = Mathf.Max(vel.BackwardPushSpeed, backSpd);
                if (backSpd > ReverseStepPushSpeedThreshold)
                {
                    float targetRev = Mathf.Clamp01((backSpd - ReverseStepPushSpeedThreshold) / 1.4f);
                    vel.ReverseStepIntensity = Mathf.Max(vel.ReverseStepIntensity, targetRev);
                }

                vel.ForwardSpeed = Mathf.Min(vel.ForwardSpeed, 1.4f);
            }
            else if (isPredominantlySideways
                     && pushSpeed >= 0.35f
                     && _aspect.LocomotionManeuverState.Has(entity)
                     && !_aspect.DeadWolfState.Has(entity)
                     && !_aspect.DuelState.Has(entity)
                     && !_aspect.HowlState.Has(entity)
                     && !_aspect.ReturningToBaseState.Has(entity))
            {
                bool isStationaryLocked = false;
                if (_aspect.AmbientAnimState.Has(entity))
                {
                    ref AmbientAnimState amb = ref _aspect.AmbientAnimState.Get(entity);
                    isStationaryLocked = amb.IsLyingPose || amb.ClampHorizontalMotion;
                }

                if (!isStationaryLocked)
                {
                    ref LocomotionManeuverState maneuver = ref _aspect.LocomotionManeuverState.Get(entity);
                    bool inLockedPhase = maneuver.Mode == LocomotionManeuverState.ModeRunStopSkid
                                         || maneuver.Mode == LocomotionManeuverState.ModeRunBrakeToWalk
                                         || maneuver.Mode == LocomotionManeuverState.ModePivot90R
                                         || maneuver.Mode == LocomotionManeuverState.ModePivot90L
                                         || maneuver.Mode == LocomotionManeuverState.ModePivot180R
                                         || maneuver.Mode == LocomotionManeuverState.ModePivot180L
                                         || maneuver.Mode == LocomotionManeuverState.ModeSideHopL
                                         || maneuver.Mode == LocomotionManeuverState.ModeSideHopR;
                    if (!inLockedPhase)
                    {
                        ref readonly WolfBalanceData wolfCfg = ref _balanceService.Wolf;
                        float sideHopMinImpact = Mathf.Clamp(
                            wolfCfg.SideHopMinImpactSpeed > 0.1f ? wolfCfg.SideHopMinImpactSpeed : 1.35f,
                            0.7f,
                            3.5f);
                        float sideStepHold = Mathf.Clamp(
                            wolfCfg.SideStepHoldDuration > 0.05f ? wolfCfg.SideStepHoldDuration : 0.40f,
                            0.15f,
                            1.00f);

                        bool isRightPush = signedLatPushSpeed >= 0f;
                        if (pushSpeed >= sideHopMinImpact && maneuver.Cooldown <= 0f)
                        {
                            // REQ-M3: impact-scaled lateral SideHop on fast dynamic obstacle shove
                            maneuver.Mode = isRightPush
                                ? LocomotionManeuverState.ModeSideHopR
                                : LocomotionManeuverState.ModeSideHopL;
                            maneuver.Elapsed = 0f;
                            maneuver.Duration = 0.500f;
                            maneuver.EntrySpeed = Mathf.Clamp(pushSpeed, 1.6f, 4.5f);
                            maneuver.HopDir = isRightPush ? rightFwd : -rightFwd;
                            maneuver.SideStepHoldTimer = 0f;
                            maneuver.Revision++;
                            vel.ForwardSpeed = Mathf.Min(vel.ForwardSpeed, 0.55f);
                        }
                        else
                        {
                            // REQ-M4: smooth SideStep r03 on moderate lateral displacement
                            byte targetSide = isRightPush
                                ? LocomotionManeuverState.ModeSideStepR
                                : LocomotionManeuverState.ModeSideStepL;
                            bool inSideStep = maneuver.Mode == LocomotionManeuverState.ModeSideStepL
                                              || maneuver.Mode == LocomotionManeuverState.ModeSideStepR;
                            if (!inSideStep || (maneuver.Mode != targetSide && maneuver.SideStepHoldTimer >= sideStepHold))
                            {
                                maneuver.Mode = targetSide;
                                maneuver.SideStepHoldTimer = 0f;
                                maneuver.Revision++;
                            }

                            vel.ForwardSpeed = Mathf.Min(vel.ForwardSpeed, 0.75f);
                        }
                    }
                }
            }

            // Trigger a goal-aligned tangential bypass maneuver ONLY when no escape maneuver is already running
            // (eliminates continuous 180-deg reverse-spinning loops around moving blocks/turnstiles!).
            if (_aspect.MovingTag.Has(entity) && steer.EscapeTimer <= 0f)
            {
                ref PathGuidance guidance = ref _aspect.PathGuidance.Get(entity);
                Vector3 goalDir = guidance.DesiredPathDir.sqrMagnitude > 0.04f
                    ? guidance.DesiredPathDir
                    : heading.Forward;

                Vector3 perpA = new Vector3(pushDir.z, 0f, -pushDir.x);
                Vector3 goalTangent = Vector3.Dot(perpA, goalDir) >= 0f ? perpA : -perpA;
                Vector3 evadeDir = (pushDir * 0.45f + goalTangent * 0.85f).normalized;

                Vector3 escapeTarget = pos.Value + evadeDir * EscapeManeuverDistance;
                if (NavMesh.Raycast(pos.Value, escapeTarget, out NavMeshHit wallHit, NavMesh.AllAreas))
                {
                    escapeTarget = Vector3.Lerp(pos.Value, wallHit.position, 0.75f);
                }

                if (NavMesh.SamplePosition(escapeTarget, out NavMeshHit navEscape, 2.5f, NavMesh.AllAreas))
                {
                    steer.EscapeWaypoint = navEscape.position;
                    steer.EscapeTimer = EscapeManeuverDuration;
                }
            }
        }
    }
}
