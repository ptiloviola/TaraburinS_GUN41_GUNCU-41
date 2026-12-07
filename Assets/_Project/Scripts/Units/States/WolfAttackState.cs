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
            WolfBalanceData balance = Context.Balance;
            _phase = AttackPhase.Approaching;
            _phaseTimer = 0f;
            _repathTimer = RepathInterval * Context.NextRandomRange(0.65f, 1.35f);
            _useLongAttackNext = Context.Rng.Next(2) == 0;

            if (Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted)
            {
                TransitionToIdle();
                return;
            }

            float speed = Context.ShouldSprint ? balance.SprintRunSpeed : balance.PatrolWalkSpeed * 1.25f;

            Context.MoveAgent.SetUpdateRotation(true);
            Context.MoveAgent.SetSpeed(speed);
            AssignApproachDestination();
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
        }

        private void AssignApproachDestination()
        {
            Vector3 selfPos = Context.MoveAgent.Position;
            Vector3 targetPos = Context.InteractionTarget.Position;
            float flankArc = Context.SteeringBalance.FlankArcOffset;

            Vector3 toTarget = targetPos - selfPos;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;
            if (dist > Context.InteractionTarget.InteractionRadius + 3.2f && flankArc > 0.25f)
            {
                Vector3 fwd = toTarget / dist;
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                Vector3 probeCenter = selfPos + fwd * Mathf.Min(dist * 0.55f, 5.5f);
                int centerCrowd = Context.Actions.CountNearbyActiveWolves(probeCenter, 2.8f);
                int leftCrowd = Context.Actions.CountNearbyActiveWolves(probeCenter - right * flankArc, 2.8f);
                int rightCrowd = Context.Actions.CountNearbyActiveWolves(probeCenter + right * flankArc, 2.8f);

                if (NavMeshQueryHelper.TryCalculateFlankApproachWaypoint(
                        selfPos,
                        targetPos,
                        Context.AssignedSlotPosition,
                        Context.InteractionTarget.InteractionRadius,
                        flankArc * Context.NextRandomRange(0.8f, 1.25f),
                        centerCrowd,
                        leftCrowd,
                        rightCrowd,
                        out Vector3 flankWaypoint))
                {
                    Context.MoveAgent.SetDestinationWithCornerWaypoint(
                        flankWaypoint,
                        Context.AssignedSlotPosition,
                        2.3f,
                        0.2f);
                    return;
                }
            }

            Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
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

            WolfBalanceData balance = Context.Balance;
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
                    _repathTimer = RepathInterval * Context.NextRandomRange(0.75f, 1.35f);
                    if (!Context.MoveAgent.HasIntermediateWaypoint)
                    {
                        Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
                    }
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
                    _repathTimer = OpeningProbeInterval * Context.NextRandomRange(0.70f, 1.45f);
                    // Actively jostle around the contact ring to claim an opening
                    float angleJitter = Context.NextRandomRange(-35f, 35f);
                    Vector3 dirToSelf = Quaternion.Euler(0f, angleJitter, 0f) * (-toTarget.normalized);
                    Vector3 desiredContactPoint = targetPos + dirToSelf * Context.InteractionTarget.InteractionRadius;
                    Context.AssignedSlotPosition = NavMeshQueryHelper.SampleNavMeshOrFallback(desiredContactPoint, targetPos);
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
            Context.InteractionTarget.ApplyInteraction(balance.AttackDamagePerHit * Context.Actions.CombatPowerMultiplier);
            Context.Actions.AddDominance(balance.DominancePerAttackHit);
            Context.Actions.AddSatiety(balance.SatietyPerAttackHit);

            Vector3 bitePoint = Vector3.Lerp(Context.MoveAgent.Position, targetPos, 0.58f) + Vector3.up * 0.72f;
            Vector3 sprayDir = (Context.MoveAgent.Position - targetPos).normalized + Vector3.up * 0.7f;

            if (wasAlive && Context.InteractionTarget.IsDepleted)
            {
                Context.Actions.SpawnBloodBurst(targetPos + Vector3.up * 0.8f, Vector3.up, 1.9f);
                Context.Actions.AddDominance(balance.DominancePerKillBonus);
                TransitionAfterKill();
                return;
            }

            Context.Actions.SpawnBloodBurst(bitePoint, sprayDir, 1.15f);

            if (Context.Actions.IsFullSatiety)
            {
                Context.Actions.EnterRestAfterFeeding();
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
            _phaseTimer = balance.AttackStartDuration * Context.NextRandomRange(0.75f, 1.30f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.AttackStart, balance.DefaultCrossFadeDuration, true);
        }

        private void EnterWaitingForOpening(WolfBalanceData balance)
        {
            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            _phase = AttackPhase.WaitingForOpening;
            _repathTimer = OpeningProbeInterval * Context.NextRandomRange(0.70f, 1.45f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Notice, balance.DefaultCrossFadeDuration);
        }

        private void PlayNextStrike(WolfBalanceData balance)
        {
            int strikeHash = _useLongAttackNext
                ? GameConstants.AnimatorStates.AttackLong
                : GameConstants.AnimatorStates.AttackShort;

            _useLongAttackNext = !_useLongAttackNext;
            _phaseTimer = balance.AttackCycleDuration * Context.NextRandomRange(0.82f, 1.22f);
            Context.AnimatorView.CrossFade(strikeHash, balance.DefaultCrossFadeDuration, true);
        }

        private void TransitionAfterKill()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.InteractionTarget = null;
            Context.Actions.NotifyEnemyKilled();
        }

        private void TransitionToIdle()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.InteractionTarget = null;
            Context.Actions.NotifyOrderCompleted();
        }
    }
}
