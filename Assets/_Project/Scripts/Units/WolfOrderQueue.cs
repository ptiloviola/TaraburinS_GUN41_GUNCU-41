using System.Collections.Generic;
using UnityEngine;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units
{
    public sealed class WolfOrderQueue
    {
        private readonly Queue<WolfOrder> _orders = new Queue<WolfOrder>(8);
        private readonly List<WolfOrder> _tempBuffer = new List<WolfOrder>(8);

        public bool HasQueuedOrders => _orders.Count > 0;
        public int Count => _orders.Count;

        public void Clear()
        {
            _orders.Clear();
        }

        public void Enqueue(WolfOrder order)
        {
            _orders.Enqueue(order);
        }

        public bool TryDequeue(out WolfOrder order)
        {
            if (_orders.Count > 0)
            {
                order = _orders.Dequeue();
                return true;
            }

            order = default;
            return false;
        }

        public void Prepend(WolfOrder order)
        {
            // Push order to the front of the queue without heap allocation
            _tempBuffer.Clear();
            while (_orders.Count > 0)
            {
                _tempBuffer.Add(_orders.Dequeue());
            }

            _orders.Enqueue(order);
            for (int i = 0; i < _tempBuffer.Count; i++)
            {
                _orders.Enqueue(_tempBuffer[i]);
            }

            _tempBuffer.Clear();
        }

        public void CopyPlannedPathPoints(
            Vector3 currentPosition,
            InteractableTargetBase activeInteractionTarget,
            bool hasActiveDestination,
            Vector3 activeCommandTargetPosition,
            List<Vector3> results)
        {
            results.Clear();
            if (_orders.Count == 0)
            {
                return;
            }

            results.Add(currentPosition);

            if (activeInteractionTarget != null && !activeInteractionTarget.IsDepleted)
            {
                results.Add(activeInteractionTarget.Position);
            }
            else if (hasActiveDestination)
            {
                results.Add(activeCommandTargetPosition);
            }

            foreach (WolfOrder order in _orders)
            {
                if (order.Kind == WolfOrderKind.AttackTarget && order.AttackTarget != null)
                {
                    results.Add(order.AttackTarget.Position);
                }
                else if (order.Kind == WolfOrderKind.EatResource && order.ResourceTarget != null)
                {
                    results.Add(order.ResourceTarget.Position);
                }
                else
                {
                    results.Add(order.Position);
                }
            }
        }
    }
}
