using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Commands
{
    public sealed class PackOrderDispatcher
    {
        private readonly ObjectsMover _objectsMover;
        private readonly RuntimeBalanceService _balanceService;
        private readonly List<MovingGroupAgent> _groupAgentsBuffer = new List<MovingGroupAgent>(64);
        private readonly List<Vector3> _slotsBuffer = new List<Vector3>(64);
        private readonly List<WolfUnitFacade> _sortedWolvesBuffer = new List<WolfUnitFacade>(64);

        public PackOrderDispatcher(ObjectsMover objectsMover, RuntimeBalanceService balanceService)
        {
            _objectsMover = objectsMover ?? throw new ArgumentNullException(nameof(objectsMover));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void IssueMoveOrder(
            IReadOnlyList<WolfUnitFacade> wolves,
            Vector3 destination,
            bool isSprint,
            bool isAttackMove,
            bool queueOrder,
            Vector3? customForward)
        {
            if (wolves == null || wolves.Count == 0)
            {
                return;
            }

            if (queueOrder)
            {
                WolfOrder queuedOrder = isAttackMove
                    ? WolfOrder.AttackMove(destination, isSprint)
                    : WolfOrder.Move(destination, isSprint);

                for (int i = 0; i < wolves.Count; i++)
                {
                    wolves[i].EnqueueOrder(queuedOrder);
                }

                return;
            }

            _groupAgentsBuffer.Clear();
            for (int i = 0; i < wolves.Count; i++)
            {
                wolves[i].ClearOrderQueue();
                wolves[i].EnterMoveCommandState(destination, isSprint, isAttackMove);
                _groupAgentsBuffer.Add(wolves[i].GroupAgent);
            }

            _objectsMover.MoveGroup(_groupAgentsBuffer, destination, customForward);
        }

        public void IssueAttackOrder(
            IReadOnlyList<WolfUnitFacade> wolves,
            AttackTargetView target,
            bool isSprint,
            bool queueOrder)
        {
            if (wolves == null || wolves.Count == 0 || target == null)
            {
                return;
            }

            // Closest wolves seize the front contact arc while trailing wolves sweep around the flanks
            SortByDistanceToTarget(wolves, target.Position);
            Vector3 packCentroid = ComputeWolvesCentroid(_sortedWolvesBuffer);

            FormationMath.CalculateRingSlotsAroundTarget(
                target.Position,
                _sortedWolvesBuffer.Count,
                target.InteractionRadius,
                _balanceService.Wolf.RingSlotSpacing,
                _slotsBuffer,
                packCentroid);

            for (int i = 0; i < _sortedWolvesBuffer.Count; i++)
            {
                if (queueOrder)
                {
                    _sortedWolvesBuffer[i].EnqueueOrder(WolfOrder.Attack(target, _slotsBuffer[i], isSprint));
                }
                else
                {
                    _sortedWolvesBuffer[i].ClearOrderQueue();
                    _sortedWolvesBuffer[i].CommandAttack(target, _slotsBuffer[i], isSprint);
                }
            }
        }

        public void IssueEatOrder(
            IReadOnlyList<WolfUnitFacade> wolves,
            ResourcePointView resource,
            bool isSprint,
            bool queueOrder)
        {
            if (wolves == null || wolves.Count == 0 || resource == null)
            {
                return;
            }

            SortByDistanceToTarget(wolves, resource.Position);
            Vector3 packCentroid = ComputeWolvesCentroid(_sortedWolvesBuffer);

            FormationMath.CalculateRingSlotsAroundTarget(
                resource.Position,
                _sortedWolvesBuffer.Count,
                resource.InteractionRadius,
                _balanceService.Wolf.RingSlotSpacing,
                _slotsBuffer,
                packCentroid);

            for (int i = 0; i < _sortedWolvesBuffer.Count; i++)
            {
                if (queueOrder)
                {
                    _sortedWolvesBuffer[i].EnqueueOrder(WolfOrder.Eat(resource, _slotsBuffer[i], isSprint));
                }
                else
                {
                    _sortedWolvesBuffer[i].ClearOrderQueue();
                    _sortedWolvesBuffer[i].CommandEat(resource, _slotsBuffer[i], isSprint);
                }
            }
        }

        public void CalculateFormationPreview(
            IReadOnlyList<WolfUnitFacade> wolves,
            Vector3 anchor,
            Vector3? customForward,
            List<Vector3> results)
        {
            _groupAgentsBuffer.Clear();
            for (int i = 0; i < wolves.Count; i++)
            {
                _groupAgentsBuffer.Add(wolves[i].GroupAgent);
            }

            _objectsMover.CalculatePreviewSlots(_groupAgentsBuffer, anchor, customForward, results);
        }

        private void SortByDistanceToTarget(IReadOnlyList<WolfUnitFacade> wolves, Vector3 targetPosition)
        {
            _sortedWolvesBuffer.Clear();
            for (int i = 0; i < wolves.Count; i++)
            {
                _sortedWolvesBuffer.Add(wolves[i]);
            }

            _sortedWolvesBuffer.Sort((a, b) =>
            {
                Vector3 da = a.Position - targetPosition;
                da.y = 0f;
                Vector3 db = b.Position - targetPosition;
                db.y = 0f;
                return da.sqrMagnitude.CompareTo(db.sqrMagnitude);
            });
        }

        private static Vector3 ComputeWolvesCentroid(List<WolfUnitFacade> wolves)
        {
            if (wolves.Count == 0)
            {
                return Vector3.zero;
            }

            Vector3 sum = Vector3.zero;
            for (int i = 0; i < wolves.Count; i++)
            {
                sum += wolves[i].Position;
            }

            return sum / wolves.Count;
        }
    }
}
