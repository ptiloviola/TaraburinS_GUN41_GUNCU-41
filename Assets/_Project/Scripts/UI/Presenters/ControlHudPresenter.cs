using System;
using UnityEngine;
using WolfPack.Commands;
using WolfPack.Movement;
using WolfPack.UI.Views;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.UI.Presenters
{
    public sealed class ControlHudPresenter : IInitializable, IDisposable
    {
        private readonly ControlHudView _hudView;
        private readonly SelectionBoxView _selectionBoxView;
        private readonly ContextTooltipView _contextTooltipView;
        private readonly WolfSpawnerService _spawnerService;
        private readonly WorldTargetsSpawnerService _targetsSpawnerService;
        private readonly SelectionService _selectionService;
        private readonly ObjectsMover _objectsMover;
        private readonly UnitCommandService _commandService;

        public ControlHudPresenter(
            ControlHudView hudView,
            SelectionBoxView selectionBoxView,
            ContextTooltipView contextTooltipView,
            WolfSpawnerService spawnerService,
            WorldTargetsSpawnerService targetsSpawnerService,
            SelectionService selectionService,
            ObjectsMover objectsMover,
            UnitCommandService commandService)
        {
            _hudView = hudView != null ? hudView : throw new ArgumentNullException(nameof(hudView));
            _selectionBoxView = selectionBoxView != null ? selectionBoxView : throw new ArgumentNullException(nameof(selectionBoxView));
            _contextTooltipView = contextTooltipView != null ? contextTooltipView : throw new ArgumentNullException(nameof(contextTooltipView));
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
            _targetsSpawnerService = targetsSpawnerService ?? throw new ArgumentNullException(nameof(targetsSpawnerService));
            _selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
            _objectsMover = objectsMover ?? throw new ArgumentNullException(nameof(objectsMover));
            _commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));
        }

        public void Initialize()
        {
            _hudView.OnSpawnOneClicked += HandleSpawnOne;
            _hudView.OnSpawnFiveClicked += HandleSpawnFive;
            _hudView.OnDespawnSelectedClicked += HandleDespawnSelected;
            _hudView.OnResetPackClicked += HandleResetPack;
            _hudView.OnSpawnAttackTargetClicked += HandleSpawnAttackTarget;
            _hudView.OnSpawnResourcePointClicked += HandleSpawnResourcePoint;
            _hudView.OnToggleModeClicked += HandleToggleMode;
            _hudView.OnAttackMoveClicked += HandleAttackMove;
            _hudView.OnSelectAllClicked += HandleSelectAll;
            _hudView.OnPatrolClicked += HandlePatrol;
            _hudView.OnStopClicked += HandleStop;

            _spawnerService.OnPoolStatsChanged += HandlePoolStatsChanged;
            _targetsSpawnerService.OnTargetsCountChanged += HandleTargetsCountChanged;
            _selectionService.OnSelectionChanged += HandleSelectionChanged;
            _selectionService.OnSelectionBoxUpdated += HandleSelectionBoxUpdated;
            _objectsMover.OnMovementModeChanged += HandleMovementModeChanged;
            _commandService.OnHoverContextChanged += HandleHoverContextChanged;
            _commandService.OnAttackMoveArmedChanged += HandleAttackMoveArmedChanged;

            _hudView.SetPoolStats(_spawnerService.ActiveCount, _spawnerService.PooledCount);
            _hudView.SetTargetsStats(_targetsSpawnerService.ActiveAttackTargets, _targetsSpawnerService.ActiveResourcePoints);
            _hudView.SetSelectedCount(_selectionService.SelectedCount);
            _hudView.SetMovementMode(_objectsMover.ActiveStrategy.DisplayName);
            _hudView.SetAttackMoveArmed(_commandService.IsAttackMoveArmed);
        }

        public void Dispose()
        {
            _hudView.OnSpawnOneClicked -= HandleSpawnOne;
            _hudView.OnSpawnFiveClicked -= HandleSpawnFive;
            _hudView.OnDespawnSelectedClicked -= HandleDespawnSelected;
            _hudView.OnResetPackClicked -= HandleResetPack;
            _hudView.OnSpawnAttackTargetClicked -= HandleSpawnAttackTarget;
            _hudView.OnSpawnResourcePointClicked -= HandleSpawnResourcePoint;
            _hudView.OnToggleModeClicked -= HandleToggleMode;
            _hudView.OnAttackMoveClicked -= HandleAttackMove;
            _hudView.OnSelectAllClicked -= HandleSelectAll;
            _hudView.OnPatrolClicked -= HandlePatrol;
            _hudView.OnStopClicked -= HandleStop;

            _spawnerService.OnPoolStatsChanged -= HandlePoolStatsChanged;
            _targetsSpawnerService.OnTargetsCountChanged -= HandleTargetsCountChanged;
            _selectionService.OnSelectionChanged -= HandleSelectionChanged;
            _selectionService.OnSelectionBoxUpdated -= HandleSelectionBoxUpdated;
            _objectsMover.OnMovementModeChanged -= HandleMovementModeChanged;
            _commandService.OnHoverContextChanged -= HandleHoverContextChanged;
            _commandService.OnAttackMoveArmedChanged -= HandleAttackMoveArmedChanged;
        }

        private void HandleSpawnOne() => _spawnerService.SpawnWolves(1);
        private void HandleSpawnFive() => _spawnerService.SpawnWolves(5);
        private void HandleDespawnSelected() => _commandService.DespawnSelected();
        private void HandleResetPack() => _spawnerService.ResetPack();
        private void HandleSpawnAttackTarget() => _targetsSpawnerService.SpawnRandomAttackTarget();
        private void HandleSpawnResourcePoint() => _targetsSpawnerService.SpawnRandomResourcePoint();
        private void HandleToggleMode() => _objectsMover.CycleMovementStrategy();
        private void HandleAttackMove() => _commandService.ToggleAttackMoveArmed();
        private void HandleSelectAll() => _selectionService.SelectAll();
        private void HandlePatrol() => _commandService.CommandSelectedPatrol();
        private void HandleStop() => _commandService.CommandSelectedStop();

        private void HandlePoolStatsChanged(int active, int pooled) => _hudView.SetPoolStats(active, pooled);
        private void HandleTargetsCountChanged(int attackCount, int resourceCount) => _hudView.SetTargetsStats(attackCount, resourceCount);
        private void HandleSelectionChanged(int selectedCount) => _hudView.SetSelectedCount(selectedCount);
        private void HandleSelectionBoxUpdated(bool visible, Rect rect) => _selectionBoxView.SetBox(visible, rect);
        private void HandleMovementModeChanged(string modeName) => _hudView.SetMovementMode(modeName);
        private void HandleHoverContextChanged(ContextCommandPreview preview) => _contextTooltipView.SetPreview(preview);
        private void HandleAttackMoveArmedChanged(bool armed) => _hudView.SetAttackMoveArmed(armed);
    }
}
