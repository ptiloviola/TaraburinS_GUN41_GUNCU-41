using System;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units.States
{
    public sealed class WolfStateContext
    {
        private readonly RuntimeBalanceService _balanceService;

        public ref readonly WolfBalanceData Balance => ref _balanceService.Wolf;
        public ref readonly CrowdSteeringBalanceData SteeringBalance => ref _balanceService.Steering;
        public MoveAgent MoveAgent { get; }
        public MovingGroupAgent GroupAgent { get; }
        public WolfAnimatorView AnimatorView { get; }
        public Transform RootTransform { get; }
        public IWolfUnitContextActions Actions { get; }
        public System.Random Rng { get; }

        public Vector3 PatrolOrigin { get; set; }
        public Vector3 CommandTargetPosition { get; set; }
        public Vector3 AssignedSlotPosition { get; set; }
        public InteractableTargetBase InteractionTarget { get; set; }
        public WolfUnitFacade DuelOpponent { get; set; }
        public bool IsDuelWinner { get; set; }
        public WolfTraits Traits { get; set; }
        public bool ShouldSprint { get; set; }
        public bool IsAttackMoveActive { get; set; }

        public WolfStateContext(
            RuntimeBalanceService balanceService,
            MoveAgent moveAgent,
            MovingGroupAgent groupAgent,
            WolfAnimatorView animatorView,
            Transform rootTransform,
            IWolfUnitContextActions actions,
            int rngSeed)
        {
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            MoveAgent = moveAgent != null ? moveAgent : throw new ArgumentNullException(nameof(moveAgent));
            GroupAgent = groupAgent != null ? groupAgent : throw new ArgumentNullException(nameof(groupAgent));
            AnimatorView = animatorView != null ? animatorView : throw new ArgumentNullException(nameof(animatorView));
            RootTransform = rootTransform != null ? rootTransform : throw new ArgumentNullException(nameof(rootTransform));
            Actions = actions ?? throw new ArgumentNullException(nameof(actions));
            Rng = new System.Random(rngSeed);
        }

        public float NextRandomRange(float min, float max)
        {
            return min + (float)Rng.NextDouble() * (max - min);
        }

        public void RotateTowards(Vector3 worldTarget, float deltaTime, float turnSpeed = 8f)
        {
            Vector3 direction = worldTarget - RootTransform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.001f)
            {
                return;
            }

            Quaternion targetRotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
            RootTransform.rotation = Quaternion.Slerp(RootTransform.rotation, targetRotation, turnSpeed * deltaTime);
        }
    }
}
