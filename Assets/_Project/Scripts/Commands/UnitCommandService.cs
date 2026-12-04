using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using WolfPack.Infrastructure;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Commands
{
    public sealed class UnitCommandService : IInitializable, ITickable, IDisposable
    {
        private const float DoubleClickWindowSeconds = 0.4f;

        private static readonly Color AttackColor = new Color(1f, 0.35f, 0.35f, 1f);
        private static readonly Color EatColor = new Color(1f, 0.85f, 0.3f, 1f);
        private static readonly Color MoveColor = new Color(0.55f, 0.92f, 1f, 1f);
        private static readonly Color SelectColor = new Color(0.45f, 1f, 0.55f, 1f);

        private readonly IInputService _inputService;
        private readonly SelectionService _selectionService;
        private readonly ObjectsMover _objectsMover;
        private readonly WolfSpawnerService _spawnerService;
        private readonly WolfUnitConfig _wolfConfig;
        private readonly Camera _camera;
        private readonly List<MovingGroupAgent> _groupAgentsBuffer = new List<MovingGroupAgent>();
        private readonly List<Vector3> _slotsBuffer = new List<Vector3>();

        private float _lastMoveCommandTime = -10f;

        public event Action<ContextCommandPreview> OnHoverContextChanged;

        public UnitCommandService(
            IInputService inputService,
            SelectionService selectionService,
            ObjectsMover objectsMover,
            WolfSpawnerService spawnerService,
            WolfUnitConfig wolfConfig,
            Camera camera)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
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
        }

        public void Dispose()
        {
            _inputService.OnSecondaryCommand -= HandleContextCommand;
            _inputService.OnPatrolHotkeyPressed -= CommandSelectedPatrol;
        }

        public void Tick()
        {
            UpdateHoverPreview();
        }

        public void CommandSelectedPatrol()
        {
            IReadOnlyList<WolfUnitFacade> selected = _selectionService.SelectedWolves;
            for (int i = 0; i < selected.Count; i++)
            {
                selected[i].CommandPatrol();
            }
        }

        public void CommandSelectedStop()
        {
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

        private void UpdateHoverPreview()
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                OnHoverContextChanged?.Invoke(ContextCommandPreview.Hidden);
                return;
            }

            Vector2 pointerPos = _inputService.PointerScreenPosition;
            Ray ray = _camera.ScreenPointToRay(pointerPos);
            if (!Physics.Raycast(ray, out RaycastHit hit, GameConstants.Physics.RaycastMaxDistance))
            {
                OnHoverContextChanged?.Invoke(ContextCommandPreview.Hidden);
                return;
            }

            bool hasSelection = _selectionService.SelectedCount > 0;

            AttackTargetView attackTarget = hit.collider.GetComponentInParent<AttackTargetView>();
            if (attackTarget != null && !attackTarget.IsDepleted)
            {
                int hp = Mathf.CeilToInt(attackTarget.CurrentHealth);
                int maxHp = Mathf.CeilToInt(attackTarget.MaxHealth);
                string label = hasSelection
                    ? $"Атака (ПКМ)  [{hp}/{maxHp} HP]"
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
                    ? $"Поедание (ПКМ)  [{hp}/{maxHp}]"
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
                OnHoverContextChanged?.Invoke(new ContextCommandPreview(true, "Перемещение (ПКМ / 2x Бег)", MoveColor, pointerPos));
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
            if (!Physics.Raycast(ray, out RaycastHit hit, GameConstants.Physics.RaycastMaxDistance))
            {
                return;
            }

            float now = Time.unscaledTime;
            bool isDoubleClickSprint = (now - _lastMoveCommandTime) <= DoubleClickWindowSeconds;
            _lastMoveCommandTime = isDoubleClickSprint ? -10f : now;

            AttackTargetView attackTarget = hit.collider.GetComponentInParent<AttackTargetView>();
            if (attackTarget != null && !attackTarget.IsDepleted)
            {
                IssueAttackOrder(selected, attackTarget, isDoubleClickSprint);
                _spawnerService.SpawnOrderMarker(attackTarget.Position);
                return;
            }

            ResourcePointView resourcePoint = hit.collider.GetComponentInParent<ResourcePointView>();
            if (resourcePoint != null && !resourcePoint.IsDepleted)
            {
                IssueEatOrder(selected, resourcePoint, isDoubleClickSprint);
                _spawnerService.SpawnOrderMarker(resourcePoint.Position);
                return;
            }

            IssueMoveOrder(selected, hit.point, isDoubleClickSprint);
            _spawnerService.SpawnOrderMarker(hit.point);
        }

        private void IssueMoveOrder(IReadOnlyList<WolfUnitFacade> wolves, Vector3 destination, bool isSprint)
        {
            _groupAgentsBuffer.Clear();
            for (int i = 0; i < wolves.Count; i++)
            {
                wolves[i].EnterMoveCommandState(destination, isSprint);
                _groupAgentsBuffer.Add(wolves[i].GroupAgent);
            }

            _objectsMover.MoveGroup(_groupAgentsBuffer, destination);
        }

        private void IssueAttackOrder(IReadOnlyList<WolfUnitFacade> wolves, AttackTargetView target, bool isSprint)
        {
            Algorithms.CalculateRingSlotsAroundTarget(
                target.Position,
                wolves.Count,
                target.InteractionRadius,
                _wolfConfig.Balance.RingSlotSpacing,
                _slotsBuffer);

            for (int i = 0; i < wolves.Count; i++)
            {
                wolves[i].CommandAttack(target, _slotsBuffer[i], isSprint);
            }
        }

        private void IssueEatOrder(IReadOnlyList<WolfUnitFacade> wolves, ResourcePointView resource, bool isSprint)
        {
            Algorithms.CalculateRingSlotsAroundTarget(
                resource.Position,
                wolves.Count,
                resource.InteractionRadius,
                _wolfConfig.Balance.RingSlotSpacing,
                _slotsBuffer);

            for (int i = 0; i < wolves.Count; i++)
            {
                wolves[i].CommandEat(resource, _slotsBuffer[i], isSprint);
            }
        }
    }
}
