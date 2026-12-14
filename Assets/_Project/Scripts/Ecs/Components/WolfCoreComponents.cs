using UnityEngine;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    public struct WolfTag { }

    public struct SelectedTag { }

    public struct MovingTag { }

    public struct Position
    {
        public Vector3 Value;
    }

    public struct Heading
    {
        public Vector3 Forward;
        public float YawDeg;
    }

    public struct Velocity
    {
        public Vector3 Value;
        public float ForwardSpeed;
        public float SignedForwardGroundSpeed;
        public float AngularVelocity;
        public float TurnNormalized;
        public float TurnSharpness;
        public float ReverseStepIntensity;
        public float BackwardPushSpeed;
    }

    public struct BodyCapsule
    {
        public float Radius;
        public float LengthFront;
        public float LengthBack;
        public float VisualScale;
    }

    public struct WolfIdentity
    {
        public float Dominance;
        public float SpeedMultiplier;
        public bool IsAlpha;
        public float WanderSeed;
    }

    public struct MoveIntent
    {
        public Vector3 Destination;
        public float StoppingDistance;
        public float DesiredSpeed;
        public bool IsSprint;
        public bool NeedsRepath;
        public float RepathCooldown;
        public int GroupId;
    }

    public struct PathBuffer
    {
        public Vector3[] Corners;
        public int CornerCount;
        public int CurrentCornerIndex;
        public bool HasValidPath;
        public bool PathIncomplete;
    }

    public struct SteeringState
    {
        public Vector3 SmoothedSteering;
        public float ForwardCongestion;
        public bool IsPivotingInPlace;
        public float LockedPivotSign;
        public float ContinuousPivotTimer;
        public float CumulativeTurnDegrees;
        public float SpinFuseTimer;
        public float TurnSpeedMultiplier;
        public bool IsSprintGaitActive;
        public float GaitHoldTimer;
        public float GaitSpeedCap;
    }

    public struct SteeringOutput
    {
        public Vector3 VelocityOffset;
        public Vector3 HardDepenetration;
        public float SpeedCapMultiplier;
    }

    public struct WolfViewRef
    {
        public WolfEcsView View;
    }
}
