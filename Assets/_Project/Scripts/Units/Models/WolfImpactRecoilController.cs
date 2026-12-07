using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Movement;

namespace WolfPack.Units
{
    public sealed class WolfImpactRecoilController
    {
        private const float DirectionEpsilonSqr = 0.001f;
        private const float VelocityEpsilonSqr = 0.01f;
        private const float RecoilDurationSeconds = 0.46f;
        private const float RecoilCooldownSeconds = 1.65f;
        private const float ClosingSpeedToVelocityFactor = 0.60f;
        private const float MinRecoilSpeed = 2.2f;
        private const float MaxRecoilSpeed = 5.0f;
        private const float VelocityDampRate = 6.5f;
        private const float HorizontalClampRadius = 0.32f;
        private const float HitBackStepCrossFadeSeconds = 0.06f;
        private const float LocomotionResumeCrossFadeSeconds = 0.14f;

        private float _recoilTimer;
        private float _cooldownTimer;
        private Vector3 _velocity;

        public bool IsRecoiling => _recoilTimer > 0f;

        public void Reset()
        {
            _recoilTimer = 0f;
            _cooldownTimer = 0f;
            _velocity = Vector3.zero;
        }

        public void TryTrigger(
            Vector3 impactNormal,
            float closingSpeed,
            Vector3 fallbackForward,
            MoveAgent moveAgent,
            WolfAnimatorView animatorView)
        {
            if (_cooldownTimer > 0f || moveAgent == null)
            {
                return;
            }

            impactNormal.y = 0f;
            if (impactNormal.sqrMagnitude < DirectionEpsilonSqr)
            {
                impactNormal = -fallbackForward;
                impactNormal.y = 0f;
                if (impactNormal.sqrMagnitude > DirectionEpsilonSqr)
                {
                    impactNormal.Normalize();
                }
            }
            else
            {
                impactNormal.Normalize();
            }

            _recoilTimer = RecoilDurationSeconds;
            _cooldownTimer = RecoilCooldownSeconds;
            _velocity = impactNormal * Mathf.Clamp(closingSpeed * ClosingSpeedToVelocityFactor, MinRecoilSpeed, MaxRecoilSpeed);

            moveAgent.SetMovementPaused(true);
            if (animatorView != null)
            {
                animatorView.SetClampHorizontalMotion(true, HorizontalClampRadius);
                animatorView.CrossFade(GameConstants.AnimatorStates.HitBackStep, HitBackStepCrossFadeSeconds, true);
            }
        }

        public void Tick(float deltaTime, bool isDead, MoveAgent moveAgent, WolfAnimatorView animatorView)
        {
            if (_cooldownTimer > 0f)
            {
                _cooldownTimer -= deltaTime;
            }

            if (_recoilTimer <= 0f)
            {
                return;
            }

            _recoilTimer -= deltaTime;
            if (_velocity.sqrMagnitude > VelocityEpsilonSqr && moveAgent != null)
            {
                moveAgent.ApplySeparationOffset(_velocity * deltaTime);
                _velocity = Vector3.Lerp(_velocity, Vector3.zero, Mathf.Clamp01(VelocityDampRate * deltaTime));
            }

            if (_recoilTimer <= 0f)
            {
                moveAgent?.SetMovementPaused(false);
                animatorView?.SetClampHorizontalMotion(false);
                if (!isDead && moveAgent != null && moveAgent.HasActiveDestination)
                {
                    animatorView?.CrossFade(GameConstants.AnimatorStates.Locomotion, LocomotionResumeCrossFadeSeconds);
                }
            }
        }
    }
}
