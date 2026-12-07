using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using Zenject;

namespace WolfPack.Movement
{
    public sealed class MovingGroupManager : MonoBehaviour, IFixedTickable
    {
        private readonly List<MovingGroup> _activeGroups = new List<MovingGroup>();
        private RuntimeBalanceService _balanceService;

        public int ActiveGroupsCount => _activeGroups.Count;

        [Inject]
        public void Construct(RuntimeBalanceService balanceService)
        {
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void AddGroup(IReadOnlyList<MovingGroupAgent> agents, bool useChainStopping)
        {
            if (agents == null || agents.Count == 0)
            {
                return;
            }

            if (_balanceService == null)
            {
                throw new InvalidOperationException($"{nameof(MovingGroupManager)} is not initialized with {nameof(RuntimeBalanceService)}.");
            }

            for (int i = 0; i < agents.Count; i++)
            {
                RemoveAgentFromAllGroups(agents[i]);
            }

            GroupMovementBalanceData balance = _balanceService.Group;
            MovingGroup group = new MovingGroup(
                agents,
                balance.ArrivalThreshold,
                balance.SwarmChainContactMultiplier,
                useChainStopping);

            if (!group.IsCompleted())
            {
                _activeGroups.Add(group);
            }
        }

        public void RemoveAgentFromAllGroups(MovingGroupAgent agent)
        {
            if (agent == null)
            {
                return;
            }

            for (int i = _activeGroups.Count - 1; i >= 0; i--)
            {
                _activeGroups[i].RemoveAgent(agent);
                if (_activeGroups[i].IsCompleted())
                {
                    _activeGroups.RemoveAt(i);
                }
            }

            agent.ResetGroupState();
        }

        public void FixedTick()
        {
            for (int i = _activeGroups.Count - 1; i >= 0; i--)
            {
                MovingGroup group = _activeGroups[i];
                group.Update();

                if (group.IsCompleted())
                {
                    _activeGroups.RemoveAt(i);
                }
            }
        }
    }
}
