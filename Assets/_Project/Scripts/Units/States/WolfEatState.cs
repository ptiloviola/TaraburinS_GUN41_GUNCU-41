using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfEatState : WolfStateBase
    {
        private const float SlotArrivalThreshold = 0.45f;
        private const float FacingTurnSpeed = 12f;

        private enum EatPhase
        {
            Approaching,
            Starting,
            EatingLoop,
            Finishing
        }

        private readonly WolfIdleState _idleState;
        private EatPhase _phase;
        private float _phaseTimer;

        public WolfEatState(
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
            _phase = EatPhase.Approaching;
            _phaseTimer = 0f;

            if (Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted)
            {
                TransitionToIdle();
                return;
            }

            Context.MoveAgent.SetUpdateRotation(true);
            Context.MoveAgent.SetSpeed(balance.CommandTrotSpeed);
            Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.MoveTrot, balance.DefaultCrossFadeDuration);
        }

        public override void Exit()
        {
            Context.MoveAgent.SetUpdateRotation(true);
        }

        public override void Tick(float deltaTime)
        {
            WolfBalanceData balance = Context.Config.Balance;
            bool targetGone = Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted;

            if (_phase == EatPhase.Approaching)
            {
                if (targetGone)
                {
                    TransitionToIdle();
                    return;
                }

                Vector3 toSlot = Context.AssignedSlotPosition - Context.MoveAgent.Position;
                toSlot.y = 0f;

                if (toSlot.sqrMagnitude <= SlotArrivalThreshold * SlotArrivalThreshold
                    || Context.MoveAgent.HasReachedDestination(SlotArrivalThreshold))
                {
                    Context.MoveAgent.Stop();
                    Context.MoveAgent.SetUpdateRotation(false);
                    _phase = EatPhase.Starting;
                    _phaseTimer = balance.EatStartDuration;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatStart, balance.DefaultCrossFadeDuration, true);
                }

                return;
            }

            if (Context.InteractionTarget != null)
            {
                Context.RotateTowards(Context.InteractionTarget.Position, deltaTime, FacingTurnSpeed);
            }

            if (_phase == EatPhase.Starting)
            {
                if (targetGone)
                {
                    BeginFinishing(balance);
                    return;
                }

                _phaseTimer -= deltaTime;
                if (_phaseTimer <= 0f)
                {
                    _phase = EatPhase.EatingLoop;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatLoop, balance.DefaultCrossFadeDuration);
                }

                return;
            }

            if (_phase == EatPhase.EatingLoop)
            {
                if (targetGone)
                {
                    BeginFinishing(balance);
                    return;
                }

                Context.InteractionTarget.ApplyInteraction(balance.EatAmountPerSecond * deltaTime);
                if (Context.InteractionTarget.IsDepleted)
                {
                    BeginFinishing(balance);
                }

                return;
            }

            _phaseTimer -= deltaTime;
            if (_phaseTimer <= 0f)
            {
                TransitionToIdle();
            }
        }

        private void BeginFinishing(WolfBalanceData balance)
        {
            _phase = EatPhase.Finishing;
            _phaseTimer = balance.EatEndDuration;
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatEnd, balance.DefaultCrossFadeDuration, true);
        }

        private void TransitionToIdle()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.InteractionTarget = null;
            _idleState.SetAutoReturnToPatrol(true);
            StateMachine.ChangeState<WolfIdleState>();
        }
    }
}
