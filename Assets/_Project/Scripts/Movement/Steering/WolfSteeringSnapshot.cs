using UnityEngine;

namespace WolfPack.Movement
{
    public readonly struct WolfSteeringSnapshot
    {
        public Vector3 Position { get; }
        public Vector3 Velocity { get; }
        public Vector3 Forward { get; }
        public float DesiredSpeed { get; }
        public float VisualScale { get; }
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
            Vector3 forward,
            float desiredSpeed,
            float visualScale,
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
            Forward = forward;
            DesiredSpeed = desiredSpeed;
            VisualScale = visualScale;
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
