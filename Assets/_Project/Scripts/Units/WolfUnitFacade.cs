using System;
using UnityEngine;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Movement;
using WolfPack.Units.States;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Units
{
    [RequireComponent(typeof(MoveAgent), typeof(MovingGroupAgent))]
    public sealed class WolfUnitFacade : MonoBehaviour, IPoolableEntity
    {
        [SerializeField] private MoveAgent _moveAgent;
        [SerializeField] private MovingGroupAgent _groupAgent;
        [SerializeField] private WolfAnimatorView _animatorView;
        [SerializeField] private WolfSelectionVisual _selectionVisual;

        private static int _nextRngSeed = 1000;

        private WolfUnitConfig _config;
        private ObjectsMover _objectsMover;
        private WolfStateContext _context;
        private WolfStateMachine _stateMachine;
        private WolfIdleState _idleState;
        private bool _isInitialized;

        public MovingGroupAgent GroupAgent => _groupAgent;
        public Vector3 Position => transform.position;

        [Inject]
        public void Construct(WolfUnitConfig config, ObjectsMover objectsMover)
        {
            _config = config != null ? config : throw new ArgumentNullException(nameof(config));
            _objectsMover = objectsMover != null ? objectsMover : throw new ArgumentNullException(nameof(objectsMover));
            EnsureInitialized();
        }

        private void Awake()
        {
            if (_moveAgent == null) _moveAgent = GetComponent<MoveAgent>();
            if (_groupAgent == null) _groupAgent = GetComponent<MovingGroupAgent>();
            if (_animatorView == null) _animatorView = GetComponentInChildren<WolfAnimatorView>();
            if (_selectionVisual == null) _selectionVisual = GetComponentInChildren<WolfSelectionVisual>();
        }

        private void EnsureInitialized()
        {
            if (_isInitialized)
            {
                return;
            }

            if (_moveAgent == null || _groupAgent == null || _animatorView == null)
            {
                throw new InvalidOperationException(
                    $"{nameof(WolfUnitFacade)} on '{name}' is missing required components (MoveAgent, MovingGroupAgent, WolfAnimatorView).");
            }

            int seed = ++_nextRngSeed;
            _context = new WolfStateContext(_config, _moveAgent, _groupAgent, _animatorView, transform, seed);
            _stateMachine = new WolfStateMachine();

            _idleState = new WolfIdleState(_context, _stateMachine);
            WolfPatrolState patrolState = new WolfPatrolState(_context, _stateMachine, _idleState);
            WolfMoveCommandState moveCommandState = new WolfMoveCommandState(_context, _stateMachine, _idleState);
            WolfAttackState attackState = new WolfAttackState(_context, _stateMachine, _idleState);
            WolfEatState eatState = new WolfEatState(_context, _stateMachine, _idleState);

            _stateMachine.RegisterState(_idleState);
            _stateMachine.RegisterState(patrolState);
            _stateMachine.RegisterState(moveCommandState);
            _stateMachine.RegisterState(attackState);
            _stateMachine.RegisterState(eatState);

            _isInitialized = true;
        }

        public void OnSpawned()
        {
            EnsureInitialized();

            _moveAgent.WarpTo(transform.position);
            _groupAgent.ResetGroupState();
            _animatorView.ResetAnimator();
            SetSelected(false);

            _context.PatrolOrigin = transform.position;
            _context.InteractionTarget = null;
            _context.ShouldSprint = false;

            _idleState.SetAutoReturnToPatrol(true);
            _stateMachine.ChangeState<WolfPatrolState>();
        }

        public void OnDespawned()
        {
            _stateMachine?.Stop();
            _objectsMover?.CancelAgentMovement(_groupAgent);
            SetSelected(false);

            if (_context != null)
            {
                _context.InteractionTarget = null;
            }
        }

        public void Tick(float deltaTime)
        {
            _stateMachine?.Tick(deltaTime);
        }

        public void SetSelected(bool isSelected)
        {
            if (_selectionVisual != null)
            {
                _selectionVisual.SetSelected(isSelected);
            }
        }

        public void EnterMoveCommandState(Vector3 destination)
        {
            _context.CommandTargetPosition = destination;
            _context.InteractionTarget = null;

            float distanceSqr = (destination - transform.position).sqrMagnitude;
            float sprintThreshold = _config.Balance.SprintDistanceThreshold;
            _context.ShouldSprint = distanceSqr >= sprintThreshold * sprintThreshold;

            _stateMachine.ChangeState<WolfMoveCommandState>();
        }

        public void CommandAttack(AttackTargetView target, Vector3 assignedSlotPosition)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = target;
            _context.AssignedSlotPosition = assignedSlotPosition;
            _stateMachine.ChangeState<WolfAttackState>();
        }

        public void CommandEat(ResourcePointView resourceTarget, Vector3 assignedSlotPosition)
        {
            if (resourceTarget == null)
            {
                throw new ArgumentNullException(nameof(resourceTarget));
            }

            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = resourceTarget;
            _context.AssignedSlotPosition = assignedSlotPosition;
            _stateMachine.ChangeState<WolfEatState>();
        }

        public void CommandPatrol()
        {
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.PatrolOrigin = transform.position;
            _context.InteractionTarget = null;
            _stateMachine.ChangeState<WolfPatrolState>();
        }

        public void CommandStop()
        {
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = null;
            _idleState.SetAutoReturnToPatrol(false);
            _stateMachine.ChangeState<WolfIdleState>();
        }
    }
}
