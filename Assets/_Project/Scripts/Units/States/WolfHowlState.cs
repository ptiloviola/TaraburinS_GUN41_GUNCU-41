using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfHowlState : WolfStateBase
    {
        private readonly WolfIdleState _idleState;
        private float _remainingTime;

        public WolfHowlState(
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
            Context.MoveAgent.Stop();
            _remainingTime = balance.VictoryHowlDuration;
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Howling, balance.DefaultCrossFadeDuration, true);
        }

        public override void Tick(float deltaTime)
        {
            _remainingTime -= deltaTime;
            if (_remainingTime <= 0f)
            {
                _idleState.SetAutoReturnToPatrol(true);
                StateMachine.ChangeState<WolfIdleState>();
            }
        }
    }
}
