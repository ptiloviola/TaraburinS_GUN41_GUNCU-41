using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class DynamicObstacleAvoidanceSolver
    {
        private const float MinLookaheadMeters = 2.5f;
        private const float MaxLookaheadMeters = 12.0f;
        private const float LookaheadSpeedScale = 0.85f;
        private const float MinEffectiveSpeed = 2.0f;
        private const float BroadphaseRejectDistanceSqr = 196f;
        private const float BoxPaddingMeters = 1.48f;
        private const int TrajectorySampleSteps = 5;
        private const float VelocityPredictionFactor = 0.95f;
        private const float CloseHitThreshold = 0.25f;
        private const float ClosePushOutWeight = 0.68f;
        private const float NormalPushOutWeight = 0.48f;
        private const float ObstacleMovingThreshold = 0.35f;
        private const float AvoidForceGain = 9.2f;
        private const float SlowdownHitThreshold = 0.45f;
        private const float MinSlowdownScale = 0.55f;
        private const float MaxSlowdownScale = 0.88f;

        private readonly List<MovingObstacle> _dynamicObstacles = new List<MovingObstacle>(8);

        public bool HasObstacles => _dynamicObstacles.Count > 0;

        public void Register(MovingObstacle obstacle)
        {
            if (obstacle != null && !_dynamicObstacles.Contains(obstacle))
            {
                _dynamicObstacles.Add(obstacle);
            }
        }

        public void Unregister(MovingObstacle obstacle)
        {
            if (obstacle != null)
            {
                _dynamicObstacles.Remove(obstacle);
            }
        }

        public Vector3 ComputeAvoidance(
            Vector3 wolfPos,
            Vector3 wolfMoveDir,
            float desiredSpeed,
            float maxLookahead,
            out bool hasThreat,
            out float speedScale)
        {
            hasThreat = false;
            speedScale = 1f;
            Vector3 totalAvoid = Vector3.zero;

            float clampedMax = Mathf.Clamp(maxLookahead, MinLookaheadMeters, MaxLookaheadMeters);
            float lookaheadDist = Mathf.Clamp(desiredSpeed * LookaheadSpeedScale, Mathf.Min(3.0f, clampedMax), clampedMax);
            float lookaheadTime = lookaheadDist / Mathf.Max(MinEffectiveSpeed, desiredSpeed);
            float invSteps = 1f / TrajectorySampleSteps;

            for (int k = 0; k < _dynamicObstacles.Count; k++)
            {
                MovingObstacle obs = _dynamicObstacles[k];
                if (obs == null || !obs.isActiveAndEnabled)
                {
                    continue;
                }

                Transform obsTr = obs.transform;
                Vector3 toObs = obsTr.position - wolfPos;
                toObs.y = 0f;
                if (toObs.sqrMagnitude > BroadphaseRejectDistanceSqr)
                {
                    continue;
                }

                Vector3 lossy = obsTr.lossyScale;
                float halfWorldX = 0.5f * Mathf.Max(0.1f, Mathf.Abs(lossy.x)) + BoxPaddingMeters;
                float halfWorldZ = 0.5f * Mathf.Max(0.1f, Mathf.Abs(lossy.z)) + BoxPaddingMeters;

                Vector3 obsVel = obs.CurrentVelocity;
                obsVel.y = 0f;
                Quaternion invObsRot = Quaternion.Inverse(obsTr.rotation);

                float earliestHitT = 2f;
                for (int s = 0; s <= TrajectorySampleSteps; s++)
                {
                    float frac = s * invSteps;
                    Vector3 sampleWolf = wolfPos + wolfMoveDir * (lookaheadDist * frac);
                    Vector3 sampleObsCenter = obsTr.position + obsVel * (lookaheadTime * frac * VelocityPredictionFactor);
                    Vector3 localDelta = invObsRot * (sampleWolf - sampleObsCenter);
                    if (Mathf.Abs(localDelta.x) < halfWorldX && Mathf.Abs(localDelta.z) < halfWorldZ)
                    {
                        earliestHitT = frac;
                        break;
                    }
                }

                if (earliestHitT <= 1.0f)
                {
                    hasThreat = true;
                    Vector3 curLocal = invObsRot * (wolfPos - obsTr.position);
                    Vector3 localObsVel = invObsRot * obsVel;
                    float urgency = 1f - earliestHitT * 0.60f;
                    float pushOutMag = earliestHitT < CloseHitThreshold ? ClosePushOutWeight : NormalPushOutWeight;

                    // Steer along the blocking face toward the trailing end (pass BEHIND a sliding block)
                    Vector3 localSteer;
                    float penRatioX = Mathf.Abs(curLocal.x) / Mathf.Max(0.1f, halfWorldX);
                    float penRatioZ = Mathf.Abs(curLocal.z) / Mathf.Max(0.1f, halfWorldZ);
                    if (penRatioZ >= penRatioX)
                    {
                        float passSignX = Mathf.Abs(localObsVel.x) > ObstacleMovingThreshold
                            ? (localObsVel.x > 0f ? -1f : 1f)
                            : (curLocal.x >= 0f ? 1f : -1f);
                        float pushOutZ = curLocal.z >= 0f ? pushOutMag : -pushOutMag;
                        localSteer = new Vector3(passSignX, 0f, pushOutZ).normalized;
                    }
                    else
                    {
                        float passSignZ = Mathf.Abs(localObsVel.z) > ObstacleMovingThreshold
                            ? (localObsVel.z > 0f ? -1f : 1f)
                            : (curLocal.z >= 0f ? 1f : -1f);
                        float pushOutX = curLocal.x >= 0f ? pushOutMag : -pushOutMag;
                        localSteer = new Vector3(pushOutX, 0f, passSignZ).normalized;
                    }

                    Vector3 worldSteer = obsTr.rotation * localSteer;
                    worldSteer.y = 0f;
                    if (worldSteer.sqrMagnitude > 0.001f)
                    {
                        totalAvoid += worldSteer.normalized * (urgency * AvoidForceGain);
                    }

                    if (earliestHitT < SlowdownHitThreshold)
                    {
                        speedScale = Mathf.Min(speedScale, Mathf.Lerp(MinSlowdownScale, MaxSlowdownScale, earliestHitT / SlowdownHitThreshold));
                    }
                }
            }

            return totalAvoid;
        }
    }
}
