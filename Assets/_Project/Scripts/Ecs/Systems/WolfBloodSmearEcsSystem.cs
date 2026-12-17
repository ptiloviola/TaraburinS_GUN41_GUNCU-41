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
        }
    }
}
