using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WolfPack.UI.Views
{
    public sealed class EcsHudView : MonoBehaviour
    {
        [SerializeField] private TMP_Text _headerText;
        [SerializeField] private TMP_Text _statsText;
        [SerializeField] private TMP_Text _formationButtonText;
        [SerializeField] private TMP_Text _hintText;
        [SerializeField] private Button _spawnOneButton;
        [SerializeField] private Button _spawnFiveButton;
        [SerializeField] private Button _spawnFiftyButton;
        [SerializeField] private Button _resetPackButton;
        [SerializeField] private Button _cycleFormationButton;
        [SerializeField] private Button _selectAllButton;
        [SerializeField] private Button _spawnEnemyButton;
        [SerializeField] private Button _spawnFoodButton;
        [SerializeField] private Button _spawnWhiteSheepButton;
        [SerializeField] private Button _spawnGreySheepButton;
        [SerializeField] private Button _dismissSelectedButton;
        [SerializeField] private Button _assignPatrolButton;
        [SerializeField] private Button _cancelPatrolButton;
        [SerializeField] private Button _toggleCorpseDespawnButton;
        [SerializeField] private TMP_Text _corpseDespawnButtonText;

        private string _lastStatsText = string.Empty;
        private string _lastFormationText = string.Empty;
        private string _lastCorpseDespawnText = string.Empty;

        public event Action<int> OnSpawnRequested;
        public event Action OnResetPackClicked;
        public event Action OnCycleFormationClicked;
        public event Action OnSelectAllClicked;
        public event Action OnSpawnEnemyClicked;
        public event Action OnSpawnFoodClicked;
        public event Action OnSpawnWhiteSheepClicked;
        public event Action OnSpawnGreySheepClicked;
        public event Action OnDismissSelectedClicked;
        public event Action OnAssignPatrolClicked;
        public event Action OnCancelPatrolClicked;
        public event Action OnToggleCorpseDespawnClicked;

        private void OnEnable()
        {
            if (_spawnOneButton != null) _spawnOneButton.onClick.AddListener(HandleSpawnOne);
            if (_spawnFiveButton != null) _spawnFiveButton.onClick.AddListener(HandleSpawnFive);
            if (_spawnFiftyButton != null) _spawnFiftyButton.onClick.AddListener(HandleSpawnFifty);
            if (_resetPackButton != null) _resetPackButton.onClick.AddListener(HandleResetPack);
            if (_cycleFormationButton != null) _cycleFormationButton.onClick.AddListener(HandleCycleFormation);
            if (_selectAllButton != null) _selectAllButton.onClick.AddListener(HandleSelectAll);
            if (_spawnEnemyButton != null) _spawnEnemyButton.onClick.AddListener(HandleSpawnEnemy);
            if (_spawnFoodButton != null) _spawnFoodButton.onClick.AddListener(HandleSpawnFood);
            if (_spawnWhiteSheepButton != null) _spawnWhiteSheepButton.onClick.AddListener(HandleSpawnWhiteSheep);
            if (_spawnGreySheepButton != null) _spawnGreySheepButton.onClick.AddListener(HandleSpawnGreySheep);
            if (_dismissSelectedButton != null) _dismissSelectedButton.onClick.AddListener(HandleDismissSelected);
            if (_assignPatrolButton != null) _assignPatrolButton.onClick.AddListener(HandleAssignPatrol);
            if (_cancelPatrolButton != null) _cancelPatrolButton.onClick.AddListener(HandleCancelPatrol);
            if (_toggleCorpseDespawnButton != null) _toggleCorpseDespawnButton.onClick.AddListener(HandleToggleCorpseDespawn);
        }

        private void OnDisable()
        {
            if (_spawnOneButton != null) _spawnOneButton.onClick.RemoveListener(HandleSpawnOne);
            if (_spawnFiveButton != null) _spawnFiveButton.onClick.RemoveListener(HandleSpawnFive);
            if (_spawnFiftyButton != null) _spawnFiftyButton.onClick.RemoveListener(HandleSpawnFifty);
            if (_resetPackButton != null) _resetPackButton.onClick.RemoveListener(HandleResetPack);
            if (_cycleFormationButton != null) _cycleFormationButton.onClick.RemoveListener(HandleCycleFormation);
            if (_selectAllButton != null) _selectAllButton.onClick.RemoveListener(HandleSelectAll);
            if (_spawnEnemyButton != null) _spawnEnemyButton.onClick.RemoveListener(HandleSpawnEnemy);
            if (_spawnFoodButton != null) _spawnFoodButton.onClick.RemoveListener(HandleSpawnFood);
            if (_spawnWhiteSheepButton != null) _spawnWhiteSheepButton.onClick.RemoveListener(HandleSpawnWhiteSheep);
            if (_spawnGreySheepButton != null) _spawnGreySheepButton.onClick.RemoveListener(HandleSpawnGreySheep);
            if (_dismissSelectedButton != null) _dismissSelectedButton.onClick.RemoveListener(HandleDismissSelected);
            if (_assignPatrolButton != null) _assignPatrolButton.onClick.RemoveListener(HandleAssignPatrol);
            if (_cancelPatrolButton != null) _cancelPatrolButton.onClick.RemoveListener(HandleCancelPatrol);
            if (_toggleCorpseDespawnButton != null) _toggleCorpseDespawnButton.onClick.RemoveListener(HandleToggleCorpseDespawn);
        }

        public void SetHeader(string text)
        {
            if (_headerText != null && _headerText.text != text)
            {
                _headerText.text = text;
            }
        }

        public void SetStats(string text)
        {
            if (_statsText != null && _lastStatsText != text)
            {
                _lastStatsText = text;
                _statsText.text = text;
            }
        }

        public void SetFormationLabel(string text)
        {
            if (_formationButtonText != null && _lastFormationText != text)
            {
                _lastFormationText = text;
                _formationButtonText.text = text;
            }
        }

        public void SetCorpseDespawnLabel(string text)
        {
            if (_corpseDespawnButtonText != null && _lastCorpseDespawnText != text)
            {
                _lastCorpseDespawnText = text;
                _corpseDespawnButtonText.text = text;
            }
        }

        public void SetHint(string text)
        {
            if (_hintText != null && _hintText.text != text)
            {
                _hintText.text = text;
            }
        }

        private void HandleSpawnOne() => OnSpawnRequested?.Invoke(1);
        private void HandleSpawnFive() => OnSpawnRequested?.Invoke(5);
        private void HandleSpawnFifty() => OnSpawnRequested?.Invoke(50);
        private void HandleResetPack() => OnResetPackClicked?.Invoke();
        private void HandleCycleFormation() => OnCycleFormationClicked?.Invoke();
        private void HandleSelectAll() => OnSelectAllClicked?.Invoke();
        private void HandleSpawnEnemy() => OnSpawnEnemyClicked?.Invoke();
        private void HandleSpawnFood() => OnSpawnFoodClicked?.Invoke();
        private void HandleSpawnWhiteSheep() => OnSpawnWhiteSheepClicked?.Invoke();
        private void HandleSpawnGreySheep() => OnSpawnGreySheepClicked?.Invoke();
        private void HandleDismissSelected() => OnDismissSelectedClicked?.Invoke();
        private void HandleAssignPatrol() => OnAssignPatrolClicked?.Invoke();
        private void HandleCancelPatrol() => OnCancelPatrolClicked?.Invoke();
        private void HandleToggleCorpseDespawn() => OnToggleCorpseDespawnClicked?.Invoke();
    }
}
