using System;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Ecs.FlowField;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    /// <summary>
    /// Peaceful wandering &amp; grazing AI for White &amp; Grey Sheep resources + upside-down carry sync on wolf backs (P0.2, 0 GC).
    /// </summary>
    public sealed class SheepWanderEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSimDeltaTime = 0.05f;
        private const float SheepWalkSpeed = 1.65f;
        private const float SheepTurnSpeedDeg = 160f;
        private const float WanderRadius = 11.0f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsWorldState _worldState;
        private readonly FlowFieldWorldMap _worldMap;

        private ProtoWorld _world;

        public SheepWanderEcsSystem(
            WolfPackAspect aspect,
            EcsWorldState worldState,
            FlowFieldWorldMap worldMap)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _worldMap = worldMap ?? throw new ArgumentNullException(nameof(worldMap));
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            if (_aspect.SheepAiState.Len() == 0)
            {
                return;
            }

            float rawDt = Time.deltaTime;
            if (rawDt <= 0.0001f)
            {
                return;
            }

            float dt = Mathf.Min(rawDt, MaxSimDeltaTime);
            System.Random rng = _worldState.Rng;

            foreach (ProtoEntity sheep in _aspect.ActiveSheep)
            {
                ref SheepAiState ai = ref _aspect.SheepAiState.Get(sheep);
                ref Position pos = ref _aspect.Position.Get(sheep);
                ref Heading heading = ref _aspect.Heading.Get(sheep);
                SheepEcsView view = _aspect.FoodViewRef.Get(sheep).View as SheepEcsView;

                if (ai.Mode == SheepAiState.ModeDead)
                {
                    continue;
                }

                // Carried upside-down on a wolf's back!
                if (ai.Mode == SheepAiState.ModeCarried)
                {
                    if (ai.CarrierWolf.TryUnpack(_world, out ProtoEntity wolf)
                        && _aspect.WolfTag.Has(wolf)
                        && !_aspect.DeadWolfState.Has(wolf)
                        && (_aspect.ReturningToBaseState.Has(wolf) || _aspect.DepositingResourceState.Has(wolf)))
                    {
                        Vector3 wolfPos = _aspect.Position.Get(wolf).Value;
                        float wolfYaw = _aspect.Heading.Get(wolf).YawDeg;
                        pos.Value = wolfPos;
                        if (view != null)
                        {
                            view.SyncCarriedOnWolfBack(wolfPos, Quaternion.Euler(0f, wolfYaw, 0f));
                            view.SyncAnimation(SheepEcsView.AnimIdle, 0.15f, ai.AnimRevision, 0.4f);
                        }

                        continue;
                    }

                    // Carrier wolf died or order cancelled -> gently drop sheep back onto NavMesh!
                    ai.Mode = SheepAiState.ModeIdle;
                    ai.StateTimer = 1.5f;
                    if (NavMesh.SamplePosition(pos.Value, out NavMeshHit dropHit, 3.0f, NavMesh.AllAreas))
                    {
                        pos.Value = dropHit.position;
                    }

                    if (view != null)
                    {
                        view.OnSpawned(); // Restores upright visual, collider & health bar
                        view.SyncTransform(pos.Value, Quaternion.Euler(0f, heading.YawDeg, 0f));
                    }

                    continue;
                }

                // Peaceful Idle / Grazing / Wander loop
                ai.StateTimer -= dt;
                int desiredAnim = SheepEcsView.AnimIdle;

                if (ai.Mode == SheepAiState.ModeWander)
                {
                    Vector3 toGoal = ai.MoveTarget - pos.Value;
                    toGoal.y = 0f;
                    if (toGoal.sqrMagnitude <= 0.45f * 0.45f || ai.StateTimer <= 0f)
                    {
                        ai.Mode = rng.NextDouble() < 0.55 ? SheepAiState.ModeGrazing : SheepAiState.ModeIdle;
                        ai.StateTimer = 2.0f + (float)rng.NextDouble() * 3.5f;
                    }
                    else
                    {
                        Vector3 dir = toGoal.normalized;
                        float targetYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                        heading.YawDeg = Mathf.MoveTowardsAngle(heading.YawDeg, targetYaw, SheepTurnSpeedDeg * dt);
                        float rad = heading.YawDeg * Mathf.Deg2Rad;
                        heading.Forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));

                        Vector3 next = pos.Value + heading.Forward * (SheepWalkSpeed * dt);
                        float topY = _worldMap.SampleExactWalkableTopY(next, pos.Value.y);
                        if (topY - pos.Value.y <= 0.6f) next.y = topY;

                        if (!NavMesh.Raycast(pos.Value, next, out _, NavMesh.AllAreas)
                            && NavMesh.SamplePosition(next, out NavMeshHit hit, 1.8f, NavMesh.AllAreas))
                        {
                            pos.Value = hit.position;
                            desiredAnim = SheepEcsView.AnimWalk;
                        }
                        else
                        {
                            ai.Mode = SheepAiState.ModeIdle;
                            ai.StateTimer = 1.4f + (float)rng.NextDouble() * 2.0f;
                        }
                    }
                }
                else
                {
                    desiredAnim = ai.Mode == SheepAiState.ModeGrazing ? SheepEcsView.AnimEat : SheepEcsView.AnimIdle;
                    if (ai.StateTimer <= 0f)
                    {
                        if (TryPickWanderPoint(pos.Value, rng, out Vector3 target))
                        {
                            ai.Mode = SheepAiState.ModeWander;
                            ai.MoveTarget = target;
                            ai.StateTimer = 5.5f + (float)rng.NextDouble() * 4.0f;
                            desiredAnim = SheepEcsView.AnimWalk;
                        }
                        else
                        {
                            ai.StateTimer = 2.0f;
                        }
                    }
                }

                if (desiredAnim != ai.AnimHash)
                {
                    ai.AnimHash = desiredAnim;
                    ai.AnimRevision++;
                }

                if (view != null)
                {
                    view.SyncTransform(pos.Value, Quaternion.Euler(0f, heading.YawDeg, 0f));
                    view.SyncAnimation(ai.AnimHash, 0.18f, ai.AnimRevision, 1.0f);
                }
            }
        }

        private static bool TryPickWanderPoint(Vector3 origin, System.Random rng, out Vector3 result)
        {
            for (int i = 0; i < 4; i++)
            {
                double ang = rng.NextDouble() * Math.PI * 2.0;
                float dist = 3.0f + (float)rng.NextDouble() * (WanderRadius - 3.0f);
                Vector3 cand = origin + new Vector3(Mathf.Cos((float)ang) * dist, 0f, Mathf.Sin((float)ang) * dist);
                if (NavMesh.SamplePosition(cand, out NavMeshHit hit, 3.0f, NavMesh.AllAreas)
                    && !NavMesh.Raycast(origin, hit.position, out _, NavMesh.AllAreas))
                {
                    result = hit.position;
                    return true;
                }
            }

            result = origin;
            return false;
        }
    }
}
