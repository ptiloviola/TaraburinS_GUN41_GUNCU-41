using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class PlatoonMovementStrategy : IGroupMovementStrategy
    {
        private readonly List<MoveAgent> _moveAgentsBuffer = new List<MoveAgent>();
        private readonly List<Vector3> _destinationsBuffer = new List<Vector3>();

        public string DisplayName => "Взвод (Platoon)";
        public bool UsesChainStopping => false;

        public void CalculateDestinationSlots(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            Vector3? customForward,
            GroupMovementBalanceData balance,
            List<Vector3> results)
        {
            _moveAgentsBuffer.Clear();
            for (int i = 0; i < agents.Count; i++)
            {
                _moveAgentsBuffer.Add(agents[i].MoveAgent);
            }

            FormationMath.CalculatePlatoonDestinations(
                _moveAgentsBuffer,
                targetPoint,
                balance.MaxPlatoonOffsetRadius,
                results);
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
