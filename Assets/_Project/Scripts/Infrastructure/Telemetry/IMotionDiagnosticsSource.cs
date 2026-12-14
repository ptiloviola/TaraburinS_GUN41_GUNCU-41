using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Infrastructure.Telemetry
{
    public struct WolfMotionDiagnosticSample
    {
        public int UnitId;
        public string StateLabel;
        public string PathFlag;
        public Vector3 Position;
        public Vector3 Destination;
        public float YawDeg;
        public float DistToGoal;
        public float MotorSpeed;
        public float RealSpeed;
        public float SignedForwardSpeed;
        public float LateralSpeed;
        public float SteerAngleDeg;
        public float AngularVelocity;
        public float ReverseStepIntensity;
        public float UnreachableDuration;
        public bool HasDestination;
        public bool IsMovingOrder;
        public bool IsIdleState;
        public bool IsPivoting;
        public bool IsPathPending;
        public bool IsPathIncomplete;
    }

    public interface IMotionDiagnosticsSource
    {
        void CollectSamples(List<WolfMotionDiagnosticSample> results);
    }
}
