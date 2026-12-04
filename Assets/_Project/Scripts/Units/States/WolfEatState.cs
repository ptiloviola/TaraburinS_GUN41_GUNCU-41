using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfEatState : WolfStateBase
    {
        private const float SlotArrivalThreshold = 0.65f;
        private const float FacingTurnSpeed = 12f;
        private const float RepathInterval = 0.5f;

        private enum EatPhase
        {
            Approaching,
            Starting,
            EatingLoop
        }

        private readonly WolfIdleState _idleState;
        private EatPhase _phase;
        private float _phaseTimer;
        private float _repathTimer;

        public WolfEatState(
            WolfStateContext context,
            WolfStateMachine stateMachine,
            WolfIdleState idleState)
            : base(context, stateMachine)
        {
            _idleState = idleState;
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Config.Balance;
            _phase = EatPhase.Approaching;
            _phaseTimer = 0f;
            _repathTimer = RepathInterval;

            if (Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted)
            {
                TransitionToIdle();
                return;
            }

            float speed = Context.ShouldSprint ? balance.SprintRunSpeed : balance.PatrolWalkSpeed * 1.25f;
            int moveAnimHash = Context.ShouldSprint
                ? GameConstants.AnimatorStates.MoveRun
                : GameConstants.AnimatorStates.MoveWalk;

            Context.MoveAgent.SetUpdateRotation(true);
            Context.MoveAgent.SetSpeed(speed);
            Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
            Context.AnimatorView.CrossFade(moveAnimHash, balance.DefaultCrossFadeDuration);
        }

        public override void Exit()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
        }

        public override void Tick(float deltaTime)
        {
            WolfBalanceData balance = Context.Config.Balance;
            bool targetGone = Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted;

            if (targetGone)
            {
                TransitionToIdle();
                return;
            }

            if (_phase == EatPhase.Approaching)
            {
                Vector3 toSlot = Context.AssignedSlotPosition - Context.MoveAgent.Position;
                toSlot.y = 0f;

                Vector3 toTarget = Context.InteractionTarget.Position - Context.MoveAgent.Position;
                toTarget.y = 0f;
                float maxEatDistance = Context.InteractionTarget.InteractionRadius + 0.65f;

                bool reachedSlot = toSlot.sqrMagnitude <= SlotArrivalThreshold * SlotArrivalThreshold;
                bool closeEnoughAndStopped = toTarget.sqrMagnitude <= maxEatDistance * maxEatDistance
                                             && Context.MoveAgent.CurrentSpeed < 0.15f;

                if (reachedSlot || closeEnoughAndStopped)
                {
                    Context.MoveAgent.Stop();
                    Context.MoveAgent.SetUpdateRotation(false);
                    Context.AnimatorView.SetClampHorizontalMotion(true, 0.05f);
                    _phase = EatPhase.Starting;
                    _phaseTimer = balance.EatStartDuration;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatStart, balance.DefaultCrossFadeDuration, true);
                    return;
                }

                _repathTimer -= deltaTime;
                if (_repathTimer <= 0f)
                {
                    _repathTimer = RepathInterval;
                    Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
                }

                return;
            }

            Context.RotateTowards(Context.InteractionTarget.Position, deltaTime, FacingTurnSpeed);

            if (_phase == EatPhase.Starting)
            {
                _phaseTimer -= deltaTime;
                if (_phaseTimer <= 0f)
                {
                    _phase = EatPhase.EatingLoop;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatLoop, balance.DefaultCrossFadeDuration);
                }

                return;
            }

            Context.InteractionTarget.ApplyInteraction(balance.EatAmountPerSecond * deltaTime);
            if (Context.InteractionTarget.IsDepleted)
            {
                TransitionToIdle();
            }
        }

        private void TransitionToIdle()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.InteractionTarget = null;
            _idleState.SetAutoReturnToPatrol(true);
            StateMachine.ChangeState<WolfIdleState>();
        }
    }
}
