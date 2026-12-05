using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public sealed class SpatialHashGrid
    {
        private readonly Dictionary<long, List<int>> _cells = new Dictionary<long, List<int>>(64);
        private readonly Stack<List<int>> _listPool = new Stack<List<int>>(64);
        private readonly List<long> _activeKeys = new List<long>(64);
        private float _inverseCellSize = 1f / 3f;

        public void SetCellSize(float cellSize)
        {
            float safeSize = Mathf.Max(0.5f, cellSize);
            _inverseCellSize = 1f / safeSize;
        }

        public void Clear()
        {
            for (int i = 0; i < _activeKeys.Count; i++)
            {
                long key = _activeKeys[i];
                if (_cells.TryGetValue(key, out List<int> list))
                {
                    list.Clear();
                    _listPool.Push(list);
                }
            }

            _cells.Clear();
            _activeKeys.Clear();
        }

        public void Insert(int agentIndex, Vector3 worldPosition)
        {
            int cx = Mathf.FloorToInt(worldPosition.x * _inverseCellSize);
            int cz = Mathf.FloorToInt(worldPosition.z * _inverseCellSize);
            long key = PackCellKey(cx, cz);

            if (!_cells.TryGetValue(key, out List<int> list))
            {
                list = _listPool.Count > 0 ? _listPool.Pop() : new List<int>(8);
                _cells[key] = list;
                _activeKeys.Add(key);
            }

            list.Add(agentIndex);
        }

        public void QueryNeighbors(Vector3 worldPosition, float radius, List<int> results)
        {
            results.Clear();
            int minX = Mathf.FloorToInt((worldPosition.x - radius) * _inverseCellSize);
            int maxX = Mathf.FloorToInt((worldPosition.x + radius) * _inverseCellSize);
            int minZ = Mathf.FloorToInt((worldPosition.z - radius) * _inverseCellSize);
            int maxZ = Mathf.FloorToInt((worldPosition.z + radius) * _inverseCellSize);

            for (int cx = minX; cx <= maxX; cx++)
            {
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    long key = PackCellKey(cx, cz);
                    if (_cells.TryGetValue(key, out List<int> cellList))
                    {
                        for (int i = 0; i < cellList.Count; i++)
                        {
                            results.Add(cellList[i]);
                        }
                    }
                }
            }
        }

        private static long PackCellKey(int cx, int cz)
        {
            return ((long)cx << 32) | (uint)cz;
        }
    }
}
