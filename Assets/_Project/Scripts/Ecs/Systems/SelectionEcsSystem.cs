using System;
using System.Collections.Generic;
using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Units;

namespace WolfPack.Ecs
{
    public sealed class SelectionEcsSystem : IProtoInitSystem, IProtoRunSystem
    {
        private const float MaxSelectionRayDistance = 300f;
        private const float ScreenProjectionHeightOffset = 0.65f;

        private readonly WolfPackAspect _aspect;
        private readonly EcsInputRequestBuffer _inputBuffer;
        private readonly EcsWorldState _worldState;
        private readonly Camera _sceneCamera;
        private readonly List<ProtoEntity> _clearScratch = new List<ProtoEntity>(600);

        private ProtoWorld _world;

        public SelectionEcsSystem(
            WolfPackAspect aspect,
            EcsInputRequestBuffer inputBuffer,
            EcsWorldState worldState,
            Camera sceneCamera)
        {
            _aspect = aspect ?? throw new ArgumentNullException(nameof(aspect));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
            _worldState = worldState ?? throw new ArgumentNullException(nameof(worldState));
            _sceneCamera = sceneCamera != null ? sceneCamera : throw new ArgumentNullException(nameof(sceneCamera));
        }

        public void Init(IProtoSystems systems)
        {
            _world = systems.World();
        }

        public void Run()
        {
            bool changed = false;

            if (_inputBuffer.TryConsumeSelectAll())
            {
                SelectAllWolves();
                changed = true;
            }

            if (_inputBuffer.TryConsumeBoxSelect(out EcsBoxSelectRequest boxRequest))
            {
                ApplyBoxSelection(in boxRequest);
                changed = true;
            }

            if (_inputBuffer.TryConsumeClickSelect(out EcsClickSelectRequest clickRequest))
            {
                ApplyClickSelection(in clickRequest);
                changed = true;
            }

            if (changed)
            {
                _worldState.SelectedWolves = _aspect.SelectedTag.Len();
            }
        }

        private void SelectAllWolves()
        {
            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                _aspect.SelectedTag.GetOrAdd(entity);
            }
        }

        private void ApplyBoxSelection(in EcsBoxSelectRequest request)
        {
            if (!request.IsAdditive)
            {
                ClearAllSelection();
            }

            Rect rect = request.ScreenRect;
            foreach (ProtoEntity entity in _aspect.AllWolves)
            {
                Vector3 worldPos = _aspect.Position.Get(entity).Value;
                worldPos.y += ScreenProjectionHeightOffset;
                Vector3 screenPos = _sceneCamera.WorldToScreenPoint(worldPos);
                if (screenPos.z > 0f && rect.Contains(new Vector2(screenPos.x, screenPos.y)))
                {
                    _aspect.SelectedTag.GetOrAdd(entity);
                }
            }
        }

        private void ApplyClickSelection(in EcsClickSelectRequest request)
        {
            Ray ray = _sceneCamera.ScreenPointToRay(request.ScreenPosition);
            bool hitWolf = false;
            ProtoEntity clickedEntity = default;

            if (Physics.Raycast(ray, out RaycastHit hit, MaxSelectionRayDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                WolfEcsView view = hit.collider.GetComponentInParent<WolfEcsView>();
                if (view != null && TryResolveAliveWolfEntity(view.BoundEntityId, out clickedEntity))
                {
                    hitWolf = true;
                }
            }

            if (!request.IsAdditive)
            {
                ClearAllSelection();
                if (hitWolf)
                {
                    _aspect.SelectedTag.GetOrAdd(clickedEntity);
                }
            }
            else if (hitWolf)
            {
                if (_aspect.SelectedTag.Has(clickedEntity))
                {
                    _aspect.SelectedTag.Del(clickedEntity);
                }
                else
                {
                    _aspect.SelectedTag.Add(clickedEntity);
                }
            }
        }

        private bool TryResolveAliveWolfEntity(int entityId, out ProtoEntity entity)
        {
            entity = default;
            if (entityId < 0)
            {
                return false;
            }

            Slice<short> gens = _world.EntityGens();
            if (entityId >= gens.Len() || gens.Get(entityId) <= 0)
            {
                return false;
            }

            ProtoEntity candidate = (ProtoEntity)entityId;
            if (!_aspect.WolfTag.Has(candidate))
            {
                return false;
            }

            entity = candidate;
            return true;
        }

        private void ClearAllSelection()
        {
            _clearScratch.Clear();
            foreach (ProtoEntity entity in _aspect.SelectedWolves)
            {
                _clearScratch.Add(entity);
            }

            for (int i = 0; i < _clearScratch.Count; i++)
            {
                _aspect.SelectedTag.Del(_clearScratch[i]);
            }

            _clearScratch.Clear();
        }
    }
}
