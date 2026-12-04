using System;
using System.Collections.Generic;

namespace WolfPack.Units.States
{
    public sealed class WolfStateMachine
    {
        private readonly Dictionary<Type, IWolfState> _states = new Dictionary<Type, IWolfState>();
        private IWolfState _currentState;

        public IWolfState CurrentState => _currentState;

        public void RegisterState<TState>(TState state) where TState : class, IWolfState
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            _states[typeof(TState)] = state;
        }

        public void ChangeState<TState>() where TState : class, IWolfState
        {
            Type stateType = typeof(TState);
            if (!_states.TryGetValue(stateType, out IWolfState nextState))
            {
                throw new KeyNotFoundException($"State '{stateType.Name}' is not registered in {nameof(WolfStateMachine)}.");
            }

            _currentState?.Exit();
            _currentState = nextState;
            _currentState.Enter();
        }

        public void Tick(float deltaTime)
        {
            _currentState?.Tick(deltaTime);
        }

        public void Stop()
        {
            _currentState?.Exit();
            _currentState = null;
        }
    }
}
