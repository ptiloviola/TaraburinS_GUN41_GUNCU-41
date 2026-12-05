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
            WolfBalanceData balance = Context.Config.Balance;
            _targetBaseSpeed = Context.ShouldSprint ? balance.SprintRunSpeed : balance.PatrolWalkSpeed * 1.25f;
            _aggroScanTimer = 0f;
            _reactionDelayTimer = Context.Traits.ReactionDelay;

            if (_reactionDelayTimer > 0.01f)
            {
                Context.MoveAgent.SetSpeed(0.6f);
            }
            else
            {
                Context.MoveAgent.SetSpeed(_targetBaseSpeed);
                Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
            }

            Context.GroupAgent.OnGroupMovementCompleted += HandleGroupMovementCompleted;
        }

        public override void Exit()
        {
            Context.GroupAgent.OnGroupMovementCompleted -= HandleGroupMovementCompleted;
        }

        public override void Tick(float deltaTime)
        {
            if (_reactionDelayTimer > 0f)
            {
                _reactionDelayTimer -= deltaTime;
                if (_reactionDelayTimer <= 0f)
                {
                    Context.MoveAgent.SetSpeed(_targetBaseSpeed);
                    Context.AnimatorView.CrossFade(
                        GameConstants.AnimatorStates.Locomotion,
                        Context.Config.Balance.DefaultCrossFadeDuration);
                }
                else
                {
                    return;
                }
            }

            if (!Context.IsAttackMoveActive || Context.FindNearestEnemy == null || _engageEnemyCallback == null)
            {
                return;
            }

            _aggroScanTimer -= deltaTime;
            if (_aggroScanTimer > 0f)
            {
                return;
            }

            _aggroScanTimer = AggroScanInterval;
            WolfBalanceData balance = Context.Config.Balance;
            AttackTargetView enemy = Context.FindNearestEnemy(Context.MoveAgent.Position, balance.AttackMoveAggroRadius);
            if (enemy != null && !enemy.IsDepleted)
            {
                _engageEnemyCallback(enemy, Context.CommandTargetPosition, Context.ShouldSprint);
            }
        }

        private void HandleGroupMovementCompleted(MovingGroupAgent _)
        {
            Context.IsAttackMoveActive = false;

            if (Context.OnOrderCompleted != null)
            {
                Context.OnOrderCompleted();
                return;
            }

            _idleState.SetPostCommandReturnToPatrol();
            StateMachine.ChangeState<WolfIdleState>();
        }
    }
}
