using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Movement;
using WolfPack.UI;
using WolfPack.Units;

namespace WolfPack.Infrastructure.Telemetry
{
    public sealed class OopMotionDiagnosticsSource : IMotionDiagnosticsSource
    {
        private readonly WolfSpawnerService _spawnerService;

        public OopMotionDiagnosticsSource(WolfSpawnerService spawnerService)
        {
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
        }

        public void CollectSamples(List<WolfMotionDiagnosticSample> results)
        {
            results.Clear();
            IReadOnlyList<WolfUnitFacade> activeWolves = _spawnerService.ActiveWolves;
            if (activeWolves == null)
            {
                return;
            }

            for (int i = 0; i < activeWolves.Count; i++)
            {
                WolfUnitFacade wolf = activeWolves[i];
                if (wolf == null || !wolf.gameObject.activeInHierarchy || wolf.IsDead || wolf.GroupAgent == null)
                {
                    continue;
                }

                MoveAgent agent = wolf.GroupAgent.MoveAgent;
                if (agent == null)
                {
                    continue;
                }

                WolfActivityStatus activityStatus = wolf.CurrentActivityStatus;
                bool hasDest = agent.HasActiveDestination;
                bool isPending = agent.IsPathPending;
                bool hasPath = agent.HasNavMeshPath;
                bool isStopped = agent.IsAgentStopped;
                bool isPivoting = agent.IsPivotingInPlace;
                NavMeshPathStatus pathStatus = agent.CurrentPathStatus;

                Vector3 pos = wolf.Position;
                Vector3 toSteer = agent.SteeringTarget - pos;
                toSteer.y = 0f;
                Vector3 fwd = wolf.transform.forward;
                fwd.y = 0f;
                float steerAngle = (toSteer.sqrMagnitude > 0.01f && fwd.sqrMagnitude > 0.001f)
                    ? Vector3.SignedAngle(fwd.normalized, toSteer.normalized, Vector3.up)
                    : 0f;

                string pathFlag;
                if (!hasDest) pathFlag = "-";
                else if (isPending) pathFlag = "PEND";
                else if (!hasPath) pathFlag = "NOPATH";
                else if (pathStatus == NavMeshPathStatus.PathPartial) pathFlag = "PART";
                else if (pathStatus == NavMeshPathStatus.PathInvalid) pathFlag = "INV";
                else if (isStopped && !isPivoting) pathFlag = "STOP";
                else pathFlag = "OK";

                results.Add(new WolfMotionDiagnosticSample
                {
                    UnitId = wolf.GetInstanceID(),
                    StateLabel = WolfUiTextFormatter.FormatActivityStatus(activityStatus),
                    PathFlag = pathFlag,
                    Position = pos,
                    Destination = agent.FinalDestination,
                    YawDeg = wolf.transform.eulerAngles.y,
                    DistToGoal = agent.DistanceToGoal,
                    MotorSpeed = agent.CurrentSpeed,
                    RealSpeed = agent.RealWorldSpeed,
                    SignedForwardSpeed = agent.SignedForwardWorldSpeed,
                    LateralSpeed = agent.LateralWorldSpeed,
                    SteerAngleDeg = steerAngle,
                    AngularVelocity = agent.CurrentAngularVelocity,
                    ReverseStepIntensity = agent.ReverseStepIntensity,
                    UnreachableDuration = agent.UnreachableDuration,
                    HasDestination = hasDest,
                    IsMovingOrder = activityStatus == WolfActivityStatus.Moving,
                    IsIdleState = activityStatus == WolfActivityStatus.Idle,
                    IsPivoting = isPivoting,
                    IsPathPending = isPending,
                    IsPathIncomplete = hasDest && !isPending && (!hasPath || pathStatus != NavMeshPathStatus.PathComplete)
                });
            }
        }
    }
}
