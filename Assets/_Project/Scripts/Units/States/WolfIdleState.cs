using UnityEngine;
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
        private bool _usePostCommandDuration;

        public WolfIdleState(WolfStateContext context, WolfStateMachine stateMachine)
            : base(context, stateMachine)
        {
        }

        public void SetAutoReturnToPatrol(bool enabled)
        {
            _autoReturnToPatrol = enabled;
            _usePostCommandDuration = false;
        }

        public void SetPostCommandReturnToPatrol()
        {
            _autoReturnToPatrol = true;
            _usePostCommandDuration = true;
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Config.Balance;
            Context.MoveAgent.Stop();

            if (_usePostCommandDuration)
            {
                float minDur = balance.PostCommandIdleMinDuration > 0.1f ? balance.PostCommandIdleMinDuration : 3.5f;
                float maxDur = Mathf.Max(minDur, balance.PostCommandIdleMaxDuration > 0.1f ? balance.PostCommandIdleMaxDuration : 8.5f);
                _remainingTime = Context.NextRandomRange(minDur, maxDur);
                Context.PatrolOrigin = Context.MoveAgent.Position;
                _usePostCommandDuration = false;
            }
            else
            {
                _remainingTime = Context.NextRandomRange(balance.IdleMinDuration, balance.IdleMaxDuration);
            }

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
                float satiety = Context.GetSatiety != null ? Context.GetSatiety() : 50f;
                if (satiety >= 70f && Context.Rng.NextDouble() < Context.Config.Balance.SatiatedIdleRestChance)
                {
                    StateMachine.ChangeState<WolfRestState>();
                    return;
                }

                StateMachine.ChangeState<WolfPatrolState>();
            }
        }
    }
}
