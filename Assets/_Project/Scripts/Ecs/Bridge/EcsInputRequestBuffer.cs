using System;
using UnityEngine;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.UI.Views;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Ecs
{
    public readonly struct EcsClickSelectRequest
    {
        public readonly Vector2 ScreenPosition;
        public readonly bool IsAdditive;

        public EcsClickSelectRequest(Vector2 screenPosition, bool isAdditive)
        {
            ScreenPosition = screenPosition;
            IsAdditive = isAdditive;
        }
    }

    public readonly struct EcsBoxSelectRequest
    {
        public readonly Rect ScreenRect;
        public readonly bool IsAdditive;

        public EcsBoxSelectRequest(Rect screenRect, bool isAdditive)
        {
            ScreenRect = screenRect;
            IsAdditive = isAdditive;
        }
    }

    public readonly struct EcsMoveOrderRequest
    {
        public readonly Vector3 TargetWorldPosition;
        public readonly bool HasCustomForward;
        public readonly Vector3 CustomForward;
        public readonly bool IsSprint;
        public readonly bool ApplyToAllWolves;
        public readonly bool SpawnVisualMarker;

        public EcsMoveOrderRequest(
            Vector3 targetWorldPosition,
            bool hasCustomForward,
            Vector3 customForward,
            bool isSprint,
            bool applyToAllWolves,
            bool spawnVisualMarker)
        {
            TargetWorldPosition = targetWorldPosition;
            HasCustomForward = hasCustomForward;
            CustomForward = customForward;
            IsSprint = isSprint;
            ApplyToAllWolves = applyToAllWolves;
            SpawnVisualMarker = spawnVisualMarker;
        }
    }

    public readonly struct EcsAttackOrderRequest
    {
        public readonly AttackTargetView TargetView;
        public readonly bool IsSprint;

        public EcsAttackOrderRequest(AttackTargetView targetView, bool isSprint)
        {
            TargetView = targetView;
            IsSprint = isSprint;
        }
    }

    public readonly struct EcsAttackMoveOrderRequest
    {
        public readonly Vector3 TargetWorldPosition;
        public readonly bool IsSprint;

        public EcsAttackMoveOrderRequest(Vector3 targetWorldPosition, bool isSprint)
        {
            TargetWorldPosition = targetWorldPosition;
            IsSprint = isSprint;
        }
    }

    public readonly struct EcsEatOrderRequest
    {
        public readonly ResourcePointView TargetView;
        public readonly bool IsSprint;

        public EcsEatOrderRequest(ResourcePointView targetView, bool isSprint)
        {
            TargetView = targetView;
            IsSprint = isSprint;
        }
    }

    public readonly struct EcsGatherOrderRequest
    {
        public readonly ResourcePointView TargetView;
        public readonly ResourceType ResourceType;

        public EcsGatherOrderRequest(ResourcePointView targetView, ResourceType resourceType)
        {
            TargetView = targetView;
            ResourceType = resourceType;
        }
    }

    public readonly struct EcsEatCorpseOrderRequest
    {
        public readonly Vector3 CorpseWorldPos;
        public readonly Component CorpseViewComponent;

        public EcsEatCorpseOrderRequest(Vector3 corpseWorldPos, Component corpseViewComponent)
        {
            CorpseWorldPos = corpseWorldPos;
            CorpseViewComponent = corpseViewComponent;
        }
    }

    public sealed class EcsInputRequestBuffer : IInitializable, ITickable, IDisposable
    {
        private const float DragBoxThresholdPx = 12f;
        private const float FacingDragMinDistanceSqr = 2.25f;
        private const float MaxGroundRayDistance = 300f;
        private const float DefaultDoubleClickWindowSeconds = 0.4f;
        private const float ResetDoubleClickTimestamp = -10f;

        private readonly IInputService _inputService;
        private readonly Camera _sceneCamera;
        private readonly SelectionBoxView _selectionBoxView;
        private readonly ContextActionMenuView _contextMenuView;
        private readonly EcsWorldState _worldState;
        private readonly float _doubleClickWindowSeconds;

        private bool _isDraggingSelectionBox;
        private Vector2 _selectionDragStart;
        private bool _isDraggingMoveOrder;
        private Vector3 _moveOrderStartWorld;
        private AttackTargetView _pendingRmbEnemyTarget;
        private ResourcePointView _pendingRmbFoodTarget;
        private Component _pendingRmbCorpseTarget;
        private Vector3 _pendingRmbCorpsePos;
        private Vector2 _pendingRmbScreenPos;

        // Active context menu target waiting for player button click
        private ResourcePointView _menuResourceTarget;
        private Component _menuCorpseTarget;
        private Vector3 _menuCorpsePos;
        private bool _menuIsSprint;
        private PatrolFlagView _pendingRmbPatrolFlag;
        private PatrolFlagView _menuPatrolFlag;
        private PatrolFlagView _draggingPatrolFlag;
        private PatrolFlagView _hoveredPatrolFlag;
        private float _lastMoveCommandTime = ResetDoubleClickTimestamp;

        private bool _hasClickSelect;
        private EcsClickSelectRequest _clickSelectRequest;

        private bool _hasBoxSelect;
        private EcsBoxSelectRequest _boxSelectRequest;

        private bool _hasSelectAll;

        private bool _hasMoveOrder;
        private EcsMoveOrderRequest _moveOrderRequest;

        private bool _hasAttackOrder;
        private EcsAttackOrderRequest _attackOrderRequest;

        private bool _hasAttackMoveOrder;
        private EcsAttackMoveOrderRequest _attackMoveOrderRequest;

        private bool _hasEatOrder;
        private EcsEatOrderRequest _eatOrderRequest;

        private bool _hasGatherOrder;
        private EcsGatherOrderRequest _gatherOrderRequest;

        private bool _hasEatCorpseOrder;
        private EcsEatCorpseOrderRequest _eatCorpseOrderRequest;

        private int _pendingSpawnCount;
        private int _pendingSpawnEnemyCount;
        private int _pendingSpawnFoodCount;
        private int _pendingSpawnWhiteSheepCount;
        private int _pendingSpawnGreySheepCount;
        private bool _pendingResetPack;
        private bool _pendingDismissSelected;
        private bool _pendingTestDamageSelected;
        private bool _pendingCycleFormation;
        private bool _pendingAssignPatrol;
        private bool _pendingCancelPatrol;

        public EcsInputRequestBuffer(
            IInputService inputService,
            Camera sceneCamera,
            SelectionBoxView selectionBoxView,
            EcsWorldState worldState,
            [Inject(Optional = true)] ContextActionMenuView contextMenuView = null,
            [Inject(Optional = true)] InputSettings inputSettings = null)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
            _selectionBoxView = selectionBoxView != null ? selectionBoxView : throw new ArgumentNullException(nameof(selectionBoxView));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _contextMenuView = contextMenuView;
            _doubleClickWindowSeconds = inputSettings != null && inputSettings.Balance.DoubleClickWindowSeconds > 0.05f
                ? inputSettings.Balance.DoubleClickWindowSeconds
                : DefaultDoubleClickWindowSeconds;
        }

        public void Initialize()
        {
            _inputService.OnPrimaryPointerDown += HandlePrimaryDown;
            _inputService.OnPrimaryPointerUp += HandlePrimaryUp;
            _inputService.OnSecondaryPointerDown += HandleSecondaryDown;
            _inputService.OnSecondaryPointerUp += HandleSecondaryUp;
            _inputService.OnSelectAllHotkeyPressed += EnqueueSelectAll;
            _inputService.OnPatrolHotkeyPressed += EnqueueAssignPatrol;
            _inputService.OnCancelPatrolHotkeyPressed += EnqueueCancelPatrol;
            _inputService.OnAttackMoveHotkeyPressed += HandleAttackMoveHotkey;
            _inputService.OnDismissSelectedHotkeyPressed += EnqueueDismissSelected;
            _inputService.OnTestDamageSelectedHotkeyPressed += EnqueueTestDamageSelected;

            if (_contextMenuView != null)
            {
                _contextMenuView.OnEatClicked += HandleContextMenuEatClicked;
                _contextMenuView.OnCarryClicked += HandleContextMenuCarryClicked;
            }
        }

        public void Dispose()
        {
            _inputService.OnPrimaryPointerDown -= HandlePrimaryDown;
            _inputService.OnPrimaryPointerUp -= HandlePrimaryUp;
            _inputService.OnSecondaryPointerDown -= HandleSecondaryDown;
            _inputService.OnSecondaryPointerUp -= HandleSecondaryUp;
            _inputService.OnSelectAllHotkeyPressed -= EnqueueSelectAll;
            _inputService.OnPatrolHotkeyPressed -= EnqueueAssignPatrol;
            _inputService.OnCancelPatrolHotkeyPressed -= EnqueueCancelPatrol;
            _inputService.OnAttackMoveHotkeyPressed -= HandleAttackMoveHotkey;
            _inputService.OnDismissSelectedHotkeyPressed -= EnqueueDismissSelected;
            _inputService.OnTestDamageSelectedHotkeyPressed -= EnqueueTestDamageSelected;

            if (_contextMenuView != null)
            {
                _contextMenuView.OnEatClicked -= HandleContextMenuEatClicked;
                _contextMenuView.OnCarryClicked -= HandleContextMenuCarryClicked;
            }
        }

        public void Tick()
        {
            Vector2 pointerPos = _inputService.PointerScreenPosition;

            if (_draggingPatrolFlag != null)
            {
                ClearHoveredPatrolFlag();
                if (TryRaycastGround(pointerPos, out Vector3 flagHoverPos))
                {
                    Vector3 navPos = NavMeshQueryHelper.SampleNavMeshOrFallback(flagHoverPos, flagHoverPos);
                    _draggingPatrolFlag.SetWorldPosition(navPos);
                }
            }
            else if (!_isDraggingSelectionBox && !_inputService.IsPointerOverUi)
            {
                PatrolFlagView hovered = TryRaycastPatrolFlag(pointerPos, out PatrolFlagView foundFlag) ? foundFlag : null;
                if (hovered != _hoveredPatrolFlag)
                {
                    ClearHoveredPatrolFlag();
                    _hoveredPatrolFlag = hovered;
                    if (_hoveredPatrolFlag != null)
                    {
                        _hoveredPatrolFlag.SetHovered(true);
                    }
                }
            }
            else
            {
                ClearHoveredPatrolFlag();
            }

            if (!_isDraggingSelectionBox)
            {
                return;
            }

            Vector2 currentPos = _inputService.PointerScreenPosition;
            if ((currentPos - _selectionDragStart).sqrMagnitude >= DragBoxThresholdPx * DragBoxThresholdPx)
            {
                _selectionBoxView.SetBox(true, BuildScreenRect(_selectionDragStart, currentPos));
            }
            else
            {
                _selectionBoxView.SetBox(false, default);
            }
        }

        public void EnqueueSpawnWolves(int count)
        {
            if (count > 0)
            {
                _pendingSpawnCount += count;
            }
        }

        public void EnqueueSpawnEnemy()
        {
            _pendingSpawnEnemyCount++;
        }

        public int ConsumeSpawnEnemyCount()
        {
            int count = _pendingSpawnEnemyCount;
            _pendingSpawnEnemyCount = 0;
            return count;
        }

        public void EnqueueSpawnFood()
        {
            _pendingSpawnFoodCount++;
        }

        public int ConsumeSpawnFoodCount()
        {
            int count = _pendingSpawnFoodCount;
            _pendingSpawnFoodCount = 0;
            return count;
        }

        public void EnqueueSpawnWhiteSheep()
        {
            _pendingSpawnWhiteSheepCount++;
        }

        public int ConsumeSpawnWhiteSheepCount()
        {
            int count = _pendingSpawnWhiteSheepCount;
            _pendingSpawnWhiteSheepCount = 0;
            return count;
        }

        public void EnqueueSpawnGreySheep()
        {
            _pendingSpawnGreySheepCount++;
        }

        public int ConsumeSpawnGreySheepCount()
        {
            int count = _pendingSpawnGreySheepCount;
            _pendingSpawnGreySheepCount = 0;
            return count;
        }

        public void EnqueueResetPack()
        {
            _pendingResetPack = true;
            _pendingSpawnCount = 0;
        }

        public void EnqueueDismissSelected()
        {
            _pendingDismissSelected = true;
        }

        public void EnqueueTestDamageSelected()
        {
            _pendingTestDamageSelected = true;
        }

        public bool TryConsumeDismissSelected()
        {
            if (!_pendingDismissSelected)
            {
                return false;
            }

            _pendingDismissSelected = false;
            return true;
        }

        public bool TryConsumeTestDamageSelected()
        {
            if (!_pendingTestDamageSelected)
            {
                return false;
            }

            _pendingTestDamageSelected = false;
            return true;
        }

        public void EnqueueCycleFormation()
        {
            _pendingCycleFormation = true;
        }

        public void EnqueueSelectAll()
        {
            _hasSelectAll = true;
        }

        public void EnqueueAssignPatrol()
        {
            _pendingAssignPatrol = true;
        }

        public void EnqueueCancelPatrol()
        {
            _pendingCancelPatrol = true;
        }

        public bool TryConsumeAssignPatrol()
        {
            if (!_pendingAssignPatrol)
            {
                return false;
            }

            _pendingAssignPatrol = false;
            return true;
        }

        public bool TryConsumeCancelPatrol()
        {
            if (!_pendingCancelPatrol)
            {
                return false;
            }

            _pendingCancelPatrol = false;
            return true;
        }

        public void EnqueueBenchmarkMoveOrder(Vector3 targetWorldPosition)
        {
            _hasMoveOrder = true;
            _moveOrderRequest = new EcsMoveOrderRequest(
                targetWorldPosition,
                hasCustomForward: false,
                customForward: Vector3.forward,
                isSprint: true,
                applyToAllWolves: true,
                spawnVisualMarker: false);
        }

        public bool TryConsumeResetPack()
        {
            if (!_pendingResetPack)
            {
                return false;
            }

            _pendingResetPack = false;
            return true;
        }

        public int ConsumeSpawnCount()
        {
            int count = _pendingSpawnCount;
            _pendingSpawnCount = 0;
            return count;
        }

        public bool TryConsumeCycleFormation()
        {
            if (!_pendingCycleFormation)
            {
                return false;
            }

            _pendingCycleFormation = false;
            return true;
        }

        public bool TryConsumeSelectAll()
        {
            if (!_hasSelectAll)
            {
                return false;
            }

            _hasSelectAll = false;
            return true;
        }

        public bool TryConsumeClickSelect(out EcsClickSelectRequest request)
        {
            if (!_hasClickSelect)
            {
                request = default;
                return false;
            }

            _hasClickSelect = false;
            request = _clickSelectRequest;
            return true;
        }

        public bool TryConsumeBoxSelect(out EcsBoxSelectRequest request)
        {
            if (!_hasBoxSelect)
            {
                request = default;
                return false;
            }

            _hasBoxSelect = false;
            request = _boxSelectRequest;
            return true;
        }

        public bool TryConsumeMoveOrder(out EcsMoveOrderRequest request)
        {
            if (!_hasMoveOrder)
            {
                request = default;
                return false;
            }

            _hasMoveOrder = false;
            request = _moveOrderRequest;
            return true;
        }

        public bool TryConsumeAttackOrder(out EcsAttackOrderRequest request)
        {
            if (!_hasAttackOrder)
            {
                request = default;
                return false;
            }

            _hasAttackOrder = false;
            request = _attackOrderRequest;
            return true;
        }

        public bool TryConsumeAttackMoveOrder(out EcsAttackMoveOrderRequest request)
        {
            if (!_hasAttackMoveOrder)
            {
                request = default;
                return false;
            }

            _hasAttackMoveOrder = false;
            request = _attackMoveOrderRequest;
            return true;
        }

        public bool TryConsumeEatOrder(out EcsEatOrderRequest request)
        {
            if (!_hasEatOrder)
            {
                request = default;
                return false;
            }

            _hasEatOrder = false;
            request = _eatOrderRequest;
            return true;
        }

        public bool TryConsumeGatherOrder(out EcsGatherOrderRequest request)
        {
            if (!_hasGatherOrder)
            {
                request = default;
                return false;
            }

            _hasGatherOrder = false;
            request = _gatherOrderRequest;
            return true;
        }

        public bool TryConsumeEatCorpseOrder(out EcsEatCorpseOrderRequest request)
        {
            if (!_hasEatCorpseOrder)
            {
                request = default;
                return false;
            }

            _hasEatCorpseOrder = false;
            request = _eatCorpseOrderRequest;
            return true;
        }

        private void HandleAttackMoveHotkey()
        {
            _worldState.IsAttackMoveArmed = !_worldState.IsAttackMoveArmed;
        }

        private void HandlePrimaryDown(Vector2 screenPos)
        {
            if (_inputService.IsPointerOverUi)
            {
                return;
            }

            _contextMenuView?.Hide();

            // Standard RTS feel: when Attack-Move (F) is armed, LMB issues Attack-Move immediately!
            if (_worldState.IsAttackMoveArmed)
            {
                _worldState.IsAttackMoveArmed = false;
                if (TryRaycastEnemy(screenPos, out AttackTargetView enemyTarget))
                {
                    _hasAttackOrder = true;
                    _attackOrderRequest = new EcsAttackOrderRequest(enemyTarget, isSprint: true);
                    return;
                }

                if (TryRaycastGround(screenPos, out Vector3 groundPoint))
                {
                    _hasAttackMoveOrder = true;
                    _attackMoveOrderRequest = new EcsAttackMoveOrderRequest(groundPoint, isSprint: true);
                    return;
                }
            }

            _isDraggingSelectionBox = true;
            _selectionDragStart = screenPos;
        }

        private void HandlePrimaryUp(Vector2 screenPos)
        {
            if (!_isDraggingSelectionBox)
            {
                return;
            }

            _isDraggingSelectionBox = false;
            _selectionBoxView.SetBox(false, default);

            bool additive = _inputService.IsAdditiveModifierHeld;
            if ((screenPos - _selectionDragStart).sqrMagnitude >= DragBoxThresholdPx * DragBoxThresholdPx)
            {
                _hasBoxSelect = true;
                _boxSelectRequest = new EcsBoxSelectRequest(BuildScreenRect(_selectionDragStart, screenPos), additive);
            }
            else
            {
                _hasClickSelect = true;
                _clickSelectRequest = new EcsClickSelectRequest(screenPos, additive);
            }
        }

        private void HandleSecondaryDown(Vector2 screenPos)
        {
            if (_inputService.IsPointerOverUi)
            {
                return;
            }

            // If currently relocating a Patrol Flag, RMB places it here and dynamically updates patrol routes!
            if (_draggingPatrolFlag != null)
            {
                if (TryRaycastGround(screenPos, out Vector3 placePos))
                {
                    Vector3 navPos = NavMeshQueryHelper.SampleNavMeshOrFallback(placePos, placePos);
                    _draggingPatrolFlag.SetWorldPosition(navPos);
                    int idx = _draggingPatrolFlag.WaypointIndex;
                    if (_worldState.PatrolWaypoints != null && idx >= 0 && idx < _worldState.PatrolWaypoints.Length)
                    {
                        _worldState.PatrolWaypoints[idx] = navPos;
                        _worldState.PatrolWaypointsRevision++;
                    }
                }

                _draggingPatrolFlag.SetDraggingVisual(false);
                _draggingPatrolFlag = null;
                return;
            }

            _contextMenuView?.Hide();
            _pendingRmbEnemyTarget = null;
            _pendingRmbFoodTarget = null;
            _pendingRmbCorpseTarget = null;
            _pendingRmbPatrolFlag = null;
            _pendingRmbScreenPos = screenPos;

            if (TryRaycastPatrolFlag(screenPos, out PatrolFlagView patrolFlag))
            {
                _pendingRmbPatrolFlag = patrolFlag;
                _isDraggingMoveOrder = true;
                _moveOrderStartWorld = patrolFlag.Position;
                return;
            }

            if (TryRaycastEnemy(screenPos, out AttackTargetView enemyTarget))
            {
                _pendingRmbEnemyTarget = enemyTarget;
                _isDraggingMoveOrder = true;
                _moveOrderStartWorld = enemyTarget.Position;
                return;
            }

            if (TryRaycastFood(screenPos, out ResourcePointView foodTarget))
            {
                _pendingRmbFoodTarget = foodTarget;
                _isDraggingMoveOrder = true;
                _moveOrderStartWorld = foodTarget.Position;
                return;
            }

            if (TryRaycastEdibleCorpse(screenPos, out Component corpseView, out Vector3 corpsePos))
            {
                _pendingRmbCorpseTarget = corpseView;
                _pendingRmbCorpsePos = corpsePos;
                _isDraggingMoveOrder = true;
                _moveOrderStartWorld = corpsePos;
                return;
            }

            if (TryRaycastGround(screenPos, out Vector3 hitPoint))
            {
                _isDraggingMoveOrder = true;
                _moveOrderStartWorld = hitPoint;
            }
        }

        private void HandleSecondaryUp(Vector2 screenPos)
        {
            if (!_isDraggingMoveOrder)
            {
                return;
            }

            _isDraggingMoveOrder = false;

            if (_pendingRmbPatrolFlag != null)
            {
                PatrolFlagView flag = _pendingRmbPatrolFlag;
                _pendingRmbPatrolFlag = null;

                if (_contextMenuView != null)
                {
                    _menuPatrolFlag = flag;
                    _menuResourceTarget = null;
                    _menuCorpseTarget = null;
                    _contextMenuView.ShowAtScreenPosition(
                        _pendingRmbScreenPos,
                        $"Точка патруля #{flag.WaypointIndex + 1}",
                        "Сменить расположение",
                        showCarry: false);
                }
                else
                {
                    _draggingPatrolFlag = flag;
                    _draggingPatrolFlag.SetDraggingVisual(true);
                }

                return;
            }

            if (_pendingRmbEnemyTarget != null && !_pendingRmbEnemyTarget.IsDepleted)
            {
                float nowEnemy = Time.unscaledTime;
                bool enemySprint = (nowEnemy - _lastMoveCommandTime) <= _doubleClickWindowSeconds;
                _lastMoveCommandTime = enemySprint ? ResetDoubleClickTimestamp : nowEnemy;
                _worldState.IsAttackMoveArmed = false;

                _hasAttackOrder = true;
                _attackOrderRequest = new EcsAttackOrderRequest(_pendingRmbEnemyTarget, enemySprint);
                _pendingRmbEnemyTarget = null;
                return;
            }

            _pendingRmbEnemyTarget = null;

            if (_pendingRmbFoodTarget != null && !_pendingRmbFoodTarget.IsDepleted)
            {
                float nowFood = Time.unscaledTime;
                bool foodSprint = (nowFood - _lastMoveCommandTime) <= _doubleClickWindowSeconds;
                _lastMoveCommandTime = foodSprint ? ResetDoubleClickTimestamp : nowFood;
                _worldState.IsAttackMoveArmed = false;

                ResourcePointView foodTarget = _pendingRmbFoodTarget;
                _pendingRmbFoodTarget = null;

                if (_contextMenuView != null && _worldState.SelectedWolves > 0)
                {
                    if (foodTarget is SheepEcsView deadSheep && deadSheep.IsDead)
                    {
                        _menuResourceTarget = null;
                        _menuCorpseTarget = deadSheep;
                        _menuCorpsePos = deadSheep.transform.position;
                        _contextMenuView.ShowAtScreenPosition(_pendingRmbScreenPos, "Труп овечки", "Съесть труп", false);
                    }
                    else
                    {
                        _menuResourceTarget = foodTarget;
                        _menuCorpseTarget = null;
                        _menuIsSprint = foodSprint;
                        bool isSheep = foodTarget is SheepEcsView;
                        string title = foodTarget is SheepEcsView sheep
                            ? (sheep.Type == ResourceType.GreySheep ? "Серая овечка" : "Белая овечка")
                            : "Бургер-гриб";
                        string primaryLabel = isSheep ? "Убить" : "Съесть";
                        string carryLabel = isSheep ? "Утащить в Логово" : "Нести в Логово";
                        _contextMenuView.ShowAtScreenPosition(_pendingRmbScreenPos, title, primaryLabel, true, carryLabel);
                    }
                }
                else
                {
                    _hasEatOrder = true;
                    _eatOrderRequest = new EcsEatOrderRequest(foodTarget, foodSprint);
                }

                return;
            }

            _pendingRmbFoodTarget = null;

            if (_pendingRmbCorpseTarget != null)
            {
                Component corpse = _pendingRmbCorpseTarget;
                Vector3 corpsePos = _pendingRmbCorpsePos;
                _pendingRmbCorpseTarget = null;
                _worldState.IsAttackMoveArmed = false;

                if (_contextMenuView != null && _worldState.SelectedWolves > 0)
                {
                    _menuResourceTarget = null;
                    _menuCorpseTarget = corpse;
                    _menuCorpsePos = corpsePos;
                    string title = corpse is HunterEcsView ? "Труп охотника" : "Труп волка";
                    _contextMenuView.ShowAtScreenPosition(_pendingRmbScreenPos, title, "Съесть труп", false);
                }
                else
                {
                    _hasEatCorpseOrder = true;
                    _eatCorpseOrderRequest = new EcsEatCorpseOrderRequest(corpsePos, corpse);
                }

                return;
            }

            bool hasCustomForward = false;
            Vector3 customForward = Vector3.forward;

            if (TryRaycastGround(screenPos, out Vector3 endPoint))
            {
                Vector3 dragDelta = endPoint - _moveOrderStartWorld;
                dragDelta.y = 0f;
                if (dragDelta.sqrMagnitude >= FacingDragMinDistanceSqr)
                {
                    hasCustomForward = true;
                    customForward = dragDelta.normalized;
                }
            }

            // Exact OOP UnitCommandService parity:
            // Single RMB click or RMB formation drag = Walk; Double RMB click within window = Sprint!
            bool isSprint = false;
            if (!hasCustomForward)
            {
                float now = Time.unscaledTime;
                isSprint = (now - _lastMoveCommandTime) <= _doubleClickWindowSeconds;
                _lastMoveCommandTime = isSprint ? ResetDoubleClickTimestamp : now;
            }
            else
            {
                _lastMoveCommandTime = ResetDoubleClickTimestamp;
            }

            if (_worldState.IsAttackMoveArmed)
            {
                _worldState.IsAttackMoveArmed = false;
                _hasAttackMoveOrder = true;
                _attackMoveOrderRequest = new EcsAttackMoveOrderRequest(_moveOrderStartWorld, isSprint);
                return;
            }

            _hasMoveOrder = true;
            _moveOrderRequest = new EcsMoveOrderRequest(
                _moveOrderStartWorld,
                hasCustomForward,
                customForward,
                isSprint: isSprint,
                applyToAllWolves: false,
                spawnVisualMarker: true);
        }

        private bool TryRaycastEnemy(Vector2 screenPos, out AttackTargetView enemy)
        {
            enemy = null;
            Ray ray = _sceneCamera.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, MaxGroundRayDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
            {
                AttackTargetView found = hit.collider.GetComponentInParent<AttackTargetView>();
                if (found != null && !found.IsDepleted)
                {
                    enemy = found;
                    return true;
                }
            }

            return false;
        }

        private bool TryRaycastFood(Vector2 screenPos, out ResourcePointView food)
        {
            food = null;
            Ray ray = _sceneCamera.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, MaxGroundRayDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
            {
                ResourcePointView found = hit.collider.GetComponentInParent<ResourcePointView>();
                if (found != null && !found.IsDepleted)
                {
                    food = found;
                    return true;
                }
            }

            return false;
        }

        private bool TryRaycastEdibleCorpse(Vector2 screenPos, out Component corpseView, out Vector3 corpsePos)
        {
            corpseView = null;
            corpsePos = Vector3.zero;
            WolfPackAspect aspect = _worldState.ActiveAspect;
            if (aspect == null)
            {
                return false;
            }

            Ray ray = _sceneCamera.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, MaxGroundRayDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
            {
                WolfEcsView wolfView = hit.collider.GetComponentInParent<WolfEcsView>();
                if (wolfView != null)
                {
                    foreach (var corpse in aspect.Corpses)
                    {
                        if (aspect.WolfViewRef.Get(corpse).View == wolfView)
                        {
                            corpseView = wolfView;
                            corpsePos = aspect.Position.Get(corpse).Value;
                            return true;
                        }
                    }
                }

                HunterEcsView hunterView = hit.collider.GetComponentInParent<HunterEcsView>();
                if (hunterView != null && hunterView.IsDepleted)
                {
                    corpseView = hunterView;
                    corpsePos = hunterView.transform.position;
                    return true;
                }

                SheepEcsView sheepView = hit.collider.GetComponentInParent<SheepEcsView>();
                if (sheepView != null && sheepView.IsDead)
                {
                    corpseView = sheepView;
                    corpsePos = sheepView.transform.position;
                    return true;
                }
            }

            // Fallback proximity pick (1.45m around ground click) so flat lying corpses (wolves, hunters, sheep) are effortless to RMB-click!
            if (TryRaycastGround(screenPos, out Vector3 groundPos))
            {
                float bestSqr = 1.45f * 1.45f;
                foreach (var corpse in aspect.EdibleCorpses)
                {
                    Vector3 cPos = aspect.Position.Get(corpse).Value;
                    Vector3 d = cPos - groundPos;
                    d.y = 0f;
                    if (d.sqrMagnitude >= bestSqr)
                    {
                        continue;
                    }

                    Component foundComp = null;
                    if (aspect.WolfViewRef.Has(corpse)) foundComp = aspect.WolfViewRef.Get(corpse).View;
                    else if (aspect.EnemyViewRef.Has(corpse)) foundComp = aspect.EnemyViewRef.Get(corpse).View;
                    else if (aspect.FoodViewRef.Has(corpse)) foundComp = aspect.FoodViewRef.Get(corpse).View;

                    if (foundComp != null)
                    {
                        bestSqr = d.sqrMagnitude;
                        corpseView = foundComp;
                        corpsePos = cPos;
                    }
                }

                if (corpseView != null)
                {
                    return true;
                }
            }

            return false;
        }

        private void ClearHoveredPatrolFlag()
        {
            if (_hoveredPatrolFlag != null)
            {
                _hoveredPatrolFlag.SetHovered(false);
                _hoveredPatrolFlag = null;
            }
        }

        private bool TryRaycastPatrolFlag(Vector2 screenPos, out PatrolFlagView flag)
        {
            flag = null;
            Ray ray = _sceneCamera.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, MaxGroundRayDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
            {
                PatrolFlagView found = hit.collider.GetComponentInParent<PatrolFlagView>();
                if (found != null)
                {
                    flag = found;
                    return true;
                }
            }

            return false;
        }

        private void HandleContextMenuEatClicked()
        {
            if (_menuPatrolFlag != null)
            {
                _draggingPatrolFlag = _menuPatrolFlag;
                _draggingPatrolFlag.SetDraggingVisual(true);
                _menuPatrolFlag = null;
                _menuResourceTarget = null;
                _menuCorpseTarget = null;
                return;
            }

            if (_menuResourceTarget != null && !_menuResourceTarget.IsDepleted)
            {
                _hasEatOrder = true;
                _eatOrderRequest = new EcsEatOrderRequest(_menuResourceTarget, _menuIsSprint);
            }
            else if (_menuCorpseTarget != null)
            {
                _hasEatCorpseOrder = true;
                _eatCorpseOrderRequest = new EcsEatCorpseOrderRequest(_menuCorpsePos, _menuCorpseTarget);
            }

            _menuResourceTarget = null;
            _menuCorpseTarget = null;
        }

        private void HandleContextMenuCarryClicked()
        {
            if (_menuResourceTarget != null && !_menuResourceTarget.IsDepleted)
            {
                ResourceType type = _menuResourceTarget is SheepEcsView sheep
                    ? sheep.Type
                    : ResourceType.Burger;
                _hasGatherOrder = true;
                _gatherOrderRequest = new EcsGatherOrderRequest(_menuResourceTarget, type);
            }

            _menuResourceTarget = null;
            _menuCorpseTarget = null;
        }

        private bool TryRaycastGround(Vector2 screenPos, out Vector3 hitPoint)
        {
            Ray ray = _sceneCamera.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, MaxGroundRayDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                hitPoint = hit.point;
                return true;
            }

            Plane fallbackGround = new Plane(Vector3.up, Vector3.zero);
            if (fallbackGround.Raycast(ray, out float enter) && enter > 0f)
            {
                hitPoint = ray.GetPoint(enter);
                return true;
            }

            hitPoint = Vector3.zero;
            return false;
        }

        private static Rect BuildScreenRect(Vector2 start, Vector2 end)
        {
            float xMin = Mathf.Min(start.x, end.x);
            float yMin = Mathf.Min(start.y, end.y);
            float width = Mathf.Abs(end.x - start.x);
            float height = Mathf.Abs(end.y - start.y);
            return new Rect(xMin, yMin, width, height);
        }
    }
}
