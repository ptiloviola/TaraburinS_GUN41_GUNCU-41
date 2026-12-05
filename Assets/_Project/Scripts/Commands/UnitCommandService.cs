using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Commands
{
    public sealed class UnitCommandService : IInitializable, ITickable, IDisposable
    {
        private const float HoverTargetSphereCastRadius = 0.45f;

        private static readonly Color AttackColor = new Color(1f, 0.35f, 0.35f, 1f);
        private static readonly Color AttackMoveColor = new Color(1f, 0.55f, 0.25f, 1f);
        private static readonly Color EatColor = new Color(1f, 0.85f, 0.3f, 1f);
        private static readonly Color MoveColor = new Color(0.55f, 0.92f, 1f, 1f);
        private static readonly Color SelectColor = new Color(0.45f, 1f, 0.55f, 1f);
        private static readonly Color AlphaSelectColor = new Color(1f, 0.84f, 0.25f, 1f);

        private readonly IInputService _inputService;
        private readonly InputSettings _inputSettings;
        private readonly SelectionService _selectionService;
        private readonly ObjectsMover _objectsMover;
        private readonly WolfSpawnerService _spawnerService;
        private readonly WolfUnitConfig _wolfConfig;
        private readonly Camera _camera;
        private readonly List<MovingGroupAgent> _groupAgentsBuffer = new List<MovingGroupAgent>();
        private readonly List<Vector3> _slotsBuffer = new List<Vector3>();
        private readonly List<WolfUnitFacade> _sortedWolvesBuffer = new List<WolfUnitFacade>();
        private readonly List<Vector3> _previewSlotsBuffer = new List<Vector3>();
        private readonly List<Vector3> _queuePathBuffer = new List<Vector3>();
        private readonly RaycastHit[] _hoverHitsBuffer = new RaycastHit[16];

        private float _lastMoveCommandTime = -10f;
        private bool _isAttackMoveArmed;
        private bool _isSecondaryDragging;
        private bool _secondaryDragOnGround;
        private Vector2 _secondaryDownScreenPos;
        private Vector3 _secondaryDownWorldPoint;

        public event Action<ContextCommandPreview> OnHoverContextChanged;
        public event Action<bool> OnAttackMoveArmedChanged;
        public event Action<bool, IReadOnlyList<Vector3>, Vector3, Vector3> OnFormationPreviewUpdated;
        public event Action<IReadOnlyList<Vector3>> OnOrderQueuePathUpdated;

        public bool IsAttackMoveArmed => _isAttackMoveArmed;

        public UnitCommandService(
            IInputService inputService,
            InputSettings inputSettings,
            SelectionService selectionService,
            ObjectsMover objectsMover,
            WolfSpawnerService spawnerService,
            WolfUnitConfig wolfConfig,
            Camera camera)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _inputSettings = inputSettings != null ? inputSettings : throw new ArgumentNullException(nameof(inputSettings));
            _selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
            _objectsMover = objectsMover ?? throw new ArgumentNullException(nameof(objectsMover));
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
            _wolfConfig = wolfConfig != null ? wolfConfig : throw new ArgumentNullException(nameof(wolfConfig));
            _camera = camera != null ? camera : throw new ArgumentNullException(nameof(camera));
        }

        public void Initialize()
        {
            _inputService.OnSecondaryPointerDown += HandleSecondaryPointerDown;
            _inputService.OnSecondaryPointerUp += HandleSecondaryPointerUp;
            _inputService.OnPatrolHotkeyPressed += CommandSelectedPatrol;
            _inputService.OnAttackMoveHotkeyPressed += ToggleAttackMoveArmed;
        }

        public void Dispose()
        {
            _inputService.OnSecondaryPointerDown -= HandleSecondaryPointerDown;
            _inputService.OnSecondaryPointerUp -= HandleSecondaryPointerUp;
            _inputService.OnPatrolHotkeyPressed -= CommandSelectedPatrol;
            _inputService.OnAttackMoveHotkeyPressed -= ToggleAttackMoveArmed;
        }

        public void Tick()
        {
            UpdateSecondaryDragPreview();
            UpdateHoverPreview();
            UpdateOrderQueuePath();
        }

        public void ToggleAttackMoveArmed()
        {
            SetAttackMoveArmed(!_isAttackMoveArmed);
        }

        public void CommandSelectedPatrol()
        {
            SetAttackMoveArmed(false);
            IReadOnlyList<WolfUnitFacade> selected = _selectionService.SelectedWolves;
            for (int i = 0; i < selected.Count; i++)
            {
                selected[i].CommandPatrol();
            }
        }

        public void CommandSelectedStop()
        {
            SetAttackMoveArmed(false);
            IReadOnlyList<WolfUnitFacade> selected = _selectionService.SelectedWolves;
            for (int i = 0; i < selected.Count; i++)
            {
                selected[i].CommandStop();
            }
        }

        public void DespawnSelected()
        {
            if (_selectionService.SelectedCount == 0)
            {
                return;
            }

            _spawnerService.DespawnWolves(_selectionService.SelectedWolves);
        }

        private void SetAttackMoveArmed(bool armed)
        {
            if (_isAttackMoveArmed == armed)
            {
                return;
            }

            _isAttackMoveArmed = armed;
            OnAttackMoveArmedChanged?.Invoke(_isAttackMoveArmed);
        }

        private void HandleSecondaryPointerDown(Vector2 screenPosition)
        {
            if (_selectionService.SelectedCount == 0)
            {
                return;
            }

            _isSecondaryDragging = true;
            _secondaryDownScreenPos = screenPosition;
            _secondaryDragOnGround = false;

            Ray ray = _camera.ScreenPointToRay(screenPosition);
            if (Physics.Raycast(ray, out RaycastHit hit, _inputSettings.Balance.RaycastMaxDistance))
            {
                bool hitTarget = hit.collider.GetComponentInParent<AttackTargetView>() != null
                                 || hit.collider.GetComponentInParent<ResourcePointView>() != null;
                if (!hitTarget)
                {
                    _secondaryDragOnGround = true;
                    _secondaryDownWorldPoint = hit.point;
                }
            }
        }

        private void UpdateSecondaryDragPreview()
        {
            if (!_isSecondaryDragging || !_secondaryDragOnGround || _selectionService.SelectedCount == 0)
            {
                return;
            }

            Vector2 currentScreenPos = _inputService.PointerScreenPosition;
            float dragPixels = Vector2.Distance(_secondaryDownScreenPos, currentScreenPos);
            if (dragPixels < _inputSettings.Balance.DragThresholdPixels)
            {
                OnFormationPreviewUpdated?.Invoke(false, null, Vector3.zero, Vector3.zero);
                return;
            }

            Vector3? customForward = ComputeDragForward(currentScreenPos);
            FillGroupAgentsBuffer(_selectionService.SelectedWolves);
            _objectsMover.CalculatePreviewSlots(_groupAgentsBuffer, _secondaryDownWorldPoint, customForward, _previewSlotsBuffer);
            OnFormationPreviewUpdated?.Invoke(true, _previewSlotsBuffer, _secondaryDownWorldPoint, customForward ?? Vector3.forward);
        }

        private void HandleSecondaryPointerUp(Vector2 screenPosition)
        {
            if (!_isSecondaryDragging)
            {
                return;
            }

            _isSecondaryDragging = false;
            OnFormationPreviewUpdated?.Invoke(false, null, Vector3.zero, Vector3.zero);

            IReadOnlyList<WolfUnitFacade> selected = _selectionService.SelectedWolves;
            if (selected.Count == 0)
            {
                return;
            }

            float dragPixels = Vector2.Distance(_secondaryDownScreenPos, screenPosition);
            if (_secondaryDragOnGround && dragPixels >= _inputSettings.Balance.DragThresholdPixels)
            {
                Vector3? customForward = ComputeDragForward(screenPosition);
                bool queueOrder = _inputService.IsAdditiveModifierHeld;
                IssueMoveOrder(selected, _secondaryDownWorldPoint, false, _isAttackMoveArmed, queueOrder, customForward);
                _spawnerService.SpawnOrderMarker(_secondaryDownWorldPoint);
                SetAttackMoveArmed(false);
                return;
            }

            HandleContextClick(_secondaryDownScreenPos, selected);
        }

        private void HandleContextClick(Vector2 screenPosition, IReadOnlyList<WolfUnitFacade> selected)
        {
            Ray ray = _camera.ScreenPointToRay(screenPosition);
            if (!Physics.Raycast(ray, out RaycastHit hit, _inputSettings.Balance.RaycastMaxDistance))
            {
                return;
            }

            float now = Time.unscaledTime;
            bool isDoubleClickSprint = (now - _lastMoveCommandTime) <= _inputSettings.Balance.DoubleClickWindowSeconds;
            _lastMoveCommandTime = isDoubleClickSprint ? -10f : now;

            bool queueOrder = _inputService.IsAdditiveModifierHeld;

            AttackTargetView attackTarget = hit.collider.GetComponentInParent<AttackTargetView>();
            if (attackTarget != null && !attackTarget.IsDepleted)
            {
                IssueAttackOrder(selected, attackTarget, isDoubleClickSprint, queueOrder);
                _spawnerService.SpawnOrderMarker(attackTarget.Position);
                SetAttackMoveArmed(false);
                return;
            }

            ResourcePointView resourcePoint = hit.collider.GetComponentInParent<ResourcePointView>();
            if (resourcePoint != null && !resourcePoint.IsDepleted)
            {
                IssueEatOrder(selected, resourcePoint, isDoubleClickSprint, queueOrder);
                _spawnerService.SpawnOrderMarker(resourcePoint.Position);
                SetAttackMoveArmed(false);
                return;
            }

            IssueMoveOrder(selected, hit.point, isDoubleClickSprint, _isAttackMoveArmed, queueOrder, null);
            _spawnerService.SpawnOrderMarker(hit.point);
            SetAttackMoveArmed(false);
        }

        private void UpdateOrderQueuePath()
        {
            IReadOnlyList<WolfUnitFacade> selected = _selectionService.SelectedWolves;
            if (selected.Count == 0)
            {
                _queuePathBuffer.Clear();
                OnOrderQueuePathUpdated?.Invoke(_queuePathBuffer);
                return;
            }

            selected[0].CopyPlannedPathPoints(_queuePathBuffer);
            OnOrderQueuePathUpdated?.Invoke(_queuePathBuffer);
        }

        private void UpdateHoverPreview()
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                OnHoverContextChanged?.Invoke(ContextCommandPreview.Hidden);
                return;
            }

            Vector2 pointerPos = _inputService.PointerScreenPosition;
            if (_isSecondaryDragging && _secondaryDragOnGround
                && Vector2.Distance(_secondaryDownScreenPos, pointerPos) >= _inputSettings.Balance.DragThresholdPixels)
            {
                OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, $"Ориентация строя: {_objectsMover.ActiveStrategy.DisplayName}", MoveColor, pointerPos));
                return;
            }

            Ray ray = _camera.ScreenPointToRay(pointerPos);
            float maxDist = _inputSettings.Balance.RaycastMaxDistance;

            AttackTargetView attackTarget = null;
            ResourcePointView resourcePoint = null;
            WolfUnitFacade hoveredWolf = null;

            int hitCount = Physics.SphereCastNonAlloc(ray, HoverTargetSphereCastRadius, _hoverHitsBuffer, maxDist);
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _hoverHitsBuffer[i].collider;
                if (col == null) continue;

                if (attackTarget == null)
                {
                    AttackTargetView candidate = col.GetComponentInParent<AttackTargetView>();
                    if (candidate != null && !candidate.IsDepleted) attackTarget = candidate;
                }

                if (resourcePoint == null)
                {
                    ResourcePointView candidate = col.GetComponentInParent<ResourcePointView>();
                    if (candidate != null && !candidate.IsDepleted) resourcePoint = candidate;
                }

                if (hoveredWolf == null)
                {
                    WolfUnitFacade candidate = col.GetComponentInParent<WolfUnitFacade>();
                    if (candidate != null) hoveredWolf = candidate;
                }
            }

            bool hasSelection = _selectionService.SelectedCount > 0;
            bool isQueueing = _inputService.IsAdditiveModifierHeld;
            string queueSuffix = isQueueing ? " [В очередь]" : string.Empty;

            if (attackTarget != null)
            {
                int hp = Mathf.CeilToInt(attackTarget.CurrentHealth);
                int maxHp = Mathf.CeilToInt(attackTarget.MaxHealth);
                string label = hasSelection
                    ? $"Атака (ПКМ){queueSuffix}  [{hp}/{maxHp} HP]"
                    : $"Цель атаки  [{hp}/{maxHp} HP]";
                OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, label, AttackColor, pointerPos));
                return;
            }

            if (resourcePoint != null)
            {
                int hp = Mathf.CeilToInt(resourcePoint.CurrentHealth);
                int maxHp = Mathf.CeilToInt(resourcePoint.MaxHealth);
                string label = hasSelection
                    ? $"Поедание (ПКМ){queueSuffix}  [{hp}/{maxHp}]"
                    : $"Еда / Ресурс  [{hp}/{maxHp}]";
                OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, label, EatColor, pointerPos));
                return;
            }

            if (hoveredWolf != null)
            {
                int hp = Mathf.CeilToInt(hoveredWolf.CurrentHealth);
                int rank = Mathf.RoundToInt(hoveredWolf.Dominance);
                int satiety = Mathf.RoundToInt(hoveredWolf.Satiety);
                string power = hoveredWolf.CombatPowerMultiplier.ToString("0.0");
                string hungerTag = hoveredWolf.IsDesperatelyHungry ? " [ЗЛОЙ/ГОЛОД!]" : string.Empty;
                string wolfLabel = $"{hoveredWolf.RankTitle} [HP {hp} | Ранг {rank} | Сытость {satiety}% | Сила x{power}{hungerTag}] • {hoveredWolf.CurrentStatusLabel}";
                Color color = hoveredWolf.IsDesperatelyHungry
                    ? AttackColor
                    : (hoveredWolf.IsAlpha ? AlphaSelectColor : SelectColor);
                OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, wolfLabel, color, pointerPos));
                return;
            }

            if (hasSelection && Physics.Raycast(ray, maxDist))
            {
                if (_isAttackMoveArmed)
                {
                    OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, $"Атака-движение (ПКМ){queueSuffix}", AttackMoveColor, pointerPos));
                }
                else
                {
                    OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, $"Перемещение (ПКМ / 2x Бег / Тянуть строй){queueSuffix}", MoveColor, pointerPos));
                }

                return;
            }

            OnHoverContextChanged?.Invoke(ContextCommandPreview.Hidden);
        }

        private Vector3? ComputeDragForward(Vector2 currentScreenPos)
        {
            Ray ray = _camera.ScreenPointToRay(currentScreenPos);
            Plane groundPlane = new Plane(Vector3.up, _secondaryDownWorldPoint);
            if (!groundPlane.Raycast(ray, out float enter))
            {
                return null;
            }

            Vector3 dragWorldPoint = ray.GetPoint(enter);
            Vector3 dir = dragWorldPoint - _secondaryDownWorldPoint;
            dir.y = 0f;
            return dir.sqrMagnitude > 0.04f ? dir.normalized : (Vector3?)null;
        }

        private void FillGroupAgentsBuffer(IReadOnlyList<WolfUnitFacade> wolves)
        {
            _groupAgentsBuffer.Clear();
            for (int i = 0; i < wolves.Count; i++)
            {
                _groupAgentsBuffer.Add(wolves[i].GroupAgent);
            }
        }

        private void IssueMoveOrder(
            IReadOnlyList<WolfUnitFacade> wolves,
            Vector3 destination,
            bool isSprint,
            bool isAttackMove,
            bool queueOrder,
            Vector3? customForward)
        {
            if (queueOrder)
            {
                WolfOrder queuedOrder = isAttackMove
                    ? WolfOrder.AttackMove(destination, isSprint)
                    : WolfOrder.Move(destination, isSprint);

                for (int i = 0; i < wolves.Count; i++)
                {
                    wolves[i].EnqueueOrder(queuedOrder);
                }

                return;
            }

            _groupAgentsBuffer.Clear();
            for (int i = 0; i < wolves.Count; i++)
            {
                wolves[i].ClearOrderQueue();
                wolves[i].EnterMoveCommandState(destination, isSprint, isAttackMove);
                _groupAgentsBuffer.Add(wolves[i].GroupAgent);
            }

            _objectsMover.MoveGroup(_groupAgentsBuffer, destination, customForward);
        }

        private void IssueAttackOrder(
            IReadOnlyList<WolfUnitFacade> wolves,
            AttackTargetView target,
            bool isSprint,
            bool queueOrder)
        {
            // Closest wolves seize the inner contact ring first regardless of rank
            SortByDistanceToTarget(wolves, target.Position);

            Algorithms.CalculateRingSlotsAroundTarget(
                target.Position,
                _sortedWolvesBuffer.Count,
                target.InteractionRadius,
                _wolfConfig.Balance.RingSlotSpacing,
                _slotsBuffer);

            for (int i = 0; i < _sortedWolvesBuffer.Count; i++)
            {
                if (queueOrder)
                {
                    _sortedWolvesBuffer[i].EnqueueOrder(WolfOrder.Attack(target, _slotsBuffer[i], isSprint));
                }
                else
                {
                    _sortedWolvesBuffer[i].ClearOrderQueue();
                    _sortedWolvesBuffer[i].CommandAttack(target, _slotsBuffer[i], isSprint);
                }
            }
        }

        private void IssueEatOrder(
            IReadOnlyList<WolfUnitFacade> wolves,
            ResourcePointView resource,
            bool isSprint,
            bool queueOrder)
        {
            SortByDistanceToTarget(wolves, resource.Position);

            Algorithms.CalculateRingSlotsAroundTarget(
                resource.Position,
                _sortedWolvesBuffer.Count,
                resource.InteractionRadius,
                _wolfConfig.Balance.RingSlotSpacing,
                _slotsBuffer);

            for (int i = 0; i < _sortedWolvesBuffer.Count; i++)
            {
                if (queueOrder)
                {
                    _sortedWolvesBuffer[i].EnqueueOrder(WolfOrder.Eat(resource, _slotsBuffer[i], isSprint));
                }
                else
                {
                    _sortedWolvesBuffer[i].ClearOrderQueue();
                    _sortedWolvesBuffer[i].CommandEat(resource, _slotsBuffer[i], isSprint);
                }
            }
        }

        private void SortByDistanceToTarget(IReadOnlyList<WolfUnitFacade> wolves, Vector3 targetPosition)
        {
            _sortedWolvesBuffer.Clear();
            for (int i = 0; i < wolves.Count; i++)
            {
                _sortedWolvesBuffer.Add(wolves[i]);
            }

            _sortedWolvesBuffer.Sort((a, b) =>
            {
                Vector3 da = a.Position - targetPosition;
                da.y = 0f;
                Vector3 db = b.Position - targetPosition;
                db.y = 0f;
                return da.sqrMagnitude.CompareTo(db.sqrMagnitude);
            });
        }
    }
}
