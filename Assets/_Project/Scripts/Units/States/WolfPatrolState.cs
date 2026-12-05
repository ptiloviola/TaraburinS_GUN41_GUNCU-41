using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Movement;

namespace WolfPack.Units.States
{
    public sealed class WolfPatrolState : WolfStateBase
    {
        private readonly WolfIdleState _idleState;

        public WolfPatrolState(
            WolfStateContext context,
            WolfStateMachine stateMachine,
            WolfIdleState idleState)
            : base(context, stateMachine)
        {
            _idleState = idleState;
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Config.Balance;
            Context.MoveAgent.SetSpeed(balance.PatrolWalkSpeed);

            Vector3 randomOffset = GetRandomPointInCircle(balance.PatrolRadius);
            Vector3 desiredPoint = Context.PatrolOrigin + randomOffset;
            Vector3 navMeshPoint = Algorithms.SampleNavMeshOrFallback(desiredPoint, Context.MoveAgent.Position);

            Context.MoveAgent.SetDestination(navMeshPoint, balance.PatrolArrivalThreshold * 0.5f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
        }

        public override void Tick(float deltaTime)
        {
            WolfBalanceData balance = Context.Config.Balance;
            if (Context.MoveAgent.HasReachedDestination(balance.PatrolArrivalThreshold))
            {
                _idleState.SetAutoReturnToPatrol(true);
                StateMachine.ChangeState<WolfIdleState>();
            }
        }

        private Vector3 GetRandomPointInCircle(float radius)
        {
            double angle = Context.Rng.NextDouble() * System.Math.PI * 2.0;
            float distance = (float)System.Math.Sqrt(Context.Rng.NextDouble()) * radius;
            return new Vector3(Mathf.Cos((float)angle) * distance, 0f, Mathf.Sin((float)angle) * distance);
        }
    }
}
