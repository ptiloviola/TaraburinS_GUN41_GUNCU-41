using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public interface IGroupMovementStrategy
    {
        string DisplayName { get; }
        bool UsesChainStopping { get; }

        void AssignDestinations(
            IReadOnlyList<MovingGroupAgent> agents,
            Vector3 targetPoint,
            GroupMovementBalanceData balance);
    }
}
