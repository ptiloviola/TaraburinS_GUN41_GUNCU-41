using System;
using UnityEngine;
using WolfPack.Infrastructure.Pooling;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;
using Zenject;

namespace WolfPack.Commands
{
    public sealed class OrderMarkerService : IInitializable
    {
        private const float MarkerGroundHeightOffset = 0.08f;

        private readonly ComponentPool<OrderMarkerView> _markerPool;
        private readonly PackSpawnSettings _spawnSettings;
        private readonly Action<OrderMarkerView> _returnMarkerHandler;

        public OrderMarkerService(ComponentPool<OrderMarkerView> markerPool, PackSpawnSettings spawnSettings)
        {
            _markerPool = markerPool ?? throw new ArgumentNullException(nameof(markerPool));
            _spawnSettings = spawnSettings != null ? spawnSettings : throw new ArgumentNullException(nameof(spawnSettings));
            _returnMarkerHandler = ReturnMarkerToPool;
        }

        public void Initialize()
        {
            _markerPool.Prewarm(_spawnSettings.Balance.MarkerPrewarmCount);
        }

        public void SpawnOrderMarker(Vector3 worldPosition)
        {
            Vector3 markerPos = worldPosition + Vector3.up * MarkerGroundHeightOffset;
            OrderMarkerView marker = _markerPool.Spawn(markerPos, Quaternion.identity);
            marker.Initialize(_returnMarkerHandler);
        }

        private void ReturnMarkerToPool(OrderMarkerView marker)
        {
            _markerPool.Despawn(marker);
        }
    }
}
