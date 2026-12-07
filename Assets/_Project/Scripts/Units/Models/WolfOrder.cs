using UnityEngine;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units
{
    public enum WolfOrderKind
    {
        Move,
        AttackMove,
        AttackTarget,
        EatResource
    }

    public readonly struct WolfOrder
    {
        public WolfOrderKind Kind { get; }
        public Vector3 Position { get; }
        public AttackTargetView AttackTarget { get; }
        public ResourcePointView ResourceTarget { get; }
        public bool IsSprint { get; }

        public WolfOrder(
            WolfOrderKind kind,
            Vector3 position,
            AttackTargetView attackTarget,
            ResourcePointView resourceTarget,
            bool isSprint)
        {
            Kind = kind;
            Position = position;
            AttackTarget = attackTarget;
            ResourceTarget = resourceTarget;
            IsSprint = isSprint;
        }

        public static WolfOrder Move(Vector3 destination, bool isSprint)
            => new WolfOrder(WolfOrderKind.Move, destination, null, null, isSprint);

        public static WolfOrder AttackMove(Vector3 destination, bool isSprint)
            => new WolfOrder(WolfOrderKind.AttackMove, destination, null, null, isSprint);

        public static WolfOrder Attack(AttackTargetView target, Vector3 slotPosition, bool isSprint)
            => new WolfOrder(WolfOrderKind.AttackTarget, slotPosition, target, null, isSprint);

        public static WolfOrder Eat(ResourcePointView resource, Vector3 slotPosition, bool isSprint)
            => new WolfOrder(WolfOrderKind.EatResource, slotPosition, null, resource, isSprint);
    }
}
