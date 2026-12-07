using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Input;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Commands
{
    public sealed class UnitCommandService : IInitializable, ITickable, IDisposable
    {
        private const float ResetDoubleClickTimestamp = -10f;
        private const float MinDragDirectionSqrMagnitude = 0.04f;

        private readonly IInputService _inputService;
        private readonly InputSettings _inputSettings;
        private readonly SelectionService _selectionService;
        private readonly PackOrderDispatcher _orderDispatcher;
        private readonly OrderMarkerService _orderMarkerService;
        private readonly WolfSpawnerService _spawnerService;
        private readonly Camera _camera;
        private readonly List<Vector3> _previewSlotsBuffer = new List<Vector3>(64);
        private readonly List<Vector3> _queuePathBuffer = new List<Vector3>(16);

        private float _lastMoveCommandTime = ResetDoubleClickTimestamp;
        private bool _isAttackMoveArmed;
        private bool _isSecondaryDragging;
        private bool _secondaryDragOnGround;
        private Vector2 _secondaryDownScreenPos;
        private Vector3 _secondaryDownWorldPoint;

        public event Action<bool> OnAttackMoveArmedChanged;
        public event Action<bool, IReadOnlyList<Vector3>, Vector3, Vector3> OnFormationPreviewUpdated;
        public event Action<IReadOnlyList<Vector3>> OnOrderQueuePathUpdated;

        public bool IsAttackMoveArmed => _isAttackMoveArmed;

        public bool IsFormationDragActive =>
            _isSecondaryDragging
            && _secondaryDragOnGround
            && _selectionService.SelectedCount > 0
            && Vector2.Distance(_secondaryDownScreenPos, _inputService.PointerScreenPosition) >= _inputSettings.Balance.DragThresholdPixels;

        public UnitCommandService(
            IInputService inputService,
            InputSettings inputSettings,
            SelectionService selectionService,
            PackOrderDispatcher orderDispatcher,
            OrderMarkerService orderMarkerService,
            WolfSpawnerService spawnerService,
            Camera camera)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _inputSettings = inputSettings != null ? inputSettings : throw new ArgumentNullException(nameof(inputSettings));
            _selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
            _orderDispatcher = orderDispatcher ?? throw new ArgumentNullException(nameof(orderDispatcher));
            _orderMarkerService = orderMarkerService ?? throw new ArgumentNullException(nameof(orderMarkerService));
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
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
            _orderDispatcher.CalculateFormationPreview(
                _selectionService.SelectedWolves,
                _secondaryDownWorldPoint,
                customForward,
                _previewSlotsBuffer);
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
                _orderDispatcher.IssueMoveOrder(selected, _secondaryDownWorldPoint, false, _isAttackMoveArmed, queueOrder, customForward);
                _orderMarkerService.SpawnOrderMarker(_secondaryDownWorldPoint);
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
            _lastMoveCommandTime = isDoubleClickSprint ? ResetDoubleClickTimestamp : now;

            bool queueOrder = _inputService.IsAdditiveModifierHeld;

            AttackTargetView attackTarget = hit.collider.GetComponentInParent<AttackTargetView>();
            if (attackTarget != null && !attackTarget.IsDepleted)
            {
                _orderDispatcher.IssueAttackOrder(selected, attackTarget, isDoubleClickSprint, queueOrder);
                _orderMarkerService.SpawnOrderMarker(attackTarget.Position);
                SetAttackMoveArmed(false);
                return;
            }

            ResourcePointView resourcePoint = hit.collider.GetComponentInParent<ResourcePointView>();
            if (resourcePoint != null && !resourcePoint.IsDepleted)
            {
                _orderDispatcher.IssueEatOrder(selected, resourcePoint, isDoubleClickSprint, queueOrder);
                _orderMarkerService.SpawnOrderMarker(resourcePoint.Position);
                SetAttackMoveArmed(false);
                return;
            }

            _orderDispatcher.IssueMoveOrder(selected, hit.point, isDoubleClickSprint, _isAttackMoveArmed, queueOrder, null);
            _orderMarkerService.SpawnOrderMarker(hit.point);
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
            return dir.sqrMagnitude > MinDragDirectionSqrMagnitude ? dir.normalized : (Vector3?)null;
        }
    }
}
