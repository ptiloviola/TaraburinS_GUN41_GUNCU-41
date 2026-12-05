using System;
using System.Collections.Generic;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    public sealed class MovingGroup
    {
        private readonly List<MovingGroupAgent> _activeAgents = new List<MovingGroupAgent>();
        private readonly List<MovingGroupAgent> _completedAgents = new List<MovingGroupAgent>();
        private readonly float _arrivalThreshold;
        private readonly float _chainContactMultiplier;
        private readonly bool _useChainStopping;

        public MovingGroup(
            IReadOnlyList<MovingGroupAgent> agents,
            float arrivalThreshold,
            float chainContactMultiplier,
            bool useChainStopping)
        {
            if (agents == null)
            {
                throw new ArgumentNullException(nameof(agents));
            }

            _arrivalThreshold = arrivalThreshold;
            _chainContactMultiplier = chainContactMultiplier;
            _useChainStopping = useChainStopping;

            for (int i = 0; i < agents.Count; i++)
            {
                MovingGroupAgent agent = agents[i];
                if (agent == null)
                {
                    continue;
                }

                agent.BeginGroupMovement();
                _activeAgents.Add(agent);
            }
        }

        public bool IsCompleted()
        {
            return _activeAgents.Count == 0;
        }

        public bool RemoveAgent(MovingGroupAgent agent)
        {
            bool removedActive = _activeAgents.Remove(agent);
            bool removedCompleted = _completedAgents.Remove(agent);
            return removedActive || removedCompleted;
        }

        public void Update()
        {
            for (int i = _activeAgents.Count - 1; i >= 0; i--)
            {
                MovingGroupAgent agent = _activeAgents[i];
                if (agent == null || !agent.gameObject.activeInHierarchy)
                {
                    _activeAgents.RemoveAt(i);
                    continue;
                }

                agent.MoveAgent.TickWaypoints();

                bool reachedOwnTarget = agent.MoveAgent.HasReachedDestination(_arrivalThreshold);
                bool stoppedByChain = _useChainStopping && IsTouchingCompletedAgent(agent);

                if (reachedOwnTarget || stoppedByChain)
                {
                    _activeAgents.RemoveAt(i);
                    _completedAgents.Add(agent);
                    agent.CompleteGroupMovement();
                }
            }
        }

        private bool IsTouchingCompletedAgent(MovingGroupAgent activeAgent)
        {
            for (int i = 0; i < _completedAgents.Count; i++)
            {
                MovingGroupAgent completed = _completedAgents[i];
                if (completed == null || !completed.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (Algorithms.IsWithinChainStopDistance(
                        activeAgent.MoveAgent,
                        completed.MoveAgent,
                        _chainContactMultiplier)
                    && !NavMesh.Raycast(activeAgent.MoveAgent.Position, completed.MoveAgent.Position, out _, NavMesh.AllAreas))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
