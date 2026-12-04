using System;

namespace WolfPack.Units.States
{
    public abstract class WolfStateBase : IWolfState
    {
        protected readonly WolfStateContext Context;
        protected readonly WolfStateMachine StateMachine;

        protected WolfStateBase(WolfStateContext context, WolfStateMachine stateMachine)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            StateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));
        }

        public virtual void Enter()
        {
        }

        public virtual void Tick(float deltaTime)
        {
        }

        public virtual void Exit()
        {
        }
    }
}
