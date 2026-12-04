using System;
using System.Collections.Generic;
using WolfPack.Input;
using WolfPack.Units;
using Zenject;

namespace WolfPack.Commands
{
    public sealed class ControlGroupsService : IInitializable, IDisposable
    {
        private readonly IInputService _inputService;
        private readonly SelectionService _selectionService;
        private readonly WolfSpawnerService _spawnerService;
        private readonly Dictionary<int, List<WolfUnitFacade>> _groups = new Dictionary<int, List<WolfUnitFacade>>();

        public ControlGroupsService(
            IInputService inputService,
            SelectionService selectionService,
            WolfSpawnerService spawnerService)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
        }

        public void Initialize()
        {
            _inputService.OnControlGroupHotkeyPressed += HandleControlGroupKey;
            _spawnerService.OnWolfDespawned += HandleWolfDespawned;
        }

        public void Dispose()
        {
            _inputService.OnControlGroupHotkeyPressed -= HandleControlGroupKey;
            _spawnerService.OnWolfDespawned -= HandleWolfDespawned;
        }

        private void HandleControlGroupKey(int groupIndex)
        {
            if (_inputService.IsControlModifierHeld)
            {
                SaveGroup(groupIndex);
            }
            else
            {
                RecallGroup(groupIndex);
            }
        }

        private void SaveGroup(int groupIndex)
        {
            if (!_groups.TryGetValue(groupIndex, out List<WolfUnitFacade> list))
            {
                list = new List<WolfUnitFacade>();
                _groups[groupIndex] = list;
            }

            list.Clear();
            IReadOnlyList<WolfUnitFacade> selected = _selectionService.SelectedWolves;
            for (int i = 0; i < selected.Count; i++)
            {
                list.Add(selected[i]);
            }
        }

        private void RecallGroup(int groupIndex)
        {
            if (!_groups.TryGetValue(groupIndex, out List<WolfUnitFacade> list) || list.Count == 0)
            {
                return;
            }

            _selectionService.SetSelection(list);
        }

        private void HandleWolfDespawned(WolfUnitFacade wolf)
        {
            foreach (KeyValuePair<int, List<WolfUnitFacade>> pair in _groups)
            {
                pair.Value.Remove(wolf);
            }
        }
    }
}
