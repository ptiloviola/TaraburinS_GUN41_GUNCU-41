using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfHowlState : WolfStateBase
    {
        private readonly WolfIdleState _idleState;
        private float _preDelayTimer;
        private float _remainingTime;
        private bool _hasStartedHowling;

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
            WolfBalanceData balance = Context.Balance;
            Context.MoveAgent.Stop();
            _hasStartedHowling = false;
            _preDelayTimer = Context.NextRandomRange(0.05f, 0.45f);
            _remainingTime = balance.VictoryHowlDuration * Context.NextRandomRange(0.82f, 1.25f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration);
        }

        public override void Tick(float deltaTime)
        {
            if (!_hasStartedHowling)
            {
                _preDelayTimer -= deltaTime;
                if (_preDelayTimer <= 0f)
                {
                    _hasStartedHowling = true;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Howling, Context.Balance.DefaultCrossFadeDuration, true);
                }

                return;
            }

            _remainingTime -= deltaTime;
            if (_remainingTime <= 0f)
            {
                _idleState.SetAutoReturnToPatrol(true);
                StateMachine.ChangeState<WolfIdleState>();
            }
        }
    }
}
