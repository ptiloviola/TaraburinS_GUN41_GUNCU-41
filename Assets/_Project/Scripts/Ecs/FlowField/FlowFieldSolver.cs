using System;
using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Ecs.FlowField
{
    public sealed class FlowFieldInstance
    {
        public int FieldId;
        public int GoalCellX;
        public int GoalCellZ;
        public Vector3 GoalWorldPosition;
        public int LastUsedFrame;
        public bool IsValid;
        public bool NeedsRebuild;

        public readonly bool[] ActiveTiles;
        public readonly ushort[] Integration;
        public readonly Vector2[] Flow;

        public FlowFieldInstance(int totalTiles, int totalCells)
        {
            ActiveTiles = new bool[totalTiles];
            Integration = new ushort[totalCells];
            Flow = new Vector2[totalCells];
        }
    }

    public sealed class FlowFieldSolver
    {
        public const ushort UnreachableCost = ushort.MaxValue;
        private const int CardinalStepScale = 10;
        private const int DiagonalStepScale = 14;
        private const float MaxSampleHeightDelta = 0.52f;
        private const int StreamlineMaxSteps = 5;
        private const float StreamlineStepMeters = 1.50f;
        private const float SharpBendDetectDegrees = 32f;
        private const float OpposingFlowDotThreshold = -0.25f;

        private readonly FlowFieldWorldMap _map;
        private readonly int[] _heapCell;
        private readonly int[] _heapCost;
        private readonly Vector2[] _smoothScratch;
        private readonly Vector3[] _streamlinePoints = new Vector3[StreamlineMaxSteps + 1];
        private int _heapSize;

        public FlowFieldSolver(FlowFieldWorldMap map)
        {
            _map = map ?? throw new ArgumentNullException(nameof(map));
            int cap = map.TotalCells * 2;
            _heapCell = new int[cap];
            _heapCost = new int[cap];
            _smoothScratch = new Vector2[map.TotalCells];
        }

        /// <summary>
        /// Runs seamless cross-tile Dijkstra integration over active tiles and builds smooth flow vectors (0 GC).
        /// </summary>
        public void BuildIntegrationAndFlow(FlowFieldInstance field)
        {
            int cellsX = _map.CellsX;
            int cellsZ = _map.CellsZ;
            int tileSize = _map.TileSizeCells;
            byte[] baseCost = _map.BaseCost;
            byte[] dynCost = _map.DynamicCost;
            byte[] edgeMask = _map.PassableEdgeMask;
            ushort[] integration = field.Integration;
            Vector2[] flow = field.Flow;
            bool[] activeTiles = field.ActiveTiles;

            // Reset only active tiles (O(active tiles), scales to huge worlds!)
            for (int tz = 0; tz < _map.TilesZ; tz++)
            {
                for (int tx = 0; tx < _map.TilesX; tx++)
                {
                    if (!activeTiles[_map.TileIndex(tx, tz)])
                    {
                        continue;
                    }

                    int x0 = tx * tileSize;
                    int z0 = tz * tileSize;
                    int x1 = x0 + tileSize;
                    int z1 = z0 + tileSize;
                    for (int cz = z0; cz < z1; cz++)
                    {
                        int rowStart = cz * cellsX;
                        for (int cx = x0; cx < x1; cx++)
                        {
                            int idx = rowStart + cx;
                            integration[idx] = UnreachableCost;
                            flow[idx] = Vector2.zero;
                        }
                    }
                }
            }

            int goalIdx = _map.CellIndex(field.GoalCellX, field.GoalCellZ);
            if (baseCost[goalIdx] >= FlowFieldWorldMap.WallCost)
            {
                field.NeedsRebuild = false;
                return;
            }

            _heapSize = 0;
            integration[goalIdx] = 0;
            HeapPush(goalIdx, 0);

            while (_heapSize > 0)
            {
                HeapPop(out int currIdx, out int currDist);
                if (currDist > integration[currIdx])
                {
                    continue;
                }

                int cx = currIdx % cellsX;
                int cz = currIdx / cellsX;
                byte mask = edgeMask[currIdx];

                bool canE = (mask & FlowFieldWorldMap.EdgeEast) != 0;
                bool canW = (mask & FlowFieldWorldMap.EdgeWest) != 0;
                bool canN = (mask & FlowFieldWorldMap.EdgeNorth) != 0;
                bool canS = (mask & FlowFieldWorldMap.EdgeSouth) != 0;

                // Cardinal neighbors
                if (canE) RelaxNeighbor(cx + 1, cz, currDist, CardinalStepScale, activeTiles, baseCost, dynCost, integration);
                if (canW) RelaxNeighbor(cx - 1, cz, currDist, CardinalStepScale, activeTiles, baseCost, dynCost, integration);
                if (canN) RelaxNeighbor(cx, cz + 1, currDist, CardinalStepScale, activeTiles, baseCost, dynCost, integration);
                if (canS) RelaxNeighbor(cx, cz - 1, currDist, CardinalStepScale, activeTiles, baseCost, dynCost, integration);

                // Diagonal neighbors (strictly no corner cutting: both orthogonal passages must be open!)
                if (canE && canN
                    && (edgeMask[currIdx + 1] & FlowFieldWorldMap.EdgeNorth) != 0
                    && (edgeMask[currIdx + cellsX] & FlowFieldWorldMap.EdgeEast) != 0)
                {
                    RelaxNeighbor(cx + 1, cz + 1, currDist, DiagonalStepScale, activeTiles, baseCost, dynCost, integration);
                }

                if (canW && canN
                    && (edgeMask[currIdx - 1] & FlowFieldWorldMap.EdgeNorth) != 0
                    && (edgeMask[currIdx + cellsX] & FlowFieldWorldMap.EdgeWest) != 0)
                {
                    RelaxNeighbor(cx - 1, cz + 1, currDist, DiagonalStepScale, activeTiles, baseCost, dynCost, integration);
                }

                if (canE && canS
                    && (edgeMask[currIdx + 1] & FlowFieldWorldMap.EdgeSouth) != 0
                    && (edgeMask[currIdx - cellsX] & FlowFieldWorldMap.EdgeEast) != 0)
                {
                    RelaxNeighbor(cx + 1, cz - 1, currDist, DiagonalStepScale, activeTiles, baseCost, dynCost, integration);
                }

                if (canW && canS
                    && (edgeMask[currIdx - 1] & FlowFieldWorldMap.EdgeSouth) != 0
                    && (edgeMask[currIdx - cellsX] & FlowFieldWorldMap.EdgeWest) != 0)
                {
                    RelaxNeighbor(cx - 1, cz - 1, currDist, DiagonalStepScale, activeTiles, baseCost, dynCost, integration);
                }
            }

            // Derive smooth unit flow vectors across all active tiles
            for (int tz = 0; tz < _map.TilesZ; tz++)
            {
                for (int tx = 0; tx < _map.TilesX; tx++)
                {
                    if (!activeTiles[_map.TileIndex(tx, tz)])
                    {
                        continue;
                    }

                    int x0 = tx * tileSize;
                    int z0 = tz * tileSize;
                    int x1 = x0 + tileSize;
                    int z1 = z0 + tileSize;

                    for (int cz = z0; cz < z1; cz++)
                    {
                        int rowStart = cz * cellsX;
                        for (int cx = x0; cx < x1; cx++)
                        {
                            int idx = rowStart + cx;
                            ushort selfInt = integration[idx];
                            if (selfInt == UnreachableCost || idx == goalIdx)
                            {
                                flow[idx] = Vector2.zero;
                                continue;
                            }

                            flow[idx] = ComputeCellFlowVector(cx, cz, idx, selfInt, edgeMask, integration, cellsX);
                        }
                    }
                }
            }

            // 1-pass laminar vector smoothing across open passable neighbors (eliminates 8-dir octagonal zigzags!)
            SmoothFlowVectors(field, activeTiles, edgeMask, integration, flow, cellsX, tileSize, goalIdx);

            field.IsValid = true;
            field.NeedsRebuild = false;
        }

        private void SmoothFlowVectors(
            FlowFieldInstance field,
            bool[] activeTiles,
            byte[] edgeMask,
            ushort[] integration,
            Vector2[] flow,
            int cellsX,
            int tileSize,
            int goalIdx)
        {
            for (int tz = 0; tz < _map.TilesZ; tz++)
            {
                for (int tx = 0; tx < _map.TilesX; tx++)
                {
                    if (!activeTiles[_map.TileIndex(tx, tz)])
                    {
                        continue;
                    }

                    int x0 = tx * tileSize;
                    int z0 = tz * tileSize;
                    for (int cz = z0; cz < z0 + tileSize; cz++)
                    {
                        int rowStart = cz * cellsX;
                        for (int cx = x0; cx < x0 + tileSize; cx++)
                        {
                            int idx = rowStart + cx;
                            Vector2 self = flow[idx];
                            if (idx == goalIdx || self.sqrMagnitude < 0.001f)
                            {
                                _smoothScratch[idx] = self;
                                continue;
                            }

                            byte mask = edgeMask[idx];
                            bool canE = (mask & FlowFieldWorldMap.EdgeEast) != 0;
                            bool canW = (mask & FlowFieldWorldMap.EdgeWest) != 0;
                            bool canN = (mask & FlowFieldWorldMap.EdgeNorth) != 0;
                            bool canS = (mask & FlowFieldWorldMap.EdgeSouth) != 0;

                            // Never average opposing vectors at a wall saddle point (prevents zero-vector deadlock on flat walls!)
                            Vector2 sum = self * 2.4f;
                            if (canE && integration[idx + 1] < UnreachableCost && Vector2.Dot(self, flow[idx + 1]) >= OpposingFlowDotThreshold)
                            {
                                sum += flow[idx + 1];
                            }

                            if (canW && integration[idx - 1] < UnreachableCost && Vector2.Dot(self, flow[idx - 1]) >= OpposingFlowDotThreshold)
                            {
                                sum += flow[idx - 1];
                            }

                            if (canN && integration[idx + cellsX] < UnreachableCost && Vector2.Dot(self, flow[idx + cellsX]) >= OpposingFlowDotThreshold)
                            {
                                sum += flow[idx + cellsX];
                            }

                            if (canS && integration[idx - cellsX] < UnreachableCost && Vector2.Dot(self, flow[idx - cellsX]) >= OpposingFlowDotThreshold)
                            {
                                sum += flow[idx - cellsX];
                            }

                            // Never let smoothing bend an arrow into a blocked wall or cliff!
                            if (!canE && sum.x > 0f) sum.x = 0f;
                            if (!canW && sum.x < 0f) sum.x = 0f;
                            if (!canN && sum.y > 0f) sum.y = 0f;
                            if (!canS && sum.y < 0f) sum.y = 0f;

                            _smoothScratch[idx] = sum.sqrMagnitude > 0.001f ? sum.normalized : self;
                        }
                    }
                }
            }

            for (int tz = 0; tz < _map.TilesZ; tz++)
            {
                for (int tx = 0; tx < _map.TilesX; tx++)
                {
                    if (!activeTiles[_map.TileIndex(tx, tz)])
                    {
                        continue;
                    }

                    int x0 = tx * tileSize;
                    int z0 = tz * tileSize;
                    for (int cz = z0; cz < z0 + tileSize; cz++)
                    {
                        int rowStart = cz * cellsX;
                        for (int cx = x0; cx < x0 + tileSize; cx++)
                        {
                            int idx = rowStart + cx;
                            flow[idx] = _smoothScratch[idx];
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Traces a short lookahead streamline along the flow field (~7m) and performs NavMesh string-pulling (funneling)
        /// plus exact upcoming bend prediction. Eliminates grid stair-stepping in corridors while staying 100% zero-alloc!
        /// </summary>
        public bool TrySampleFunneledDirection(
            FlowFieldInstance field,
            Vector3 worldPos,
            out Vector3 directionXZ,
            out float upcomingBendDeg,
            out float upcomingBendDist)
        {
            upcomingBendDeg = 0f;
            upcomingBendDist = 999f;

            if (!TrySampleDirectionBilinear(field, worldPos, out Vector3 baseDir))
            {
                directionXZ = Vector3.zero;
                return false;
            }

            _streamlinePoints[0] = worldPos;
            Vector3 cursor = worldPos;
            Vector3 prevDir = baseDir;
            int count = 0;

            for (int step = 1; step <= StreamlineMaxSteps; step++)
            {
                Vector3 nextPos = cursor + prevDir * StreamlineStepMeters;
                _map.WorldToCellClamped(nextPos, out int ncx, out int ncz);
                int nIdx = _map.CellIndex(ncx, ncz);

                if (!field.ActiveTiles[_map.CellToTileIndex(ncx, ncz)]
                    || _map.BaseCost[nIdx] >= FlowFieldWorldMap.WallCost
                    || field.Integration[nIdx] >= UnreachableCost)
                {
                    break;
                }

                float nextY = _map.SurfaceHeight[nIdx];
                if (Mathf.Abs(nextY - cursor.y) > MaxSampleHeightDelta * 1.25f)
                {
                    break;
                }

                nextPos.y = nextY;
                _streamlinePoints[step] = nextPos;
                count = step;

                if (ncx == field.GoalCellX && ncz == field.GoalCellZ)
                {
                    break;
                }

                if (!TrySampleDirectionBilinear(field, nextPos, out Vector3 nextDir))
                {
                    break;
                }

                cursor = nextPos;
                prevDir = nextDir;
            }

            // Two-tier string-pulling (0 GC):
            // 1) Prefer furthest clear waypoint with open wall clearance (< TightWallPaddingCost)
            //    so wide corners keep clean shoulder margin.
            // 2) If inside a narrow 2-cell corridor where all cells touch a wall, fall back to furthest
            //    clear walkable waypoint (< WallCost) so the wolf runs straight instead of zigzagging!
            Vector3 resolvedDir = baseDir;
            bool foundFunnel = false;

            for (int k = count; k >= 2; k--)
            {
                Vector3 candidate = _streamlinePoints[k];
                _map.WorldToCellClamped(candidate, out int ccx, out int ccz);
                if (_map.BaseCost[_map.CellIndex(ccx, ccz)] >= FlowFieldWorldMap.TightWallPaddingCost)
                {
                    continue;
                }

                if (!NavMesh.Raycast(worldPos, candidate, out _, NavMesh.AllAreas))
                {
                    Vector3 toCand = candidate - worldPos;
                    toCand.y = 0f;
                    if (toCand.sqrMagnitude > 0.04f)
                    {
                        resolvedDir = toCand.normalized;
                        foundFunnel = true;
                        break;
                    }
                }
            }

            if (!foundFunnel)
            {
                for (int k = count; k >= 2; k--)
                {
                    Vector3 candidate = _streamlinePoints[k];
                    if (!NavMesh.Raycast(worldPos, candidate, out _, NavMesh.AllAreas))
                    {
                        Vector3 toCand = candidate - worldPos;
                        toCand.y = 0f;
                        if (toCand.sqrMagnitude > 0.04f)
                        {
                            resolvedDir = toCand.normalized;
                            break;
                        }
                    }
                }
            }

            // Measure upcoming corridor bend using 2-step chords (~2.2m) against the smooth resolvedDir
            // so 1-cell grid quantization in narrow straight corridors never triggers false corner braking!
            for (int step = 2; step <= count; step++)
            {
                Vector3 chord = _streamlinePoints[step] - _streamlinePoints[step - 2];
                chord.y = 0f;
                if (chord.sqrMagnitude < 0.09f)
                {
                    continue;
                }

                float bendDeg = Vector3.Angle(resolvedDir, chord);
                if (bendDeg > upcomingBendDeg)
                {
                    upcomingBendDeg = bendDeg;
                }

                if (bendDeg >= SharpBendDetectDegrees && upcomingBendDist > 500f)
                {
                    upcomingBendDist = (step - 1) * StreamlineStepMeters;
                }
            }

            directionXZ = resolvedDir;
            return true;
        }

        /// <summary>
        /// Edge-Safe &amp; Height-Safe bilinear flow sampling across cells AND tile boundaries (0 GC).
        /// Never bleeds flow arrows across thin walls or 3D hill cliff drops!
        /// </summary>
        public bool TrySampleDirectionBilinear(FlowFieldInstance field, Vector3 worldPos, out Vector3 directionXZ)
        {
            directionXZ = Vector3.zero;
            if (field == null || !field.IsValid)
            {
                return false;
            }

            // 1. Resolve wolf's true surface-matched anchor cell (prevents rotated cliff overlap bug!)
            if (!TryFindSurfaceMatchedAnchorCell(field, worldPos, out int anchorCx, out int anchorCz))
            {
                return false;
            }

            float fx = (worldPos.x - _map.Origin.x) * _map.InvCellSize - 0.5f;
            float fz = (worldPos.z - _map.Origin.z) * _map.InvCellSize - 0.5f;

            int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, _map.CellsX - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt(fz), 0, _map.CellsZ - 1);
            int x1 = Mathf.Min(x0 + 1, _map.CellsX - 1);
            int z1 = Mathf.Min(z0 + 1, _map.CellsZ - 1);

            float tx = Mathf.Clamp01(fx - x0);
            float tz = Mathf.Clamp01(fz - z0);

            Vector2 anchorFlow = field.Flow[_map.CellIndex(anchorCx, anchorCz)];
            Vector2 accum = Vector2.zero;
            float weightSum = 0f;

            AccumulateConnectedCellSample(field, anchorCx, anchorCz, anchorFlow, worldPos.y, x0, z0, (1f - tx) * (1f - tz), ref accum, ref weightSum);
            AccumulateConnectedCellSample(field, anchorCx, anchorCz, anchorFlow, worldPos.y, x1, z0, tx * (1f - tz), ref accum, ref weightSum);
            AccumulateConnectedCellSample(field, anchorCx, anchorCz, anchorFlow, worldPos.y, x0, z1, (1f - tx) * tz, ref accum, ref weightSum);
            AccumulateConnectedCellSample(field, anchorCx, anchorCz, anchorFlow, worldPos.y, x1, z1, tx * tz, ref accum, ref weightSum);

            if (weightSum > 0.001f && accum.sqrMagnitude > 0.0004f)
            {
                accum.Normalize();
                directionXZ = new Vector3(accum.x, 0f, accum.y);
                return true;
            }

            int anchorIdx = _map.CellIndex(anchorCx, anchorCz);
            Vector2 v = field.Flow[anchorIdx];
            if (v.sqrMagnitude > 0.0004f)
            {
                v.Normalize();
                directionXZ = new Vector3(v.x, 0f, v.y);
                return true;
            }

            return false;
        }

        private bool TryFindSurfaceMatchedAnchorCell(FlowFieldInstance field, Vector3 worldPos, out int outCx, out int outCz)
        {
            _map.WorldToCellClamped(worldPos, out int cx, out int cz);
            if (IsValidSurfaceCell(field, cx, cz, worldPos.y))
            {
                outCx = cx;
                outCz = cz;
                return true;
            }

            // Wolf is near a rotated cliff or wall border where the cell center snapped to another elevation:
            // search immediate 3x3 cells for the closest walkable cell on the SAME elevation!
            int bestCx = -1;
            int bestCz = -1;
            float bestDistSqr = float.PositiveInfinity;

            int minX = Mathf.Max(0, cx - 1);
            int maxX = Mathf.Min(_map.CellsX - 1, cx + 1);
            int minZ = Mathf.Max(0, cz - 1);
            int maxZ = Mathf.Min(_map.CellsZ - 1, cz + 1);

            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if (!IsValidSurfaceCell(field, x, z, worldPos.y))
                    {
                        continue;
                    }

                    Vector3 cPos = _map.CellCenterToWorld(x, z, worldPos.y);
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

            if (bestCx >= 0)
            {
                outCx = bestCx;
                outCz = bestCz;
                return true;
            }

            // Last-resort fallback without strict height check (e.g. during large drop recovery)
            int homeIdx = _map.CellIndex(cx, cz);
            if (field.ActiveTiles[_map.CellToTileIndex(cx, cz)]
                && _map.BaseCost[homeIdx] < FlowFieldWorldMap.WallCost
                && field.Integration[homeIdx] < UnreachableCost)
            {
                outCx = cx;
                outCz = cz;
                return true;
            }

            outCx = cx;
            outCz = cz;
            return false;
        }

        private bool IsValidSurfaceCell(FlowFieldInstance field, int cx, int cz, float worldY)
        {
            if (!field.ActiveTiles[_map.CellToTileIndex(cx, cz)])
            {
                return false;
            }

            int idx = _map.CellIndex(cx, cz);
            if (_map.BaseCost[idx] >= FlowFieldWorldMap.WallCost || field.Integration[idx] >= UnreachableCost)
            {
                return false;
            }

            return Mathf.Abs(worldY - _map.SurfaceHeight[idx]) <= MaxSampleHeightDelta;
        }

        private void AccumulateConnectedCellSample(
            FlowFieldInstance field,
            int anchorCx,
            int anchorCz,
            Vector2 anchorFlow,
            float worldY,
            int cx,
            int cz,
            float weight,
            ref Vector2 accum,
            ref float weightSum)
        {
            if (weight <= 0.0001f || !IsValidSurfaceCell(field, cx, cz, worldY))
            {
                return;
            }

            if (!AreAdjacentCellsPassable(anchorCx, anchorCz, cx, cz))
            {
                return;
            }

            int idx = _map.CellIndex(cx, cz);
            Vector2 v = field.Flow[idx];
            if (v.sqrMagnitude <= 0.0004f)
            {
                return;
            }

            // Anti-saddle-point guard: never cancel opposing vectors across a wall split point!
            if (anchorFlow.sqrMagnitude > 0.0004f && Vector2.Dot(anchorFlow, v) < OpposingFlowDotThreshold)
            {
                return;
            }

            accum += v * weight;
            weightSum += weight;
        }

        private bool AreAdjacentCellsPassable(int ax, int az, int bx, int bz)
        {
            int dx = bx - ax;
            int dz = bz - az;
            if (dx == 0 && dz == 0)
            {
                return true;
            }

            if (dx < -1 || dx > 1 || dz < -1 || dz > 1)
            {
                return false;
            }

            byte[] mask = _map.PassableEdgeMask;
            int aIdx = _map.CellIndex(ax, az);
            byte aMask = mask[aIdx];

            if (dx == 1 && dz == 0) return (aMask & FlowFieldWorldMap.EdgeEast) != 0;
            if (dx == -1 && dz == 0) return (aMask & FlowFieldWorldMap.EdgeWest) != 0;
            if (dx == 0 && dz == 1) return (aMask & FlowFieldWorldMap.EdgeNorth) != 0;
            if (dx == 0 && dz == -1) return (aMask & FlowFieldWorldMap.EdgeSouth) != 0;

            // Diagonal neighbor: require BOTH orthogonal passages open so we never bleed across wall corners/cliffs!
            int cellsX = _map.CellsX;
            if (dx == 1 && dz == 1)
            {
                return (aMask & FlowFieldWorldMap.EdgeEast) != 0
                       && (aMask & FlowFieldWorldMap.EdgeNorth) != 0
                       && (mask[aIdx + 1] & FlowFieldWorldMap.EdgeNorth) != 0
                       && (mask[aIdx + cellsX] & FlowFieldWorldMap.EdgeEast) != 0;
            }

            if (dx == -1 && dz == 1)
            {
                return (aMask & FlowFieldWorldMap.EdgeWest) != 0
                       && (aMask & FlowFieldWorldMap.EdgeNorth) != 0
                       && (mask[aIdx - 1] & FlowFieldWorldMap.EdgeNorth) != 0
                       && (mask[aIdx + cellsX] & FlowFieldWorldMap.EdgeWest) != 0;
            }

            if (dx == 1 && dz == -1)
            {
                return (aMask & FlowFieldWorldMap.EdgeEast) != 0
                       && (aMask & FlowFieldWorldMap.EdgeSouth) != 0
                       && (mask[aIdx + 1] & FlowFieldWorldMap.EdgeSouth) != 0
                       && (mask[aIdx - cellsX] & FlowFieldWorldMap.EdgeEast) != 0;
            }

            return (aMask & FlowFieldWorldMap.EdgeWest) != 0
                   && (aMask & FlowFieldWorldMap.EdgeSouth) != 0
                   && (mask[aIdx - 1] & FlowFieldWorldMap.EdgeSouth) != 0
                   && (mask[aIdx - cellsX] & FlowFieldWorldMap.EdgeWest) != 0;
        }

        private void RelaxNeighbor(
            int nx,
            int nz,
            int currDist,
            int stepScale,
            bool[] activeTiles,
            byte[] baseCost,
            byte[] dynCost,
            ushort[] integration)
        {
            if (!activeTiles[_map.CellToTileIndex(nx, nz)])
            {
                return;
            }

            int nIdx = _map.CellIndex(nx, nz);
            byte bCost = baseCost[nIdx];
            if (bCost >= FlowFieldWorldMap.WallCost)
            {
                return;
            }

            int cellCost = bCost + dynCost[nIdx];
            if (cellCost > 250) cellCost = 250;

            int nextDist = currDist + cellCost * stepScale;
            if (nextDist >= UnreachableCost)
            {
                return;
            }

            if (nextDist < integration[nIdx])
            {
                integration[nIdx] = (ushort)nextDist;
                HeapPush(nIdx, nextDist);
            }
        }

        private static Vector2 ComputeCellFlowVector(
            int cx,
            int cz,
            int idx,
            ushort selfInt,
            byte[] edgeMask,
            ushort[] integration,
            int cellsX)
        {
            byte mask = edgeMask[idx];
            bool canE = (mask & FlowFieldWorldMap.EdgeEast) != 0;
            bool canW = (mask & FlowFieldWorldMap.EdgeWest) != 0;
            bool canN = (mask & FlowFieldWorldMap.EdgeNorth) != 0;
            bool canS = (mask & FlowFieldWorldMap.EdgeSouth) != 0;

            // Find steepest downhill neighbor (8-connected without corner-cutting)
            int bestDx = 0;
            int bestDz = 0;
            int bestInt = selfInt;

            if (canE && integration[idx + 1] < bestInt) { bestInt = integration[idx + 1]; bestDx = 1; bestDz = 0; }
            if (canW && integration[idx - 1] < bestInt) { bestInt = integration[idx - 1]; bestDx = -1; bestDz = 0; }
            if (canN && integration[idx + cellsX] < bestInt) { bestInt = integration[idx + cellsX]; bestDx = 0; bestDz = 1; }
            if (canS && integration[idx - cellsX] < bestInt) { bestInt = integration[idx - cellsX]; bestDx = 0; bestDz = -1; }

            if (canE && canN
                && (edgeMask[idx + 1] & FlowFieldWorldMap.EdgeNorth) != 0
                && (edgeMask[idx + cellsX] & FlowFieldWorldMap.EdgeEast) != 0
                && integration[idx + cellsX + 1] < bestInt)
            {
                bestInt = integration[idx + cellsX + 1]; bestDx = 1; bestDz = 1;
            }

            if (canW && canN
                && (edgeMask[idx - 1] & FlowFieldWorldMap.EdgeNorth) != 0
                && (edgeMask[idx + cellsX] & FlowFieldWorldMap.EdgeWest) != 0
                && integration[idx + cellsX - 1] < bestInt)
            {
                bestInt = integration[idx + cellsX - 1]; bestDx = -1; bestDz = 1;
            }

            if (canE && canS
                && (edgeMask[idx + 1] & FlowFieldWorldMap.EdgeSouth) != 0
                && (edgeMask[idx - cellsX] & FlowFieldWorldMap.EdgeEast) != 0
                && integration[idx - cellsX + 1] < bestInt)
            {
                bestInt = integration[idx - cellsX + 1]; bestDx = 1; bestDz = -1;
            }

            if (canW && canS
                && (edgeMask[idx - 1] & FlowFieldWorldMap.EdgeSouth) != 0
                && (edgeMask[idx - cellsX] & FlowFieldWorldMap.EdgeWest) != 0
                && integration[idx - cellsX - 1] < bestInt)
            {
                bestInt = integration[idx - cellsX - 1]; bestDx = -1; bestDz = -1;
            }

            // Smooth wall-aware gradient (works in open fields AND inside narrow maze corridors!)
            bool hasE = canE && integration[idx + 1] < UnreachableCost;
            bool hasW = canW && integration[idx - 1] < UnreachableCost;
            bool hasN = canN && integration[idx + cellsX] < UnreachableCost;
            bool hasS = canS && integration[idx - cellsX] < UnreachableCost;

            float gx = 0f;
            if (hasE && hasW) gx = integration[idx - 1] - integration[idx + 1];
            else if (hasE) gx = (selfInt - integration[idx + 1]) * 1.5f;
            else if (hasW) gx = (integration[idx - 1] - selfInt) * 1.5f;

            float gz = 0f;
            if (hasN && hasS) gz = integration[idx - cellsX] - integration[idx + cellsX];
            else if (hasN) gz = (selfInt - integration[idx + cellsX]) * 1.5f;
            else if (hasS) gz = (integration[idx - cellsX] - selfInt) * 1.5f;

            // Clamp gradient so it never pushes into a blocked wall or cliff
            if (!hasE && gx > 0f) gx = 0f;
            if (!hasW && gx < 0f) gx = 0f;
            if (!hasN && gz > 0f) gz = 0f;
            if (!hasS && gz < 0f) gz = 0f;

            Vector2 grad = new Vector2(gx, gz);
            if (grad.sqrMagnitude > 0.01f)
            {
                grad.Normalize();
                if (bestDx != 0 || bestDz != 0)
                {
                    Vector2 best = new Vector2(bestDx, bestDz).normalized;
                    Vector2 blended = grad * 0.72f + best * 0.28f;
                    if (!hasE && blended.x > 0f) blended.x = 0f;
                    if (!hasW && blended.x < 0f) blended.x = 0f;
                    if (!hasN && blended.y > 0f) blended.y = 0f;
                    if (!hasS && blended.y < 0f) blended.y = 0f;
                    if (blended.sqrMagnitude > 0.001f)
                    {
                        return blended.normalized;
                    }
                }

                return grad;
            }

            if (bestDx != 0 || bestDz != 0)
            {
                return new Vector2(bestDx, bestDz).normalized;
            }

            // Deterministic wall-tangent tie-breaker if cell sits on an exact symmetric saddle point beside a wall
            if ((!hasW || !hasE) && (hasN || hasS))
            {
                return hasN ? Vector2.up : Vector2.down;
            }

            if ((!hasN || !hasS) && (hasE || hasW))
            {
                return hasE ? Vector2.right : Vector2.left;
            }

            return Vector2.zero;
        }

        private void HeapPush(int cellIdx, int cost)
        {
            if (_heapSize >= _heapCell.Length)
            {
                return;
            }

            int i = _heapSize++;
            _heapCell[i] = cellIdx;
            _heapCost[i] = cost;

            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (_heapCost[parent] <= _heapCost[i])
                {
                    break;
                }

                Swap(i, parent);
                i = parent;
            }
        }

        private void HeapPop(out int cellIdx, out int cost)
        {
            cellIdx = _heapCell[0];
            cost = _heapCost[0];
            _heapSize--;

            if (_heapSize <= 0)
            {
                return;
            }

            _heapCell[0] = _heapCell[_heapSize];
            _heapCost[0] = _heapCost[_heapSize];

            int i = 0;
            while (true)
            {
                int left = (i << 1) + 1;
                int right = left + 1;
                int smallest = i;

                if (left < _heapSize && _heapCost[left] < _heapCost[smallest])
                {
                    smallest = left;
                }

                if (right < _heapSize && _heapCost[right] < _heapCost[smallest])
                {
                    smallest = right;
                }

                if (smallest == i)
                {
                    break;
                }

                Swap(i, smallest);
                i = smallest;
            }
        }

        private void Swap(int a, int b)
        {
            int tc = _heapCell[a];
            _heapCell[a] = _heapCell[b];
            _heapCell[b] = tc;

            int td = _heapCost[a];
            _heapCost[a] = _heapCost[b];
            _heapCost[b] = td;
        }
    }
}
