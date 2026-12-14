using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Ecs
{
    public sealed class PathCornerArrayPool
    {
        public const int MaxCornersPerEntity = 32;

        private readonly Stack<Vector3[]> _pool = new Stack<Vector3[]>(600);

        public void Prewarm(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _pool.Push(new Vector3[MaxCornersPerEntity]);
            }
        }

        public Vector3[] Rent()
        {
            return _pool.Count > 0 ? _pool.Pop() : new Vector3[MaxCornersPerEntity];
        }

        public void Return(Vector3[] buffer)
        {
            if (buffer != null)
            {
                _pool.Push(buffer);
            }
        }
    }
}
