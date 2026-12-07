using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Movement;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units.States
{
    public sealed class WolfEatState : WolfStateBase
    {
        private const float SlotArrivalThreshold = 0.65f;
        private const float ContactMargin = 0.85f;
        private const float FacingTurnSpeed = 12f;
        private const float RepathInterval = 0.5f;
        private const float OpeningProbeInterval = 0.55f;

        private enum EatPhase
        {
            Approaching,
            WaitingForOpening,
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
        private float _eatFlakeTimer;
        private Vector3 _snarlLookPosition;

        public bool IsEatingInPlace => _phase == EatPhase.EatingLoop || _phase == EatPhase.Snarling;
        public bool IsWaitingForOpening => _phase == EatPhase.WaitingForOpening;
        public bool CanClaimVacatedSlot(InteractableTargetBase foodTarget)
        {
            return foodTarget != null
                   && Context.InteractionTarget == foodTarget
                   && (_phase == EatPhase.WaitingForOpening || _phase == EatPhase.Approaching);
        }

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
            WolfBalanceData balance = Context.Balance;
            _phase = EatPhase.Approaching;
            _phaseTimer = 0f;
            _repathTimer = RepathInterval * Context.NextRandomRange(0.65f, 1.35f);
            _snarlCheckTimer = balance.SnarlCheckInterval * Context.NextRandomRange(0.55f, 1.65f);
            _snarlCooldownTimer = 0f;
            _eatFlakeTimer = Context.NextRandomRange(0.18f, 0.45f);

            if (Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted)
            {
                FinishOrReturnToIdle();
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

        public void ClaimVacatedSlot(Vector3 slotPosition)
        {
            if (Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted)
            {
                return;
            }

            WolfBalanceData balance = Context.Balance;
            Context.AssignedSlotPosition = NavMeshQueryHelper.SampleNavMeshOrFallback(slotPosition, Context.InteractionTarget.Position);
            _phase = EatPhase.Approaching;
            _repathTimer = RepathInterval * Context.NextRandomRange(0.65f, 1.25f);
            Context.MoveAgent.SetUpdateRotation(true);
            Context.MoveAgent.SetSpeed(balance.PatrolWalkSpeed * 1.5f);
            Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.18f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
        }

        public void TriggerSnarlReaction(Vector3 aggressorPosition, bool roarBack)
        {
            if (_phase != EatPhase.EatingLoop || _snarlCooldownTimer > 0f)
            {
                return;
            }

            WolfBalanceData balance = Context.Balance;
            _phase = EatPhase.Snarling;
            _phaseTimer = balance.SnarlDuration * Context.NextRandomRange(0.75f, 1.15f);
            _snarlCooldownTimer = balance.SnarlCooldown * Context.NextRandomRange(0.8f, 1.3f);
            _snarlLookPosition = aggressorPosition;

            int animHash = roarBack ? GameConstants.AnimatorStates.ExRoar : GameConstants.AnimatorStates.Notice;
            Context.AnimatorView.CrossFade(animHash, balance.DefaultCrossFadeDuration, true);
        }

        public override void Tick(float deltaTime)
        {
            WolfBalanceData balance = Context.Balance;
            if (Context.InteractionTarget == null || Context.InteractionTarget.IsDepleted)
            {
                FinishOrReturnToIdle();
                return;
            }

            if (_snarlCooldownTimer > 0f)
            {
                _snarlCooldownTimer -= deltaTime;
            }

            Vector3 targetPos = Context.InteractionTarget.Position;
            Vector3 toTarget = targetPos - Context.MoveAgent.Position;
            toTarget.y = 0f;
            float maxContactDist = Context.InteractionTarget.InteractionRadius + ContactMargin;
            bool inContactRange = toTarget.sqrMagnitude <= maxContactDist * maxContactDist;

            if (_phase == EatPhase.Approaching)
            {
                Vector3 toSlot = Context.AssignedSlotPosition - Context.MoveAgent.Position;
                toSlot.y = 0f;
                bool reachedSlot = toSlot.sqrMagnitude <= SlotArrivalThreshold * SlotArrivalThreshold;

                if (inContactRange && (reachedSlot || Context.MoveAgent.CurrentSpeed < 0.2f))
                {
                    BeginEatingStart(balance);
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

            if (_phase == EatPhase.WaitingForOpening)
            {
                Context.RotateTowards(targetPos, deltaTime, FacingTurnSpeed);
                if (inContactRange)
                {
                    BeginEatingStart(balance);
                    return;
                }

                _repathTimer -= deltaTime;
                if (_repathTimer <= 0f)
                {
                    _repathTimer = OpeningProbeInterval * Context.NextRandomRange(0.75f, 1.45f);
                    Vector3 desiredContactPoint;
                    if (!Context.Actions.TryFindLeastCrowdedFoodSlot(Context.InteractionTarget, out desiredContactPoint))
                    {
                        float angleJitter = Context.NextRandomRange(-40f, 40f);
                        Vector3 dirToSelf = Quaternion.Euler(0f, angleJitter, 0f) * (-toTarget.normalized);
                        desiredContactPoint = NavMeshQueryHelper.SampleNavMeshOrFallback(
                            targetPos + dirToSelf * Context.InteractionTarget.InteractionRadius,
                            targetPos);
                    }

                    Context.AssignedSlotPosition = desiredContactPoint;
                    Context.MoveAgent.SetUpdateRotation(true);
                    Context.MoveAgent.SetSpeed(balance.PatrolWalkSpeed * 1.35f);
                    Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
                    _phase = EatPhase.Approaching;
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

            if (!inContactRange)
            {
                EnterWaitingForOpening(balance);
                return;
            }

            Context.RotateTowards(targetPos, deltaTime, FacingTurnSpeed);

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

            bool wasAvailable = !Context.InteractionTarget.IsDepleted;
            Color foodColor = Context.InteractionTarget.SurfaceColor;
            Context.InteractionTarget.ApplyInteraction(balance.EatAmountPerSecond * deltaTime);
            Context.Actions.AddDominance(balance.DominancePerEatSecond * deltaTime);
            Context.Actions.AddSatiety(balance.SatietyPerEatSecond * deltaTime);

            _eatFlakeTimer -= deltaTime;
            if (_eatFlakeTimer <= 0f)
            {
                _eatFlakeTimer = Context.NextRandomRange(0.26f, 0.54f);
                Vector3 chewPoint = Vector3.Lerp(Context.MoveAgent.Position, targetPos, 0.62f) + Vector3.up * 0.42f;
                Vector3 flakeSpray = (Context.MoveAgent.Position - targetPos).normalized * 0.6f + Vector3.up * 0.9f;
                Context.Actions.SpawnFoodBurst(chewPoint, flakeSpray, foodColor, 0.95f);
            }

            if (wasAvailable && Context.InteractionTarget.IsDepleted)
            {
                Context.Actions.SpawnFoodBurst(targetPos + Vector3.up * 0.5f, Vector3.up, foodColor, 1.6f);
                Context.Actions.AddDominance(balance.DominancePerLastBiteBonus);
                FinishOrReturnToIdle();
                return;
            }

            if (Context.Actions.IsFullSatiety)
            {
                InteractableTargetBase foodTarget = Context.InteractionTarget;
                Vector3 vacatedSlot = Context.MoveAgent.Position;
                Context.Actions.NotifyFeedingSlotVacated(foodTarget, vacatedSlot);
                Context.Actions.EnterRestAfterFeeding();
                return;
            }

            if (_snarlCooldownTimer <= 0f)
            {
                _snarlCheckTimer -= deltaTime;
                if (_snarlCheckTimer <= 0f)
                {
                    _snarlCheckTimer = balance.SnarlCheckInterval * Context.NextRandomRange(0.65f, 1.55f);
                    WolfUnitFacade neighbor = Context.Actions.FindNearbyEatingNeighbor(balance.SnarlTriggerDistance);
                    float dominanceFactor = Mathf.Lerp(0.6f, 1.55f, Context.Traits.NormalizedDominance);
                    if (neighbor != null && Context.Rng.NextDouble() < balance.SnarlChancePerCheck * dominanceFactor)
                    {
                        _phase = EatPhase.Snarling;
                        _phaseTimer = balance.SnarlDuration * Context.NextRandomRange(0.80f, 1.20f);
                        _snarlCooldownTimer = balance.SnarlCooldown * Context.NextRandomRange(0.80f, 1.35f);
                        _snarlLookPosition = neighbor.Position;

                        Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.ExRoar, balance.DefaultCrossFadeDuration, true);
                        bool neighborRoarsBack = neighbor.Dominance >= Context.Traits.Dominance
                                                 || Context.Rng.NextDouble() < 0.25;
                        neighbor.ReactToSnarl(Context.RootTransform.position, neighborRoarsBack);
                    }
                }
            }
        }

        private void BeginEatingStart(WolfBalanceData balance)
        {
            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            Context.AnimatorView.SetClampHorizontalMotion(true, 0.05f);
            _phase = EatPhase.Starting;
            _phaseTimer = balance.EatStartDuration * Context.NextRandomRange(0.75f, 1.30f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatStart, balance.DefaultCrossFadeDuration, true);
        }

        private void EnterWaitingForOpening(WolfBalanceData balance)
        {
            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            _phase = EatPhase.WaitingForOpening;
            _repathTimer = OpeningProbeInterval * Context.NextRandomRange(0.70f, 1.40f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration);
        }

        private void FinishOrReturnToIdle()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.InteractionTarget = null;
            Context.Actions.NotifyOrderCompleted();
        }
    }
}
