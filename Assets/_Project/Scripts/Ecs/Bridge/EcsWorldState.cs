using System;
using UnityEngine;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    public sealed class EcsWorldState
    {
        private const int DefaultDeterministicSeed = 20261213;

        public ComponentPool<WolfEcsView> WolfViewPool { get; }
        public ComponentPool<OrderMarkerView> OrderMarkerPool { get; }
        public ComponentPool<AttackTargetView> AttackTargetPool { get; }
        public ComponentPool<ResourcePointView> ResourcePointPool { get; }
        public System.Random Rng { get; }
        public Vector3 SpawnCenter { get; }

        public WolfPackAspect ActiveAspect { get; set; }
        public EcsFormationType CurrentFormation { get; set; } = EcsFormationType.Swarm;
        public int ActiveWolves { get; set; }
        public int SelectedWolves { get; set; }
        public int ActiveEnemies { get; set; }
        public int ActiveFoods { get; set; }
        public bool IsAttackMoveArmed { get; set; }
        public int NextGroupId { get; set; } = 1;

        public EcsWorldState(
            ComponentPool<WolfEcsView> wolfViewPool,
            ComponentPool<OrderMarkerView> orderMarkerPool,
            ComponentPool<AttackTargetView> attackTargetPool,
            ComponentPool<ResourcePointView> resourcePointPool,
            Vector3 spawnCenter)
        {
            WolfViewPool = wolfViewPool ?? throw new ArgumentNullException(nameof(wolfViewPool));
            OrderMarkerPool = orderMarkerPool ?? throw new ArgumentNullException(nameof(orderMarkerPool));
            AttackTargetPool = attackTargetPool ?? throw new ArgumentNullException(nameof(attackTargetPool));
            ResourcePointPool = resourcePointPool ?? throw new ArgumentNullException(nameof(resourcePointPool));
            SpawnCenter = spawnCenter;
            Rng = new System.Random(DefaultDeterministicSeed);
        }

        public void SpawnOrderMarker(Vector3 worldPosition)
        {
            OrderMarkerView marker = OrderMarkerPool.Spawn(worldPosition + new Vector3(0f, 0.05f, 0f), Quaternion.identity);
            marker.Initialize(ReturnOrderMarker);
        }

        private void ReturnOrderMarker(OrderMarkerView marker)
        {
            if (marker != null)
            {
                OrderMarkerPool.Despawn(marker);
            }
        }
    }
}
