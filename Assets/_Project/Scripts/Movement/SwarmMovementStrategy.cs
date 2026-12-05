using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class SwarmMovementStrategy : IGroupMovementStrategy
    {
        private readonly List<MoveAgent> _moveAgentsBuffer = new List<MoveAgent>();

        public string DisplayName => "Рой (Swarm)";
        public bool UsesChainStopping => true;

        public void CalculateDestinationSlots(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            Vector3? customForward,
            GroupMovementBalanceData balance,
            List<Vector3> results)
        {
            results.Clear();
            Vector3 snapped = Algorithms.SampleNavMeshOrFallback(targetPoint, targetPoint);
            if (agents.Count == 1)
            {
                results.Add(snapped);
                return;
            }

            Algorithms.CalculateRingSlotsAroundTarget(
                snapped,
                agents.Count,
                1.2f,
                Mathf.Max(1.3f, balance.FormationUnitSpacing * 0.8f),
                results);
        }

        public void AssignDestinations(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            Vector3? customForward,
            GroupMovementBalanceData balance)
        {
            _moveAgentsBuffer.Clear();
            for (int i = 0; i < agents.Count; i++)
            {
                _moveAgentsBuffer.Add(agents[i].MoveAgent);
            }

            Vector3 centroid = Algorithms.CalculateGroupCentroid(_moveAgentsBuffer);
            Vector3 snappedTarget = Algorithms.SampleNavMeshOrFallback(targetPoint, targetPoint);

            for (int i = 0; i < agents.Count; i++)
            {
                MoveAgent moveAgent = agents[i].MoveAgent;

                if (Algorithms.TryCalculateCornerRoundedWaypoint(
                        moveAgent.Position,
                        centroid,
                        snappedTarget,
                        balance.CornerRoundingOffset,
                        out Vector3 roundedWaypoint))
                {
                    moveAgent.SetDestinationWithCornerWaypoint(
                        roundedWaypoint,
                        snappedTarget,
                        balance.CornerWaypointReachDistance);
                }
                else if (Algorithms.TryCalculateObstacleDetour(
                             moveAgent.Position,
                             snappedTarget,
                             balance.ObstacleProbeDistance,
                             balance.ObstacleDetourOffset,
                             out Vector3 detourPoint))
                {
                    moveAgent.SetDestinationWithCornerWaypoint(
                        detourPoint,
                        snappedTarget,
                        balance.CornerWaypointReachDistance);
                }
                else
                {
                    moveAgent.SetDestination(snappedTarget);
                }
            }
        }
    }
}
