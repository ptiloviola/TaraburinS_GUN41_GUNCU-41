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
        private int _lastBurgers = -1;
        private int _lastWhiteSheep = -1;
        private int _lastGreySheep = -1;
        private bool _lastAttackMoveArmed;
        private bool _lastAutoDespawnCorpses;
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
            _view.OnSpawnWhiteSheepClicked += HandleSpawnWhiteSheep;
            _view.OnSpawnGreySheepClicked += HandleSpawnGreySheep;
            _view.OnDismissSelectedClicked += HandleDismissSelected;
            _view.OnAssignPatrolClicked += HandleAssignPatrol;
            _view.OnCancelPatrolClicked += HandleCancelPatrol;
            _view.OnToggleCorpseDespawnClicked += HandleToggleCorpseDespawn;

            _view.SetHeader("WolfPack ECS (EcsProto + Tiled Flow Field)");
            _view.SetHint("ЛКМ/Рамка: выбор | Space: всех | Del: распустить | K: урон\nP/U: патруль/снять | ПКМ: приказы/флажки | F1-F5: оверлеи");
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
            _view.OnSpawnWhiteSheepClicked -= HandleSpawnWhiteSheep;
            _view.OnSpawnGreySheepClicked -= HandleSpawnGreySheep;
            _view.OnDismissSelectedClicked -= HandleDismissSelected;
            _view.OnAssignPatrolClicked -= HandleAssignPatrol;
            _view.OnCancelPatrolClicked -= HandleCancelPatrol;
            _view.OnToggleCorpseDespawnClicked -= HandleToggleCorpseDespawn;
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
            int burgers = _worldState.LairBurgers;
            int whiteSheep = _worldState.LairWhiteSheep;
            int greySheep = _worldState.LairGreySheep;
            bool attackMoveArmed = _worldState.IsAttackMoveArmed;
            EcsFormationType formation = _worldState.CurrentFormation;

            if (force || active != _lastActive || pooled != _lastPooled || selected != _lastSelected
                || enemies != _lastEnemies || foods != _lastFoods
                || burgers != _lastBurgers || whiteSheep != _lastWhiteSheep || greySheep != _lastGreySheep
                || attackMoveArmed != _lastAttackMoveArmed)
            {
                _lastActive = active;
                _lastPooled = pooled;
                _lastSelected = selected;
                _lastEnemies = enemies;
                _lastFoods = foods;
                _lastBurgers = burgers;
                _lastWhiteSheep = whiteSheep;
                _lastGreySheep = greySheep;
                _lastAttackMoveArmed = attackMoveArmed;
                string modeTag = attackMoveArmed ? " | [АТАКА-ХОД (F)]" : string.Empty;
                _view.SetStats(
                    $"Волки: {active} (пул: {pooled}) | Выбрано: {selected} | Охотники: {enemies}{modeTag}\n" +
                    $"Логово: Бургеры: {burgers} | Белые овцы: {whiteSheep} | Серые овцы: {greySheep}");
            }

            if (force || formation != _lastFormation)
            {
                _lastFormation = formation;
                _view.SetFormationLabel($"Строй: {EcsFormationLabels.GetDisplayName(formation)}");
            }

            bool autoDespawn = _worldState.AutoDespawnCorpsesToPool;
            if (force || autoDespawn != _lastAutoDespawnCorpses)
            {
                _lastAutoDespawnCorpses = autoDespawn;
                _view.SetCorpseDespawnLabel(autoDespawn ? "Трупы: в пул (8с)" : "Трупы: лежат");
            }
        }

        private void HandleSpawnRequested(int count) => _inputBuffer.EnqueueSpawnWolves(count);
        private void HandleResetClicked() => _inputBuffer.EnqueueResetPack();
        private void HandleCycleFormation() => _inputBuffer.EnqueueCycleFormation();
        private void HandleSelectAll() => _inputBuffer.EnqueueSelectAll();
        private void HandleSpawnEnemy() => _inputBuffer.EnqueueSpawnEnemy();
        private void HandleSpawnFood() => _inputBuffer.EnqueueSpawnFood();
        private void HandleSpawnWhiteSheep() => _inputBuffer.EnqueueSpawnWhiteSheep();
        private void HandleSpawnGreySheep() => _inputBuffer.EnqueueSpawnGreySheep();
        private void HandleDismissSelected() => _inputBuffer.EnqueueDismissSelected();
        private void HandleAssignPatrol() => _inputBuffer.EnqueueAssignPatrol();
        private void HandleCancelPatrol() => _inputBuffer.EnqueueCancelPatrol();
        private void HandleToggleCorpseDespawn()
        {
            _worldState.AutoDespawnCorpsesToPool = !_worldState.AutoDespawnCorpsesToPool;
            RefreshUi(force: true);
        }
    }
}
