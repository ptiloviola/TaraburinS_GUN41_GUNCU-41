using System;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Movement;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs.FlowField
{
    public sealed class FlowFieldWorldMap
    {
        public const byte WallCost = 255;
        public const byte OpenCost = 1;
        public const byte SoftWallPaddingCost = 2;
        public const byte TightWallPaddingCost = 4;

        public const byte EdgeEast = 1 << 0;
        public const byte EdgeWest = 1 << 1;
        public const byte EdgeNorth = 1 << 2;
        public const byte EdgeSouth = 1 << 3;

        private const float DefaultCellSize = 1.5f;
        private const int DefaultTileSizeCells = 10; // 10x10 cells = 15x15m tile
        private const int DefaultTilesX = 10;        // 150m total (-75..+75m)
        private const int DefaultTilesZ = 10;
        private const float TightEdgeDist = 0.45f;
        private const float SoftEdgeDist = 1.05f;
        private const float MaxPassableStepHeight = 0.45f;
        private const float BakeHeightProbeTopY = 25f;
        private const float BakeHeightProbeDistance = 50f;
        private const int MaxBakeProbeHits = 16;

        private readonly RaycastHit[] _bakeProbeHits = new RaycastHit[MaxBakeProbeHits];

        public readonly float CellSize;
        public readonly float InvCellSize;
        public readonly int TileSizeCells;
        public readonly int TilesX;
        public readonly int TilesZ;
        public readonly int TotalTiles;
        public readonly int CellsX;
        public readonly int CellsZ;
        public readonly int TotalCells;
        public readonly Vector3 Origin;

        public readonly byte[] BaseCost;
        public readonly byte[] DynamicCost;
        public readonly byte[] PassableEdgeMask;
        public readonly float[] SurfaceHeight;
        public readonly Vector3[] SurfaceNormal;
        public readonly Vector3[] SampledWorldPos;

        public bool IsBaked { get; private set; }

        public FlowFieldWorldMap(
            float cellSize = DefaultCellSize,
            int tileSizeCells = DefaultTileSizeCells,
            int tilesX = DefaultTilesX,
            int tilesZ = DefaultTilesZ)
        {
            CellSize = Mathf.Max(0.5f, cellSize);
            InvCellSize = 1f / CellSize;
            TileSizeCells = Mathf.Max(4, tileSizeCells);
            TilesX = Mathf.Max(1, tilesX);
            TilesZ = Mathf.Max(1, tilesZ);
            TotalTiles = TilesX * TilesZ;
            CellsX = TilesX * TileSizeCells;
            CellsZ = TilesZ * TileSizeCells;
            TotalCells = CellsX * CellsZ;
            Origin = new Vector3(-CellsX * CellSize * 0.5f, 0f, -CellsZ * CellSize * 0.5f);

            BaseCost = new byte[TotalCells];
            DynamicCost = new byte[TotalCells];
            PassableEdgeMask = new byte[TotalCells];
            SurfaceHeight = new float[TotalCells];
            SurfaceNormal = new Vector3[TotalCells];
            SampledWorldPos = new Vector3[TotalCells];
            for (int i = 0; i < TotalCells; i++)
            {
                SurfaceNormal[i] = Vector3.up;
            }
        }

        public void BakeFromNavMesh()
        {
            float sampleRadius = CellSize * 0.78f;
            float maxXzSnapSqr = (CellSize * 0.56f) * (CellSize * 0.56f);

            for (int cz = 0; cz < CellsZ; cz++)
            {
                for (int cx = 0; cx < CellsX; cx++)
                {
                    int idx = CellIndex(cx, cz);
                    Vector3 flatCenter = CellCenterToWorld(cx, cz, 0f);
                    float probeY = SampleStaticGroundHeight(flatCenter.x, flatCenter.z, out Vector3 probeNormal);

                    Vector3 center = new Vector3(flatCenter.x, probeY, flatCenter.z);
                    if (NavMesh.SamplePosition(center, out NavMeshHit hit, sampleRadius, NavMesh.AllAreas))
                    {
                        float dx = hit.position.x - center.x;
                        float dz = hit.position.z - center.z;
                        if (dx * dx + dz * dz <= maxXzSnapSqr)
                        {
                            SampledWorldPos[idx] = hit.position;
                            SurfaceHeight[idx] = hit.position.y;
                            SurfaceNormal[idx] = probeNormal;
                            byte cost = OpenCost;
                            if (NavMesh.FindClosestEdge(hit.position, out NavMeshHit edgeHit, NavMesh.AllAreas))
                            {
                                if (edgeHit.distance < TightEdgeDist)
                                {
                                    cost = TightWallPaddingCost;
                                }
                                else if (edgeHit.distance < SoftEdgeDist)
                                {
                                    cost = SoftWallPaddingCost;
                                }
                            }

                            BaseCost[idx] = cost;
                            continue;
                        }
                    }

                    BaseCost[idx] = WallCost;
                    SurfaceHeight[idx] = 0f;
                    SurfaceNormal[idx] = Vector3.up;
                    SampledWorldPos[idx] = center;
                }
            }

            // Build exact symmetric cardinal edge passability using true on-NavMesh SampledWorldPos
            // (prevents narrow maze corridors/doorways from ever sealing shut when cell centers graze a wall!)
            for (int cz = 0; cz < CellsZ; cz++)
            {
                for (int cx = 0; cx < CellsX; cx++)
                {
                    int idx = CellIndex(cx, cz);
                    if (BaseCost[idx] == WallCost)
                    {
                        PassableEdgeMask[idx] = 0;
                        continue;
                    }

                    byte mask = 0;
                    Vector3 posA = SampledWorldPos[idx];
                    float yA = posA.y;

                    if (cx + 1 < CellsX && IsEdgePassable(posA, yA, cx + 1, cz)) mask |= EdgeEast;
                    if (cx - 1 >= 0 && IsEdgePassable(posA, yA, cx - 1, cz)) mask |= EdgeWest;
                    if (cz + 1 < CellsZ && IsEdgePassable(posA, yA, cx, cz + 1)) mask |= EdgeNorth;
                    if (cz - 1 >= 0 && IsEdgePassable(posA, yA, cx, cz - 1)) mask |= EdgeSouth;

                    PassableEdgeMask[idx] = mask;
                }
            }

            Array.Clear(DynamicCost, 0, DynamicCost.Length);
            IsBaked = true;
        }

        private float SampleStaticGroundHeight(float worldX, float worldZ, out Vector3 surfaceNormal)
        {
            surfaceNormal = Vector3.up;
            int hitCount = Physics.RaycastNonAlloc(
                new Vector3(worldX, BakeHeightProbeTopY, worldZ),
                Vector3.down,
                _bakeProbeHits,
                BakeHeightProbeDistance,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            float bestY = 0f;
            bool found = false;
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _bakeProbeHits[i].collider;
                if (col == null)
                {
                    continue;
                }

                // Ignore dynamic moving blocks and rotating turnstile blades so they never bake as permanent static walls!
                if (col.GetComponentInParent<MovingObstacle>() != null
                    || col.GetComponentInParent<RotatingTurnstile>() != null)
                {
                    continue;
                }

                float hitY = _bakeProbeHits[i].point.y;
                if (!found || hitY > bestY)
                {
                    bestY = hitY;
                    Vector3 n = _bakeProbeHits[i].normal;
                    surfaceNormal = n.y >= 0.65f ? n.normalized : Vector3.up;
                    found = true;
                }
            }

            return bestY;
        }

        private bool IsEdgePassable(Vector3 posA, float yA, int nx, int nz)
        {
            int nIdx = CellIndex(nx, nz);
            if (BaseCost[nIdx] >= WallCost)
            {
                return false;
            }

            Vector3 posB = SampledWorldPos[nIdx];
            if (Mathf.Abs(yA - posB.y) > MaxPassableStepHeight)
            {
                return false;
            }

            return !NavMesh.Raycast(posA, posB, out _, NavMesh.AllAreas)
                   && !NavMesh.Raycast(posB, posA, out _, NavMesh.AllAreas);
        }

        public void ClearDynamicCost()
        {
            Array.Clear(DynamicCost, 0, DynamicCost.Length);
        }

        public void AddDynamicCost(int cx, int cz, byte addCost, byte maxCap)
        {
            if (cx < 0 || cx >= CellsX || cz < 0 || cz >= CellsZ)
            {
                return;
            }

            int idx = CellIndex(cx, cz);
            if (BaseCost[idx] >= WallCost)
            {
                return;
            }

            int next = DynamicCost[idx] + addCost;
            DynamicCost[idx] = (byte)(next > maxCap ? maxCap : next);
        }

        public void StampOrientedBoxDynamicCost(Transform boxTransform, Vector3 halfExtents, float paddingMeters, byte addCost)
        {
            if (boxTransform == null)
            {
                return;
            }

            Vector3 center = boxTransform.position;
            Vector3 lossy = boxTransform.lossyScale;
            float sx = Mathf.Max(0.05f, Mathf.Abs(lossy.x));
            float sz = Mathf.Max(0.05f, Mathf.Abs(lossy.z));
            float worldHalfX = halfExtents.x * sx + paddingMeters;
            float worldHalfZ = halfExtents.z * sz + paddingMeters;
            float broadRadius = Mathf.Sqrt(worldHalfX * worldHalfX + worldHalfZ * worldHalfZ);

            WorldToCellClamped(new Vector3(center.x - broadRadius, 0f, center.z - broadRadius), out int minX, out int minZ);
            WorldToCellClamped(new Vector3(center.x + broadRadius, 0f, center.z + broadRadius), out int maxX, out int maxZ);

            float localHalfX = halfExtents.x + paddingMeters / sx;
            float localHalfZ = halfExtents.z + paddingMeters / sz;

            for (int cz = minZ; cz <= maxZ; cz++)
            {
                for (int cx = minX; cx <= maxX; cx++)
                {
                    int idx = CellIndex(cx, cz);
                    if (BaseCost[idx] >= WallCost)
                    {
                        continue;
                    }

                    Vector3 cellWorld = CellCenterToWorld(cx, cz, center.y);
                    Vector3 localPt = boxTransform.InverseTransformPoint(cellWorld);
                    if (Mathf.Abs(localPt.x) <= localHalfX && Mathf.Abs(localPt.z) <= localHalfZ)
                    {
                        int next = DynamicCost[idx] + addCost;
                        DynamicCost[idx] = (byte)(next > 120 ? 120 : next);
                    }
                }
            }
        }

        public int CellIndex(int cx, int cz) => cz * CellsX + cx;

        public int TileIndex(int tx, int tz) => tz * TilesX + tx;

        public int CellToTileIndex(int cx, int cz) => (cz / TileSizeCells) * TilesX + (cx / TileSizeCells);

        public void WorldToCellClamped(Vector3 worldPos, out int cx, out int cz)
        {
            cx = Mathf.Clamp(Mathf.FloorToInt((worldPos.x - Origin.x) * InvCellSize), 0, CellsX - 1);
            cz = Mathf.Clamp(Mathf.FloorToInt((worldPos.z - Origin.z) * InvCellSize), 0, CellsZ - 1);
        }

        public bool FindNearestWalkableCell(Vector3 worldPos, out int outCx, out int outCz)
        {
            WorldToCellClamped(worldPos, out int cx, out int cz);
            if (BaseCost[CellIndex(cx, cz)] < WallCost)
            {
                outCx = cx;
                outCz = cz;
                return true;
            }

            for (int radius = 1; radius <= 6; radius++)
            {
                int bestCx = -1;
                int bestCz = -1;
                float bestDistSqr = float.PositiveInfinity;

                int minX = Mathf.Max(0, cx - radius);
                int maxX = Mathf.Min(CellsX - 1, cx + radius);
                int minZ = Mathf.Max(0, cz - radius);
                int maxZ = Mathf.Min(CellsZ - 1, cz + radius);

                for (int z = minZ; z <= maxZ; z++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        if (x != minX && x != maxX && z != minZ && z != maxZ)
                        {
                            continue;
                        }

                        if (BaseCost[CellIndex(x, z)] < WallCost)
                        {
                            Vector3 cPos = CellCenterToWorld(x, z, 0f);
                            float dx = cPos.x - worldPos.x;
                            float dz = cPos.z - worldPos.z;
                            float dSqr = dx * dx + dz * dz;
                            if (dSqr < bestDistSqr)
                            {
                                bestDistSqr = dSqr;
                                bestCx = x;
                                bestCz = z;
                            }
                        }
                    }
                }

                if (bestCx >= 0)
                {
                    outCx = bestCx;
                    outCz = bestCz;
                    return true;
                }
            }

            outCx = cx;
            outCz = cz;
            return false;
        }

        public Vector3 CellCenterToWorld(int cx, int cz, float y)
        {
            return new Vector3(
                Origin.x + (cx + 0.5f) * CellSize,
                y,
                Origin.z + (cz + 0.5f) * CellSize);
        }

        public float SampleSurfaceHeight(Vector3 worldPos)
        {
            WorldToCellClamped(worldPos, out int cx, out int cz);
            return SurfaceHeight[CellIndex(cx, cz)];
        }

        /// <summary>
        /// Zero-raycast, O(1) bilinear terrain normal lookup from pre-baked SurfaceNormal[].
        /// Early-exits immediately to Vector3.up on flat arena ground (zero overhead on 90%+ of the map).
        /// </summary>
        public Vector3 SampleSurfaceNormal(Vector3 worldPos, float maxTiltDeg = 28f)
        {
            if (!IsBaked)
            {
                return Vector3.up;
            }

            WorldToCellClamped(worldPos, out int cx, out int cz);
            int idx = CellIndex(cx, cz);
            if (worldPos.y <= 0.03f && SurfaceHeight[idx] <= 0.03f && SurfaceNormal[idx].y >= 0.999f)
            {
                return Vector3.up;
            }

            float fx = (worldPos.x - Origin.x) * InvCellSize - 0.5f;
            float fz = (worldPos.z - Origin.z) * InvCellSize - 0.5f;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, CellsX - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt(fz), 0, CellsZ - 1);
            int x1 = Mathf.Min(x0 + 1, CellsX - 1);
            int z1 = Mathf.Min(z0 + 1, CellsZ - 1);
            float tx = Mathf.Clamp01(fx - x0);
            float tz = Mathf.Clamp01(fz - z0);

            Vector3 n00 = GetWalkableNormal(x0, z0);
            Vector3 n10 = GetWalkableNormal(x1, z0);
            Vector3 n01 = GetWalkableNormal(x0, z1);
            Vector3 n11 = GetWalkableNormal(x1, z1);

            Vector3 nx0 = n00 * (1f - tx) + n10 * tx;
            Vector3 nx1 = n01 * (1f - tx) + n11 * tx;
            Vector3 blended = nx0 * (1f - tz) + nx1 * tz;
            if (blended.sqrMagnitude < 0.0001f)
            {
                return Vector3.up;
            }

            blended.Normalize();
            float clampedMax = Mathf.Clamp(maxTiltDeg, 0f, 45f);
            float cosMinY = Mathf.Cos(clampedMax * Mathf.Deg2Rad);
            if (blended.y < cosMinY)
            {
                float angle = Vector3.Angle(Vector3.up, blended);
                if (angle > 0.01f)
                {
                    blended = Vector3.Slerp(Vector3.up, blended, clampedMax / angle);
                }
            }

            return blended;
        }

        private Vector3 GetWalkableNormal(int cx, int cz)
        {
            int idx = CellIndex(cx, cz);
            return BaseCost[idx] < WallCost ? SurfaceNormal[idx] : Vector3.up;
        }

        /// <summary>
        /// Zero-cost on flat ground (returns 0 without raycasts); on elevated hills (Hill_*),
        /// casts a single non-alloc downward ray to get the exact continuous slope height so wolves never sink inside hills.
        /// </summary>
        public float SampleExactWalkableTopY(Vector3 worldPos, float currentY)
        {
            if (!IsBaked)
            {
                return currentY;
            }

            float cellY = SampleSurfaceHeight(worldPos);
            if (cellY <= 0.04f && currentY <= 0.04f)
            {
                return 0f;
            }

            float probeTop = Mathf.Max(cellY, currentY) + 2.5f;
            int hitCount = Physics.RaycastNonAlloc(
                new Vector3(worldPos.x, probeTop, worldPos.z),
                Vector3.down,
                _bakeProbeHits,
                6.5f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            float bestY = cellY;
            bool found = false;
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _bakeProbeHits[i].collider;
                if (col == null)
                {
                    continue;
                }

                // Skip dynamic units, moving obstacles, turnstiles, and interactable targets
                if (col.GetComponentInParent<WolfEcsView>() != null
                    || col.GetComponentInParent<InteractableTargetBase>() != null
                    || col.GetComponentInParent<MovingObstacle>() != null
                    || col.GetComponentInParent<RotatingTurnstile>() != null)
                {
                    continue;
                }

                // Only accept walkable surfaces (horizontal/sloped terrain, not vertical walls)
                if (_bakeProbeHits[i].normal.y < 0.65f)
                {
                    continue;
                }

                float hitY = _bakeProbeHits[i].point.y;
                if (hitY <= 2.2f && (!found || hitY > bestY))
                {
                    bestY = hitY;
                    found = true;
                }
            }

            return found ? bestY : cellY;
        }
    }
}
