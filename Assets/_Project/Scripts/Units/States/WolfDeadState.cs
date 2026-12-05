using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfDeadState : WolfStateBase
    {
        private float _remainingTime;
        private bool _notified;

        public WolfDeadState(WolfStateContext context, WolfStateMachine stateMachine)
            : base(context, stateMachine)
        {
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Config.Balance;
            _remainingTime = balance.DeathAnimationDuration > 0.2f ? balance.DeathAnimationDuration : 2.0f;
            _notified = false;

            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            Context.AnimatorView.SetClampHorizontalMotion(true, 0.1f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Dead, 0.12f, true);
        }

        public override void Exit()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
        }

        public override void Tick(float deltaTime)
        {
            if (_notified)
            {
                return;
            }

            _remainingTime -= deltaTime;
            if (_remainingTime <= 0f)
            {
                _notified = true;
                Context.OnDeathFinished?.Invoke();
            }
        }
    }
}
