using UnityEngine;

namespace WolfPack.Movement
{
    public readonly struct WolfSteeringSnapshot
    {
        public Vector3 Position { get; }
        public Vector3 Velocity { get; }
        public Vector3 FlatForward { get; }
        public Vector3 MoveDir { get; }
        public Vector3 CapsuleTail { get; }
        public Vector3 CapsuleSnout { get; }
        public float CapsuleFrontLen { get; }
        public float CapsuleBackLen { get; }
        public float CapsuleRadius { get; }
        public float CapsuleReach { get; }
        public float DesiredSpeed { get; }
        public float Dominance { get; }
        public float PerlinSeed { get; }
        public float DistanceToGoal { get; }
        public bool IsMoving { get; }
        public bool IsDesperatelyHungry { get; }
        public int PreferredOvertakeSign { get; }
        public float OvertakeCommitTimer { get; }

        public WolfSteeringSnapshot(
            Vector3 position,
            Vector3 velocity,
            Vector3 flatForward,
            Vector3 moveDir,
            Vector3 capsuleTail,
            Vector3 capsuleSnout,
            float capsuleFrontLen,
            float capsuleBackLen,
            float capsuleRadius,
            float capsuleReach,
            float desiredSpeed,
            float dominance,
            float perlinSeed,
            float distanceToGoal,
            bool isMoving,
            bool isDesperatelyHungry,
            int preferredOvertakeSign,
            float overtakeCommitTimer)
        {
            Position = position;
            Velocity = velocity;
            FlatForward = flatForward;
            MoveDir = moveDir;
            CapsuleTail = capsuleTail;
            CapsuleSnout = capsuleSnout;
            CapsuleFrontLen = capsuleFrontLen;
            CapsuleBackLen = capsuleBackLen;
            CapsuleRadius = capsuleRadius;
            CapsuleReach = capsuleReach;
            DesiredSpeed = desiredSpeed;
            Dominance = dominance;
            PerlinSeed = perlinSeed;
            DistanceToGoal = distanceToGoal;
            IsMoving = isMoving;
            IsDesperatelyHungry = isDesperatelyHungry;
            PreferredOvertakeSign = preferredOvertakeSign;
            OvertakeCommitTimer = overtakeCommitTimer;
        }
    }
}
