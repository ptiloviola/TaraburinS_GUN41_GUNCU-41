using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class BackwardPushController
    {
        private const float InitialSlideDelaySeconds = 0.13f;
        private const float MinBackwardPushSpeed = 0.16f;
        private const float DurationRampSeconds = 0.22f;
        private const float FullForceSpeedRange = 2.2f;
        private const float NonlinearForceExponent = 0.75f;
        private const float IntensityRiseLerpRate = 9f;
        private const float IntensityDecayLerpRate = 10f;
        private const float SustainedTimeDecayRate = 2.2f;
        private const float ZeroSnapThreshold = 0.005f;

        private float _sustainedBackwardPushTime;
        private float _reverseStepIntensity;

        public float ReverseStepIntensity => _reverseStepIntensity;

        public void Reset()
        {
            _sustainedBackwardPushTime = 0f;
            _reverseStepIntensity = 0f;
        }

        public void Tick(float dt, bool isLyingDown, bool isPivotingInPlace, float signedForwardWorldSpeed)
        {
            float backwardSpeed = Mathf.Max(0f, -signedForwardWorldSpeed);

            if (!isLyingDown && !isPivotingInPlace && backwardSpeed > MinBackwardPushSpeed)
            {
                _sustainedBackwardPushTime += dt;
                if (_sustainedBackwardPushTime >= InitialSlideDelaySeconds)
                {
                    float durationRamp = Mathf.SmoothStep(
                        0f,
                        1f,
                        Mathf.Clamp01((_sustainedBackwardPushTime - InitialSlideDelaySeconds) / DurationRampSeconds));
                    float forceNorm = Mathf.Clamp01((backwardSpeed - MinBackwardPushSpeed) / FullForceSpeedRange);
                    float nonlinearForce = Mathf.Pow(forceNorm, NonlinearForceExponent);
                    float targetIntensity = durationRamp * nonlinearForce;
                    _reverseStepIntensity = Mathf.Lerp(_reverseStepIntensity, targetIntensity, Mathf.Clamp01(IntensityRiseLerpRate * dt));
                    return;
                }
            }
            else
            {
                _sustainedBackwardPushTime = Mathf.Max(0f, _sustainedBackwardPushTime - SustainedTimeDecayRate * dt);
            }

            _reverseStepIntensity = Mathf.Lerp(_reverseStepIntensity, 0f, Mathf.Clamp01(IntensityDecayLerpRate * dt));
            if (_reverseStepIntensity < ZeroSnapThreshold)
            {
                _reverseStepIntensity = 0f;
            }
        }
    }
}
