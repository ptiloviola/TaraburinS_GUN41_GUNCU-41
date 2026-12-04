using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfEatState : WolfStateBase
    {
        private const float SlotArrivalThreshold = 0.65f;
        private const float FacingTurnSpeed = 12f;
        private const float RepathInterval = 0.5f;

        private enum EatPhase
        {
            Approaching,
            Starting,
            EatingLoop,
            Snarling
        }

        private readonly WolfIdleState _idleState;
        private EatPhase _phase;
        private float _phaseTimer;
        private float _repathTimer;
        private float _snarlCheckTimer;
        private float _snarlCooldownTimer;
        private Vector3 _snarlLookPosition;

        public bool IsEatingInPlace => _phase == EatPhase.EatingLoop || _phase == EatPhase.Snarling;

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
            _repathTimer = RepathInterval;
            _snarlCheckTimer = balance.SnarlCheckInterval;
            _snarlCooldownTimer = 0f;

            if (Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted)
            {
                FinishOrReturnToIdle();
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

        public void TriggerSnarlReaction(Vector3 aggressorPosition, bool roarBack)
        {
            if (_phase != EatPhase.EatingLoop || _snarlCooldownTimer > 0f)
            {
                return;
            }

            WolfBalanceData balance = Context.Config.Balance;
            _phase = EatPhase.Snarling;
            _phaseTimer = balance.SnarlDuration * 0.85f;
            _snarlCooldownTimer = balance.SnarlCooldown;
            _snarlLookPosition = aggressorPosition;

            int animHash = roarBack ? GameConstants.AnimatorStates.ExRoar : GameConstants.AnimatorStates.Notice;
            Context.AnimatorView.CrossFade(animHash, balance.DefaultCrossFadeDuration, true);
        }

        public override void Tick(float deltaTime)
        {
            WolfBalanceData balance = Context.Config.Balance;
            bool targetGone = Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted;

            if (targetGone)
            {
                FinishOrReturnToIdle();
                return;
            }

            if (_snarlCooldownTimer > 0f)
            {
                _snarlCooldownTimer -= deltaTime;
            }

            if (_phase == EatPhase.Approaching)
            {
                Vector3 toSlot = Context.AssignedSlotPosition - Context.MoveAgent.Position;
                toSlot.y = 0f;

                Vector3 toTarget = Context.InteractionTarget.Position - Context.MoveAgent.Position;
                toTarget.y = 0f;
                float maxEatDistance = Context.InteractionTarget.InteractionRadius + 0.65f;

                bool reachedSlot = toSlot.sqrMagnitude <= SlotArrivalThreshold * SlotArrivalThreshold;
                bool closeEnoughAndStopped = toTarget.sqrMagnitude <= maxEatDistance * maxEatDistance
                                             && Context.MoveAgent.CurrentSpeed < 0.15f;

                if (reachedSlot || closeEnoughAndStopped)
                {
                    Context.MoveAgent.Stop();
                    Context.MoveAgent.SetUpdateRotation(false);
                    Context.AnimatorView.SetClampHorizontalMotion(true, 0.05f);
                    _phase = EatPhase.Starting;
                    _phaseTimer = balance.EatStartDuration;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatStart, balance.DefaultCrossFadeDuration, true);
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

            if (_phase == EatPhase.Snarling)
            {
                Context.RotateTowards(_snarlLookPosition, deltaTime, FacingTurnSpeed * 1.25f);
                _phaseTimer -= deltaTime;
                if (_phaseTimer <= 0f)
                {
                    _phase = EatPhase.EatingLoop;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatLoop, balance.DefaultCrossFadeDuration);
                }

                return;
            }

            Context.RotateTowards(Context.InteractionTarget.Position, deltaTime, FacingTurnSpeed);

            if (_phase == EatPhase.Starting)
            {
                _phaseTimer -= deltaTime;
                if (_phaseTimer <= 0f)
                {
                    _phase = EatPhase.EatingLoop;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatLoop, balance.DefaultCrossFadeDuration);
                }

                return;
            }

            // EatingLoop: drain resource & periodically check for close neighbors to snarl at
            Context.InteractionTarget.ApplyInteraction(balance.EatAmountPerSecond * deltaTime);
            if (Context.InteractionTarget.IsDepleted)
            {
                FinishOrReturnToIdle();
                return;
            }

            if (_snarlCooldownTimer <= 0f && Context.FindNearbyEatingNeighbor != null)
            {
                _snarlCheckTimer -= deltaTime;
                if (_snarlCheckTimer <= 0f)
                {
                    _snarlCheckTimer = balance.SnarlCheckInterval;
                    WolfUnitFacade neighbor = Context.FindNearbyEatingNeighbor(balance.SnarlTriggerDistance);
                    if (neighbor != null && Context.Rng.NextDouble() < balance.SnarlChancePerCheck)
                    {
                        _phase = EatPhase.Snarling;
                        _phaseTimer = balance.SnarlDuration;
                        _snarlCooldownTimer = balance.SnarlCooldown;
                        _snarlLookPosition = neighbor.Position;

                        Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.ExRoar, balance.DefaultCrossFadeDuration, true);
                        bool neighborRoarsBack = Context.Rng.NextDouble() < 0.45;
                        neighbor.ReactToSnarl(Context.RootTransform.position, neighborRoarsBack);
                    }
                }
            }
        }

        private void FinishOrReturnToIdle()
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
