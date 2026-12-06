using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Movement;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units.States
{
    public sealed class WolfMoveCommandState : WolfStateBase
    {
        private const float AggroScanInterval = 0.25f;

        private readonly WolfIdleState _idleState;
        private readonly System.Action<AttackTargetView, Vector3, bool> _engageEnemyCallback;
        private float _aggroScanTimer;
        private float _reactionDelayTimer;
        private float _targetBaseSpeed;

        public WolfMoveCommandState(
            WolfStateContext context,
            WolfStateMachine stateMachine,
            WolfIdleState idleState,
            System.Action<AttackTargetView, Vector3, bool> engageEnemyCallback)
            : base(context, stateMachine)
        {
            _idleState = idleState;
            _engageEnemyCallback = engageEnemyCallback;
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Balance;
            _targetBaseSpeed = Context.ShouldSprint ? balance.SprintRunSpeed : balance.PatrolWalkSpeed * 1.25f;
            _aggroScanTimer = Context.NextRandomRange(0f, AggroScanInterval);

            Context.MoveAgent.SetSpeed(_targetBaseSpeed);

            bool alreadyMoving = Context.MoveAgent.RealWorldSpeed > 0.35f || Context.MoveAgent.CurrentSpeed > 0.35f;
            if (alreadyMoving)
            {
                // Already in motion: NEVER freeze the pack on re-clicks or double-click sprint transitions!
                _reactionDelayTimer = 0f;
                Context.MoveAgent.SetMovementPaused(false);
                Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, 0.14f);
            }
            else
            {
                _reactionDelayTimer = Context.Traits.ReactionDelay + Context.NextRandomRange(0f, 0.18f);
                if (_reactionDelayTimer > 0.01f)
                {
                    // Stay genuinely stationary during reaction delay instead of sliding in Wait pose!
                    Context.MoveAgent.SetMovementPaused(true);
                }
                else
                {
                    Context.MoveAgent.SetMovementPaused(false);
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
                }
            }

            Context.GroupAgent.OnGroupMovementCompleted += HandleGroupMovementCompleted;
        }

        public override void Exit()
        {
            Context.MoveAgent.SetMovementPaused(false);
            Context.GroupAgent.OnGroupMovementCompleted -= HandleGroupMovementCompleted;
        }

        public override void Tick(float deltaTime)
        {
            if (_reactionDelayTimer > 0f)
            {
                _reactionDelayTimer -= deltaTime;
                if (_reactionDelayTimer <= 0f)
                {
                    Context.MoveAgent.SetMovementPaused(false);
                    Context.MoveAgent.SetSpeed(_targetBaseSpeed);
                    Context.AnimatorView.CrossFade(
                        GameConstants.AnimatorStates.Locomotion,
                        Context.Balance.DefaultCrossFadeDuration);
                }
                else
                {
                    return;
                }
            }

            if (!Context.IsAttackMoveActive || _engageEnemyCallback == null)
            {
                return;
            }

            _aggroScanTimer -= deltaTime;
            if (_aggroScanTimer > 0f)
            {
                return;
            }

            _aggroScanTimer = AggroScanInterval;
            WolfBalanceData balance = Context.Balance;
            AttackTargetView enemy = Context.Actions.FindNearestEnemy(Context.MoveAgent.Position, balance.AttackMoveAggroRadius);
            if (enemy != null && !enemy.IsDepleted)
            {
                _engageEnemyCallback(enemy, Context.CommandTargetPosition, Context.ShouldSprint);
            }
        }

        private void HandleGroupMovementCompleted(MovingGroupAgent _)
        {
            Context.IsAttackMoveActive = false;
            Context.Actions.NotifyOrderCompleted();
        }
    }
}
