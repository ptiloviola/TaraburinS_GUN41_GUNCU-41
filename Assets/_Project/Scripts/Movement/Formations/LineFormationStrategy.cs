using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class LineFormationStrategy : IGroupMovementStrategy
    {
        private readonly List<MoveAgent> _moveAgentsBuffer = new List<MoveAgent>();
        private readonly List<Vector3> _destinationsBuffer = new List<Vector3>();

        public string DisplayName => "Шеренга (Line)";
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
            Vector3 forward = customForward ?? (targetPoint - centroid);
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

            float spacing = Mathf.Max(1.2f, balance.FormationUnitSpacing);
            float halfSpan = (agents.Count - 1) * 0.5f;

            for (int i = 0; i < agents.Count; i++)
            {
                float lateral = (i - halfSpan) * spacing;
                results.Add(NavMeshQueryHelper.SampleNavMeshOrFallback(targetPoint + right * lateral, targetPoint));
            }
        }

        public void AssignDestinations(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            Vector3? customForward,
            GroupMovementBalanceData balance)
        {
            CalculateDestinationSlots(agents, targetPoint, customForward, balance, _destinationsBuffer);
            Vector3 centroid = FormationMath.CalculateGroupCentroid(_moveAgentsBuffer);

            for (int i = 0; i < agents.Count; i++)
            {
                MoveAgent moveAgent = agents[i].MoveAgent;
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
    }
}
