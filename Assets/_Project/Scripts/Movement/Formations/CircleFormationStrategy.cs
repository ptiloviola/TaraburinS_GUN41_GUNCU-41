using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class CircleFormationStrategy : IGroupMovementStrategy
    {
        private readonly List<MoveAgent> _moveAgentsBuffer = new List<MoveAgent>();
        private readonly List<Vector3> _slotsBuffer = new List<Vector3>();

        public string DisplayName => "Круг (Circle)";
        public bool UsesChainStopping => false;

        public void CalculateDestinationSlots(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            Vector3? customForward,
            GroupMovementBalanceData balance,
            List<Vector3> results)
        {
            FormationMath.CalculateRingSlotsAroundTarget(
                targetPoint,
                agents.Count,
                Mathf.Max(1.8f, balance.CircleFormationBaseRadius),
                Mathf.Max(1.4f, balance.FormationUnitSpacing),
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

            Vector3 centroid = FormationMath.CalculateGroupCentroid(_moveAgentsBuffer);
            CalculateDestinationSlots(agents, targetPoint, customForward, balance, _slotsBuffer);

            for (int i = 0; i < agents.Count; i++)
            {
                MoveAgent moveAgent = agents[i].MoveAgent;
                Vector3 destination = _slotsBuffer[i];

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
