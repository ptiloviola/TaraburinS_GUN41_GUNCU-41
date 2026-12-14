using System;
using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Ecs.FlowField
{
    public readonly struct FlowFieldPortalSegment
    {
        public readonly Vector3 Start;
        public readonly Vector3 End;
        public readonly int TileA;
        public readonly int TileB;

        public FlowFieldPortalSegment(Vector3 start, Vector3 end, int tileA, int tileB)
        {
            Start = start;
            End = end;
            TileA = tileA;
            TileB = tileB;
        }
    }

    public sealed class FlowFieldPortalGraph
    {
        private readonly FlowFieldWorldMap _map;
        private readonly List<int>[] _tileNeighbors;
        private readonly List<FlowFieldPortalSegment> _debugPortals = new List<FlowFieldPortalSegment>(256);

        // Reusable zero-alloc buffers for tile-level Macro-BFS / Macro-A*
        private readonly int[] _tileParent;
        private readonly int[] _tileDist;
        private readonly int[] _bfsQueue;

        public IReadOnlyList<FlowFieldPortalSegment> DebugPortals => _debugPortals;

        public FlowFieldPortalGraph(FlowFieldWorldMap map)
        {
            _map = map ?? throw new ArgumentNullException(nameof(map));
            _tileNeighbors = new List<int>[map.TotalTiles];
            for (int i = 0; i < map.TotalTiles; i++)
            {
                _tileNeighbors[i] = new List<int>(8);
            }

            _tileParent = new int[map.TotalTiles];
            _tileDist = new int[map.TotalTiles];
            _bfsQueue = new int[map.TotalTiles];
        }

        public void BuildPortals()
        {
            _debugPortals.Clear();
            for (int i = 0; i < _tileNeighbors.Length; i++)
            {
                _tileNeighbors[i].Clear();
            }

            int tileSize = _map.TileSizeCells;

            // Scan vertical shared edges: (tx, tz) <-> (tx + 1, tz)
            for (int tz = 0; tz < _map.TilesZ; tz++)
            {
                for (int tx = 0; tx < _map.TilesX - 1; tx++)
                {
                    int tileA = _map.TileIndex(tx, tz);
                    int tileB = _map.TileIndex(tx + 1, tz);
                    int cxA = (tx + 1) * tileSize - 1;
                    int zStart = tz * tileSize;
                    int zEnd = zStart + tileSize;

                    int runStart = -1;
                    for (int cz = zStart; cz <= zEnd; cz++)
                    {
                        bool open = cz < zEnd
                                    && (_map.PassableEdgeMask[_map.CellIndex(cxA, cz)] & FlowFieldWorldMap.EdgeEast) != 0;
                        if (open && runStart < 0)
                        {
                            runStart = cz;
                        }
                        else if (!open && runStart >= 0)
                        {
                            RegisterPortal(tileA, tileB, cxA, runStart, cxA, cz - 1, isVerticalEdge: true);
                            runStart = -1;
                        }
                    }
                }
            }

            // Scan horizontal shared edges: (tx, tz) <-> (tx, tz + 1)
            for (int tz = 0; tz < _map.TilesZ - 1; tz++)
            {
                for (int tx = 0; tx < _map.TilesX; tx++)
                {
                    int tileA = _map.TileIndex(tx, tz);
                    int tileB = _map.TileIndex(tx, tz + 1);
                    int czA = (tz + 1) * tileSize - 1;
                    int xStart = tx * tileSize;
                    int xEnd = xStart + tileSize;

                    int runStart = -1;
                    for (int cx = xStart; cx <= xEnd; cx++)
                    {
                        bool open = cx < xEnd
                                    && (_map.PassableEdgeMask[_map.CellIndex(cx, czA)] & FlowFieldWorldMap.EdgeNorth) != 0;
                        if (open && runStart < 0)
                        {
                            runStart = cx;
                        }
                        else if (!open && runStart >= 0)
                        {
                            RegisterPortal(tileA, tileB, runStart, czA, cx - 1, czA, isVerticalEdge: false);
                            runStart = -1;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Uses portal connectivity from goalTileIdx to all occupied source tiles to activate
        /// only the relevant tile corridor (plus 1-tile lateral padding for alternative bypasses).
        /// Scales cleanly to arbitrarily long maps!
        /// </summary>
        public void ComputeActiveTileCorridor(int goalTileIdx, bool[] sourceTileMask, bool[] outActiveTileMask)
        {
            int totalTiles = _map.TotalTiles;

            // For standard maps (<= 144 tiles, e.g. 150x150m = 100 tiles), full Dijkstra takes ~0.4 ms
            // amortized (< 0.01 ms/frame) and guarantees 100% maze connectivity even when a wall splits
            // a single tile into disconnected inside/outside rooms!
            // (For massive >180m streaming worlds, region-split portals per tile will be used.)
            if (totalTiles <= 144)
            {
                for (int i = 0; i < totalTiles; i++)
                {
                    outActiveTileMask[i] = true;
                }

                return;
            }

            Array.Clear(outActiveTileMask, 0, totalTiles);

            for (int i = 0; i < totalTiles; i++)
            {
                _tileDist[i] = -1;
                _tileParent[i] = -1;
            }

            int remainingSources = 0;
            if (sourceTileMask != null)
            {
                for (int i = 0; i < totalTiles; i++)
                {
                    if (sourceTileMask[i])
                    {
                        remainingSources++;
                    }
                }
            }

            int head = 0;
            int tail = 0;
            _tileDist[goalTileIdx] = 0;
            _bfsQueue[tail++] = goalTileIdx;

            while (head < tail)
            {
                int current = _bfsQueue[head++];
                if (sourceTileMask != null && sourceTileMask[current])
                {
                    remainingSources--;
                    if (remainingSources <= 0)
                    {
                        // Reached all occupied pack tiles — stop expanding further on huge/long maps!
                        break;
                    }
                }

                List<int> neighbors = _tileNeighbors[current];
                for (int i = 0; i < neighbors.Count; i++)
                {
                    int next = neighbors[i];
                    if (_tileDist[next] >= 0)
                    {
                        continue;
                    }

                    _tileDist[next] = _tileDist[current] + 1;
                    _tileParent[next] = current;
                    _bfsQueue[tail++] = next;
                }
            }

            // Always activate goal tile + its 1-tile ring
            ActivateTileWithPadding(goalTileIdx, outActiveTileMask);

            if (sourceTileMask != null)
            {
                for (int i = 0; i < totalTiles; i++)
                {
                    if (!sourceTileMask[i])
                    {
                        continue;
                    }

                    // Trace macro path back to goal and pad 1 tile laterally so crowd bypass corridors are included!
                    int cursor = i;
                    int safety = totalTiles;
                    while (cursor >= 0 && safety-- > 0)
                    {
                        ActivateTileWithPadding(cursor, outActiveTileMask);
                        cursor = _tileParent[cursor];
                    }
                }
            }
        }

        private void ActivateTileWithPadding(int tileIdx, bool[] activeMask)
        {
            int tx = tileIdx % _map.TilesX;
            int tz = tileIdx / _map.TilesX;

            int minX = Mathf.Max(0, tx - 1);
            int maxX = Mathf.Min(_map.TilesX - 1, tx + 1);
            int minZ = Mathf.Max(0, tz - 1);
            int maxZ = Mathf.Min(_map.TilesZ - 1, tz + 1);

            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    activeMask[_map.TileIndex(x, z)] = true;
                }
            }
        }

        private void RegisterPortal(int tileA, int tileB, int startX, int startZ, int endX, int endZ, bool isVerticalEdge)
        {
            if (!_tileNeighbors[tileA].Contains(tileB))
            {
                _tileNeighbors[tileA].Add(tileB);
            }

            if (!_tileNeighbors[tileB].Contains(tileA))
            {
                _tileNeighbors[tileB].Add(tileA);
            }

            float halfCell = _map.CellSize * 0.5f;
            float y = Mathf.Max(
                _map.SurfaceHeight[_map.CellIndex(startX, startZ)],
                _map.SurfaceHeight[_map.CellIndex(endX, endZ)]) + 0.14f;

            Vector3 pStart = _map.CellCenterToWorld(startX, startZ, y);
            Vector3 pEnd = _map.CellCenterToWorld(endX, endZ, y);

            if (isVerticalEdge)
            {
                pStart.x += halfCell;
                pEnd.x += halfCell;
                pStart.z -= halfCell * 0.8f;
                pEnd.z += halfCell * 0.8f;
            }
            else
            {
                pStart.z += halfCell;
                pEnd.z += halfCell;
                pStart.x -= halfCell * 0.8f;
                pEnd.x += halfCell * 0.8f;
            }

            _debugPortals.Add(new FlowFieldPortalSegment(pStart, pEnd, tileA, tileB));
        }
    }
}
