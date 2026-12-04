using WolfPack.Infrastructure;
using WolfPack.Movement;

namespace WolfPack.Units.States
{
    public sealed class WolfMoveCommandState : WolfStateBase
    {
        private readonly WolfIdleState _idleState;

        public WolfMoveCommandState(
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
            float speed = Context.ShouldSprint ? balance.SprintRunSpeed : balance.PatrolWalkSpeed * 1.25f;
            int animHash = Context.ShouldSprint
                ? GameConstants.AnimatorStates.MoveRun
                : GameConstants.AnimatorStates.MoveWalk;

            Context.MoveAgent.SetSpeed(speed);
            Context.AnimatorView.CrossFade(animHash, balance.DefaultCrossFadeDuration);
            Context.GroupAgent.OnGroupMovementCompleted += HandleGroupMovementCompleted;
        }

        public override void Exit()
        {
            Context.GroupAgent.OnGroupMovementCompleted -= HandleGroupMovementCompleted;
        }

        private void HandleGroupMovementCompleted(MovingGroupAgent _)
        {
            _idleState.SetAutoReturnToPatrol(false);
            StateMachine.ChangeState<WolfIdleState>();
        }
    }
}
