using System;
using Leopotam.EcsProto;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Movement;

namespace WolfPack.Ecs
{
    public sealed class PathfindingEcsSystem : IProtoRunSystem
    {
        private const int MaxNavMeshPathQueriesPerFrame = 24;
        private const float BaseRepathIntervalSeconds = 1.4f;
        private const float RepathJitterSpanSeconds = 0.6f;
        private const float DirectLineMinDistSqr = 0.04f;

        private readonly WolfPackAspect _aspect;
        private readonly RuntimeBalanceService _balanceService;
        private readonly NavMeshPath _reusablePath = new NavMeshPath();

        public PathfindingEcsSystem(
            WolfPackAspect aspect,
            RuntimeBalanceService balanceService)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _balanceService = balanceService ?? throw new ArgumentNullException(nameof(balanceService));
        }

        public void Run()
        {
            float dt = Time.deltaTime;
            int queriesUsedThisFrame = 0;
            float cornerWallOffset = _balanceService.Wolf.CornerWallOffset;

            foreach (ProtoEntity entity in _aspect.MovingWolves)
            {
                ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                ref PathBuffer pathBuf = ref _aspect.PathBuffer.Get(entity);

                if (intent.RepathCooldown > 0f)
                {
                    intent.RepathCooldown -= dt;
                }

                bool periodicDue = intent.RepathCooldown <= 0f;
                if (!intent.NeedsRepath && (!periodicDue || !pathBuf.HasValidPath))
                {
                    if (pathBuf.HasValidPath)
                    {
                        continue;
                    }
                }

                Vector3 startPos = _aspect.Position.Get(entity).Value;
                Vector3 dest = intent.Destination;

                // Fast path: direct unobstructed line of sight on NavMesh skips full A* completely!
                Vector3 delta = dest - startPos;
                delta.y = 0f;
                if (delta.sqrMagnitude > DirectLineMinDistSqr
                    && !NavMesh.Raycast(startPos, dest, out _, NavMesh.AllAreas))
                {
                    pathBuf.Corners[0] = startPos;
                    pathBuf.Corners[1] = dest;
                    pathBuf.CornerCount = 2;
                    pathBuf.CurrentCornerIndex = 1;
                    pathBuf.HasValidPath = true;
                    pathBuf.PathIncomplete = false;
                    intent.NeedsRepath = false;
                    intent.RepathCooldown = ComputeStaggeredCooldown(entity);
                    continue;
                }

                if (queriesUsedThisFrame >= MaxNavMeshPathQueriesPerFrame)
                {
                    continue;
                }

                queriesUsedThisFrame++;
                bool success = NavMesh.CalculatePath(startPos, dest, NavMesh.AllAreas, _reusablePath);
                if (success && _reusablePath.status != NavMeshPathStatus.PathInvalid)
                {
                    int cornerCount = _reusablePath.GetCornersNonAlloc(pathBuf.Corners);
                    if (cornerCount >= 2)
                    {
                        if (cornerWallOffset > 0.02f && cornerCount > 2)
                        {
                            PullIntermediateCornersFromWalls(pathBuf.Corners, cornerCount, cornerWallOffset);
                        }

                        pathBuf.CornerCount = cornerCount;
                        pathBuf.CurrentCornerIndex = 1;
                        pathBuf.HasValidPath = true;
                        pathBuf.PathIncomplete = _reusablePath.status == NavMeshPathStatus.PathPartial;
                        intent.NeedsRepath = false;
                        intent.RepathCooldown = ComputeStaggeredCooldown(entity);
                        continue;
                    }
                }

                // Fallback straight-line target if NavMesh start was slightly off-mesh
                Vector3 snappedStart = NavMeshQueryHelper.SampleNavMeshOrFallback(startPos, startPos);
                if (NavMesh.CalculatePath(snappedStart, dest, NavMesh.AllAreas, _reusablePath)
                    && _reusablePath.status != NavMeshPathStatus.PathInvalid)
                {
                    int cornerCount = _reusablePath.GetCornersNonAlloc(pathBuf.Corners);
                    if (cornerCount >= 2)
                    {
                        pathBuf.CornerCount = cornerCount;
                        pathBuf.CurrentCornerIndex = 1;
                        pathBuf.HasValidPath = true;
                        pathBuf.PathIncomplete = _reusablePath.status == NavMeshPathStatus.PathPartial;
                        intent.NeedsRepath = false;
                        intent.RepathCooldown = ComputeStaggeredCooldown(entity);
                        continue;
                    }
                }

                pathBuf.Corners[0] = startPos;
                pathBuf.Corners[1] = dest;
                pathBuf.CornerCount = 2;
                pathBuf.CurrentCornerIndex = 1;
                pathBuf.HasValidPath = true;
                pathBuf.PathIncomplete = true;
                intent.NeedsRepath = false;
                intent.RepathCooldown = ComputeStaggeredCooldown(entity);
            }
        }

        private float ComputeStaggeredCooldown(ProtoEntity entity)
        {
            float hash = (((int)entity * 37) % 100) * 0.01f;
            return BaseRepathIntervalSeconds + hash * RepathJitterSpanSeconds;
        }

        private static void PullIntermediateCornersFromWalls(Vector3[] corners, int count, float minClearance)
        {
            int lastIntermediate = count - 1;
            for (int i = 1; i < lastIntermediate; i++)
            {
                corners[i] = NavMeshQueryHelper.PullAwayFromNavMeshEdge(corners[i], minClearance);
            }
        }
    }
}
