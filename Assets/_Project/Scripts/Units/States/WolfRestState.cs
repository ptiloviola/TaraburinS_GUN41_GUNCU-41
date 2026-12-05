using UnityEngine;
using WolfPack.Infrastructure;
using WolfPack.Movement;

namespace WolfPack.Units.States
{
    public sealed class WolfRestState : WolfStateBase
    {
        private const float RetreatArrivalThreshold = 0.8f;

        private static readonly int[] RestPoseHashes =
        {
            GameConstants.AnimatorStates.WaitRandomA,
            GameConstants.AnimatorStates.WaitRandomB,
            GameConstants.AnimatorStates.WaitRandomC,
            GameConstants.AnimatorStates.WaitRandomD
        };

        private enum RestPhase
        {
            SteppingAway,
            LyingDown
        }

        private RestPhase _phase;
        private Vector3 _retreatPoint;
        private float _restTimer;

        public bool IsLyingDown => _phase == RestPhase.LyingDown;

        public WolfRestState(WolfStateContext context, WolfStateMachine stateMachine)
            : base(context, stateMachine)
        {
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Config.Balance;
            _phase = RestPhase.SteppingAway;
            _restTimer = Context.NextRandomRange(balance.RestDurationMin, balance.RestDurationMax);

            Vector3 awayDir;
            if (Context.InteractionTarget != null)
            {
                awayDir = Context.MoveAgent.Position - Context.InteractionTarget.Position;
                awayDir.y = 0f;
            }
            else
            {
                double angle = Context.Rng.NextDouble() * System.Math.PI * 2.0;
                awayDir = new Vector3(Mathf.Cos((float)angle), 0f, Mathf.Sin((float)angle));
            }

            if (awayDir.sqrMagnitude < 0.01f)
            {
                awayDir = -Context.RootTransform.forward;
            }

            // Add slight random angle so full wolves scatter naturally rather than walking in a line
            float jitterDeg = Context.NextRandomRange(-40f, 40f);
            awayDir = Quaternion.Euler(0f, jitterDeg, 0f) * awayDir.normalized;

            Vector3 desired = Context.MoveAgent.Position + awayDir * balance.RestRetreatDistance;
            _retreatPoint = Algorithms.SampleNavMeshOrFallback(desired, Context.MoveAgent.Position);

            Context.InteractionTarget = null;
            Context.MoveAgent.SetUpdateRotation(true);
            Context.MoveAgent.SetSpeed(balance.PatrolWalkSpeed);
            Context.MoveAgent.SetDestination(_retreatPoint, 0.3f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
        }

        public override void Tick(float deltaTime)
        {
            if (_phase == RestPhase.SteppingAway)
            {
                Vector3 toPoint = _retreatPoint - Context.MoveAgent.Position;
                toPoint.y = 0f;
                if (toPoint.sqrMagnitude <= RetreatArrivalThreshold * RetreatArrivalThreshold
                    || Context.MoveAgent.HasReachedDestination(RetreatArrivalThreshold))
                {
                    Context.MoveAgent.Stop();
                    _phase = RestPhase.LyingDown;
                    int poseHash = RestPoseHashes[Context.Rng.Next(RestPoseHashes.Length)];
                    Context.AnimatorView.CrossFade(poseHash, Context.Config.Balance.DefaultCrossFadeDuration, true);
                }

                return;
            }

            _restTimer -= deltaTime;
            if (_restTimer <= 0f)
            {
                StateMachine.ChangeState<WolfPatrolState>();
            }
        }
    }
}
