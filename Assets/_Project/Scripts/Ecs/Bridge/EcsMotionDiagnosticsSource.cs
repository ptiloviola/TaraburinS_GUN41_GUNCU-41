using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Infrastructure.Telemetry;

namespace WolfPack.Ecs
{
    public sealed class EcsMotionDiagnosticsSource : IMotionDiagnosticsSource
    {
        private readonly EcsWorldState _worldState;
        private readonly FlowFieldCache _flowFieldCache;

        public EcsMotionDiagnosticsSource(
            EcsWorldState worldState,
            FlowFieldCache flowFieldCache)
        {
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
        }

        public void CollectSamples(List<WolfMotionDiagnosticSample> results)
        {
            results.Clear();
            WolfPackAspect aspect = _worldState.ActiveAspect;
            if (aspect == null)
            {
                return;
            }

            foreach (ProtoEntity entity in aspect.AllWolves)
            {
                ref Position pos = ref aspect.Position.Get(entity);
                ref Heading heading = ref aspect.Heading.Get(entity);
                ref Velocity vel = ref aspect.Velocity.Get(entity);
                ref MoveIntent intent = ref aspect.MoveIntent.Get(entity);
                ref SteeringState steer = ref aspect.SteeringState.Get(entity);

                bool isMoving = aspect.MovingTag.Has(entity);
                bool hasMoveOrder = aspect.MoveOrderTag.Has(entity);
                bool isAttacking = aspect.AttackTargetRef.Has(entity);
                bool isEating = aspect.EatTargetRef.Has(entity);
                bool isDueling = aspect.DuelState.Has(entity);
                bool isDead = aspect.DeadWolfState.Has(entity);
                bool isHowling = aspect.HowlState.Has(entity);
                bool isResting = aspect.RestState.Has(entity);
                bool isWandering = aspect.WanderState.Has(entity);
                bool isDodging = aspect.ObstacleDodgeTag.Has(entity);

                Vector3 toGoal = intent.Destination - pos.Value;
                toGoal.y = 0f;
                float distToGoal = isMoving ? toGoal.magnitude : 0f;

                bool hasField = isMoving && _flowFieldCache.FindSlot(intent.FlowFieldId) != null;
                string pathFlag = !isMoving ? "-" : (hasField ? "FF" : "DIRECT");
                if (aspect.LocomotionManeuverState.Has(entity))
                {
                    byte mMode = aspect.LocomotionManeuverState.Get(entity).Mode;
                    switch (mMode)
                    {
                        case LocomotionManeuverState.ModeRunStopSkid: pathFlag = "SKID"; break;
                        case LocomotionManeuverState.ModeRunBrakeToWalk: pathFlag = "BRAKE2W"; break;
                        case LocomotionManeuverState.ModePivot90R: pathFlag = "PIVOT90_R"; break;
                        case LocomotionManeuverState.ModePivot90L: pathFlag = "PIVOT90_L"; break;
                        case LocomotionManeuverState.ModePivot180R: pathFlag = "PIVOT_R"; break;
                        case LocomotionManeuverState.ModePivot180L: pathFlag = "PIVOT_L"; break;
                        case LocomotionManeuverState.ModeSideHopL: pathFlag = "HOP_L"; break;
                        case LocomotionManeuverState.ModeSideHopR: pathFlag = "HOP_R"; break;
                        case LocomotionManeuverState.ModeSideStepL: pathFlag = "SIDE_L"; break;
                        case LocomotionManeuverState.ModeSideStepR: pathFlag = "SIDE_R"; break;
                        case LocomotionManeuverState.ModeSniffWalk: pathFlag = "SNIFF"; break;
                    }
                }

                string stateLabel;
                if (isDead)
                {
                    stateLabel = "Смерть";
                }
                else if (isDueling)
                {
                    stateLabel = "Дуэль";
                }
                else if (isAttacking)
                {
                    byte phase = aspect.AttackTargetRef.Get(entity).Phase;
                    stateLabel = phase == AttackTargetRef.PhaseWaitingForOpening
                        ? "Очередь (Бой)"
                        : (isMoving ? "Атака-Бег" : "Атака");
                }
                else if (isEating)
                {
                    byte phase = aspect.EatTargetRef.Get(entity).Phase;
                    stateLabel = phase == EatTargetRef.PhaseWaitingForOpening
                        ? "Очередь (Еда)"
                        : (phase == EatTargetRef.PhaseSnarling
                            ? "Рычит (Еда)"
                            : (isMoving ? "К еде" : "Ест"));
                }
                else if (isHowling)
                {
                    stateLabel = "Вой";
                }
                else if (hasMoveOrder && isMoving)
                {
                    stateLabel = aspect.AttackMoveOrder.Has(entity) ? "Атака-Ход" : "Приказ (ECS)";
                }
                else if (isDodging && isMoving)
                {
                    stateLabel = "Уклонение";
                }
                else if (isResting)
                {
                    stateLabel = isMoving ? "Отход ко сну" : "Сон/Отдых";
                }
                else if (isWandering && isMoving)
                {
                    stateLabel = "Блуждание";
                }
                else
                {
                    stateLabel = isMoving ? "Движение (ECS)" : "Покой";
                }

                results.Add(new WolfMotionDiagnosticSample
                {
                    UnitId = (int)entity,
                    StateLabel = stateLabel,
                    PathFlag = pathFlag,
                    Position = pos.Value,
                    Destination = intent.Destination,
                    YawDeg = heading.YawDeg,
                    DistToGoal = distToGoal,
                    MotorSpeed = vel.ForwardSpeed,
                    RealSpeed = vel.RealWorldSpeed,
                    SignedForwardSpeed = vel.SignedForwardGroundSpeed,
                    LateralSpeed = vel.LateralGroundSpeed,
                    SteerAngleDeg = intent.LastSteerAngleDeg,
                    AngularVelocity = vel.AngularVelocity,
                    ReverseStepIntensity = vel.ReverseStepIntensity,
                    UnreachableDuration = 0f,
                    HasDestination = isMoving,
                    IsMovingOrder = hasMoveOrder && isMoving,
                    IsIdleState = !isMoving,
                    IsPivoting = steer.IsPivotingInPlace,
                    IsPathPending = false,
                    IsPathIncomplete = false
                });
            }
        }
    }
}
