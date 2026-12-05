using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfIdleState : WolfStateBase
    {
        private static readonly int[] OneShotWaitHashes =
        {
            GameConstants.AnimatorStates.WaitRandomA,
            GameConstants.AnimatorStates.WaitRandomB,
            GameConstants.AnimatorStates.WaitRandomC,
            GameConstants.AnimatorStates.WaitRandomD,
            GameConstants.AnimatorStates.NoticeLook,
            GameConstants.AnimatorStates.NoticeHearing,
            GameConstants.AnimatorStates.Notice
        };

        private enum IdleAnimPhase
        {
            BaseWait,
            OneShotVariant,
            LieDownStart,
            LieDownLoop,
            LieDownEnd
        }

        private float _remainingTime;
        private float _animPhaseTimer;
        private IdleAnimPhase _animPhase;
        private int _lastVariantIndex = -1;
        private bool _isPostCommandWait;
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
            WolfBalanceData balance = Context.Balance;
            Context.MoveAgent.Stop();

            _isPostCommandWait = _usePostCommandDuration;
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

            // Start in desynced base Wait, then stagger diverse animations individually per wolf
            _animPhase = IdleAnimPhase.BaseWait;
            _animPhaseTimer = _isPostCommandWait
                ? Context.NextRandomRange(0.35f, 2.25f)
                : Context.NextRandomRange(0.55f, 2.85f);

            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration);
        }

        public override void Tick(float deltaTime)
        {
            TickAmbientAnimations(deltaTime);

            if (!_autoReturnToPatrol)
            {
                return;
            }

            _remainingTime -= deltaTime;
            if (_remainingTime <= 0f)
            {
                if (Context.Actions.Satiety >= 70f && Context.Rng.NextDouble() < Context.Balance.SatiatedIdleRestChance)
                {
                    StateMachine.ChangeState<WolfRestState>();
                    return;
                }

                StateMachine.ChangeState<WolfPatrolState>();
            }
        }

        private void TickAmbientAnimations(float deltaTime)
        {
            _animPhaseTimer -= deltaTime;
            if (_animPhaseTimer > 0f)
            {
                return;
            }

            WolfBalanceData balance = Context.Balance;

            if (_animPhase == IdleAnimPhase.BaseWait)
            {
                // Post-command waiting gets richer variety so wolves arriving at a point look alive & varied
                float varietyChance = _isPostCommandWait
                    ? Mathf.Max(0.78f, balance.RandomIdleVariantChance)
                    : balance.RandomIdleVariantChance;

                if (Context.Rng.NextDouble() < varietyChance)
                {
                    // 22% chance to smoothly lie down via Wait_Random_E_St -> E_Loop -> E_Ed if enough idle time remains
                    bool canLieDown = !_autoReturnToPatrol || _remainingTime > 3.6f;
                    if (canLieDown && Context.Rng.NextDouble() < 0.22)
                    {
                        _animPhase = IdleAnimPhase.LieDownStart;
                        _animPhaseTimer = Context.NextRandomRange(0.85f, 1.15f);
                        Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.WaitRandomEStart, balance.DefaultCrossFadeDuration, true);
                        return;
                    }

                    int nextIdx = PickNextVariantIndex();
                    _lastVariantIndex = nextIdx;
                    _animPhase = IdleAnimPhase.OneShotVariant;
                    _animPhaseTimer = Context.NextRandomRange(2.1f, 3.8f);
                    Context.AnimatorView.CrossFade(OneShotWaitHashes[nextIdx], balance.DefaultCrossFadeDuration, true);
                    return;
                }

                // Stay calmly in base Wait and re-roll later
                _animPhaseTimer = Context.NextRandomRange(1.4f, 3.2f);
                return;
            }

            if (_animPhase == IdleAnimPhase.LieDownStart)
            {
                _animPhase = IdleAnimPhase.LieDownLoop;
                _animPhaseTimer = Context.NextRandomRange(2.2f, 4.8f);
                Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.WaitRandomELoop, balance.DefaultCrossFadeDuration);
                return;
            }

            if (_animPhase == IdleAnimPhase.LieDownLoop)
            {
                _animPhase = IdleAnimPhase.LieDownEnd;
                _animPhaseTimer = Context.NextRandomRange(0.85f, 1.15f);
                Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.WaitRandomEEnd, balance.DefaultCrossFadeDuration, true);
                return;
            }

            // Return to base Wait after OneShotVariant or LieDownEnd before next staggered roll
            _animPhase = IdleAnimPhase.BaseWait;
            _animPhaseTimer = Context.NextRandomRange(0.8f, 2.6f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration);
        }

        private int PickNextVariantIndex()
        {
            int count = OneShotWaitHashes.Length;
            int idx = Context.Rng.Next(count);
            if (idx == _lastVariantIndex && count > 1)
            {
                idx = (idx + 1 + Context.Rng.Next(count - 1)) % count;
            }

            return idx;
        }
    }
}
