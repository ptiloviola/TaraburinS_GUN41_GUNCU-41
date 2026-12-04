using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class WedgeFormationStrategy : IGroupMovementStrategy
    {
        private readonly List<MoveAgent> _moveAgentsBuffer = new List<MoveAgent>();

        public string DisplayName => "Клин (Wedge)";
        public bool UsesChainStopping => false;

        public void AssignDestinations(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            GroupMovementBalanceData balance)
        {
            _moveAgentsBuffer.Clear();
            for (int i = 0; i < agents.Count; i++)
            {
                _moveAgentsBuffer.Add(agents[i].MoveAgent);
            }

            Vector3 centroid = Algorithms.CalculateGroupCentroid(_moveAgentsBuffer);
            Vector3 forward = targetPoint - centroid;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

            float spacing = Mathf.Max(1.2f, balance.FormationUnitSpacing);

            for (int i = 0; i < agents.Count; i++)
            {
                Vector3 localOffset;
                if (i == 0)
                {
                    localOffset = Vector3.zero;
                }
                else
                {
                    int rank = (i + 1) / 2;
                    float side = (i % 2 == 1) ? -1f : 1f;
                    localOffset = -forward * (rank * spacing * 0.9f) + right * (side * rank * spacing * 0.75f);
                }

                Vector3 destination = Algorithms.SampleNavMeshOrFallback(targetPoint + localOffset, targetPoint);
                MoveAgent moveAgent = agents[i].MoveAgent;

                if (Algorithms.TryCalculateCornerRoundedWaypoint(
                        moveAgent.Position,
                        centroid,
                        destination,
                        balance.CornerRoundingOffset,
                        out Vector3 roundedWaypoint))
                {
                    moveAgent.SetDestinationWithCornerWaypoint(
                        roundedWaypoint,
                        destination,
                        balance.CornerWaypointReachDistance);
                }
                else
                {
                    moveAgent.SetDestination(destination);
                }
            }
        }
    }
}
