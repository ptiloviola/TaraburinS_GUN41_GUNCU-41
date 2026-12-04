using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public interface IGroupMovementStrategy
    {
        string DisplayName { get; }
        bool UsesChainStopping { get; }

        void CalculateDestinationSlots(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            Vector3? customForward,
            GroupMovementBalanceData balance,
            List<Vector3> results);

        void AssignDestinations(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            Vector3? customForward,
            GroupMovementBalanceData balance);
    }
}
