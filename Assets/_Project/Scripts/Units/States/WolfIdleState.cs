using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfIdleState : WolfStateBase
    {
        private static readonly int[] RandomIdleHashes =
        {
            GameConstants.AnimatorStates.WaitRandomA,
            GameConstants.AnimatorStates.WaitRandomB,
            GameConstants.AnimatorStates.WaitRandomC,
            GameConstants.AnimatorStates.WaitRandomD
        };

        private float _remainingTime;
        private bool _autoReturnToPatrol;

        public WolfIdleState(WolfStateContext context, WolfStateMachine stateMachine)
            : base(context, stateMachine)
        {
        }

        public void SetAutoReturnToPatrol(bool enabled)
        {
            _autoReturnToPatrol = enabled;
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Config.Balance;
            Context.MoveAgent.Stop();

            _remainingTime = Context.NextRandomRange(balance.IdleMinDuration, balance.IdleMaxDuration);

            bool playVariant = Context.Rng.NextDouble() < balance.RandomIdleVariantChance;
            int animHash = playVariant
                ? RandomIdleHashes[Context.Rng.Next(RandomIdleHashes.Length)]
                : GameConstants.AnimatorStates.Wait;

            Context.AnimatorView.CrossFade(animHash, balance.DefaultCrossFadeDuration);
        }

        public override void Tick(float deltaTime)
        {
            if (!_autoReturnToPatrol)
            {
                return;
            }

            _remainingTime -= deltaTime;
            if (_remainingTime <= 0f)
            {
                StateMachine.ChangeState<WolfPatrolState>();
            }
        }
    }
}
