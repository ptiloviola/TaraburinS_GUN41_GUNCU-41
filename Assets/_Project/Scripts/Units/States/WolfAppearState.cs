using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfAppearState : WolfStateBase
    {
        private float _remainingTime;

        public WolfAppearState(WolfStateContext context, WolfStateMachine stateMachine)
            : base(context, stateMachine)
        {
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Balance;
            Context.MoveAgent.Stop();
            // Stagger appear duration per wolf so spawned batches never exit into Patrol on the same frame
            _remainingTime = balance.AppearDuration * Context.NextRandomRange(0.70f, 1.50f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Appear, 0.05f, true);
        }

        public override void Tick(float deltaTime)
        {
            _remainingTime -= deltaTime;
            if (_remainingTime <= 0f)
            {
                StateMachine.ChangeState<WolfPatrolState>();
            }
        }
    }
}
