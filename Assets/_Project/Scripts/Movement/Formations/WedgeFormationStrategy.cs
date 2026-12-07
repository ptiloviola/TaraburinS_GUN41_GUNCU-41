using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class WedgeFormationStrategy : IGroupMovementStrategy
    {
        private readonly List<MoveAgent> _moveAgentsBuffer = new List<MoveAgent>();
        private readonly List<MovingGroupAgent> _sortedAgentsBuffer = new List<MovingGroupAgent>();
        private readonly List<Vector3> _destinationsBuffer = new List<Vector3>();

        public string DisplayName => "Клин (Wedge)";
        public bool UsesChainStopping => false;

        public void CalculateDestinationSlots(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            Vector3? customForward,
            GroupMovementBalanceData balance,
            List<Vector3> results)
        {
            results.Clear();
            _moveAgentsBuffer.Clear();
            for (int i = 0; i < agents.Count; i++)
            {
                _moveAgentsBuffer.Add(agents[i].MoveAgent);
            }

            Vector3 centroid = FormationMath.CalculateGroupCentroid(_moveAgentsBuffer);
            Vector3 forward = ResolveForward(centroid, targetPoint, customForward);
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

                results.Add(NavMeshQueryHelper.SampleNavMeshOrFallback(targetPoint + localOffset, targetPoint));
            }
        }

        public void AssignDestinations(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            Vector3? customForward,
            GroupMovementBalanceData balance)
        {
            // Sort by Dominance descending so the Alpha wolf always leads the tip of the Wedge
            _sortedAgentsBuffer.Clear();
            for (int i = 0; i < agents.Count; i++)
            {
                _sortedAgentsBuffer.Add(agents[i]);
            }

            _sortedAgentsBuffer.Sort((a, b) => b.MoveAgent.Dominance.CompareTo(a.MoveAgent.Dominance));

            CalculateDestinationSlots(_sortedAgentsBuffer, targetPoint, customForward, balance, _destinationsBuffer);
            Vector3 centroid = FormationMath.CalculateGroupCentroid(_moveAgentsBuffer);

            for (int i = 0; i < _sortedAgentsBuffer.Count; i++)
            {
                MoveAgent moveAgent = _sortedAgentsBuffer[i].MoveAgent;
                Vector3 destination = _destinationsBuffer[i];

                if (NavMeshQueryHelper.TryCalculateCornerRoundedWaypoint(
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

        private static Vector3 ResolveForward(Vector3 centroid, Vector3 targetPoint, Vector3? customForward)
        {
            Vector3 dir = customForward ?? (targetPoint - centroid);
            dir.y = 0f;
            return dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
        }
    }
}
