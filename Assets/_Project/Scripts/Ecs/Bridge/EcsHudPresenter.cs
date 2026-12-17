using System;
using UnityEngine;
using WolfPack.UI.Views;
using Zenject;

namespace WolfPack.Ecs
{
    public sealed class EcsHudPresenter : IInitializable, ITickable, IDisposable
    {
        private const float RefreshIntervalSeconds = 0.15f;

        private readonly EcsHudView _view;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;

        private float _refreshTimer;
        private int _lastActive = -1;
        private int _lastPooled = -1;
        private int _lastSelected = -1;
        private int _lastEnemies = -1;
        private int _lastFoods = -1;
        private bool _lastAttackMoveArmed;
        private EcsFormationType _lastFormation = (EcsFormationType)(-1);

        public EcsHudPresenter(
            EcsHudView view,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState)
        {
            _view = view != null ? view : throw new ArgumentNullException(nameof(view));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
        }

        public void Initialize()
        {
            _view.OnSpawnRequested += HandleSpawnRequested;
            _view.OnResetPackClicked += HandleResetClicked;
            _view.OnCycleFormationClicked += HandleCycleFormation;
            _view.OnSelectAllClicked += HandleSelectAll;
            _view.OnSpawnEnemyClicked += HandleSpawnEnemy;
            _view.OnSpawnFoodClicked += HandleSpawnFood;
            _view.OnDismissSelectedClicked += HandleDismissSelected;

            _view.SetHeader("WolfPack ECS (EcsProto + Tiled Flow Field)");
            _view.SetHint("ЛКМ/Рамка: выбор | Space: всех | Del: распустить | K: тест урона\nПКМ: строй/атака/еда | F: атака-ход | F1-F4: оверлеи");
            RefreshUi(force: true);
        }

        public void Dispose()
        {
            _view.OnSpawnRequested -= HandleSpawnRequested;
            _view.OnResetPackClicked -= HandleResetClicked;
            _view.OnCycleFormationClicked -= HandleCycleFormation;
            _view.OnSelectAllClicked -= HandleSelectAll;
            _view.OnSpawnEnemyClicked -= HandleSpawnEnemy;
            _view.OnSpawnFoodClicked -= HandleSpawnFood;
            _view.OnDismissSelectedClicked -= HandleDismissSelected;
        }

        public void Tick()
        {
            _refreshTimer -= Time.unscaledDeltaTime;
            if (_refreshTimer <= 0f)
            {
                _refreshTimer = RefreshIntervalSeconds;
                RefreshUi(force: false);
            }
        }

        private void RefreshUi(bool force)
        {
            int active = _worldState.ActiveWolves;
            int pooled = _worldState.WolfViewPool.PooledCount;
            int selected = _worldState.SelectedWolves;
            int enemies = _worldState.ActiveEnemies;
            int foods = _worldState.ActiveFoods;
            bool attackMoveArmed = _worldState.IsAttackMoveArmed;
            EcsFormationType formation = _worldState.CurrentFormation;

            if (force || active != _lastActive || pooled != _lastPooled || selected != _lastSelected || enemies != _lastEnemies || foods != _lastFoods || attackMoveArmed != _lastAttackMoveArmed)
            {
                _lastActive = active;
                _lastPooled = pooled;
                _lastSelected = selected;
                _lastEnemies = enemies;
                _lastFoods = foods;
                _lastAttackMoveArmed = attackMoveArmed;
                string modeTag = attackMoveArmed ? " | [АТАКА-ХОД (F)]" : string.Empty;
                _view.SetStats($"Волки: {active} (пул: {pooled}) | Выбрано: {selected}\nОхотники: {enemies} | Еда: {foods}{modeTag}");
            }

            if (force || formation != _lastFormation)
            {
                _lastFormation = formation;
                _view.SetFormationLabel($"Строй: {EcsFormationLabels.GetDisplayName(formation)}");
            }
        }

        private void HandleSpawnRequested(int count) => _inputBuffer.EnqueueSpawnWolves(count);
        private void HandleResetClicked() => _inputBuffer.EnqueueResetPack();
        private void HandleCycleFormation() => _inputBuffer.EnqueueCycleFormation();
        private void HandleSelectAll() => _inputBuffer.EnqueueSelectAll();
        private void HandleSpawnEnemy() => _inputBuffer.EnqueueSpawnEnemy();
        private void HandleSpawnFood() => _inputBuffer.EnqueueSpawnFood();
        private void HandleDismissSelected() => _inputBuffer.EnqueueDismissSelected();
    }
}
