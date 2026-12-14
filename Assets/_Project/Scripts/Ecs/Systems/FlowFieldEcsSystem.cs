using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using UnityEngine;
using WolfPack.Ecs.FlowField;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.UI.Views;

namespace WolfPack.Ecs
{
    public sealed class FlowFieldEcsSystem : IProtoInitSystem, IProtoRunSystem, IProtoDestroySystem
    {
        private static readonly bool EnableDynamicJamRebuild = false; // Layer 1-2 isolation; enabled with 3x3 jam density in Layer 3
        private const float DynamicStampRebuildIntervalSeconds = 0.65f;
        private const float DebugRefreshIntervalSeconds = 0.12f;
        private const float JammedWolfSpeedThreshold = 0.65f;
        private const float JammedWolfMaxSteerAngle = 40f;
        private const int MinJammedWolvesForCellCost = 3;
        private const byte JammedWolfExtraCost = 3;
        private const byte CrowdDynamicCostCap = 12;
        private const byte StoppedBlockStampCost = 18;
        private const float StoppedBlockSpeedSqrThreshold = 0.09f; // < 0.3 m/s = stationary barricade/gate
        private const float MovingBlockStampPadding = 0.65f;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        private static readonly Color TileGridColor = new Color(0.28f, 0.56f, 0.82f, 0.45f);
        private static readonly Color PortalColor = new Color(0.15f, 0.95f, 1.00f, 0.85f);
        private static readonly Color FlowArrowColor = new Color(0.22f, 0.96f, 0.45f, 0.90f);
        private static readonly Color CrowdHeatColor = new Color(1.00f, 0.72f, 0.12f, 0.85f);
        private static readonly Color ObstacleHeatColor = new Color(1.00f, 0.22f, 0.18f, 0.92f);
        private static readonly Color WallCellColor = new Color(0.35f, 0.35f, 0.42f, 0.38f);
        private static readonly Color GoalMarkerColor = new Color(1.00f, 0.92f, 0.20f, 1.00f);

        private readonly WolfPackAspect _aspect;
        private readonly FlowFieldCache _flowFieldCache;
        private readonly DynamicObstacleRegistry _obstacleRegistry;
        private readonly IInputService _inputService;
        private readonly FlowFieldDebugView _debugView;

        private readonly List<int> _activeFieldIds = new List<int>(8);
        private readonly bool[] _livePackTileMask;
        private readonly byte[] _cellJammedCounts;

        private float _stampTimer;
        private float _debugRefreshTimer;

        public FlowFieldEcsSystem(
            WolfPackAspect aspect,
            FlowFieldCache flowFieldCache,
            DynamicObstacleRegistry obstacleRegistry,
            IInputService inputService,
            FlowFieldDebugView debugView)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _flowFieldCache = flowFieldCache ?? throw new ArgumentNullException(nameof(flowFieldCache));
            _obstacleRegistry = obstacleRegistry ?? throw new ArgumentNullException(nameof(obstacleRegistry));
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _debugView = debugView;
            _livePackTileMask = new bool[_flowFieldCache.Map.TotalTiles];
            _cellJammedCounts = new byte[_flowFieldCache.Map.TotalCells];
        }

        public void Init(IProtoSystems systems)
        {
            _flowFieldCache.InitializeFromNavMesh();
            _inputService.OnFlowFieldDebugHotkeyPressed += HandleToggleDebug;
            if (_debugView != null)
            {
                _debugView.SetVisible(false);
            }
        }

        public void Destroy()
        {
            _inputService.OnFlowFieldDebugHotkeyPressed -= HandleToggleDebug;
            if (_debugView != null)
            {
                _debugView.SetVisible(false);
            }
        }

        public void Run()
        {
            if (EnableDynamicJamRebuild)
            {
                float dt = Time.deltaTime;
                _stampTimer -= dt;

                if (_stampTimer <= 0f)
                {
                    _stampTimer = DynamicStampRebuildIntervalSeconds;
                    StampDynamicCostsAndRebuildActiveFields();
                }
            }

            if (_debugView != null && _debugView.IsVisible)
            {
                _debugRefreshTimer -= Time.unscaledDeltaTime;
                if (_debugRefreshTimer <= 0f)
                {
                    _debugRefreshTimer = DebugRefreshIntervalSeconds;
                    RefreshDebugOverlay();
                }
            }
        }

        private void StampDynamicCostsAndRebuildActiveFields()
        {
            FlowFieldWorldMap map = _flowFieldCache.Map;
            _activeFieldIds.Clear();
            Array.Clear(_livePackTileMask, 0, _livePackTileMask.Length);

            bool anyMoving = false;
            foreach (ProtoEntity entity in _aspect.MovingWolves)
            {
                anyMoving = true;
                int fid = _aspect.MoveIntent.Get(entity).FlowFieldId;
                if (fid != FlowFieldCache.InvalidFieldId && !_activeFieldIds.Contains(fid))
                {
                    _activeFieldIds.Add(fid);
                }

                Vector3 pos = _aspect.Position.Get(entity).Value;
                map.WorldToCellClamped(pos, out int cx, out int cz);
                _livePackTileMask[map.CellToTileIndex(cx, cz)] = true;
            }

            if (!anyMoving)
            {
                return;
            }

            map.ClearDynamicCost();
            Array.Clear(_cellJammedCounts, 0, _cellJammedCounts.Length);

            // 1. Count ONLY genuinely stuck/stopped wolves per cell — NEVER stamp wolves that are
            // actively turning/pivoting, otherwise the pack stamps a cost mountain under its own feet
            // and flips its own Flow Field arrows backward!
            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                bool isMoving = _aspect.MovingTag.Has(entity);
                bool isJammed;
                if (!isMoving)
                {
                    isJammed = true;
                }
                else
                {
                    ref Velocity vel = ref _aspect.Velocity.Get(entity);
                    ref MoveIntent intent = ref _aspect.MoveIntent.Get(entity);
                    ref SteeringState steer = ref _aspect.SteeringState.Get(entity);
                    isJammed = !steer.IsPivotingInPlace
                               && vel.RealWorldSpeed < JammedWolfSpeedThreshold
                               && Mathf.Abs(intent.LastSteerAngleDeg) < JammedWolfMaxSteerAngle;
                }

                if (!isJammed)
                {
                    continue;
                }

                Vector3 pos = _aspect.Position.Get(entity).Value;
                map.WorldToCellClamped(pos, out int cx, out int cz);
                int idx = map.CellIndex(cx, cz);
                if (_cellJammedCounts[idx] < 20)
                {
                    _cellJammedCounts[idx]++;
                }
            }

            int totalCells = map.TotalCells;
            for (int idx = 0; idx < totalCells; idx++)
            {
                byte jammed = _cellJammedCounts[idx];
                if (jammed >= MinJammedWolvesForCellCost && map.BaseCost[idx] < FlowFieldWorldMap.WallCost)
                {
                    int extra = (jammed - MinJammedWolvesForCellCost + 1) * JammedWolfExtraCost;
                    map.DynamicCost[idx] = (byte)(extra > CrowdDynamicCostCap ? CrowdDynamicCostCap : extra);
                }
            }

            // 2. Fast-moving blocks & rotating turnstile blades are handled at full framerate by
            // local predictive DynamicObstacleAvoidanceSolver (stamping fast movers into a 0.6s Dijkstra grid
            // creates lagging ghost walls that flip flow arrows 150 deg under wolves!).
            // Stamp ONLY genuinely stationary/closed barricades (< 0.3 m/s) into the macro Flow Field.
            IReadOnlyList<MovingObstacle> blocks = _obstacleRegistry.MovingObstacles;
            for (int i = 0; i < blocks.Count; i++)
            {
                MovingObstacle block = blocks[i];
                if (block != null
                    && block.isActiveAndEnabled
                    && block.CurrentVelocity.sqrMagnitude < StoppedBlockSpeedSqrThreshold)
                {
                    map.StampOrientedBoxDynamicCost(block.transform, UnitCubeHalfExtents, MovingBlockStampPadding, StoppedBlockStampCost);
                }
            }

            // 3. Rebuild only currently active cached Flow Fields across their active tile corridor
            for (int i = 0; i < _activeFieldIds.Count; i++)
            {
                _flowFieldCache.RebuildSlotById(_activeFieldIds[i], _livePackTileMask);
            }
        }

        private void HandleToggleDebug()
        {
            if (_debugView == null)
            {
                return;
            }

            _debugView.ToggleVisible();
            if (_debugView.IsVisible)
            {
                _debugRefreshTimer = 0f;
                RefreshDebugOverlay();
            }
        }

        private void RefreshDebugOverlay()
        {
            _debugView.ClearLines();
            FlowFieldWorldMap map = _flowFieldCache.Map;
            FlowFieldInstance field = _flowFieldCache.GetPrimaryDebugField();

            float tileWorldSize = map.TileSizeCells * map.CellSize;
            float cellHalf = map.CellSize * 0.42f;
            float arrowLen = map.CellSize * 0.62f;

            // 1. Active tile grid borders (or full tile grid if no order issued yet)
            for (int tz = 0; tz < map.TilesZ; tz++)
            {
                for (int tx = 0; tx < map.TilesX; tx++)
                {
                    int tileIdx = map.TileIndex(tx, tz);
                    if (field != null && !field.ActiveTiles[tileIdx])
                    {
                        continue;
                    }

                    float x0 = map.Origin.x + tx * tileWorldSize;
                    float z0 = map.Origin.z + tz * tileWorldSize;
                    float x1 = x0 + tileWorldSize;
                    float z1 = z0 + tileWorldSize;
                    float y = 0.22f;

                    _debugView.AddLine(new Vector3(x0, y, z0), new Vector3(x1, y, z0), TileGridColor);
                    _debugView.AddLine(new Vector3(x1, y, z0), new Vector3(x1, y, z1), TileGridColor);
                    _debugView.AddLine(new Vector3(x1, y, z1), new Vector3(x0, y, z1), TileGridColor);
                    _debugView.AddLine(new Vector3(x0, y, z1), new Vector3(x0, y, z0), TileGridColor);
                }
            }

            // 2. Portals on active tile boundaries
            IReadOnlyList<FlowFieldPortalSegment> portals = _flowFieldCache.PortalGraph.DebugPortals;
            for (int i = 0; i < portals.Count; i++)
            {
                FlowFieldPortalSegment p = portals[i];
                if (field == null || (field.ActiveTiles[p.TileA] && field.ActiveTiles[p.TileB]))
                {
                    _debugView.AddLine(p.Start, p.End, PortalColor);
                }
            }

            if (field == null)
            {
                return;
            }

            // 3. Cells inside active tiles: flow arrows, crowd/obstacle dynamic stamps, and walls
            int tileSize = map.TileSizeCells;
            for (int tz = 0; tz < map.TilesZ; tz++)
            {
                for (int tx = 0; tx < map.TilesX; tx++)
                {
                    if (!field.ActiveTiles[map.TileIndex(tx, tz)])
                    {
                        continue;
                    }

                    int x0 = tx * tileSize;
                    int z0 = tz * tileSize;
                    for (int cz = z0; cz < z0 + tileSize; cz++)
                    {
                        for (int cx = x0; cx < x0 + tileSize; cx++)
                        {
                            int idx = map.CellIndex(cx, cz);
                            float y = map.SurfaceHeight[idx] + 0.16f;
                            Vector3 center = map.CellCenterToWorld(cx, cz, y);

                            if (map.BaseCost[idx] >= FlowFieldWorldMap.WallCost)
                            {
                                _debugView.AddSquareXZ(center, cellHalf * 0.65f, WallCellColor);
                                continue;
                            }

                            byte dyn = map.DynamicCost[idx];
                            if (dyn >= StoppedBlockStampCost)
                            {
                                _debugView.AddSquareXZ(center, cellHalf, ObstacleHeatColor);
                            }
                            else if (dyn >= JammedWolfExtraCost)
                            {
                                _debugView.AddSquareXZ(center, cellHalf * 0.85f, CrowdHeatColor);
                            }

                            if (field.Integration[idx] < FlowFieldSolver.UnreachableCost)
                            {
                                Vector2 dir = field.Flow[idx];
                                if (dir.sqrMagnitude > 0.01f)
                                {
                                    Vector3 dir3 = new Vector3(dir.x, 0f, dir.y).normalized;
                                    _debugView.AddArrow(center - dir3 * (arrowLen * 0.45f), dir3, arrowLen, FlowArrowColor);
                                }
                            }
                        }
                    }
                }
            }

            // 4. Goal cell beacon
            Vector3 goalPos = field.GoalWorldPosition + new Vector3(0f, 0.25f, 0f);
            _debugView.AddSquareXZ(goalPos, map.CellSize * 0.65f, GoalMarkerColor);
            _debugView.AddLine(goalPos, goalPos + Vector3.up * 2.5f, GoalMarkerColor);
        }
    }
}
