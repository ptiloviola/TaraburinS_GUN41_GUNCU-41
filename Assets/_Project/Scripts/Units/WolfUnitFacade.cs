using System;
using System.Collections.Generic;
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

        private readonly Queue<WolfOrder> _orderQueue = new Queue<WolfOrder>();
        private readonly List<MovingGroupAgent> _singleAgentBuffer = new List<MovingGroupAgent>(1);

        private WolfUnitConfig _config;
        private ObjectsMover _objectsMover;
        private WolfSpawnerService _spawnerService;
        private WorldTargetsSpawnerService _targetsSpawnerService;
        private WolfStateContext _context;
        private WolfStateMachine _stateMachine;
        private WolfIdleState _idleState;
        private WolfEatState _eatState;
        private bool _isInitialized;

        public MovingGroupAgent GroupAgent => _groupAgent;
        public Vector3 Position => transform.position;
        public bool IsCurrentlyEating => _stateMachine != null && _stateMachine.CurrentState == _eatState && _eatState.IsEatingInPlace;
        public bool IsBusyWithCommand => _stateMachine != null
                                         && _stateMachine.CurrentState != null
                                         && !(_stateMachine.CurrentState is WolfIdleState)
                                         && !(_stateMachine.CurrentState is WolfPatrolState);

        [Inject]
        public void Construct(
            WolfUnitConfig config,
            ObjectsMover objectsMover,
            WolfSpawnerService spawnerService,
            WorldTargetsSpawnerService targetsSpawnerService)
        {
            _config = config != null ? config : throw new ArgumentNullException(nameof(config));
            _objectsMover = objectsMover != null ? objectsMover : throw new ArgumentNullException(nameof(objectsMover));
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
            _targetsSpawnerService = targetsSpawnerService ?? throw new ArgumentNullException(nameof(targetsSpawnerService));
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
            _context = new WolfStateContext(
                _config,
                _moveAgent,
                _groupAgent,
                _animatorView,
                transform,
                seed,
                FindNearbyEatingNeighbor,
                FindNearestEnemy,
                HandleOrderCompleted,
                HandleEnemyKilled);

            _animatorView.InitializeRandomization(_context.Rng);

            _stateMachine = new WolfStateMachine();

            _idleState = new WolfIdleState(_context, _stateMachine);
            WolfAppearState appearState = new WolfAppearState(_context, _stateMachine);
            WolfHowlState howlState = new WolfHowlState(_context, _stateMachine, _idleState);
            WolfPatrolState patrolState = new WolfPatrolState(_context, _stateMachine, _idleState);
            WolfMoveCommandState moveCommandState = new WolfMoveCommandState(_context, _stateMachine, _idleState, HandleAttackMoveEnemySpotted);
            WolfAttackState attackState = new WolfAttackState(_context, _stateMachine, _idleState);
            _eatState = new WolfEatState(_context, _stateMachine, _idleState);

            _stateMachine.RegisterState(_idleState);
            _stateMachine.RegisterState(appearState);
            _stateMachine.RegisterState(howlState);
            _stateMachine.RegisterState(patrolState);
            _stateMachine.RegisterState(moveCommandState);
            _stateMachine.RegisterState(attackState);
            _stateMachine.RegisterState(_eatState);

            _isInitialized = true;
        }

        public void OnSpawned()
        {
            EnsureInitialized();

            _orderQueue.Clear();
            _moveAgent.WarpTo(transform.position);
            _groupAgent.ResetGroupState();
            _animatorView.ResetAnimator();
            SetSelected(false);

            _context.PatrolOrigin = transform.position;
            _context.InteractionTarget = null;
            _context.ShouldSprint = false;
            _context.IsAttackMoveActive = false;

            _stateMachine.ChangeState<WolfAppearState>();
        }

        public void OnDespawned()
        {
            _orderQueue.Clear();
            _stateMachine?.Stop();
            _objectsMover?.CancelAgentMovement(_groupAgent);
            SetSelected(false);

            if (_context != null)
            {
                _context.InteractionTarget = null;
                _context.IsAttackMoveActive = false;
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

        public void ReactToSnarl(Vector3 aggressorPosition, bool roarBack)
        {
            if (IsCurrentlyEating)
            {
                _eatState.TriggerSnarlReaction(aggressorPosition, roarBack);
            }
        }

        public void ClearOrderQueue()
        {
            _orderQueue.Clear();
        }

        public void EnqueueOrder(WolfOrder order)
        {
            if (!IsBusyWithCommand && _orderQueue.Count == 0)
            {
                ExecuteSingleOrder(order);
                return;
            }

            _orderQueue.Enqueue(order);
        }

        public void EnterMoveCommandState(Vector3 destination, bool isSprint, bool isAttackMove = false)
        {
            _context.CommandTargetPosition = destination;
            _context.InteractionTarget = null;
            _context.ShouldSprint = isSprint;
            _context.IsAttackMoveActive = isAttackMove;

            _stateMachine.ChangeState<WolfMoveCommandState>();
        }

        public void CommandAttack(AttackTargetView target, Vector3 assignedSlotPosition, bool isSprint)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = target;
            _context.AssignedSlotPosition = assignedSlotPosition;
            _context.ShouldSprint = isSprint;
            _context.IsAttackMoveActive = false;
            _stateMachine.ChangeState<WolfAttackState>();
        }

        public void CommandEat(ResourcePointView resourceTarget, Vector3 assignedSlotPosition, bool isSprint)
        {
            if (resourceTarget == null)
            {
                throw new ArgumentNullException(nameof(resourceTarget));
            }

            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = resourceTarget;
            _context.AssignedSlotPosition = assignedSlotPosition;
            _context.ShouldSprint = isSprint;
            _context.IsAttackMoveActive = false;
            _stateMachine.ChangeState<WolfEatState>();
        }

        public void CommandPatrol()
        {
            _orderQueue.Clear();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.PatrolOrigin = transform.position;
            _context.InteractionTarget = null;
            _context.IsAttackMoveActive = false;
            _stateMachine.ChangeState<WolfPatrolState>();
        }

        public void CommandStop()
        {
            _orderQueue.Clear();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = null;
            _context.IsAttackMoveActive = false;
            _idleState.SetAutoReturnToPatrol(false);
            _stateMachine.ChangeState<WolfIdleState>();
        }

        public void CopyPlannedPathPoints(List<Vector3> results)
        {
            results.Clear();
            if (!IsBusyWithCommand && _orderQueue.Count == 0)
            {
                return;
            }

            results.Add(transform.position);

            if (_context.InteractionTarget != null && !_context.InteractionTarget.IsDepleted)
            {
                results.Add(_context.InteractionTarget.Position);
            }
            else if (_moveAgent.HasActiveDestination)
            {
                results.Add(_moveAgent.FinalDestination);
            }

            foreach (WolfOrder order in _orderQueue)
            {
                if (order.Kind == WolfOrderKind.AttackTarget && order.AttackTarget != null)
                {
                    results.Add(order.AttackTarget.Position);
                }
                else if (order.Kind == WolfOrderKind.EatResource && order.ResourceTarget != null)
                {
                    results.Add(order.ResourceTarget.Position);
                }
                else
                {
                    results.Add(order.Position);
                }
            }
        }

        private void HandleEnemyKilled()
        {
            if (_orderQueue.Count > 0)
            {
                HandleOrderCompleted();
                return;
            }

            if (_context.Rng.NextDouble() < _config.Balance.VictoryHowlChance)
            {
                _stateMachine.ChangeState<WolfHowlState>();
                return;
            }

            _idleState.SetAutoReturnToPatrol(true);
            _stateMachine.ChangeState<WolfIdleState>();
        }

        private void HandleOrderCompleted()
        {
            while (_orderQueue.Count > 0)
            {
                WolfOrder next = _orderQueue.Dequeue();
                if (ExecuteSingleOrder(next))
                {
                    return;
                }
            }

            _idleState.SetAutoReturnToPatrol(false);
            _stateMachine.ChangeState<WolfIdleState>();
        }

        private bool ExecuteSingleOrder(WolfOrder order)
        {
            if (order.Kind == WolfOrderKind.AttackTarget)
            {
                if (order.AttackTarget == null || order.AttackTarget.IsDepleted)
                {
                    return false;
                }

                CommandAttack(order.AttackTarget, order.Position, order.IsSprint);
                return true;
            }

            if (order.Kind == WolfOrderKind.EatResource)
            {
                if (order.ResourceTarget == null || order.ResourceTarget.IsDepleted)
                {
                    return false;
                }

                CommandEat(order.ResourceTarget, order.Position, order.IsSprint);
                return true;
            }

            bool isAttackMove = order.Kind == WolfOrderKind.AttackMove;
            EnterMoveCommandState(order.Position, order.IsSprint, isAttackMove);
            _singleAgentBuffer.Clear();
            _singleAgentBuffer.Add(_groupAgent);
            _objectsMover.MoveGroup(_singleAgentBuffer, order.Position);
            return true;
        }

        private void HandleAttackMoveEnemySpotted(AttackTargetView enemy, Vector3 resumeDestination, bool isSprint)
        {
            // Push resume AttackMove order to the front of the queue so the wolf continues after killing the target
            WolfOrder[] remaining = _orderQueue.ToArray();
            _orderQueue.Clear();
            _orderQueue.Enqueue(WolfOrder.AttackMove(resumeDestination, isSprint));
            for (int i = 0; i < remaining.Length; i++)
            {
                _orderQueue.Enqueue(remaining[i]);
            }

            Vector3 dirFromEnemy = (transform.position - enemy.Position);
            dirFromEnemy.y = 0f;
            if (dirFromEnemy.sqrMagnitude < 0.01f)
            {
                dirFromEnemy = Vector3.forward;
            }

            Vector3 slotPos = Algorithms.SampleNavMeshOrFallback(
                enemy.Position + dirFromEnemy.normalized * enemy.InteractionRadius,
                enemy.Position);

            CommandAttack(enemy, slotPos, true);
        }

        private WolfUnitFacade FindNearbyEatingNeighbor(float maxDistance)
        {
            return _spawnerService.FindNearbyEatingWolf(this, maxDistance);
        }

        private AttackTargetView FindNearestEnemy(Vector3 fromPosition, float maxRange)
        {
            return _targetsSpawnerService.FindNearestAttackTarget(fromPosition, maxRange);
        }
    }
}
