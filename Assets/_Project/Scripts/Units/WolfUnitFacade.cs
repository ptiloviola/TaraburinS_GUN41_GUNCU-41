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
        private const float DefaultDominance = 50f;
        private const float DefaultAlphaRankThreshold = 80f;
        private const float DominanceDeltaEpsilon = 0.0001f;
        private const float DominanceDecayEpsilon = 0.00001f;
        private const float MaxSatietyNormalizedDivisor = 100f;
        private const float MinDuelCooldownMultiplier = 0.75f;
        private const float MaxDuelCooldownMultiplier = 1.35f;
        private const float DeathBloodBurstOffsetY = 0.65f;
        private const float DeathBloodBurstIntensity = 1.85f;
        private const float CorpseCarveTimeToStationary = 0.25f;
        private const float CorpseCarveRadius = 0.62f;
        private const float MinConfiguredTrappedHowlDelay = 0.3f;
        private const float FallbackTrappedHowlDelay = 2.0f;
        private const float MinTrappedHowlCooldown = 7.0f;
        private const float MaxTrappedHowlCooldown = 11.5f;
        private const float VisualSpeedTargetScale = 0.85f;
        private const float VisualSpeedBlendFactor = 0.14f;
        private const float AttackMoveDirEpsilonSqr = 0.01f;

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
        private readonly WolfImpactRecoilController _impactRecoil = new WolfImpactRecoilController();
        private readonly List<MovingGroupAgent> _singleAgentBuffer = new List<MovingGroupAgent>(1);

        private RuntimeBalanceService _balanceService;
        private ObjectsMover _objectsMover;
        private WolfSpawnerService _spawnerService;
        private PackFeedingCoordinator _feedingCoordinator;
        private WorldTargetsSpawnerService _targetsSpawnerService;
        private PackVfxService _vfxService;
        private Camera _sceneCamera;
        private WolfStateContext _context;
        private WolfStateSet _states;
        private bool _isInitialized;

        public MovingGroupAgent GroupAgent => _groupAgent;
        public Vector3 Position => transform.position;
        public float Dominance => _context != null ? _context.Traits.Dominance : DefaultDominance;
        public float Satiety => _vitalStats.Satiety;
        public float CurrentHealth => _vitalStats.CurrentHealth;
        public float MaxHealth => _balanceService != null ? _balanceService.Wolf.MaxHealth : 0f;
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
        public bool IsCurrentlyEating => _states.Machine != null && _states.Machine.CurrentState == _states.Eat && _states.Eat.IsEatingInPlace;
        public bool CanClaimVacatedFoodSlot(InteractableTargetBase foodTarget) => _states.Machine != null
                                                                                  && _states.Machine.CurrentState == _states.Eat
                                                                                  && _states.Eat.CanClaimVacatedSlot(foodTarget);
        public bool IsActivelyAttacking => _states.Machine != null && _states.Machine.CurrentState == _states.Attack && !_states.Attack.IsWaitingForOpening;
        public bool IsDueling => _states.Machine != null && _states.Machine.CurrentState == _states.Duel;
        public bool CanParticipateInDuel => _isInitialized
                                            && gameObject.activeInHierarchy
                                            && !IsDead
                                            && _vitalStats.IsDuelCooldownReady
                                            && !IsDueling
                                            && (_states.Machine.CurrentState is WolfIdleState
                                                || _states.Machine.CurrentState is WolfPatrolState);

        public WolfRankTier RankTier => WolfVitalStatsModel.GetRankTier(
            Dominance,
            IsAlpha,
            _balanceService != null ? _balanceService.Wolf.AlphaRankThreshold : DefaultAlphaRankThreshold);

        public WolfActivityStatus CurrentActivityStatus => _states.ResolveActivityStatus();

        public bool IsBusyWithCommand => _states.Machine != null
                                         && _states.Machine.CurrentState != null
                                         && !(_states.Machine.CurrentState is WolfIdleState)
                                         && !(_states.Machine.CurrentState is WolfPatrolState);

        public bool HasQueuedOrders => _orderQueue.HasQueuedOrders;

        [Inject]
        public void Construct(
            RuntimeBalanceService balanceService,
            ObjectsMover objectsMover,
            WolfSpawnerService spawnerService,
            PackFeedingCoordinator feedingCoordinator,
            WorldTargetsSpawnerService targetsSpawnerService,
            PackVfxService vfxService,
            Camera sceneCamera)
        {
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
            _objectsMover = objectsMover != null ? objectsMover : throw new ArgumentNullException(nameof(objectsMover));
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
            _feedingCoordinator = feedingCoordinator ?? throw new ArgumentNullException(nameof(feedingCoordinator));
            _targetsSpawnerService = targetsSpawnerService ?? throw new ArgumentNullException(nameof(targetsSpawnerService));
            _vfxService = vfxService ?? throw new ArgumentNullException(nameof(vfxService));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
            EnsureInitialized();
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

        private void OnDestroy()
        {
            if (_balanceService != null)
            {
                _balanceService.OnBalanceChanged -= HandleRuntimeBalanceChanged;
            }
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

            _states = WolfStateMachineFactory.Create(_context, HandleAttackMoveEnemySpotted);
            _isInitialized = true;
        }

        private void HandleRuntimeBalanceChanged()
        {
            if (_isInitialized && _context != null && !IsDead)
            {
                ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
                _context.Traits = _context.Traits.WithDominance(
                    _context.Traits.Dominance,
                    balance.MaxReactionDelay,
                    balance.AlphaRankThreshold);
                ApplyTraitsToVisualsAndAgent(resetSteering: false);
                _vitalStats.ClampHealthToMax(in balance);
                UpdateHealthBarVisual();
            }
        }

        public void OnSpawned()
        {
            EnsureInitialized();

            if (_corpseObstacle != null) _corpseObstacle.enabled = false;
            _moveAgent.SetAgentEnabled(true);
            _orderQueue.Clear();
            _vitalStats.ResetForSpawn(in _balanceService.Wolf, _context.Rng);
            _impactRecoil.Reset();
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

            _context.Traits = WolfVitalStatsModel.CreateInitialTraits(in _balanceService.Wolf, _context.Rng);
            ApplyTraitsToVisualsAndAgent(resetSteering: true);

            _context.PatrolOrigin = transform.position;
            _context.InteractionTarget = null;
            _context.DuelOpponent = null;
            _context.ShouldSprint = false;
            _context.IsAttackMoveActive = false;

            _states.Machine.ChangeState<WolfAppearState>();
        }

        public void OnDespawned()
        {
            if (_corpseObstacle != null) _corpseObstacle.enabled = false;
            _moveAgent?.SetAgentEnabled(true);
            _orderQueue.Clear();
            _states.Machine?.Stop();
            _objectsMover?.CancelAgentMovement(_groupAgent);
            SetSelected(false);

            if (_context != null)
            {
                _context.InteractionTarget = null;
                _context.IsAttackMoveActive = false;
            }
        }

        public void AddDominance(float delta)
        {
            if (_context == null || Mathf.Abs(delta) < DominanceDeltaEpsilon)
            {
                return;
            }

            ref readonly WolfBalanceData balance = ref _balanceService.Wolf;
            _context.Traits = _context.Traits.WithDominance(
                _context.Traits.Dominance + delta,
                balance.MaxReactionDelay,
                balance.AlphaRankThreshold);

            ApplyTraitsToVisualsAndAgent(resetSteering: false);
        }

        public void AddSatiety(float rawAmount)
        {
            if (_context != null)
            {
                _vitalStats.AddSatiety(rawAmount, _context.Traits.NormalizedDominance);
            }
        }

        public void EnterRestAfterFeeding()
        {
            _objectsMover.CancelAgentMovement(_groupAgent);
            _states.Machine.ChangeState<WolfRestState>();
        }

        public void StartDuel(WolfUnitFacade opponent, bool isWinner)
        {
            if (opponent == null || !CanParticipateInDuel)
            {
                return;
            }

            float cooldown = _balanceService.Wolf.DuelCooldown * _context.NextRandomRange(MinDuelCooldownMultiplier, MaxDuelCooldownMultiplier);
            _vitalStats.SetDuelCooldown(cooldown);
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.DuelOpponent = opponent;
            _context.IsDuelWinner = isWinner;
            _states.Machine.ChangeState<WolfDuelState>();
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
                SpawnBloodBurst(transform.position + Vector3.up * DeathBloodBurstOffsetY, Vector3.up, DeathBloodBurstIntensity);
                _vfxService?.SpawnDeathBloodPool(transform.position);
                _orderQueue.Clear();
                _objectsMover.CancelAgentMovement(_groupAgent);
                SetSelected(false);
                if (_bodyCollider != null) _bodyCollider.enabled = false;
                if (_rankIndicatorView != null) _rankIndicatorView.gameObject.SetActive(false);
                if (_healthBarView != null) _healthBarView.gameObject.SetActive(false);
                _spawnerService.NotifyWolfDied(this);
                _states.Machine.ChangeState<WolfDeadState>();
            }
        }

        public void AwardDuelKillBonus()
        {
            if (IsDead || _balanceService == null)
            {
                return;
            }

            AddDominance(_balanceService.Wolf.DominancePerDuelKillBonus);
            if (_states.Machine != null && !(_states.Machine.CurrentState is WolfDeadState))
            {
                _states.Machine.ChangeState<WolfHowlState>();
            }
        }

        public void ConvertToCorpseObstacle()
        {
            _states.Machine?.Stop();
            _objectsMover?.CancelAgentMovement(_groupAgent);
            _moveAgent.SetAgentEnabled(false);
            _animatorView?.FreezeCorpsePose();

            if (_corpseObstacle != null)
            {
                _corpseObstacle.carving = true;
                _corpseObstacle.carveOnlyStationary = true;
                _corpseObstacle.carvingTimeToStationary = CorpseCarveTimeToStationary;
                _corpseObstacle.radius = CorpseCarveRadius;
                _corpseObstacle.enabled = true;
            }
        }

        public void NotifyDeathFinished()
        {
            _spawnerService.HandleWolfDeathFinished(this);
        }

        public void Tick(float deltaTime)
        {
            _vitalStats.TickCooldowns(deltaTime);
            _impactRecoil.Tick(deltaTime, IsDead, _moveAgent, _animatorView);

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

                if (Mathf.Abs(dominanceDecayDelta) > DominanceDecayEpsilon)
                {
                    AddDominance(dominanceDecayDelta);
                }

                if (_rankIndicatorView != null && _context != null)
                {
                    _rankIndicatorView.UpdateVisual(
                        _context.Traits.NormalizedDominance,
                        _context.Traits.IsAlpha,
                        _vitalStats.Satiety / MaxSatietyNormalizedDivisor,
                        IsDesperatelyHungry,
                        deltaTime);
                }
            }

            if (_moveAgent != null)
            {
                _moveAgent.IsDesperatelyHungry = IsDesperatelyHungry;
                _moveAgent.IsLyingDown = _states.Machine != null
                                         && _states.Machine.CurrentState == _states.Rest
                                         && _states.Rest.IsLyingDown;
            }

            _states.Machine?.Tick(deltaTime);
            CheckTrappedDistressHowl();
        }

        public void TickLocomotion(float deltaTime)
        {
            if (_moveAgent != null && _balanceService != null && !IsDead && !_impactRecoil.IsRecoiling)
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
            if (_animatorView == null)
            {
                return;
            }

            if (_moveAgent != null && _balanceService != null && !IsDead)
            {
                float forwardGroundSpeed = Mathf.Max(0f, _moveAgent.SignedForwardWorldSpeed);
                float visualSpeed = _moveAgent.HasActiveDestination
                    ? Mathf.Lerp(forwardGroundSpeed, Mathf.Max(forwardGroundSpeed, _moveAgent.CurrentSpeed * VisualSpeedTargetScale), VisualSpeedBlendFactor)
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
                _states.Eat.TriggerSnarlReaction(aggressorPosition, roarBack);
            }
        }

        public void ClaimVacatedFoodSlot(Vector3 slotPosition)
        {
            if (!IsDead && _states.Machine != null && _states.Machine.CurrentState == _states.Eat)
            {
                _states.Eat.ClaimVacatedSlot(slotPosition);
            }
        }

        public void TriggerImpactRecoil(Vector3 impactNormal, float closingSpeed)
        {
            if (IsDead || !gameObject.activeInHierarchy)
            {
                return;
            }

            _impactRecoil.TryTrigger(impactNormal, closingSpeed, transform.forward, _moveAgent, _animatorView);
        }

        public void ClearOrderQueue() => _orderQueue.Clear();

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
            _states.Machine.ChangeState<WolfMoveCommandState>();
        }

        public void CommandAttack(AttackTargetView target, Vector3 assignedSlotPosition, bool isSprint)
        {
            if (IsDead) return;
            if (target == null) throw new ArgumentNullException(nameof(target));

            _vitalStats.ClearTrappedHowlCooldown();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = target;
            _context.AssignedSlotPosition = assignedSlotPosition;
            _context.ShouldSprint = isSprint;
            _context.IsAttackMoveActive = false;
            _states.Machine.ChangeState<WolfAttackState>();
        }

        public void CommandEat(ResourcePointView resourceTarget, Vector3 assignedSlotPosition, bool isSprint)
        {
            if (IsDead) return;
            if (resourceTarget == null) throw new ArgumentNullException(nameof(resourceTarget));

            _vitalStats.ClearTrappedHowlCooldown();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = resourceTarget;
            _context.AssignedSlotPosition = assignedSlotPosition;
            _context.ShouldSprint = isSprint;
            _context.IsAttackMoveActive = false;
            _states.Machine.ChangeState<WolfEatState>();
        }

        public void CommandPatrol()
        {
            if (IsDead) return;

            _orderQueue.Clear();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.PatrolOrigin = transform.position;
            _context.InteractionTarget = null;
            _context.IsAttackMoveActive = false;
            _states.Machine.ChangeState<WolfPatrolState>();
        }

        public void CommandStop()
        {
            if (IsDead) return;

            _orderQueue.Clear();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = null;
            _context.IsAttackMoveActive = false;
            _states.Idle.SetAutoReturnToPatrol(false);
            _states.Machine.ChangeState<WolfIdleState>();
        }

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
                _states.Machine.ChangeState<WolfHowlState>();
                return;
            }

            _states.Idle.SetAutoReturnToPatrol(true);
            _states.Machine.ChangeState<WolfIdleState>();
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

            _states.Idle.SetPostCommandReturnToPatrol();
            _states.Machine.ChangeState<WolfIdleState>();
        }

        public WolfUnitFacade FindNearbyEatingNeighbor(float maxDistance) => _feedingCoordinator.FindNearbyEatingWolf(this, maxDistance);

        public AttackTargetView FindNearestEnemy(Vector3 fromPosition, float maxRange) => _targetsSpawnerService.FindNearestAttackTarget(fromPosition, maxRange);

        public int CountNearbyActiveWolves(Vector3 worldPosition, float radius) => _feedingCoordinator.CountNearbyActiveWolves(worldPosition, radius, this);

        public bool TryFindLeastCrowdedFoodSlot(InteractableTargetBase foodTarget, out Vector3 bestSlot) => _feedingCoordinator.TryFindLeastCrowdedFoodSlot(foodTarget, this, out bestSlot);

        public void NotifyFeedingSlotVacated(InteractableTargetBase foodTarget, Vector3 vacatedSlotPosition) => _feedingCoordinator.NotifyFeedingSlotVacated(foodTarget, vacatedSlotPosition, this);

        public void SpawnBloodBurst(Vector3 worldPosition, Vector3 sprayDirection, float intensity = 1f) => _vfxService?.SpawnBloodFleshBurst(worldPosition, sprayDirection, intensity);

        public void SpawnFoodBurst(Vector3 worldPosition, Vector3 sprayDirection, Color foodColor, float intensity = 1f) => _vfxService?.SpawnFoodFlakesBurst(worldPosition, sprayDirection, foodColor, intensity);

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

        private void UpdateHealthBarVisual()
        {
            if (_healthBarView != null)
            {
                _healthBarView.SetNormalizedValue(_vitalStats.CurrentHealth / MaxHealth);
            }
        }

        private void CheckTrappedDistressHowl()
        {
            float trappedDelay = _balanceService != null && _balanceService.Wolf.TrappedHowlDelaySeconds > MinConfiguredTrappedHowlDelay
                ? _balanceService.Wolf.TrappedHowlDelaySeconds
                : FallbackTrappedHowlDelay;
            if (IsDead || _moveAgent == null || !_moveAgent.IsTrappedUnreachable(trappedDelay) || !_vitalStats.IsTrappedHowlReady)
            {
                return;
            }

            IWolfState current = _states.Machine?.CurrentState;
            bool isTryingToReachGoal = current is WolfMoveCommandState
                                       || current is WolfPatrolState
                                       || (current == _states.Attack && !IsActivelyAttacking)
                                       || (current == _states.Eat && !IsCurrentlyEating);
            if (!isTryingToReachGoal)
            {
                return;
            }

            _orderQueue.Clear();
            _objectsMover.CancelAgentMovement(_groupAgent);
            _context.InteractionTarget = null;
            _context.IsAttackMoveActive = false;
            _moveAgent.ResetUnreachableTracking();
            _vitalStats.SetTrappedHowlCooldown(_context.NextRandomRange(MinTrappedHowlCooldown, MaxTrappedHowlCooldown));
            _states.Howl.SetTrappedHowl(true);
            _states.Machine.ChangeState<WolfHowlState>();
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

            Vector3 dirFromEnemy = transform.position - enemy.Position;
            dirFromEnemy.y = 0f;
            if (dirFromEnemy.sqrMagnitude < AttackMoveDirEpsilonSqr)
            {
                dirFromEnemy = Vector3.forward;
            }

            Vector3 slotPos = NavMeshQueryHelper.SampleNavMeshOrFallback(
                enemy.Position + dirFromEnemy.normalized * enemy.InteractionRadius,
                enemy.Position);

            CommandAttack(enemy, slotPos, true);
        }
    }
}
