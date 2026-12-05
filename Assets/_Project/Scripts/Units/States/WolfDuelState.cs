using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfDuelState : WolfStateBase
    {
        private const float FacingTurnSpeed = 14f;
        private const float DuelMaxLungeDistance = 0.0f;
        private const float DuelSpacingPushSpeed = 6.5f;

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
            WolfBalanceData balance = Context.Balance;
            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            Context.AnimatorView.SetClampHorizontalMotion(true, DuelMaxLungeDistance);

            _phase = DuelPhase.Snarl;
            _phaseTimer = balance.DuelDuration * Context.NextRandomRange(0.22f, 0.36f);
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

            WolfBalanceData balance = Context.Balance;
            Vector3 opponentPos = Context.DuelOpponent.Position;
            Context.RotateTowards(opponentPos, deltaTime, FacingTurnSpeed);

            // Keep configurable snout-to-snout duel spacing so heads stay at the tuned gap
            float snoutLength = Mathf.Max(0.2f, Context.SteeringBalance.BodyLengthFront);
            float minDuelCenterDistance = snoutLength * 2f + Mathf.Max(0f, balance.DuelSnoutDistance);
            Vector3 awayFromOpponent = Context.MoveAgent.Position - opponentPos;
            awayFromOpponent.y = 0f;
            float dist = awayFromOpponent.magnitude;
            if (dist < minDuelCenterDistance)
            {
                Vector3 pushDir = dist > 0.01f ? awayFromOpponent / dist : -Context.RootTransform.forward;
                float step = Mathf.Min((minDuelCenterDistance - dist) * 0.65f, DuelSpacingPushSpeed * deltaTime);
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
                _phaseTimer = balance.DuelDuration * Context.NextRandomRange(0.36f, 0.50f);
                int clashHash = Context.Rng.Next(2) == 0
                    ? GameConstants.AnimatorStates.AttackShort
                    : GameConstants.AnimatorStates.AttackLong;
                Context.AnimatorView.CrossFade(clashHash, balance.DefaultCrossFadeDuration, true);

                Vector3 clashMid = (Context.MoveAgent.Position + opponentPos) * 0.5f + Vector3.up * 0.72f;
                Vector3 clashSpray = Vector3.Cross(Vector3.up, (opponentPos - Context.MoveAgent.Position).normalized) * (Context.IsDuelWinner ? 1f : -1f) + Vector3.up * 0.85f;
                Context.Actions.SpawnBloodBurst(clashMid, clashSpray, 0.95f);
                return;
            }

            if (_phase == DuelPhase.Clash)
            {
                _phase = DuelPhase.Resolve;
                _phaseTimer = balance.DuelDuration * Context.NextRandomRange(0.24f, 0.38f);

                Vector3 hitPoint = Vector3.Lerp(Context.MoveAgent.Position, opponentPos, 0.35f) + Vector3.up * 0.68f;
                Vector3 hitSpray = (Context.MoveAgent.Position - opponentPos).normalized + Vector3.up * 0.8f;
                Context.Actions.SpawnBloodBurst(hitPoint, hitSpray, Context.IsDuelWinner ? 0.9f : 1.45f);

                float opponentPower = Context.DuelOpponent != null ? Context.DuelOpponent.CombatPowerMultiplier : 1f;

                if (Context.IsDuelWinner)
                {
                    Context.Actions.AddDominance(balance.DominancePerDuelWin);
                    Context.Actions.ApplyDamage(balance.DuelWinnerDamage * opponentPower);
                    if (StateMachine.CurrentState != this)
                    {
                        Context.DuelOpponent?.AwardDuelKillBonus();
                        return;
                    }

                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.ExRoar, balance.DefaultCrossFadeDuration, true);
                }
                else
                {
                    Context.Actions.AddDominance(-balance.DominancePerDuelLoss);
                    Context.Actions.ApplyDamage(balance.DuelLoserDamage * opponentPower);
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
