using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfAttackState : WolfStateBase
    {
        private const float SlotArrivalThreshold = 0.65f;
        private const float FacingTurnSpeed = 12f;
        private const float RepathInterval = 0.5f;

        private enum AttackPhase
        {
            Approaching,
            WindUp,
            Striking
        }

        private readonly WolfIdleState _idleState;
        private AttackPhase _phase;
        private float _phaseTimer;
        private float _repathTimer;
        private bool _useLongAttackNext;

        public WolfAttackState(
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
            _phase = AttackPhase.Approaching;
            _phaseTimer = 0f;
            _repathTimer = RepathInterval;
            _useLongAttackNext = false;

            if (Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted)
            {
                TransitionToIdle();
                return;
            }

            float speed = Context.ShouldSprint ? balance.SprintRunSpeed : balance.PatrolWalkSpeed * 1.25f;
            int moveAnimHash = Context.ShouldSprint
                ? GameConstants.AnimatorStates.MoveRun
                : GameConstants.AnimatorStates.MoveWalk;

            Context.MoveAgent.SetUpdateRotation(true);
            Context.MoveAgent.SetSpeed(speed);
            Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
            Context.AnimatorView.CrossFade(moveAnimHash, balance.DefaultCrossFadeDuration);
        }

        public override void Exit()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
        }

        public override void Tick(float deltaTime)
        {
            if (Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted)
            {
                TransitionToIdle();
                return;
            }

            WolfBalanceData balance = Context.Config.Balance;
            Vector3 targetPos = Context.InteractionTarget.Position;

            if (_phase == AttackPhase.Approaching)
            {
                Vector3 toSlot = Context.AssignedSlotPosition - Context.MoveAgent.Position;
                toSlot.y = 0f;

                Vector3 toTarget = targetPos - Context.MoveAgent.Position;
                toTarget.y = 0f;
                float maxAttackDistance = Context.InteractionTarget.InteractionRadius + 0.65f;

                bool reachedSlot = toSlot.sqrMagnitude <= SlotArrivalThreshold * SlotArrivalThreshold;
                bool closeEnoughAndStopped = toTarget.sqrMagnitude <= maxAttackDistance * maxAttackDistance
                                             && Context.MoveAgent.CurrentSpeed < 0.15f;

                if (reachedSlot || closeEnoughAndStopped)
                {
                    Context.MoveAgent.Stop();
                    Context.MoveAgent.SetUpdateRotation(false);
                    Context.AnimatorView.SetClampHorizontalMotion(true, 0.45f);
                    _phase = AttackPhase.WindUp;
                    _phaseTimer = balance.AttackStartDuration;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.AttackStart, balance.DefaultCrossFadeDuration, true);
                    return;
                }

                _repathTimer -= deltaTime;
                if (_repathTimer <= 0f)
                {
                    _repathTimer = RepathInterval;
                    Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
                }

                return;
            }

            Context.RotateTowards(targetPos, deltaTime, FacingTurnSpeed);
            _phaseTimer -= deltaTime;

            if (_phaseTimer > 0f)
            {
                return;
            }

            if (_phase == AttackPhase.WindUp)
            {
                _phase = AttackPhase.Striking;
                PlayNextStrike(balance);
                return;
            }

            Context.InteractionTarget.ApplyInteraction(balance.AttackDamagePerHit);
            if (Context.InteractionTarget.IsDepleted)
            {
                TransitionAfterKill();
                return;
            }

            PlayNextStrike(balance);
        }

        private void PlayNextStrike(WolfBalanceData balance)
        {
            int strikeHash = _useLongAttackNext
                ? GameConstants.AnimatorStates.AttackLong
                : GameConstants.AnimatorStates.AttackShort;

            _useLongAttackNext = !_useLongAttackNext;
            _phaseTimer = balance.AttackCycleDuration;
            Context.AnimatorView.CrossFade(strikeHash, balance.DefaultCrossFadeDuration, true);
        }

        private void TransitionAfterKill()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.InteractionTarget = null;

            if (Context.OnEnemyKilled != null)
            {
                Context.OnEnemyKilled();
                return;
            }

            TransitionToIdle();
        }

        private void TransitionToIdle()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.InteractionTarget = null;

            if (Context.OnOrderCompleted != null)
            {
                Context.OnOrderCompleted();
                return;
            }

            _idleState.SetAutoReturnToPatrol(true);
            StateMachine.ChangeState<WolfIdleState>();
        }
    }
}
