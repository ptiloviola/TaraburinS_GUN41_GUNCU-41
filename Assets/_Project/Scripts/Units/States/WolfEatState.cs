using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Movement;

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
        private Vector3 _snarlLookPosition;

        public bool IsEatingInPlace => _phase == EatPhase.EatingLoop || _phase == EatPhase.Snarling;
        public bool IsWaitingForOpening => _phase == EatPhase.WaitingForOpening;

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
                    _repathTimer = RepathInterval;
                    Context.MoveAgent.SetDestination(Context.AssignedSlotPosition, 0.2f);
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
                    _repathTimer = OpeningProbeInterval;
                    float angleJitter = Context.NextRandomRange(-35f, 35f);
                    Vector3 dirToSelf = Quaternion.Euler(0f, angleJitter, 0f) * (-toTarget.normalized);
                    Vector3 desiredContactPoint = targetPos + dirToSelf * Context.InteractionTarget.InteractionRadius;
                    Context.AssignedSlotPosition = Algorithms.SampleNavMeshOrFallback(desiredContactPoint, targetPos);
                    Context.MoveAgent.SetUpdateRotation(true);
                    Context.MoveAgent.SetSpeed(balance.PatrolWalkSpeed * 1.25f);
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
            Context.InteractionTarget.ApplyInteraction(balance.EatAmountPerSecond * deltaTime);
            Context.AddDominance?.Invoke(balance.DominancePerEatSecond * deltaTime);
            Context.AddSatiety?.Invoke(balance.SatietyPerEatSecond * deltaTime);

            if (wasAvailable && Context.InteractionTarget.IsDepleted)
            {
                Context.AddDominance?.Invoke(balance.DominancePerLastBiteBonus);
                FinishOrReturnToIdle();
                return;
            }

            if (Context.IsFullSatiety != null && Context.IsFullSatiety() && Context.EnterRestAfterFeeding != null)
            {
                Context.EnterRestAfterFeeding();
                return;
            }

            if (_snarlCooldownTimer <= 0f && Context.FindNearbyEatingNeighbor != null)
            {
                _snarlCheckTimer -= deltaTime;
                if (_snarlCheckTimer <= 0f)
                {
                    _snarlCheckTimer = balance.SnarlCheckInterval;
                    WolfUnitFacade neighbor = Context.FindNearbyEatingNeighbor(balance.SnarlTriggerDistance);
                    float dominanceFactor = Mathf.Lerp(0.6f, 1.55f, Context.Traits.NormalizedDominance);
                    if (neighbor != null && Context.Rng.NextDouble() < balance.SnarlChancePerCheck * dominanceFactor)
                    {
                        _phase = EatPhase.Snarling;
                        _phaseTimer = balance.SnarlDuration;
                        _snarlCooldownTimer = balance.SnarlCooldown;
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
            _phaseTimer = balance.EatStartDuration;
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.EatStart, balance.DefaultCrossFadeDuration, true);
        }

        private void EnterWaitingForOpening(WolfBalanceData balance)
        {
            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            _phase = EatPhase.WaitingForOpening;
            _repathTimer = OpeningProbeInterval;
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Wait, balance.DefaultCrossFadeDuration);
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
