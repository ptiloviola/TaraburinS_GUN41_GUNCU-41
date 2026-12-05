using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;
using WolfPack.Movement;

namespace WolfPack.Units.States
{
    public sealed class WolfRestState : WolfStateBase
    {
        private const float RetreatArrivalThreshold = 0.85f;
        private const float RetreatTimeoutSeconds = 6.5f;
        private const int RetreatCandidateSamples = 6;
        private const int YieldingAvoidancePriority = 84;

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
            Settling,
            LieDownStart,
            Resting
        }

        private RestPhase _phase;
        private Vector3 _retreatPoint;
        private float _phaseTimer;
        private float _restTimer;
        private bool _isLyingDown;

        public bool IsLyingDown => (_phase == RestPhase.Resting || _phase == RestPhase.LieDownStart) && _isLyingDown;
        public bool IsRestingInPlace => _phase == RestPhase.Resting || _phase == RestPhase.Settling || _phase == RestPhase.LieDownStart;

        public WolfRestState(WolfStateContext context, WolfStateMachine stateMachine)
            : base(context, stateMachine)
        {
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Balance;
            _phase = RestPhase.SteppingAway;
            _phaseTimer = RetreatTimeoutSeconds;
            _restTimer = Context.NextRandomRange(balance.RestDurationMin, balance.RestDurationMax);
            _isLyingDown = false;

            _retreatPoint = ChooseQuietRetreatPoint(balance);

            Context.InteractionTarget = null;
            Context.MoveAgent.SetUpdateRotation(true);
            // Temporarily yield priority while walking away so incoming hungry wolves slip straight into the food ring
            Context.MoveAgent.SetAvoidancePriority(YieldingAvoidancePriority);
            Context.MoveAgent.SetSpeed(balance.PatrolWalkSpeed * Context.NextRandomRange(1.05f, 1.25f));
            Context.MoveAgent.SetDestination(_retreatPoint, 0.35f);
            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Locomotion, balance.DefaultCrossFadeDuration);
        }

        public override void Exit()
        {
            Context.MoveAgent.RestoreDominancePriority();
        }

        public override void Tick(float deltaTime)
        {
            if (_phase == RestPhase.SteppingAway)
            {
                _phaseTimer -= deltaTime;
                Vector3 toPoint = _retreatPoint - Context.MoveAgent.Position;
                toPoint.y = 0f;
                bool arrived = toPoint.sqrMagnitude <= RetreatArrivalThreshold * RetreatArrivalThreshold
                               || Context.MoveAgent.HasReachedDestination(RetreatArrivalThreshold)
                               || _phaseTimer <= 0f;

                if (arrived)
                {
                    Context.MoveAgent.Stop();
                    Context.MoveAgent.RestoreDominancePriority();
                    Context.PatrolOrigin = Context.MoveAgent.Position;
                    _phase = RestPhase.Settling;
                    _phaseTimer = Context.NextRandomRange(0.25f, 1.15f);
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Wait, Context.Balance.DefaultCrossFadeDuration);
                }

                return;
            }

            if (_phase == RestPhase.Settling)
            {
                _phaseTimer -= deltaTime;
                if (_phaseTimer <= 0f)
                {
                    float lieChance = Context.Balance.SatiatedRestLieDownChance > 0.01f
                        ? Context.Balance.SatiatedRestLieDownChance
                        : 0.80f;
                    _isLyingDown = Context.Rng.NextDouble() < lieChance;

                    if (_isLyingDown)
                    {
                        if (Context.Rng.NextDouble() < 0.50)
                        {
                            _phase = RestPhase.LieDownStart;
                            _phaseTimer = Context.NextRandomRange(0.85f, 1.10f);
                            Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.WaitRandomEStart, Context.Balance.DefaultCrossFadeDuration, true);
                        }
                        else
                        {
                            _phase = RestPhase.Resting;
                            int poseHash = RestPoseHashes[Context.Rng.Next(RestPoseHashes.Length)];
                            Context.AnimatorView.CrossFade(poseHash, Context.Balance.DefaultCrossFadeDuration, true);
                        }
                    }
                    else
                    {
                        _phase = RestPhase.Resting;
                        Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.Wait, Context.Balance.DefaultCrossFadeDuration);
                    }
                }

                return;
            }

            if (_phase == RestPhase.LieDownStart)
            {
                _phaseTimer -= deltaTime;
                if (_phaseTimer <= 0f)
                {
                    _phase = RestPhase.Resting;
                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.WaitRandomELoop, Context.Balance.DefaultCrossFadeDuration);
                }

                return;
            }

            _restTimer -= deltaTime;
            if (_restTimer <= 0f)
            {
                StateMachine.ChangeState<WolfPatrolState>();
            }
        }

        private Vector3 ChooseQuietRetreatPoint(WolfBalanceData balance)
        {
            Vector3 selfPos = Context.MoveAgent.Position;
            Vector3 foodPos = Context.InteractionTarget != null ? Context.InteractionTarget.Position : selfPos;
            bool hasFoodSource = Context.InteractionTarget != null;

            Vector3 baseAwayDir;
            if (hasFoodSource)
            {
                baseAwayDir = selfPos - foodPos;
                baseAwayDir.y = 0f;
            }
            else
            {
                double angle = Context.Rng.NextDouble() * System.Math.PI * 2.0;
                baseAwayDir = new Vector3(Mathf.Cos((float)angle), 0f, Mathf.Sin((float)angle));
            }

            if (baseAwayDir.sqrMagnitude < 0.01f)
            {
                baseAwayDir = -Context.RootTransform.forward;
            }

            baseAwayDir.Normalize();

            float baseDistance = Mathf.Max(4.0f, balance.RestRetreatDistance);
            Vector3 bestPoint = selfPos;
            float bestScore = float.NegativeInfinity;

            for (int i = 0; i < RetreatCandidateSamples; i++)
            {
                float spreadDeg = hasFoodSource
                    ? Context.NextRandomRange(-75f, 75f)
                    : (360f / RetreatCandidateSamples) * i + Context.NextRandomRange(-20f, 20f);
                float dist = baseDistance * Context.NextRandomRange(0.85f, 1.32f);
                Vector3 dir = Quaternion.Euler(0f, spreadDeg, 0f) * baseAwayDir;
                Vector3 desired = selfPos + dir * dist;

                if (!NavMesh.SamplePosition(desired, out NavMeshHit hit, 3.5f, NavMesh.AllAreas))
                {
                    continue;
                }

                Vector3 candidate = hit.position;
                Vector3 deltaFromSelf = candidate - selfPos;
                deltaFromSelf.y = 0f;
                float movedDist = deltaFromSelf.magnitude;

                int crowdCount = Context.Actions.CountNearbyActiveWolves(candidate, 3.0f);
                float score = movedDist * 1.15f - crowdCount * 4.2f;

                if (hasFoodSource)
                {
                    Vector3 fromFood = candidate - foodPos;
                    fromFood.y = 0f;
                    score += fromFood.magnitude * 0.85f;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPoint = candidate;
                }
            }

            if (bestScore <= float.NegativeInfinity)
            {
                Vector3 fallback = selfPos + baseAwayDir * baseDistance;
                return Algorithms.SampleNavMeshOrFallback(fallback, selfPos);
            }

            return bestPoint;
        }
    }
}
