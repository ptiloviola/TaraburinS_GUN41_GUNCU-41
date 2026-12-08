using UnityEngine;
using WolfPack.Units.Vfx;

namespace WolfPack.Movement
{
    public sealed class TurnstileBloodSmearController
    {
        private const int ArmCount = 4;
        private const int PickupSampleSegments = 3;
        private const float PickupSampleIntervalSeconds = 0.08f;
        private const float MinSmearRadius = 1.15f;
        private const float PickupSampleRadius = 0.72f;
        private const float MinActiveRotationDegPerSec = 0.5f;
        private const float MinActiveCharge = 0.04f;
        private const float CentrifugalStartDegPerSec = 26f;
        private const float CentrifugalRangeDegPerSec = 115f;
        private const float CentrifugalDriftAccelThreshold = 0.55f;
        private const float CentrifugalDriftGain = 0.28f;
        private const float MaxCentrifugalSlideSpeed = 2.4f;
        private const float MinFlingCentrifugal = 0.10f;
        private const float MinFlingCharge = 0.14f;
        private const float SlowFlingSpacing = 2.15f;
        private const float FastFlingSpacing = 0.88f;
        private const float MinFlingReachMeters = 1.6f;
        private const float MaxFlingReachMeters = 6.2f;
        private const float HighCentrifugalDropThreshold = 0.45f;
        private const float FlightDistExponent = 1.35f;
        private const float MinFlightDistMeters = 0.35f;
        private const float TangentialFlingWeight = 0.86f;
        private const float RadialFlingWeight = 0.51f;

        private static readonly float[] PickupSegmentFractions = { 0.34f, 0.64f, 0.90f };

        private struct ArmSmearState
        {
            public float Charge;
            public float Radius;
            public float StepAccum;
            public float NextStepSpacing;
            public float FlingAccum;
            public float NextFlingSpacing;
            public Color Color;
            public bool FromCorpse;
        }

        private readonly ArmSmearState[] _armSmears = new ArmSmearState[ArmCount];
        private readonly System.Random _rng;
        private float _pickupSampleTimer;

        public TurnstileBloodSmearController(int randomSeed)
        {
            _rng = new System.Random(randomSeed);
        }

        public void ChargeArmFromWorldPoint(
            Transform rotorTransform,
            float maxBladeRadius,
            Vector3 worldPos,
            Color paintColor,
            float targetCharge)
        {
            Vector3 local = rotorTransform.InverseTransformPoint(worldPos);
            local.y = 0f;
            float dist = Mathf.Clamp(local.magnitude, MinSmearRadius, maxBladeRadius - 0.15f);

            int armIndex;
            if (Mathf.Abs(local.x) >= Mathf.Abs(local.z))
            {
                armIndex = local.x >= 0f ? 0 : 1;
            }
            else
            {
                armIndex = local.z >= 0f ? 2 : 3;
            }

            ref ArmSmearState arm = ref _armSmears[armIndex];
            arm.Color = arm.Charge > 0.1f ? Color.Lerp(arm.Color, paintColor, 0.55f) : paintColor;
            arm.Radius = arm.Charge > 0.25f ? Mathf.Lerp(arm.Radius, dist, 0.50f) : dist;
            arm.Charge = Mathf.Max(arm.Charge, targetCharge);
            arm.FromCorpse = true;
        }

        public void Tick(
            Transform rotorTransform,
            float maxBladeRadius,
            float speedDegPerSec,
            float spinDir,
            float dt,
            in PackVfxBalanceData vfxCfg,
            PackVfxService vfxService)
        {
            if (vfxService == null || rotorTransform == null)
            {
                return;
            }

            if (vfxCfg.ObstacleSmearStrength <= 0.01f)
            {
                ClearAllCharges();
                return;
            }

            float absSpeedDeg = Mathf.Abs(speedDegPerSec);
            if (absSpeedDeg < MinActiveRotationDegPerSec || dt <= 0.0001f)
            {
                return;
            }

            Vector3 hubPos = rotorTransform.position;
            hubPos.y = 0f;

            _pickupSampleTimer -= dt;
            if (_pickupSampleTimer <= 0f)
            {
                _pickupSampleTimer = PickupSampleIntervalSeconds;
                if (vfxService.HasAnySmearSourceInRange(hubPos, maxBladeRadius + PickupSampleRadius))
                {
                    SampleBloodPoolsAlongArms(rotorTransform, hubPos, maxBladeRadius, vfxService);
                }
            }

            AdvanceArmSmearsAndCentrifugalFling(
                rotorTransform,
                hubPos,
                maxBladeRadius,
                speedDegPerSec,
                absSpeedDeg,
                spinDir,
                dt,
                in vfxCfg,
                vfxService);
        }

        private void ClearAllCharges()
        {
            for (int a = 0; a < ArmCount; a++)
            {
                _armSmears[a].Charge = 0f;
                _armSmears[a].FromCorpse = false;
            }
        }

        private void SampleBloodPoolsAlongArms(
            Transform rotorTransform,
            Vector3 hubPos,
            float maxBladeRadius,
            PackVfxService vfxService)
        {
            for (int a = 0; a < ArmCount; a++)
            {
                Vector3 armDir = GetArmWorldDirectionXZ(rotorTransform, a);
                for (int seg = 0; seg < PickupSampleSegments; seg++)
                {
                    float sampleR = Mathf.Lerp(MinSmearRadius, maxBladeRadius - 0.15f, PickupSegmentFractions[seg]);
                    Vector3 samplePoint = hubPos + armDir * sampleR;
                    if (vfxService.TryPickUpSmearPaintAtPoint(samplePoint, PickupSampleRadius, out Color pickedColor))
                    {
                        ref ArmSmearState arm = ref _armSmears[a];
                        arm.Color = arm.Charge > 0.12f ? Color.Lerp(arm.Color, pickedColor, 0.50f) : pickedColor;
                        arm.Radius = arm.Charge > 0.25f ? Mathf.Lerp(arm.Radius, sampleR, 0.45f) : sampleR;
                        arm.Charge = Mathf.Max(arm.Charge, 0.95f);
                    }
                }
            }
        }

        private void AdvanceArmSmearsAndCentrifugalFling(
            Transform rotorTransform,
            Vector3 hubPos,
            float maxBladeRadius,
            float speedDegPerSec,
            float absSpeedDeg,
            float spinDir,
            float dt,
            in PackVfxBalanceData vfxCfg,
            PackVfxService vfxService)
        {
            float absOmega = Mathf.Abs(speedDegPerSec * Mathf.Deg2Rad);
            float smearDistance = Mathf.Max(1.5f, vfxCfg.ObstacleSmearDistanceMeters);
            float baseStepSpacing = Mathf.Clamp(vfxCfg.ObstacleSmearStepSpacing, 0.25f, 2.0f);
            float centrifugal01 = Mathf.Clamp01((absSpeedDeg - CentrifugalStartDegPerSec) / CentrifugalRangeDegPerSec);

            for (int a = 0; a < ArmCount; a++)
            {
                ref ArmSmearState arm = ref _armSmears[a];
                if (arm.Charge <= MinActiveCharge)
                {
                    arm.FromCorpse = false;
                    continue;
                }

                Vector3 armDir = GetArmWorldDirectionXZ(rotorTransform, a);
                Vector3 tangentDir = Vector3.Cross(Vector3.up * spinDir, armDir);
                tangentDir.y = 0f;
                if (tangentDir.sqrMagnitude < 0.001f)
                {
                    continue;
                }

                tangentDir.Normalize();

                float radius = Mathf.Clamp(arm.Radius, MinSmearRadius, maxBladeRadius - 0.15f);
                float arcStep = absOmega * radius * dt;

                // Centrifugal outward migration along the blade (a_c = omega^2 * r)
                float centrifugalAccel = absOmega * absOmega * radius;
                if (centrifugalAccel > CentrifugalDriftAccelThreshold)
                {
                    float outwardSlide = Mathf.Min(MaxCentrifugalSlideSpeed, (centrifugalAccel - CentrifugalDriftAccelThreshold) * CentrifugalDriftGain) * dt;
                    radius = Mathf.Min(maxBladeRadius - 0.12f, radius + outwardSlide);
                    arm.Radius = radius;
                }

                // Organic curved rotational smear along the swept circular arc
                if (arm.NextStepSpacing <= 0.05f)
                {
                    arm.NextStepSpacing = baseStepSpacing * NextRange(0.75f, 1.28f);
                }

                arm.StepAccum += arcStep;
                if (arm.StepAccum >= arm.NextStepSpacing)
                {
                    arm.StepAccum -= arm.NextStepSpacing;
                    arm.NextStepSpacing = baseStepSpacing * NextRange(0.75f, 1.28f);

                    float stampRadius = Mathf.Clamp(radius + NextRange(-0.24f, 0.24f), MinSmearRadius * 0.85f, maxBladeRadius + 0.12f);
                    Vector3 smearDir = (tangentDir + armDir * (centrifugal01 * NextRange(0.22f, 0.52f))).normalized;
                    Vector3 trailPos = hubPos + armDir * stampRadius - tangentDir * NextRange(0.32f, 0.54f);
                    vfxService.SpawnSmearTrailDecal(trailPos, smearDir, arm.Color, arm.Charge);
                }

                // Natural randomized centrifugal liquid dispersal at higher RPM
                if (centrifugal01 > MinFlingCentrifugal && arm.Charge > MinFlingCharge)
                {
                    EmitCentrifugalSprayIfDue(
                        ref arm,
                        hubPos,
                        armDir,
                        tangentDir,
                        radius,
                        maxBladeRadius,
                        absOmega,
                        centrifugal01,
                        dt,
                        vfxService);
                }

                float drainMult = 1f + centrifugal01 * 0.55f;
                arm.Charge = Mathf.Max(0f, arm.Charge - (arcStep * drainMult) / smearDistance);
            }
        }

        private void EmitCentrifugalSprayIfDue(
            ref ArmSmearState arm,
            Vector3 hubPos,
            Vector3 armDir,
            Vector3 tangentDir,
            float radius,
            float maxBladeRadius,
            float absOmega,
            float centrifugal01,
            float dt,
            PackVfxService vfxService)
        {
            float baseFlingSpacing = Mathf.Lerp(SlowFlingSpacing, FastFlingSpacing, centrifugal01);
            if (arm.NextFlingSpacing <= 0.05f)
            {
                arm.NextFlingSpacing = baseFlingSpacing * NextRange(0.55f, 1.55f);
            }

            arm.FlingAccum += absOmega * maxBladeRadius * dt;
            if (arm.FlingAccum < arm.NextFlingSpacing)
            {
                return;
            }

            arm.FlingAccum -= arm.NextFlingSpacing;
            arm.NextFlingSpacing = baseFlingSpacing * NextRange(0.50f, 1.65f);

            float launchRadius = Mathf.Lerp(radius, maxBladeRadius, NextRange(0.45f, 1.0f));
            Vector3 launchPos = hubPos + armDir * launchRadius + Vector3.up * NextRange(0.28f, 0.58f);
            Vector3 baseFlingDir = (tangentDir * TangentialFlingWeight + armDir * RadialFlingWeight).normalized;
            Vector3 sprayDir = (Quaternion.Euler(0f, NextRange(-12f, 12f), 0f) * baseFlingDir).normalized;

            float burstIntensity = Mathf.Clamp(centrifugal01 * arm.Charge * NextRange(0.55f, 0.95f), 0.18f, 1.0f);
            vfxService.SpawnCentrifugalBloodSpray(launchPos, sprayDir, arm.Color, burstIntensity, centrifugal01, arm.FromCorpse);

            int dropCount = centrifugal01 > HighCentrifugalDropThreshold ? 3 : 2;
            float maxReach = Mathf.Lerp(MinFlingReachMeters, MaxFlingReachMeters, centrifugal01);
            for (int d = 0; d < dropCount; d++)
            {
                float distFactor = Mathf.Pow(NextRange(0f, 1f), FlightDistExponent);
                float flightDist = Mathf.Lerp(MinFlightDistMeters, maxReach, distFactor) * (0.65f + 0.35f * arm.Charge);
                Vector3 dropDir = (Quaternion.Euler(0f, NextRange(-18f, 18f), 0f) * baseFlingDir).normalized;
                float releaseR = Mathf.Lerp(radius, maxBladeRadius, NextRange(0.55f, 1.0f));
                Vector3 landingPos = hubPos + armDir * releaseR + dropDir * flightDist;

                float sizeMult = Mathf.Lerp(0.55f, 1.25f, NextRange(0.2f, 0.7f) + distFactor * 0.45f);
                vfxService.SpawnCentrifugalDropletDecal(landingPos, dropDir, arm.Color, arm.Charge, centrifugal01, sizeMult);
            }
        }

        private static Vector3 GetArmWorldDirectionXZ(Transform rotorTransform, int armIndex)
        {
            Vector3 dir;
            switch (armIndex)
            {
                case 0: dir = rotorTransform.right; break;
                case 1: dir = -rotorTransform.right; break;
                case 2: dir = rotorTransform.forward; break;
                default: dir = -rotorTransform.forward; break;
            }

            dir.y = 0f;
            return dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.forward;
        }

        private float NextRange(float min, float max)
        {
            return min + (float)_rng.NextDouble() * (max - min);
        }
    }
}
