using System;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    public sealed class WolfViewSyncEcsSystem : IProtoRunSystem
    {
        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly Camera _sceneCamera;

        public WolfViewSyncEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService,
            Camera sceneCamera)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
        }

        public void Run()
        {
            float dt = Time.deltaTime;
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;

            foreach (ProtoEntity entity in _aspect.WolvesWithView)
            {
                WolfEcsView view = _aspect.WolfViewRef.Get(entity).View;
                if (view == null)
                {
                    continue;
                }

                ref Position pos = ref _aspect.Position.Get(entity);
                ref Heading heading = ref _aspect.Heading.Get(entity);
                ref Velocity vel = ref _aspect.Velocity.Get(entity);
                ref SteeringState steer = ref _aspect.SteeringState.Get(entity);

                view.SyncTransform(pos.Value, Quaternion.Euler(0f, heading.YawDeg, 0f));
                view.SetSelected(_aspect.SelectedTag.Has(entity));
                view.SetPatrolling(_aspect.PatrolRouteState.Has(entity));

                bool isDying = _aspect.DeadWolfState.Has(entity);
                bool isMoving = !isDying && _aspect.MovingTag.Has(entity);
                int ambientHash = 0;
                float ambientFade = balance.DefaultCrossFadeDuration;
                bool ambientForceRestart = false;
                bool isLyingPose = false;
                bool clampHorizontal = false;
                float maxHorizontalOffset = balance.MaxAttackLungeDistance;
                uint ambientRevision = 0;
                if (_aspect.AmbientAnimState.Has(entity))
                {
                    ref AmbientAnimState amb = ref _aspect.AmbientAnimState.Get(entity);
                    ambientHash = amb.StateHash;
                    ambientFade = amb.CrossFadeDuration;
                    ambientForceRestart = amb.ForceRestart;
                    isLyingPose = amb.IsLyingPose;
                    clampHorizontal = amb.ClampHorizontalMotion;
                    maxHorizontalOffset = amb.MaxHorizontalOffset;
                    ambientRevision = amb.Revision;
                }

                view.SetClampHorizontalMotion(clampHorizontal, maxHorizontalOffset);

                if (_aspect.WolfVitals.Has(entity))
                {
                    ref WolfVitals vitals = ref _aspect.WolfVitals.Get(entity);
                    float hpNorm = vitals.MaxHealth > 0.01f ? Mathf.Clamp01(vitals.Health / vitals.MaxHealth) : 1f;
                    view.SetHealthNormalized(hpNorm);
                }

                view.SyncLocomotionAnimation(
                    isMoving,
                    isDying ? 0f : vel.ForwardSpeed,
                    isDying ? 0f : vel.SignedForwardGroundSpeed,
                    isDying ? 0f : vel.RealWorldSpeed,
                    isDying ? 0f : vel.AngularVelocity,
                    isDying ? 0f : vel.TurnNormalized,
                    isDying ? 0f : vel.TurnSharpness,
                    !isDying && steer.IsPivotingInPlace,
                    isDying ? 0f : vel.ReverseStepIntensity,
                    isDying ? 0f : vel.BackwardPushSpeed,
                    ambientHash,
                    ambientFade,
                    ambientForceRestart,
                    isLyingPose,
                    ambientRevision,
                    in balance,
                    dt);
            }
        }

        public void LateRun()
        {
            float dt = Time.deltaTime;
            Quaternion cameraRot = _sceneCamera.transform.rotation;

            foreach (ProtoEntity entity in _aspect.WolvesWithView)
            {
                WolfEcsView view = _aspect.WolfViewRef.Get(entity).View;
                if (view == null)
                {
                    continue;
                }

                ref WolfIdentity identity = ref _aspect.WolfIdentity.Get(entity);
                float normalizedDominance = Mathf.Clamp01(identity.Dominance / 100f);
                float satietyNorm = 1f;
                bool isDesperate = false;
                if (_aspect.WolfVitals.Has(entity))
                {
                    float satiety = _aspect.WolfVitals.Get(entity).Satiety;
                    satietyNorm = Mathf.Clamp01(satiety / 100f);
                    isDesperate = satiety <= _balanceService.Wolf.DesperateHungerThreshold;
                }

                view.ApplyPostAnimatorAndBillboards(
                    dt,
                    cameraRot,
                    normalizedDominance,
                    identity.IsAlpha,
                    satietyNorm,
                    isDesperate);
            }
        }
    }
}
