using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Balance;

namespace WolfPack.Movement
{
    public sealed class ObjectsMover
    {
        private readonly MovingGroupManager _groupManager;
        private readonly RuntimeBalanceService _balanceService;
        private readonly IReadOnlyList<IGroupMovementStrategy> _strategies;
        private int _activeStrategyIndex;

        public event Action<string> OnMovementModeChanged;

        public IGroupMovementStrategy ActiveStrategy => _strategies[_activeStrategyIndex];

        public ObjectsMover(
            MovingGroupManager groupManager,
            RuntimeBalanceService balanceService,
            IReadOnlyList<IGroupMovementStrategy> strategies)
        {
            _groupManager = groupManager != null ? groupManager : throw new ArgumentNullException(nameof(groupManager));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));

            if (strategies == null || strategies.Count == 0)
            {
                throw new ArgumentException("At least one movement strategy must be registered.", nameof(strategies));
            }

            _strategies = strategies;
            _activeStrategyIndex = 0;
        }

        public void CalculatePreviewSlots(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 destination,
            Vector3? customForward,
            List<Vector3> results)
        {
            results.Clear();
            if (agents == null || agents.Count == 0)
            {
                return;
            }

            ActiveStrategy.CalculateDestinationSlots(agents, destination, customForward, _balanceService.Group, results);
        }

        public void MoveGroup(IReadOnlyList<MovingGroupAgent> agents, Vector3 destination, Vector3? customForward = null)
        {
            if (agents == null || agents.Count == 0)
            {
                return;
            }

            IGroupMovementStrategy strategy = ActiveStrategy;
            strategy.AssignDestinations(agents, destination, customForward, _balanceService.Group);
            _groupManager.AddGroup(agents, strategy.UsesChainStopping);
        }

        public void CancelAgentMovement(MovingGroupAgent agent)
        {
            if (agent == null)
            {
                return;
            }

            _groupManager.RemoveAgentFromAllGroups(agent);
            agent.MoveAgent.Stop();
        }

        public void CycleMovementStrategy()
        {
            _activeStrategyIndex = (_activeStrategyIndex + 1) % _strategies.Count;
            OnMovementModeChanged?.Invoke(ActiveStrategy.DisplayName);
        }
    }
}
