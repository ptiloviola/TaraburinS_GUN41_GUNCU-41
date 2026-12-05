using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Movement;

namespace WolfPack.Units.States
{
    public sealed class WolfAttackState : WolfStateBase
    {
        private const float SlotArrivalThreshold = 0.65f;
        private const float ContactMargin = 0.85f;
        private const float FacingTurnSpeed = 12f;
        private const float RepathInterval = 0.5f;
        private const float OpeningProbeInterval = 0.55f;

        private enum AttackPhase
        {
            Approaching,
            WaitingForOpening,
            WindUp,
            Striking
        }

        private readonly WolfIdleState _idleState;
        private AttackPhase _phase;
        private float _phaseTimer;
        private float _repathTimer;
        private bool _useLongAttackNext;

        public bool IsWaitingForOpening => _phase == AttackPhase.WaitingForOpening;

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

            Context.MoveAgent.SetUpdateRotation(true);
            Context.MoveAgent.SetSpeed(speed);
            Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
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
            Vector3 toTarget = targetPos - Context.MoveAgent.Position;
            toTarget.y = 0f;
            float maxContactDist = Context.InteractionTarget.InteractionRadius + ContactMargin;
            bool inContactRange = toTarget.sqrMagnitude <= maxContactDist * maxContactDist;

            if (_phase == AttackPhase.Approaching)
            {
                Vector3 toSlot = Context.AssignedSlotPosition - Context.MoveAgent.Position;
                toSlot.y = 0f;
                bool reachedSlot = toSlot.sqrMagnitude <= SlotArrivalThreshold * SlotArrivalThreshold;

                if (inContactRange && (reachedSlot || Context.MoveAgent.CurrentSpeed < 0.2f))
                {
                    BeginAttackWindUp(balance);
                    return;
                }

                if (reachedSlot && !inContactRange)
                {
                    EnterWaitingForOpening(balance);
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

            if (_phase == AttackPhase.WaitingForOpening)
            {
                Context.RotateTowards(targetPos, deltaTime, FacingTurnSpeed);
                if (inContactRange)
                {
                    BeginAttackWindUp(balance);
                    return;
                }

                _repathTimer -= deltaTime;
                if (_repathTimer <= 0f)
                {
                    _repathTimer = OpeningProbeInterval;
                    // Actively jostle around the contact ring to claim an opening
                    float angleJitter = Context.NextRandomRange(-35f, 35f);
                    Vector3 dirToSelf = Quaternion.Euler(0f, angleJitter, 0f) * (-toTarget.normalized);
                    Vector3 desiredContactPoint = targetPos + dirToSelf * Context.InteractionTarget.InteractionRadius;
                    Context.AssignedSlotPosition = Algorithms.SampleNavMeshOrFallback(desiredContactPoint, targetPos);
                    Context.MoveAgent.SetUpdateRotation(true);
                    Context.MoveAgent.SetSpeed(balance.PatrolWalkSpeed * 1.35f);
                    Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
                    _phase = AttackPhase.Approaching;
                }

                return;
            }

            // If pushed out of contact range while fighting, step back in instead of hitting air
            if (!inContactRange)
            {
                EnterWaitingForOpening(balance);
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

            bool wasAlive = !Context.InteractionTarget.IsDepleted;
            float powerMult = Context.GetCombatPowerMultiplier != null ? Context.GetCombatPowerMultiplier() : 1f;
            Context.InteractionTarget.ApplyInteraction(balance.AttackDamagePerHit * powerMult);
            Context.AddDominance?.Invoke(balance.DominancePerAttackHit);
            Context.AddSatiety?.Invoke(balance.SatietyPerAttackHit);

            if (wasAlive && Context.InteractionTarget.IsDepleted)
            {
                Context.AddDominance?.Invoke(balance.DominancePerKillBonus);
                TransitionAfterKill();
                return;
            }

            if (Context.IsFullSatiety != null && Context.IsFullSatiety() && Context.EnterRestAfterFeeding != null)
            {
                Context.EnterRestAfterFeeding();
                return;
            }

            PlayNextStrike(balance);
        }

        private void BeginAttackWindUp(WolfBalanceData balance)
        {
            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            Context.AnimatorView.SetClampHorizontalMotion(true, balance.MaxAttackLungeDistance);
            _phase = AttackPhase.WindUp;
            _phaseTimer = balance.AttackStartDuration;
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.AttackStart, balance.DefaultCrossFadeDuration, true);
        }

        private void EnterWaitingForOpening(WolfBalanceData balance)
        {
            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            _phase = AttackPhase.WaitingForOpening;
            _repathTimer = OpeningProbeInterval;
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Notice, balance.DefaultCrossFadeDuration);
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
