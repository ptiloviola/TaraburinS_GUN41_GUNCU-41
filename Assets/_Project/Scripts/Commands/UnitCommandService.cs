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
        private static readonly Color AttackColor = new Color(1f, 0.35f, 0.35f, 1f);
        private static readonly Color AttackMoveColor = new Color(1f, 0.55f, 0.25f, 1f);
        private static readonly Color EatColor = new Color(1f, 0.85f, 0.3f, 1f);
        private static readonly Color MoveColor = new Color(0.55f, 0.92f, 1f, 1f);
        private static readonly Color SelectColor = new Color(0.45f, 1f, 0.55f, 1f);

        private readonly IInputService _inputService;
        private readonly InputSettings _inputSettings;
        private readonly SelectionService _selectionService;
        private readonly ObjectsMover _objectsMover;
        private readonly WolfSpawnerService _spawnerService;
        private readonly WolfUnitConfig _wolfConfig;
        private readonly Camera _camera;
        private readonly List<MovingGroupAgent> _groupAgentsBuffer = new List<MovingGroupAgent>();
        private readonly List<Vector3> _slotsBuffer = new List<Vector3>();

        private float _lastMoveCommandTime = -10f;
        private bool _isAttackMoveArmed;

        public event Action<ContextCommandPreview> OnHoverContextChanged;
        public event Action<bool> OnAttackMoveArmedChanged;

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
            _inputService.OnSecondaryCommand += HandleContextCommand;
            _inputService.OnPatrolHotkeyPressed += CommandSelectedPatrol;
            _inputService.OnAttackMoveHotkeyPressed += ToggleAttackMoveArmed;
        }

        public void Dispose()
        {
            _inputService.OnSecondaryCommand -= HandleContextCommand;
            _inputService.OnPatrolHotkeyPressed -= CommandSelectedPatrol;
            _inputService.OnAttackMoveHotkeyPressed -= ToggleAttackMoveArmed;
        }

        public void Tick()
        {
            UpdateHoverPreview();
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

        private void UpdateHoverPreview()
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                OnHoverContextChanged?.Invoke(ContextCommandPreview.Hidden);
                return;
            }

            Vector2 pointerPos = _inputService.PointerScreenPosition;
            Ray ray = _camera.ScreenPointToRay(pointerPos);
            if (!Physics.Raycast(ray, out RaycastHit hit, _inputSettings.Balance.RaycastMaxDistance))
            {
                OnHoverContextChanged?.Invoke(ContextCommandPreview.Hidden);
                return;
            }

            bool hasSelection = _selectionService.SelectedCount > 0;
            bool isQueueing = _inputService.IsAdditiveModifierHeld;
            string queueSuffix = isQueueing ? " [В очередь]" : string.Empty;

            AttackTargetView attackTarget = hit.collider.GetComponentInParent<AttackTargetView>();
            if (attackTarget != null && !attackTarget.IsDepleted)
            {
                int hp = Mathf.CeilToInt(attackTarget.CurrentHealth);
                int maxHp = Mathf.CeilToInt(attackTarget.MaxHealth);
                string label = hasSelection
                    ? $"Атака (ПКМ){queueSuffix}  [{hp}/{maxHp} HP]"
                    : $"Цель атаки  [{hp}/{maxHp} HP]";
                OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, label, AttackColor, pointerPos));
                return;
            }

            ResourcePointView resourcePoint = hit.collider.GetComponentInParent<ResourcePointView>();
            if (resourcePoint != null && !resourcePoint.IsDepleted)
            {
                int hp = Mathf.CeilToInt(resourcePoint.CurrentHealth);
                int maxHp = Mathf.CeilToInt(resourcePoint.MaxHealth);
                string label = hasSelection
                    ? $"Поедание (ПКМ){queueSuffix}  [{hp}/{maxHp}]"
                    : $"Еда / Ресурс  [{hp}/{maxHp}]";
                OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, label, EatColor, pointerPos));
                return;
            }

            WolfUnitFacade hoveredWolf = hit.collider.GetComponentInParent<WolfUnitFacade>();
            if (hoveredWolf != null)
            {
                OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, "Выделить волка (ЛКМ)", SelectColor, pointerPos));
                return;
            }

            if (hasSelection)
            {
                if (_isAttackMoveArmed)
                {
                    OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, $"Атака-движение (ПКМ){queueSuffix}", AttackMoveColor, pointerPos));
                }
                else
                {
                    OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, $"Перемещение (ПКМ / 2x Бег){queueSuffix}", MoveColor, pointerPos));
                }

                return;
            }

            OnHoverContextChanged?.Invoke(ContextCommandPreview.Hidden);
        }

        private void HandleContextCommand(Vector2 screenPosition)
        {
            IReadOnlyList<WolfUnitFacade> selected = _selectionService.SelectedWolves;
            if (selected.Count == 0)
            {
                return;
            }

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

            IssueMoveOrder(selected, hit.point, isDoubleClickSprint, _isAttackMoveArmed, queueOrder);
            _spawnerService.SpawnOrderMarker(hit.point);
            SetAttackMoveArmed(false);
        }

        private void IssueMoveOrder(
            IReadOnlyList<WolfUnitFacade> wolves,
            Vector3 destination,
            bool isSprint,
            bool isAttackMove,
            bool queueOrder)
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

            _objectsMover.MoveGroup(_groupAgentsBuffer, destination);
        }

        private void IssueAttackOrder(
            IReadOnlyList<WolfUnitFacade> wolves,
            AttackTargetView target,
            bool isSprint,
            bool queueOrder)
        {
            Algorithms.CalculateRingSlotsAroundTarget(
                target.Position,
                wolves.Count,
                target.InteractionRadius,
                _wolfConfig.Balance.RingSlotSpacing,
                _slotsBuffer);

            for (int i = 0; i < wolves.Count; i++)
            {
                if (queueOrder)
                {
                    wolves[i].EnqueueOrder(WolfOrder.Attack(target, _slotsBuffer[i], isSprint));
                }
                else
                {
                    wolves[i].ClearOrderQueue();
                    wolves[i].CommandAttack(target, _slotsBuffer[i], isSprint);
                }
            }
        }

        private void IssueEatOrder(
            IReadOnlyList<WolfUnitFacade> wolves,
            ResourcePointView resource,
            bool isSprint,
            bool queueOrder)
        {
            Algorithms.CalculateRingSlotsAroundTarget(
                resource.Position,
                wolves.Count,
                resource.InteractionRadius,
                _wolfConfig.Balance.RingSlotSpacing,
                _slotsBuffer);

            for (int i = 0; i < wolves.Count; i++)
            {
                if (queueOrder)
                {
                    wolves[i].EnqueueOrder(WolfOrder.Eat(resource, _slotsBuffer[i], isSprint));
                }
                else
                {
                    wolves[i].ClearOrderQueue();
                    wolves[i].CommandEat(resource, _slotsBuffer[i], isSprint);
                }
            }
        }
    }
}
