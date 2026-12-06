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
            WolfBalanceData balance = Context.Balance;
            _remainingTime = balance.DeathAnimationDuration > 0.2f ? balance.DeathAnimationDuration : 2.0f;
            _notified = false;

            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            // Lock horizontal offset tightly to root during death so the body never snaps/jerks
            // when ConvertToCorpseObstacle stops the state machine
            Context.AnimatorView.SetClampHorizontalMotion(true, 0.0f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Dead, 0.12f, true);
        }

        public override void Exit()
        {
            // Do NOT release horizontal clamp on death exit (prevents the corpse from snapping sideways);
            // WolfAnimatorView.ResetAnimator() restores defaults cleanly when the wolf is pooled & respawned.
            Context.MoveAgent.SetUpdateRotation(true);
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
                Context.Actions.NotifyDeathFinished();
            }
        }
    }
}
