using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;
using WolfPack.Infrastructure.Balance;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Movement;
using WolfPack.Units.States;
using WolfPack.Units.Vfx;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Units
{
    [RequireComponent(typeof(MoveAgent), typeof(MovingGroupAgent))]
    public sealed class WolfUnitFacade : MonoBehaviour, IPoolableEntity, IWolfUnitContextActions
    {
        [SerializeField] private MoveAgent _moveAgent;
        [SerializeField] private MovingGroupAgent _groupAgent;
        [SerializeField] private WolfAnimatorView _animatorView;
        [SerializeField] private WolfSelectionVisual _selectionVisual;
        [SerializeField] private WolfRankIndicatorView _rankIndicatorView;
        [SerializeField] private WorldHealthBarView _healthBarView;
        [SerializeField] private Collider _bodyCollider;
        [SerializeField] private NavMeshObstacle _corpseObstacle;

        private static int _nextRngSeed = 1000;

        private readonly WolfOrderQueue _orderQueue = new WolfOrderQueue();
        private readonly WolfVitalStatsModel _vitalStats = new WolfVitalStatsModel();
        private readonly List<MovingGroupAgent> _singleAgentBuffer = new List<MovingGroupAgent>(1);

        private RuntimeBalanceService _balanceService;
        private ObjectsMover _objectsMover;
        private WolfSpawnerService _spawnerService;
        private WorldTargetsSpawnerService _targetsSpawnerService;
        private PackVfxService _vfxService;
        private Camera _sceneCamera;
        private WolfStateContext _context;
        private WolfStateMachine _stateMachine;
        private WolfIdleState _idleState;
        private WolfAttackState _attackState;
        private WolfEatState _eatState;
        private WolfDuelState _duelState;
        private WolfRestState _restState;
        private WolfHowlState _howlState;
        private WolfDeadState _deadState;
        private float _impactRecoilTimer;
        private float _impactRecoilCooldown;
        private Vector3 _impactRecoilVelocity;
        private bool _isInitialized;

        public MovingGroupAgent GroupAgent => _groupAgent;
        public Vector3 Position => transform.position;
        public float Dominance => _context != null ? _context.Traits.Dominance : 50f;
        public float Satiety => _vitalStats.Satiety;
        public float CurrentHealth => _vitalStats.CurrentHealth;
        public float MaxHealth => _balanceService != null ? WolfVitalStatsModel.GetMaxHealth(in _balanceService.Wolf) : 100f;
        public bool IsDead => _vitalStats.IsDead;

        public float CombatPowerMultiplier
        {
            get
            {
                if (_balanceService == null || _context == null) return 1f;
                WolfTraits traits = _context.Traits;
                return _vitalStats.ComputeCombatPowerMultiplier(in traits, in _balanceService.Wolf);
            }
        }
        public bool IsAlpha => _context != null && _context.Traits.IsAlpha;
        public bool IsDesperatelyHungry => _balanceService != null && _vitalStats.IsDesperatelyHungry(in _balanceService.Wolf);
        public bool IsFullSatiety => _balanceService != null && _vitalStats.IsFullSatiety(in _balanceService.Wolf);
        public bool IsCurrentlyEating => _stateMachine != null && _stateMachine.CurrentState == _eatState && _eatState.IsEatingInPlace;
        public bool CanClaimVacatedFoodSlot(InteractableTargetBase foodTarget) => _stateMachine != null
                                                                                  && _stateMachine.CurrentState == _eatState
                                                                                  && _eatState.CanClaimVacatedSlot(foodTarget);
        public bool IsActivelyAttacking => _stateMachine != null && _stateMachine.CurrentState == _attackState && !_attackState.IsWaitingForOpening;
        public bool IsDueling => _stateMachine != null && _stateMachine.CurrentState == _duelState;
        public bool CanParticipateInDuel => _isInitialized
                                            && gameObject.activeInHierarchy
                                            && !IsDead
                                            && _vitalStats.IsDuelCooldownReady
                                            && !IsDueling
                                            && (_stateMachine.CurrentState is WolfIdleState
                                                || _stateMachine.CurrentState is WolfPatrolState);

        public string RankTitle => WolfVitalStatsModel.GetRankTitle(Dominance, IsAlpha);

        public string CurrentStatusLabel
        {
            get
            {
                if (_stateMachine == null || _stateMachine.CurrentState == null) return "Покой";
                IWolfState state = _stateMachine.CurrentState;
                if (state == _deadState) return "Погиб";
                if (state == _duelState) return "Стычка!";
                if (state == _restState)
                {
                    if (_restState.IsLyingDown) return "Сытый (лежит)";
                    return _restState.IsRestingInPlace ? "Сытый (отдыхает)" : "Отходит от еды";
                }
                if (state == _attackState) return _attackState.IsWaitingForOpening ? "Пробивается к цели" : "Атака";
                if (state == _eatState) return _eatState.IsWaitingForOpening ? "Пробивается к еде" : "Ест";
                if (state is WolfMoveCommandState) return "Движение";
                if (state == _howlState) return _howlState.IsTrappedHowl ? "Заперт (воет!)" : "Вой";
                if (state is WolfPatrolState) return "Патруль";
                if (state is WolfAppearState) return "Появление";
                return "Покой";
            }
        }
        public bool IsBusyWithCommand => _stateMachine != null
                                         && _stateMachine.CurrentState != null
                                         && !(_stateMachine.CurrentState is WolfIdleState)
                                         && !(_stateMachine.CurrentState is WolfPatrolState);

        [Inject]
        public void Construct(
            RuntimeBalanceService balanceService,
            ObjectsMover objectsMover,
            WolfSpawnerService spawnerService,
            WorldTargetsSpawnerService targetsSpawnerService,
            PackVfxService vfxService,
            Camera sceneCamera)
        {
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _objectsMover = objectsMover != null ? objectsMover : throw new ArgumentNullException(nameof(objectsMover));
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
            _targetsSpawnerService = targetsSpawnerService ?? throw new ArgumentNullException(nameof(targetsSpawnerService));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
            EnsureInitialized();
        }

        private void OnDestroy()
        {
            if (_balanceService != null)
            {
                _balanceService.OnBalanceChanged -= HandleRuntimeBalanceChanged;
            }
        }

        private void HandleRuntimeBalanceChanged()
        {
            if (_isInitialized && _context != null && !IsDead)
            {
                ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
                float alphaThreshold = balance.AlphaRankThreshold > 50f ? balance.AlphaRankThreshold : 80f;
                _context.Traits = _context.Traits.WithDominance(
                    _context.Traits.Dominance,
                    balance.MaxReactionDelay,
                    alphaThreshold);
                ApplyTraitsToVisualsAndAgent(resetSteering: false);
                _vitalStats.ClampHealthToMax(in balance);
                UpdateHealthBarVisual();
            }
        }

        private void Awake()
        {
            if (_moveAgent == null) _moveAgent = GetComponent<MoveAgent>();
            if (_groupAgent == null) _groupAgent = GetComponent<MovingGroupAgent>();
            if (_animatorView == null) _animatorView = GetComponentInChildren<WolfAnimatorView>();
            if (_selectionVisual == null) _selectionVisual = GetComponentInChildren<WolfSelectionVisual>();
            if (_rankIndicatorView == null) _rankIndicatorView = GetComponentInChildren<WolfRankIndicatorView>(true);
            if (_healthBarView == null) _healthBarView = GetComponentInChildren<WorldHealthBarView>(true);
            if (_bodyCollider == null) _bodyCollider = GetComponent<Collider>();
            if (_corpseObstacle == null) _corpseObstacle = GetComponent<NavMeshObstacle>();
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
                _balanceService,
                _moveAgent,
                _groupAgent,
                _animatorView,
                transform,
                this,
                seed);

            _balanceService.OnBalanceChanged += HandleRuntimeBalanceChanged;

            _animatorView.InitializeRandomization(_context.Rng);
            if (_healthBarView != null)
            {
                _healthBarView.SetCamera(_sceneCamera);
            }

            _stateMachine = new WolfStateMachine();

            _idleState = new WolfIdleState(_context, _stateMachine);
            WolfAppearState appearState = new WolfAppearState(_context, _stateMachine);
            _howlState = new WolfHowlState(_context, _stateMachine, _idleState);
            WolfPatrolState patrolState = new WolfPatrolState(_context, _stateMachine, _idleState);
            WolfMoveCommandState moveCommandState = new WolfMoveCommandState(_context, _stateMachine, _idleState, HandleAttackMoveEnemySpotted);
            _attackState = new WolfAttackState(_context, _stateMachine, _idleState);
            _eatState = new WolfEatState(_context, _stateMachine, _idleState);
            _duelState = new WolfDuelState(_context, _stateMachine, _idleState);
            _restState = new WolfRestState(_context, _stateMachine);
            _deadState = new WolfDeadState(_context, _stateMachine);

            _stateMachine.RegisterState(_idleState);
            _stateMachine.RegisterState(appearState);
            _stateMachine.RegisterState(_howlState);
            _stateMachine.RegisterState(patrolState);
            _stateMachine.RegisterState(moveCommandState);
            _stateMachine.RegisterState(_attackState);
            _stateMachine.RegisterState(_eatState);
            _stateMachine.RegisterState(_duelState);
            _stateMachine.RegisterState(_restState);
            _stateMachine.RegisterState(_deadState);

            _isInitialized = true;
        }

        public void OnSpawned()
        {
            EnsureInitialized();

            if (_corpseObstacle != null) _corpseObstacle.enabled = false;
            _moveAgent.SetAgentEnabled(true);
            _orderQueue.Clear();
            _vitalStats.ResetForSpawn(in _balanceService.Wolf, _context.Rng);
            _impactRecoilTimer = 0f;
            _impactRecoilCooldown = 0f;
            _impactRecoilVelocity = Vector3.zero;
            if (_bodyCollider != null) _bodyCollider.enabled = true;
            if (_rankIndicatorView != null) _rankIndicatorView.gameObject.SetActive(true);
            if (_healthBarView != null)
            {
                _healthBarView.gameObject.SetActive(true);
                _healthBarView.SetNormalizedValue(1f);
            }

            _moveAgent.WarpTo(transform.position);
            _groupAgent.ResetGroupState();
            _animatorView.ResetAnimator();
            SetSelected(false);

            AssignIndividualTraits();

            _context.PatrolOrigin = transform.position;
            _context.InteractionTarget = null;
            _context.DuelOpponent = null;
            _context.ShouldSprint = false;
            _context.IsAttackMoveActive = false;

            _stateMachine.ChangeState<WolfAppearState>();
        }

        private void AssignIndividualTraits()
        {
            _context.Traits = WolfVitalStatsModel.CreateInitialTraits(in _balanceService.Wolf, _context.Rng);
            ApplyTraitsToVisualsAndAgent(resetSteering: true);
        }

        public void AddDominance(float delta)
        {
            if (_context == null || Mathf.Abs(delta) < 0.0001f)
            {
                return;
            }

            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            float alphaThreshold = balance.AlphaRankThreshold > 50f ? balance.AlphaRankThreshold : 80f;
            _context.Traits = _context.Traits.WithDominance(
                _context.Traits.Dominance + delta,
                balance.MaxReactionDelay,
                alphaThreshold);

            ApplyTraitsToVisualsAndAgent(resetSteering: false);
        }

        public void AddSatiety(float rawAmount)
        {
            if (_context == null)
            {
                return;
            }

            _vitalStats.AddSatiety(rawAmount, _context.Traits.NormalizedDominance);
        }

        public void EnterRestAfterFeeding()
        {
            _objectsMover.CancelAgentMovement(_groupAgent);
            _stateMachine.ChangeState<WolfRestState>();
        }

        public void StartDuel(WolfUnitFacade opponent, bool isWinner)
        {
            if (opponent == null || !CanParticipateInDuel)
            {
                return;
            }

            _vitalStats.SetDuelCooldown(_balanceService.Wolf.DuelCooldown * _context.NextRandomRange(0.75f, 1.35f));
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.DuelOpponent = opponent;
            _context.IsDuelWinner = isWinner;
            _stateMachine.ChangeState<WolfDuelState>();
        }

        private void ApplyTraitsToVisualsAndAgent(bool resetSteering)
        {
            WolfTraits traits = _context.Traits;
            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            float effectiveSpeedMultiplier = WolfVitalStatsModel.ComputeEffectiveSpeedMultiplier(in traits, in balance);

            if (resetSteering)
            {
                _moveAgent.ConfigureSteeringProfile(
                    traits.Dominance,
                    traits.PerlinSeed,
                    effectiveSpeedMultiplier,
                    in balance);
            }
            else
            {
                _moveAgent.UpdateDynamicRankProfile(
                    traits.Dominance,
                    effectiveSpeedMultiplier,
                    in balance);
            }

            float visualScale = WolfVitalStatsModel.ComputeVisualScale(in traits, in balance);
            _moveAgent.VisualScale = visualScale;
            if (_animatorView != null)
            {
                _animatorView.transform.localScale = Vector3.one * visualScale;
            }
        }

        public void ApplyDamage(float amount)
        {
            if (!_vitalStats.ApplyDamage(amount, out bool justDied))
            {
                return;
            }

            UpdateHealthBarVisual();

            if (justDied)
            {
                SpawnBloodBurst(transform.position + Vector3.up * 0.65f, Vector3.up, 1.85f);
                _vfxService?.SpawnDeathBloodPool(transform.position);
                _orderQueue.Clear();
                _objectsMover.CancelAgentMovement(_groupAgent);
                SetSelected(false);
                if (_bodyCollider != null) _bodyCollider.enabled = false;
                if (_rankIndicatorView != null) _rankIndicatorView.gameObject.SetActive(false);
                if (_healthBarView != null) _healthBarView.gameObject.SetActive(false);
                _spawnerService.NotifyWolfDied(this);
                _stateMachine.ChangeState<WolfDeadState>();
            }
        }

        public void AwardDuelKillBonus()
        {
            if (IsDead || _balanceService == null)
            {
                return;
            }

            AddDominance(_balanceService.Wolf.DominancePerDuelKillBonus);
            if (_stateMachine != null && !(_stateMachine.CurrentState is WolfDeadState))
            {
                _stateMachine.ChangeState<WolfHowlState>();
            }
        }

        public void ConvertToCorpseObstacle()
        {
            _stateMachine?.Stop();
            _objectsMover?.CancelAgentMovement(_groupAgent);
            _moveAgent.SetAgentEnabled(false);
            _animatorView?.FreezeCorpsePose();

            if (_corpseObstacle != null)
            {
                _corpseObstacle.carving = true;
                _corpseObstacle.carveOnlyStationary = true;
                _corpseObstacle.carvingTimeToStationary = 0.25f;
                _corpseObstacle.radius = 0.62f;
                _corpseObstacle.enabled = true;
            }
        }

        public void NotifyDeathFinished()
        {
            _spawnerService.HandleWolfDeathFinished(this);
        }

        private void UpdateHealthBarVisual()
        {
            if (_healthBarView != null)
            {
                _healthBarView.SetNormalizedValue(_vitalStats.CurrentHealth / MaxHealth);
            }
        }

        public void OnDespawned()
        {
            if (_corpseObstacle != null) _corpseObstacle.enabled = false;
            _moveAgent?.SetAgentEnabled(true);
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
            _vitalStats.TickCooldowns(deltaTime);

            if (_impactRecoilCooldown > 0f)
            {
                _impactRecoilCooldown -= deltaTime;
            }

            if (_impactRecoilTimer > 0f)
            {
                _impactRecoilTimer -= deltaTime;
                if (_impactRecoilVelocity.sqrMagnitude > 0.01f)
                {
                    _moveAgent.ApplySeparationOffset(_impactRecoilVelocity * deltaTime);
                    _impactRecoilVelocity = Vector3.Lerp(_impactRecoilVelocity, Vector3.zero, Mathf.Clamp01(6.5f * deltaTime));
                }

                if (_impactRecoilTimer <= 0f)
                {
                    _moveAgent.SetMovementPaused(false);
                    _animatorView?.SetClampHorizontalMotion(false);
                    if (!IsDead && _moveAgent.HasActiveDestination)
                    {
                        _animatorView?.CrossFade(GameConstants.AnimatorStates.Locomotion, 0.14f);
                    }
                }
            }

            if (_balanceService != null && !IsDead)
            {
                _vitalStats.TickVitals(
                    deltaTime,
                    in _balanceService.Wolf,
                    IsCurrentlyEating,
                    IsActivelyAttacking,
                    out bool healthChanged,
                    out float dominanceDecayDelta);

                if (healthChanged)
                {
                    UpdateHealthBarVisual();
                }

                if (Mathf.Abs(dominanceDecayDelta) > 0.00001f)
                {
                    AddDominance(dominanceDecayDelta);
                }

                if (_rankIndicatorView != null && _context != null)
                {
                    _rankIndicatorView.UpdateVisual(
                        _context.Traits.NormalizedDominance,
                        _context.Traits.IsAlpha,
                        _vitalStats.Satiety / 100f,
                        IsDesperatelyHungry,
                        deltaTime);
                }
            }

            if (_moveAgent != null)
            {
                _moveAgent.IsDesperatelyHungry = IsDesperatelyHungry;
                _moveAgent.IsLyingDown = _stateMachine != null && _stateMachine.CurrentState == _restState && _restState.IsLyingDown;
            }

            _stateMachine?.Tick(deltaTime);

            // If the wolf has tried in vain to reach an unreachable destination for a sustained period
            // (e.g. sealed inside the maze behind corpses), stop pacing and let out a distress howl!
            float trappedDelay = _balanceService != null && _balanceService.Wolf.TrappedHowlDelaySeconds > 0.3f
                ? _balanceService.Wolf.TrappedHowlDelaySeconds
                : 2.0f;
            if (!IsDead && _moveAgent != null && _moveAgent.IsTrappedUnreachable(trappedDelay) && _vitalStats.IsTrappedHowlReady)
            {
                IWolfState current = _stateMachine?.CurrentState;
                bool isTryingToReachGoal = current is WolfMoveCommandState
                                           || current is WolfPatrolState
                                           || (current == _attackState && !IsActivelyAttacking)
                                           || (current == _eatState && !IsCurrentlyEating);
                if (isTryingToReachGoal)
                {
                    _orderQueue.Clear();
                    _objectsMover.CancelAgentMovement(_groupAgent);
                    _context.InteractionTarget = null;
                    _context.IsAttackMoveActive = false;
                    _moveAgent.ResetUnreachableTracking();
                    _vitalStats.SetTrappedHowlCooldown(_context.NextRandomRange(7.0f, 11.5f));
                    _howlState.SetTrappedHowl(true);
                    _stateMachine.ChangeState<WolfHowlState>();
                }
            }
        }

        public void TickLocomotion(float deltaTime)
        {
            if (_moveAgent != null && _balanceService != null && !IsDead && _impactRecoilTimer <= 0f)
            {
                ref readonly WolfBalanceData wolfBalance = ref _balanceService.Wolf;
                _moveAgent.TickLocomotion(deltaTime, wolfBalance.SprintRunSpeed, wolfBalance.PatrolWalkSpeed);
            }
        }

        public void TickMoveAgentLate(float deltaTime, CrowdSteeringSystem crowdSteering = null)
        {
            if (!IsDead && _moveAgent != null)
            {
                _moveAgent.TickLate(deltaTime, crowdSteering);
            }
        }

        public void TickAnimatorLate(float deltaTime)
        {
            if (_animatorView != null)
            {
                if (_moveAgent != null && _balanceService != null && !IsDead)
                {
                    // Drive paw cadence from forward-aligned ground speed so pure lateral crowd pushes & wall stops never churn legs
                    float forwardGroundSpeed = Mathf.Max(0f, _moveAgent.SignedForwardWorldSpeed);
                    float visualSpeed = _moveAgent.HasActiveDestination
                        ? Mathf.Lerp(forwardGroundSpeed, Mathf.Max(forwardGroundSpeed, _moveAgent.CurrentSpeed * 0.85f), 0.14f)
                        : forwardGroundSpeed;
                    _animatorView.UpdateLocomotion(
                        visualSpeed,
                        in _balanceService.Wolf,
                        deltaTime,
                        _moveAgent.CurrentTurnNormalized,
                        _moveAgent.CurrentTurnSharpness,
                        _moveAgent.IsPivotingInPlace,
                        _moveAgent.ReverseStepIntensity,
                        _moveAgent.BackwardPushSpeed);
                }

                _animatorView.ApplyPostAnimatorCorrections(deltaTime);
            }
        }

        public void SyncHealthBarBillboard(Quaternion cameraRotation)
        {
            if (!IsDead && _healthBarView != null)
            {
                _healthBarView.SyncBillboard(cameraRotation);
            }
        }

        public void SetSelected(bool isSelected)
        {
            if (isSelected && IsDead)
            {
                return;
            }

            if (_selectionVisual != null)
            {
                _selectionVisual.SetSelected(isSelected);
            }
        }

        public void ReactToSnarl(Vector3 aggressorPosition, bool roarBack)
        {
            if (!IsDead && IsCurrentlyEating)
            {
                _eatState.TriggerSnarlReaction(aggressorPosition, roarBack);
            }
        }

        public void ClaimVacatedFoodSlot(Vector3 slotPosition)
        {
            if (!IsDead && _stateMachine != null && _stateMachine.CurrentState == _eatState)
            {
                _eatState.ClaimVacatedSlot(slotPosition);
            }
        }

        public void TriggerImpactRecoil(Vector3 impactNormal, float closingSpeed)
        {
            if (IsDead || _impactRecoilCooldown > 0f || !gameObject.activeInHierarchy || _moveAgent == null)
            {
                return;
            }

            impactNormal.y = 0f;
            if (impactNormal.sqrMagnitude < 0.001f)
            {
                impactNormal = -transform.forward;
            }
            else
            {
                impactNormal.Normalize();
            }

            _impactRecoilTimer = 0.46f;
            _impactRecoilCooldown = 1.65f;
            _impactRecoilVelocity = impactNormal * Mathf.Clamp(closingSpeed * 0.60f, 2.2f, 5.0f);

            _moveAgent.SetMovementPaused(true);
            if (_animatorView != null)
            {
                _animatorView.SetClampHorizontalMotion(true, 0.32f);
                _animatorView.CrossFade(GameConstants.AnimatorStates.HitBackStep, 0.06f, true);
            }
        }

        public void ClearOrderQueue()
        {
            _orderQueue.Clear();
        }

        public void EnqueueOrder(WolfOrder order)
        {
            if (IsDead)
            {
                return;
            }

            if (!IsBusyWithCommand && _orderQueue.Count == 0)
            {
                ExecuteSingleOrder(order);
                return;
            }

            _orderQueue.Enqueue(order);
        }

        public void EnterMoveCommandState(Vector3 destination, bool isSprint, bool isAttackMove = false)
        {
            if (IsDead)
            {
                return;
            }

            _vitalStats.ClearTrappedHowlCooldown();
            _context.CommandTargetPosition = destination;
            _context.InteractionTarget = null;
            _context.ShouldSprint = isSprint;
            _context.IsAttackMoveActive = isAttackMove;

            _stateMachine.ChangeState<WolfMoveCommandState>();
        }

        public void CommandAttack(AttackTargetView target, Vector3 assignedSlotPosition, bool isSprint)
        {
            if (IsDead)
            {
                return;
            }

            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            _vitalStats.ClearTrappedHowlCooldown();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = target;
            _context.AssignedSlotPosition = assignedSlotPosition;
            _context.ShouldSprint = isSprint;
            _context.IsAttackMoveActive = false;
            _stateMachine.ChangeState<WolfAttackState>();
        }

        public void CommandEat(ResourcePointView resourceTarget, Vector3 assignedSlotPosition, bool isSprint)
        {
            if (IsDead)
            {
                return;
            }

            if (resourceTarget == null)
            {
                throw new ArgumentNullException(nameof(resourceTarget));
            }

            _vitalStats.ClearTrappedHowlCooldown();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = resourceTarget;
            _context.AssignedSlotPosition = assignedSlotPosition;
            _context.ShouldSprint = isSprint;
            _context.IsAttackMoveActive = false;
            _stateMachine.ChangeState<WolfEatState>();
        }

        public void CommandPatrol()
        {
            if (IsDead)
            {
                return;
            }

            _orderQueue.Clear();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.PatrolOrigin = transform.position;
            _context.InteractionTarget = null;
            _context.IsAttackMoveActive = false;
            _stateMachine.ChangeState<WolfPatrolState>();
        }

        public void CommandStop()
        {
            if (IsDead)
            {
                return;
            }

            _orderQueue.Clear();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = null;
            _context.IsAttackMoveActive = false;
            _idleState.SetAutoReturnToPatrol(false);
            _stateMachine.ChangeState<WolfIdleState>();
        }

        public bool HasQueuedOrders => _orderQueue.HasQueuedOrders;

        public void CopyPlannedPathPoints(List<Vector3> results)
        {
            _orderQueue.CopyPlannedPathPoints(
                transform.position,
                _context.InteractionTarget,
                _moveAgent.HasActiveDestination,
                _context.CommandTargetPosition,
                results);
        }

        public void NotifyEnemyKilled()
        {
            if (_orderQueue.HasQueuedOrders)
            {
                NotifyOrderCompleted();
                return;
            }

            if (_context.Rng.NextDouble() < _balanceService.Wolf.VictoryHowlChance)
            {
                _stateMachine.ChangeState<WolfHowlState>();
                return;
            }

            _idleState.SetAutoReturnToPatrol(true);
            _stateMachine.ChangeState<WolfIdleState>();
        }

        public void NotifyOrderCompleted()
        {
            while (_orderQueue.TryDequeue(out WolfOrder next))
            {
                if (ExecuteSingleOrder(next))
                {
                    return;
                }
            }

            _idleState.SetPostCommandReturnToPatrol();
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
            _orderQueue.Prepend(WolfOrder.AttackMove(resumeDestination, isSprint));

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

        public WolfUnitFacade FindNearbyEatingNeighbor(float maxDistance)
        {
            return _spawnerService.FindNearbyEatingWolf(this, maxDistance);
        }

        public AttackTargetView FindNearestEnemy(Vector3 fromPosition, float maxRange)
        {
            return _targetsSpawnerService.FindNearestAttackTarget(fromPosition, maxRange);
        }

        public int CountNearbyActiveWolves(Vector3 worldPosition, float radius)
        {
            return _spawnerService.CountNearbyActiveWolves(worldPosition, radius, this);
        }

        public bool TryFindLeastCrowdedFoodSlot(InteractableTargetBase foodTarget, out Vector3 bestSlot)
        {
            return _spawnerService.TryFindLeastCrowdedFoodSlot(foodTarget, this, out bestSlot);
        }

        public void NotifyFeedingSlotVacated(InteractableTargetBase foodTarget, Vector3 vacatedSlotPosition)
        {
            _spawnerService.NotifyFeedingSlotVacated(foodTarget, vacatedSlotPosition, this);
        }

        public void SpawnBloodBurst(Vector3 worldPosition, Vector3 sprayDirection, float intensity = 1f)
        {
            _vfxService?.SpawnBloodFleshBurst(worldPosition, sprayDirection, intensity);
        }

        public void SpawnFoodBurst(Vector3 worldPosition, Vector3 sprayDirection, Color foodColor, float intensity = 1f)
        {
            _vfxService?.SpawnFoodFlakesBurst(worldPosition, sprayDirection, foodColor, intensity);
        }
    }
}
