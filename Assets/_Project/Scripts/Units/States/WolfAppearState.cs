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
            WolfBalanceData balance = Context.Config.Balance;
            Context.MoveAgent.Stop();
            _remainingTime = balance.AppearDuration;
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
