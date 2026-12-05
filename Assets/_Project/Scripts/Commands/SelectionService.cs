using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Input;
using WolfPack.Units;
using Zenject;

namespace WolfPack.Commands
{
    public sealed class SelectionService : IInitializable, ITickable, IDisposable
    {
        private readonly IInputService _inputService;
        private readonly InputSettings _inputSettings;
        private readonly WolfSpawnerService _spawnerService;
        private readonly Camera _camera;
        private readonly List<WolfUnitFacade> _selectedWolves = new List<WolfUnitFacade>();

        private bool _isDragging;
        private Vector2 _dragStartScreenPos;

        public event Action<int> OnSelectionChanged;
        public event Action<bool, Rect> OnSelectionBoxUpdated;

        public IReadOnlyList<WolfUnitFacade> SelectedWolves => _selectedWolves;
        public int SelectedCount => _selectedWolves.Count;

        public SelectionService(
            IInputService inputService,
            InputSettings inputSettings,
            WolfSpawnerService spawnerService,
            Camera camera)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _inputSettings = inputSettings != null ? inputSettings : throw new ArgumentNullException(nameof(inputSettings));
            _spawnerService = spawnerService != null ? spawnerService : throw new ArgumentNullException(nameof(spawnerService));
            _camera = camera != null ? camera : throw new ArgumentNullException(nameof(camera));
        }

        public void Initialize()
        {
            _inputService.OnPrimaryPointerDown += HandlePointerDown;
            _inputService.OnPrimaryPointerUp += HandlePointerUp;
            _inputService.OnSelectAllHotkeyPressed += SelectAll;
            _spawnerService.OnWolfDespawned += HandleWolfDespawned;
        }

        public void Dispose()
        {
            _inputService.OnPrimaryPointerDown -= HandlePointerDown;
            _inputService.OnPrimaryPointerUp -= HandlePointerUp;
            _inputService.OnSelectAllHotkeyPressed -= SelectAll;
            _spawnerService.OnWolfDespawned -= HandleWolfDespawned;
        }

        public void Tick()
        {
            if (!_isDragging)
            {
                return;
            }

            Vector2 currentPos = _inputService.PointerScreenPosition;
            float dragDistance = Vector2.Distance(_dragStartScreenPos, currentPos);
            bool showBox = dragDistance >= _inputSettings.Balance.DragThresholdPixels;
            OnSelectionBoxUpdated?.Invoke(showBox, BuildScreenRect(_dragStartScreenPos, currentPos));
        }

        public void SelectAll()
        {
            ClearSelectionInternal();
            IReadOnlyList<WolfUnitFacade> activeWolves = _spawnerService.ActiveWolves;
            for (int i = 0; i < activeWolves.Count; i++)
            {
                AddToSelectionInternal(activeWolves[i]);
            }

            OnSelectionChanged?.Invoke(_selectedWolves.Count);
        }

        public void SetSelection(IReadOnlyList<WolfUnitFacade> wolves)
        {
            ClearSelectionInternal();
            if (wolves != null)
            {
                for (int i = 0; i < wolves.Count; i++)
                {
                    WolfUnitFacade wolf = wolves[i];
                    if (wolf != null && wolf.gameObject.activeInHierarchy)
                    {
                        AddToSelectionInternal(wolf);
                    }
                }
            }

            OnSelectionChanged?.Invoke(_selectedWolves.Count);
        }

        public void ClearSelection()
        {
            if (_selectedWolves.Count == 0)
            {
                return;
            }

            ClearSelectionInternal();
            OnSelectionChanged?.Invoke(0);
        }

        private void HandlePointerDown(Vector2 screenPosition)
        {
            _isDragging = true;
            _dragStartScreenPos = screenPosition;
        }

        private void HandlePointerUp(Vector2 screenPosition)
        {
            if (!_isDragging)
            {
                return;
            }

            _isDragging = false;
            OnSelectionBoxUpdated?.Invoke(false, Rect.zero);

            bool additive = _inputService.IsAdditiveModifierHeld;
            float dragDistance = Vector2.Distance(_dragStartScreenPos, screenPosition);

            if (dragDistance >= _inputSettings.Balance.DragThresholdPixels)
            {
                SelectInBox(BuildScreenRect(_dragStartScreenPos, screenPosition), additive);
            }
            else
            {
                SelectSingleAtScreenPoint(screenPosition, additive);
            }
        }

        private void SelectSingleAtScreenPoint(Vector2 screenPosition, bool additive)
        {
            if (!additive)
            {
                ClearSelectionInternal();
            }

            Ray ray = _camera.ScreenPointToRay(screenPosition);
            if (Physics.Raycast(ray, out RaycastHit hit, _inputSettings.Balance.RaycastMaxDistance))
            {
                WolfUnitFacade wolf = hit.collider.GetComponentInParent<WolfUnitFacade>();
                if (wolf != null)
                {
                    if (additive && _selectedWolves.Contains(wolf))
                    {
                        RemoveFromSelectionInternal(wolf);
                    }
                    else
                    {
                        AddToSelectionInternal(wolf);
                    }
                }
            }

            OnSelectionChanged?.Invoke(_selectedWolves.Count);
        }

        private void SelectInBox(Rect screenRect, bool additive)
        {
            if (!additive)
            {
                ClearSelectionInternal();
            }

            IReadOnlyList<WolfUnitFacade> activeWolves = _spawnerService.ActiveWolves;
            for (int i = 0; i < activeWolves.Count; i++)
            {
                WolfUnitFacade wolf = activeWolves[i];
                Vector3 screenPoint = _camera.WorldToScreenPoint(wolf.Position);
                if (screenPoint.z < 0f)
                {
                    continue;
                }

                if (screenRect.Contains(new Vector2(screenPoint.x, screenPoint.y)))
                {
                    AddToSelectionInternal(wolf);
                }
            }

            OnSelectionChanged?.Invoke(_selectedWolves.Count);
        }

        private void HandleWolfDespawned(WolfUnitFacade wolf)
        {
            if (RemoveFromSelectionInternal(wolf))
            {
                OnSelectionChanged?.Invoke(_selectedWolves.Count);
            }
        }

        private void AddToSelectionInternal(WolfUnitFacade wolf)
        {
            if (wolf == null || wolf.IsDead || _selectedWolves.Contains(wolf))
            {
                return;
            }

            _selectedWolves.Add(wolf);
            wolf.SetSelected(true);
        }

        private bool RemoveFromSelectionInternal(WolfUnitFacade wolf)
        {
            if (!_selectedWolves.Remove(wolf))
            {
                return false;
            }

            if (wolf != null)
            {
                wolf.SetSelected(false);
            }

            return true;
        }

        private void ClearSelectionInternal()
        {
            for (int i = 0; i < _selectedWolves.Count; i++)
            {
                if (_selectedWolves[i] != null)
                {
                    _selectedWolves[i].SetSelected(false);
                }
            }

            _selectedWolves.Clear();
        }

        private static Rect BuildScreenRect(Vector2 start, Vector2 end)
        {
            float minX = Mathf.Min(start.x, end.x);
            float minY = Mathf.Min(start.y, end.y);
            float width = Mathf.Abs(end.x - start.x);
            float height = Mathf.Abs(end.y - start.y);
            return new Rect(minX, minY, width, height);
        }
    }
}
