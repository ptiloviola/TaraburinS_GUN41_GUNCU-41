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
            Algorithms.CalculatePlatoonDestinations(
                _moveAgentsBuffer,
                targetPoint,
                balance.MaxPlatoonOffsetRadius,
                _destinationsBuffer);

            for (int i = 0; i < agents.Count; i++)
            {
                MoveAgent moveAgent = agents[i].MoveAgent;
                Vector3 destination = _destinationsBuffer[i];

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
