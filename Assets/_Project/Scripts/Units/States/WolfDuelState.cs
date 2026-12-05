using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfDuelState : WolfStateBase
    {
        private const float FacingTurnSpeed = 14f;
        private const float MinDuelCenterDistance = 2.75f;
        private const float DuelMaxLungeDistance = 0.0f;
        private const float DuelSpacingPushSpeed = 6.0f;

        private enum DuelPhase
        {
            Snarl,
            Clash,
            Resolve
        }

        private readonly WolfIdleState _idleState;
        private DuelPhase _phase;
        private float _phaseTimer;

        public WolfDuelState(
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
            Context.MoveAgent.SetUpdateRotation(false);
            Context.AnimatorView.SetClampHorizontalMotion(true, DuelMaxLungeDistance);

            _phase = DuelPhase.Snarl;
            _phaseTimer = balance.DuelDuration * 0.28f;
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.ExRoar, balance.DefaultCrossFadeDuration, true);
        }

        public override void Exit()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.DuelOpponent = null;
        }

        public override void Tick(float deltaTime)
        {
            if (Context.DuelOpponent == null || !Context.DuelOpponent.gameObject.activeInHierarchy)
            {
                FinishDuel();
                return;
            }

            WolfBalanceData balance = Context.Config.Balance;
            Vector3 opponentPos = Context.DuelOpponent.Position;
            Context.RotateTowards(opponentPos, deltaTime, FacingTurnSpeed);

            // Keep snout-to-snout duel spacing so heads never clip into each other
            Vector3 awayFromOpponent = Context.MoveAgent.Position - opponentPos;
            awayFromOpponent.y = 0f;
            float dist = awayFromOpponent.magnitude;
            if (dist < MinDuelCenterDistance)
            {
                Vector3 pushDir = dist > 0.01f ? awayFromOpponent / dist : -Context.RootTransform.forward;
                float step = Mathf.Min((MinDuelCenterDistance - dist) * 0.65f, DuelSpacingPushSpeed * deltaTime);
                Context.MoveAgent.ApplySeparationOffset(pushDir * step);
            }

            _phaseTimer -= deltaTime;

            if (_phaseTimer > 0f)
            {
                return;
            }

            if (_phase == DuelPhase.Snarl)
            {
                _phase = DuelPhase.Clash;
                _phaseTimer = balance.DuelDuration * 0.42f;
                Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.AttackShort, balance.DefaultCrossFadeDuration, true);
                return;
            }

            if (_phase == DuelPhase.Clash)
            {
                _phase = DuelPhase.Resolve;
                _phaseTimer = balance.DuelDuration * 0.30f;

                float opponentPower = Context.DuelOpponent != null ? Context.DuelOpponent.CombatPowerMultiplier : 1f;

                if (Context.IsDuelWinner)
                {
                    Context.AddDominance?.Invoke(balance.DominancePerDuelWin);
                    Context.ApplyDamage?.Invoke(balance.DuelWinnerDamage * opponentPower);
                    if (StateMachine.CurrentState != this)
                    {
                        Context.DuelOpponent?.AwardDuelKillBonus();
                        return;
                    }

                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.ExRoar, balance.DefaultCrossFadeDuration, true);
                }
                else
                {
                    Context.AddDominance?.Invoke(-balance.DominancePerDuelLoss);
                    Context.ApplyDamage?.Invoke(balance.DuelLoserDamage * opponentPower);
                    if (StateMachine.CurrentState != this)
                    {
                        Context.DuelOpponent?.AwardDuelKillBonus();
                        return;
                    }

                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.BackStep, balance.DefaultCrossFadeDuration, true);
                }

                return;
            }

            FinishDuel();
        }

        private void FinishDuel()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.DuelOpponent = null;
            _idleState.SetAutoReturnToPatrol(true);
            StateMachine.ChangeState<WolfIdleState>();
        }
    }
}
