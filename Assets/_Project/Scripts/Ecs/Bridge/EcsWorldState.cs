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
        public ComponentPool<SheepEcsView> WhiteSheepPool { get; }
        public ComponentPool<SheepEcsView> GreySheepPool { get; }
        public System.Random Rng { get; }
        public Vector3 SpawnCenter { get; }
        public Vector3 LairPosition { get; }
        public LairCounterView LairCounterView { get; }
        public Vector3[] HunterPortalPositions { get; }
        public Vector3[] PatrolWaypoints { get; }
        public int PatrolWaypointsRevision { get; set; } = 1;

        public WolfPackAspect ActiveAspect { get; set; }
        public EcsFormationType CurrentFormation { get; set; } = EcsFormationType.Swarm;
        public int ActiveWolves { get; set; }
        public int SelectedWolves { get; set; }
        public int ActiveEnemies { get; set; }
        public int ActiveFoods { get; set; }
        public int LairBurgers { get; set; }
        public int LairWhiteSheep { get; set; }
        public int LairGreySheep { get; set; }
        public bool AutoDespawnCorpsesToPool { get; set; }
        public bool IsAttackMoveArmed { get; set; }
        public int NextGroupId { get; set; } = 1;

        public EcsWorldState(
            ComponentPool<WolfEcsView> wolfViewPool,
            ComponentPool<OrderMarkerView> orderMarkerPool,
            ComponentPool<AttackTargetView> attackTargetPool,
            ComponentPool<ResourcePointView> resourcePointPool,
            ComponentPool<SheepEcsView> whiteSheepPool,
            ComponentPool<SheepEcsView> greySheepPool,
            Vector3 spawnCenter,
            Vector3 lairPosition,
            Vector3[] hunterPortalPositions,
            Vector3[] patrolWaypoints = null,
            LairCounterView lairCounterView = null)
        {
            WolfViewPool = wolfViewPool ?? throw new ArgumentNullException(nameof(wolfViewPool));
            OrderMarkerPool = orderMarkerPool ?? throw new ArgumentNullException(nameof(orderMarkerPool));
            AttackTargetPool = attackTargetPool ?? throw new ArgumentNullException(nameof(attackTargetPool));
            ResourcePointPool = resourcePointPool ?? throw new ArgumentNullException(nameof(resourcePointPool));
            WhiteSheepPool = whiteSheepPool ?? throw new ArgumentNullException(nameof(whiteSheepPool));
            GreySheepPool = greySheepPool ?? throw new ArgumentNullException(nameof(greySheepPool));
            SpawnCenter = spawnCenter;
            LairPosition = lairPosition;
            LairCounterView = lairCounterView;
            HunterPortalPositions = hunterPortalPositions != null && hunterPortalPositions.Length > 0
                ? hunterPortalPositions
                : new[] { new Vector3(36f, 0f, 44f) };
            PatrolWaypoints = patrolWaypoints != null && patrolWaypoints.Length > 0
                ? patrolWaypoints
                : new[]
                {
                    new Vector3(-34f, 0f, -26f),
                    new Vector3(-38f, 0f, 34f),
                    new Vector3(0f, 0f, 42f),
                    new Vector3(38f, 0f, 20f),
                    new Vector3(34f, 0f, -34f)
                };
            Rng = new System.Random(DefaultDeterministicSeed);
        }

        public void DespawnResourceView(ResourcePointView view, ResourceType type)
        {
            if (view == null)
            {
                return;
            }

            if (type == ResourceType.WhiteSheep && view is SheepEcsView whiteSheep)
            {
                WhiteSheepPool.Despawn(whiteSheep);
                return;
            }

            if (type == ResourceType.GreySheep && view is SheepEcsView greySheep)
            {
                GreySheepPool.Despawn(greySheep);
                return;
            }

            ResourcePointPool.Despawn(view);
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
