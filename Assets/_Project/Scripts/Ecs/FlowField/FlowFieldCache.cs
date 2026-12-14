using System;
using UnityEngine;

namespace WolfPack.Ecs.FlowField
{
    public sealed class FlowFieldCache
    {
        public const int InvalidFieldId = -1;
        private const int MaxCachedFields = 8;

        private readonly FlowFieldWorldMap _map;
        private readonly FlowFieldPortalGraph _portalGraph;
        private readonly FlowFieldSolver _solver;
        private readonly FlowFieldInstance[] _slots;
        private readonly bool[] _corridorScratch;

        private int _nextFieldId = 1;
        private int _primaryDebugSlotIndex = -1;

        public FlowFieldWorldMap Map => _map;
        public FlowFieldPortalGraph PortalGraph => _portalGraph;

        public FlowFieldCache(FlowFieldWorldMap map)
        {
            _map = map ?? throw new ArgumentNullException(nameof(map));
            _portalGraph = new FlowFieldPortalGraph(map);
            _solver = new FlowFieldSolver(map);
            _slots = new FlowFieldInstance[MaxCachedFields];
            for (int i = 0; i < MaxCachedFields; i++)
            {
                _slots[i] = new FlowFieldInstance(map.TotalTiles, map.TotalCells);
            }

            _corridorScratch = new bool[map.TotalTiles];
        }

        public void InitializeFromNavMesh()
        {
            _map.BakeFromNavMesh();
            _portalGraph.BuildPortals();
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i].IsValid = false;
                _slots[i].FieldId = InvalidFieldId;
            }

            _primaryDebugSlotIndex = -1;
        }

        public int AcquireOrGetField(Vector3 worldTarget, bool[] sourceTileMask)
        {
            if (!_map.IsBaked)
            {
                InitializeFromNavMesh();
            }

            _map.FindNearestWalkableCell(worldTarget, out int goalCx, out int goalCz);
            int goalTileIdx = _map.CellToTileIndex(goalCx, goalCz);
            int frame = Time.frameCount;

            // 1. Check cache hit for identical goal cell
            for (int i = 0; i < _slots.Length; i++)
            {
                FlowFieldInstance slot = _slots[i];
                if (slot.IsValid && slot.GoalCellX == goalCx && slot.GoalCellZ == goalCz)
                {
                    slot.LastUsedFrame = frame;
                    _primaryDebugSlotIndex = i;

                    _portalGraph.ComputeActiveTileCorridor(goalTileIdx, sourceTileMask, _corridorScratch);
                    bool expanded = MergeActiveTiles(slot.ActiveTiles, _corridorScratch);
                    if (expanded || slot.NeedsRebuild)
                    {
                        _solver.BuildIntegrationAndFlow(slot);
                    }

                    return slot.FieldId;
                }
            }

            // 2. Evict least recently used slot
            int victimIndex = 0;
            int oldestFrame = int.MaxValue;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].IsValid)
                {
                    victimIndex = i;
                    break;
                }

                if (_slots[i].LastUsedFrame < oldestFrame)
                {
                    oldestFrame = _slots[i].LastUsedFrame;
                    victimIndex = i;
                }
            }

            FlowFieldInstance chosen = _slots[victimIndex];
            chosen.FieldId = _nextFieldId++;
            chosen.GoalCellX = goalCx;
            chosen.GoalCellZ = goalCz;
            chosen.GoalWorldPosition = _map.CellCenterToWorld(goalCx, goalCz, _map.SurfaceHeight[_map.CellIndex(goalCx, goalCz)]);
            chosen.LastUsedFrame = frame;

            _portalGraph.ComputeActiveTileCorridor(goalTileIdx, sourceTileMask, chosen.ActiveTiles);
            _solver.BuildIntegrationAndFlow(chosen);

            _primaryDebugSlotIndex = victimIndex;
            return chosen.FieldId;
        }

        public void RebuildSlotById(int fieldId, bool[] livePackTileMask)
        {
            FlowFieldInstance slot = FindSlot(fieldId);
            if (slot == null)
            {
                return;
            }

            int goalTileIdx = _map.CellToTileIndex(slot.GoalCellX, slot.GoalCellZ);
            _portalGraph.ComputeActiveTileCorridor(goalTileIdx, livePackTileMask, slot.ActiveTiles);
            _solver.BuildIntegrationAndFlow(slot);
        }

        public bool TrySampleDirection(int fieldId, Vector3 worldPos, out Vector3 directionXZ)
        {
            FlowFieldInstance slot = FindSlot(fieldId);
            if (slot == null)
            {
                directionXZ = Vector3.zero;
                return false;
            }

            slot.LastUsedFrame = Time.frameCount;
            return _solver.TrySampleDirectionBilinear(slot, worldPos, out directionXZ);
        }

        public bool TrySampleFunneledDirection(
            int fieldId,
            Vector3 worldPos,
            out Vector3 directionXZ,
            out float upcomingBendDeg,
            out float upcomingBendDist)
        {
            FlowFieldInstance slot = FindSlot(fieldId);
            if (slot == null)
            {
                directionXZ = Vector3.zero;
                upcomingBendDeg = 0f;
                upcomingBendDist = 999f;
                return false;
            }

            slot.LastUsedFrame = Time.frameCount;
            return _solver.TrySampleFunneledDirection(slot, worldPos, out directionXZ, out upcomingBendDeg, out upcomingBendDist);
        }

        public FlowFieldInstance GetPrimaryDebugField()
        {
            if (_primaryDebugSlotIndex >= 0 && _primaryDebugSlotIndex < _slots.Length && _slots[_primaryDebugSlotIndex].IsValid)
            {
                return _slots[_primaryDebugSlotIndex];
            }

            return null;
        }

        public FlowFieldInstance FindSlot(int fieldId)
        {
            if (fieldId == InvalidFieldId)
            {
                return null;
            }

            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].IsValid && _slots[i].FieldId == fieldId)
                {
                    return _slots[i];
                }
            }

            return null;
        }

        private static bool MergeActiveTiles(bool[] target, bool[] addition)
        {
            bool changed = false;
            for (int i = 0; i < target.Length; i++)
            {
                if (addition[i] && !target[i])
                {
                    target[i] = true;
                    changed = true;
                }
            }

            return changed;
        }
    }
}
