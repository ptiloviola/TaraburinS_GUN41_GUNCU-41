using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    public sealed class MovingGroup
    {
        private readonly List<MovingGroupAgent> _activeAgents = new List<MovingGroupAgent>();
        private readonly List<MovingGroupAgent> _completedAgents = new List<MovingGroupAgent>();
        private readonly float _arrivalThreshold;
        private readonly float _chainContactMultiplier;
        private readonly float _maxChainStopGoalRadius;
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

            // Cap chain-stopping to a bounded pack cluster radius around the goal so a single early arrival
            // can never cascade-cancel orders of trailing wolves 10..25m away or outside a maze entrance.
            _maxChainStopGoalRadius = Mathf.Clamp(2.6f + Mathf.Sqrt(_activeAgents.Count) * 1.15f, 3.8f, 8.8f);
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
            MoveAgent activeMove = activeAgent.MoveAgent;
            if (activeMove.HasIntermediateWaypoint
                || activeMove.DistanceToGoal > _maxChainStopGoalRadius
                || activeMove.NavMeshRemainingDistance > _maxChainStopGoalRadius * 1.25f)
            {
                return false;
            }

            for (int i = 0; i < _completedAgents.Count; i++)
            {
                MovingGroupAgent completed = _completedAgents[i];
                if (completed == null || !completed.gameObject.activeInHierarchy)
                {
                    continue;
                }

                MoveAgent completedMove = completed.MoveAgent;
                if (completedMove.DistanceToGoal > _maxChainStopGoalRadius)
                {
                    continue;
                }

                if (Algorithms.IsWithinChainStopDistance(
                        activeMove,
                        completedMove,
                        _chainContactMultiplier)
                    && !NavMesh.Raycast(activeMove.Position, completedMove.Position, out _, NavMesh.AllAreas))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
