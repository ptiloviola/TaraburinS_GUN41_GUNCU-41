using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units.Vfx;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Lets moving wolves pick up fresh blood on their paws when crossing blood pools
    /// and leave fading crimson paw-smear trails across the snow (Stage 2, 0 GC).
    /// Complements automatic MovingObstacle &amp; RotatingTurnstile blood smearing via PackVfxService.
    /// </summary>
    public sealed class WolfBloodSmearEcsSystem : IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float PickupCheckIntervalSeconds = 0.12f;
        private const float PawPickupRadiusMeters = 0.55f;
        private const float PawTrailStepSpacingMeters = 0.62f;
        private const float PawSmearDrainDistanceMeters = 4.6f;
        private const float MinActiveCharge = 0.05f;
        private const float PawPrintSizeMultiplier = 0.34f;
        private const float PawPrintSpreadIntensity = 0.22f;
        // Sheep blood smearing (dragged carcasses smear wide streaks like blocks/turnstiles; wandering sheep smear softer tracks)
        private const float DraggedSheepPickupRadiusMeters = 0.90f;
        private const float DraggedSheepStepSpacingMeters = 0.38f;
        private const float DraggedSheepDrainDistanceMeters = 9.5f;
        private const float WalkSheepPickupRadiusMeters = 0.62f;
        private const float WalkSheepStepSpacingMeters = 0.54f;
        private const float WalkSheepDrainDistanceMeters = 4.8f;

        private readonly WolfPackAspect _aspect;
        private readonly PackVfxService _vfxService;
        private readonly RuntimeBalanceService _balanceService;

        public WolfBloodSmearEcsSystem(
            WolfPackAspect aspect,
            PackVfxService vfxService,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void Run()
        {
            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            if (vfxCfg.ObstacleSmearStrength <= 0.01f)
            {
                return;
            }

            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);

            foreach (ProtoEntity wolf in _aspect.MovingBloodSmearWolves)
            {
                ref BloodPawSmear smear = ref _aspect.BloodPawSmear.Get(wolf);
                Vector3 pos = _aspect.Position.Get(wolf).Value;

                smear.PickupTimer -= dt;
                if (smear.PickupTimer <= 0f)
                {
                    smear.PickupTimer = PickupCheckIntervalSeconds;
                    if (_vfxService.TryPickUpSmearPaintAtPoint(pos, PawPickupRadiusMeters, out Color pickedColor))
                    {
                        smear.PaintColor = smear.Charge > 0.1f
                            ? Color.Lerp(smear.PaintColor, pickedColor, 0.55f)
                            : pickedColor;
                        smear.Charge = 1.0f;
                    }
                }

                if (smear.Charge <= MinActiveCharge)
                {
                    continue;
                }

                float groundSpeed = _aspect.Velocity.Get(wolf).RealWorldSpeed;
                float stepDist = groundSpeed * dt;
                if (stepDist < 0.002f)
                {
                    continue;
                }

                smear.StepAccum += stepDist;
                if (smear.StepAccum >= PawTrailStepSpacingMeters)
                {
                    smear.StepAccum -= PawTrailStepSpacingMeters;
                    Vector3 fwd = _aspect.Heading.Get(wolf).Forward;
                    _vfxService.SpawnCentrifugalDropletDecal(
                        pos,
                        fwd,
                        smear.PaintColor,
                        smear.Charge * 0.72f,
                        PawPrintSpreadIntensity,
                        PawPrintSizeMultiplier);
                }

                smear.Charge = Mathf.Max(0f, smear.Charge - stepDist / PawSmearDrainDistanceMeters);
            }

            // Sheep blood smearing: dragged carcasses smear wide crimson trails across snow just like moving blocks/turnstiles!
            if (_aspect.SheepAiState.Len() > 0)
            {
                TickSheepBloodSmearing(dt);
            }
        }

        private void TickSheepBloodSmearing(float dt)
        {
            foreach (ProtoEntity sheep in _aspect.ActiveSheep)
            {
                ref SheepAiState ai = ref _aspect.SheepAiState.Get(sheep);
                if (ai.Mode == SheepAiState.ModeDead)
                {
                    continue;
                }

                Vector3 pos = _aspect.Position.Get(sheep).Value;
                if (_aspect.FoodViewRef.Has(sheep)
                    && _aspect.FoodViewRef.Get(sheep).View is WolfPack.Units.WorldTargets.SheepEcsView sheepView)
                {
                    Vector3 bodyCenter = sheepView.VisualBodyWorldCenter;
                    pos.x = bodyCenter.x;
                    pos.z = bodyCenter.z;
                }
                if (!ai.LastSmearPosInit)
                {
                    ai.LastSmearPos = pos;
                    ai.LastSmearPosInit = true;
                    continue;
                }

                bool isDragged = ai.Mode == SheepAiState.ModeCarried;
                Vector3 delta = pos - ai.LastSmearPos;
                delta.y = 0f;
                float stepDist = delta.magnitude;
                ai.LastSmearPos = pos;

                // Only pick up & smear when the sheep is actually moving across the snow
                if (stepDist < 0.0002f)
                {
                    continue;
                }

                float pickupRadius = isDragged ? DraggedSheepPickupRadiusMeters : WalkSheepPickupRadiusMeters;
                float stepSpacing = isDragged ? DraggedSheepStepSpacingMeters : WalkSheepStepSpacingMeters;
                float drainDist = isDragged ? DraggedSheepDrainDistanceMeters : WalkSheepDrainDistanceMeters;

                ai.SmearPickupTimer -= dt;
                if (ai.SmearPickupTimer <= 0f)
                {
                    ai.SmearPickupTimer = 0.08f;
                    if (_vfxService.TryPickUpSmearPaintAtPoint(pos, pickupRadius, out Color pickedColor))
                    {
                        ai.SmearPaintColor = ai.SmearCharge > 0.1f
                            ? Color.Lerp(ai.SmearPaintColor, pickedColor, 0.60f)
                            : pickedColor;
                        ai.SmearCharge = 1.0f;
                    }
                }

                if (ai.SmearCharge <= MinActiveCharge)
                {
                    continue;
                }

                ai.SmearStepAccum += stepDist;
                if (ai.SmearStepAccum >= stepSpacing)
                {
                    ai.SmearStepAccum -= stepSpacing;
                    Vector3 travelDir = delta / stepDist;
                    float visualCharge = isDragged ? ai.SmearCharge * 0.96f : ai.SmearCharge * 0.52f;
                    _vfxService.SpawnSmearTrailDecal(pos, travelDir, ai.SmearPaintColor, visualCharge);
                }

                ai.SmearCharge = Mathf.Max(0f, ai.SmearCharge - stepDist / drainDist);
            }
        }
    }
}
