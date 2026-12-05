using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WolfPack.UI.Views
{
    public sealed class ControlHudView : MonoBehaviour
    {
        [Header("Status Labels")]
        [SerializeField] private TMP_Text _poolStatsText;
        [SerializeField] private TMP_Text _targetsStatsText;
        [SerializeField] private TMP_Text _selectedCountText;
        [SerializeField] private TMP_Text _movementModeText;

        [Header("Pool Controls")]
        [SerializeField] private Button _spawnOneButton;
        [SerializeField] private Button _spawnFiveButton;
        [SerializeField] private Button _despawnSelectedButton;
        [SerializeField] private Button _resetPackButton;
        [SerializeField] private Button _toggleCorpsesButton;
        [SerializeField] private TMP_Text _toggleCorpsesButtonText;

        [Header("World Targets Controls")]
        [SerializeField] private Button _spawnAttackTargetButton;
        [SerializeField] private Button _spawnResourcePointButton;

        [Header("Command Controls")]
        [SerializeField] private Button _toggleModeButton;
        [SerializeField] private Button _attackMoveButton;
        [SerializeField] private TMP_Text _attackMoveButtonText;
        [SerializeField] private Button _selectAllButton;
        [SerializeField] private Button _patrolButton;
        [SerializeField] private Button _stopButton;
        [SerializeField] private Button _balanceWindowButton;

        public event Action OnSpawnOneClicked;
        public event Action OnSpawnFiveClicked;
        public event Action OnDespawnSelectedClicked;
        public event Action OnResetPackClicked;
        public event Action OnToggleCorpsesClicked;
        public event Action OnSpawnAttackTargetClicked;
        public event Action OnSpawnResourcePointClicked;
        public event Action OnToggleModeClicked;
        public event Action OnAttackMoveClicked;
        public event Action OnSelectAllClicked;
        public event Action OnPatrolClicked;
        public event Action OnStopClicked;
        public event Action OnBalanceWindowClicked;

        private void OnEnable()
        {
            BindButton(_spawnOneButton, HandleSpawnOne);
            BindButton(_spawnFiveButton, HandleSpawnFive);
            BindButton(_despawnSelectedButton, HandleDespawnSelected);
            BindButton(_resetPackButton, HandleResetPack);
            BindButton(_toggleCorpsesButton, HandleToggleCorpses);
            BindButton(_spawnAttackTargetButton, HandleSpawnAttackTarget);
            BindButton(_spawnResourcePointButton, HandleSpawnResourcePoint);
            BindButton(_toggleModeButton, HandleToggleMode);
            BindButton(_attackMoveButton, HandleAttackMove);
            BindButton(_selectAllButton, HandleSelectAll);
            BindButton(_patrolButton, HandlePatrol);
            BindButton(_stopButton, HandleStop);
            BindButton(_balanceWindowButton, HandleBalanceWindow);
        }

        private void OnDisable()
        {
            UnbindButton(_spawnOneButton, HandleSpawnOne);
            UnbindButton(_spawnFiveButton, HandleSpawnFive);
            UnbindButton(_despawnSelectedButton, HandleDespawnSelected);
            UnbindButton(_resetPackButton, HandleResetPack);
            UnbindButton(_toggleCorpsesButton, HandleToggleCorpses);
            UnbindButton(_spawnAttackTargetButton, HandleSpawnAttackTarget);
            UnbindButton(_spawnResourcePointButton, HandleSpawnResourcePoint);
            UnbindButton(_toggleModeButton, HandleToggleMode);
            UnbindButton(_attackMoveButton, HandleAttackMove);
            UnbindButton(_selectAllButton, HandleSelectAll);
            UnbindButton(_patrolButton, HandlePatrol);
            UnbindButton(_stopButton, HandleStop);
            UnbindButton(_balanceWindowButton, HandleBalanceWindow);
        }

        public void SetPoolStats(int activeCount, int pooledCount)
        {
            if (_poolStatsText != null)
            {
                _poolStatsText.text = $"Волки (Пул): Активно {activeCount} | В пуле {pooledCount}";
            }
        }

        public void SetTargetsStats(int attackTargets, int resourcePoints)
        {
            if (_targetsStatsText != null)
            {
                _targetsStatsText.text = $"Объекты: Целей {attackTargets} | Еды {resourcePoints}";
            }
        }

        public void SetSelectedCount(int selectedCount)
        {
            if (_selectedCountText != null)
            {
                _selectedCountText.text = $"Выделено: {selectedCount}";
            }
        }

        public void SetMovementMode(string modeDisplayName)
        {
            if (_movementModeText != null)
            {
                _movementModeText.text = $"Формация: {modeDisplayName}";
            }
        }

        public void SetAttackMoveArmed(bool armed)
        {
            if (_attackMoveButtonText != null)
            {
                _attackMoveButtonText.text = armed ? "Attack-Move: АКТИВЕН (ПКМ)" : "Attack-Move (F)";
            }
        }

        public void SetCorpsesAsObstacles(bool keepAsObstacles)
        {
            if (_toggleCorpsesButtonText != null)
            {
                _toggleCorpsesButtonText.text = keepAsObstacles
                    ? "Трупы: ПРЕПЯТСТВИЯ (ВКЛ)"
                    : "Трупы: В пул (ВЫКЛ)";
            }
        }

        private void HandleSpawnOne() => OnSpawnOneClicked?.Invoke();
        private void HandleSpawnFive() => OnSpawnFiveClicked?.Invoke();
        private void HandleDespawnSelected() => OnDespawnSelectedClicked?.Invoke();
        private void HandleResetPack() => OnResetPackClicked?.Invoke();
        private void HandleToggleCorpses() => OnToggleCorpsesClicked?.Invoke();
        private void HandleSpawnAttackTarget() => OnSpawnAttackTargetClicked?.Invoke();
        private void HandleSpawnResourcePoint() => OnSpawnResourcePointClicked?.Invoke();
        private void HandleToggleMode() => OnToggleModeClicked?.Invoke();
        private void HandleAttackMove() => OnAttackMoveClicked?.Invoke();
        private void HandleSelectAll() => OnSelectAllClicked?.Invoke();
        private void HandlePatrol() => OnPatrolClicked?.Invoke();
        private void HandleStop() => OnStopClicked?.Invoke();
        private void HandleBalanceWindow() => OnBalanceWindowClicked?.Invoke();

        private static void BindButton(Button button, UnityEngine.Events.UnityAction action)
        {
            if (button != null)
            {
                button.onClick.AddListener(action);
            }
        }

        private static void UnbindButton(Button button, UnityEngine.Events.UnityAction action)
        {
            if (button != null)
            {
                button.onClick.RemoveListener(action);
            }
        }
    }
}
