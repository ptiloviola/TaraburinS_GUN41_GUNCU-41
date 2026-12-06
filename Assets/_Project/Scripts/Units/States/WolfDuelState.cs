using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units.States
{
    public sealed class WolfDuelState : WolfStateBase
    {
        private const float FacingTurnSpeed = 14f;
        private const float DuelMaxLungeDistance = 0.08f;
        private const float DuelSpacingPushSpeed = 5.2f;
        private const float LungeForwardSpeed = 0.85f;
        private const float KnockbackSpeed = 1.65f;

        private enum DuelPhase
        {
            Standoff,
            Lunge,
            Grapple,
            Resolve
        }

        private readonly WolfIdleState _idleState;
        private DuelPhase _phase;
        private float _phaseTimer;
        private float _sideSign;

        public WolfDuelState(
            WolfStateContext context,
            WolfStateMachine stateMachine,
            WolfIdleState idleState)
            : base(context, stateMachine)
        {
            _idleState = idleState;
        }

        public override void Enter()
        {
            WolfBalanceData balance = Context.Balance;
            Context.MoveAgent.Stop();
            Context.MoveAgent.SetUpdateRotation(false);
            Context.AnimatorView.SetClampHorizontalMotion(true, DuelMaxLungeDistance);

            _phase = DuelPhase.Standoff;
            _phaseTimer = balance.DuelDuration * Context.NextRandomRange(0.22f, 0.34f);
            _sideSign = Context.IsDuelWinner ? 1f : -1f;

            int introHash = Context.Rng.Next(2) == 0 && Context.AnimatorView.HasState(GameConstants.AnimatorStates.AttackStart)
                ? GameConstants.AnimatorStates.AttackStart
                : GameConstants.AnimatorStates.ExRoar;
            Context.AnimatorView.CrossFade(introHash, 0.12f, true);
        }

        public override void Exit()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.DuelOpponent = null;
        }

        public override void Tick(float deltaTime)
        {
            if (Context.DuelOpponent == null || !Context.DuelOpponent.gameObject.activeInHierarchy)
            {
                FinishDuel();
                return;
            }

            WolfBalanceData balance = Context.Balance;
            Vector3 selfPos = Context.MoveAgent.Position;
            Vector3 opponentPos = Context.DuelOpponent.Position;
            Context.RotateTowards(opponentPos, deltaTime, FacingTurnSpeed);

            Vector3 toOpponent = opponentPos - selfPos;
            toOpponent.y = 0f;
            float dist = toOpponent.magnitude;
            Vector3 dirToOpponent = dist > 0.01f ? toOpponent / dist : Context.RootTransform.forward;
            Vector3 tangent = Vector3.Cross(Vector3.up, dirToOpponent) * _sideSign;

            float snoutLength = Mathf.Max(0.2f, Context.SteeringBalance.BodyLengthFront);
            float baseDuelDist = snoutLength * 2f + Mathf.Max(0f, balance.DuelSnoutDistance);

            // Grounded spacing without sideways ice-skating: keep clean snout distance, small lunge on strike, recoil on hit
            if (_phase == DuelPhase.Standoff)
            {
                if (dist < baseDuelDist)
                {
                    float step = Mathf.Min((baseDuelDist - dist) * 0.65f, DuelSpacingPushSpeed * deltaTime);
                    Context.MoveAgent.ApplySeparationOffset(-dirToOpponent * step);
                }
            }
            else if (_phase == DuelPhase.Lunge)
            {
                float clinchDist = Mathf.Max(snoutLength * 1.75f, baseDuelDist * 0.84f);
                if (dist > clinchDist)
                {
                    Context.MoveAgent.ApplySeparationOffset(dirToOpponent * (LungeForwardSpeed * deltaTime));
                }
            }
            else if (_phase == DuelPhase.Grapple)
            {
                if (!Context.IsDuelWinner && dist < baseDuelDist)
                {
                    Context.MoveAgent.ApplySeparationOffset(-dirToOpponent * (0.9f * deltaTime));
                }
            }
            else if (_phase == DuelPhase.Resolve)
            {
                if (!Context.IsDuelWinner && dist < baseDuelDist + 0.65f)
                {
                    Context.MoveAgent.ApplySeparationOffset(-dirToOpponent * (KnockbackSpeed * deltaTime));
                }
            }

            _phaseTimer -= deltaTime;
            if (_phaseTimer > 0f)
            {
                return;
            }

            if (_phase == DuelPhase.Standoff)
            {
                _phase = DuelPhase.Lunge;
                _phaseTimer = balance.DuelDuration * Context.NextRandomRange(0.24f, 0.34f);

                int lungeHash = Context.Rng.Next(3) switch
                {
                    0 when Context.AnimatorView.HasState(GameConstants.AnimatorStates.MoveAttackGear3) => GameConstants.AnimatorStates.MoveAttackGear3,
                    1 when Context.AnimatorView.HasState(GameConstants.AnimatorStates.AttackWolfLink) => GameConstants.AnimatorStates.AttackWolfLink,
                    _ => GameConstants.AnimatorStates.AttackLong
                };
                Context.AnimatorView.CrossFade(lungeHash, 0.10f, true);

                Vector3 clashMid = (selfPos + opponentPos) * 0.5f + Vector3.up * 0.72f;
                Vector3 clashSpray = tangent + Vector3.up * 0.85f;
                Context.Actions.SpawnBloodBurst(clashMid, clashSpray, 1.05f);
                return;
            }

            if (_phase == DuelPhase.Lunge)
            {
                _phase = DuelPhase.Grapple;
                _phaseTimer = balance.DuelDuration * Context.NextRandomRange(0.26f, 0.38f);

                int grappleHash;
                if (Context.IsDuelWinner)
                {
                    grappleHash = Context.Rng.Next(2) == 0
                        ? GameConstants.AnimatorStates.AttackShort
                        : GameConstants.AnimatorStates.AttackLong;
                }
                else
                {
                    grappleHash = Context.AnimatorView.HasState(GameConstants.AnimatorStates.Damage)
                        ? GameConstants.AnimatorStates.Damage
                        : GameConstants.AnimatorStates.HitBackStep;
                }

                Context.AnimatorView.CrossFade(grappleHash, 0.10f, true);

                Vector3 hitPoint = Vector3.Lerp(selfPos, opponentPos, 0.35f) + Vector3.up * 0.68f;
                Vector3 hitSpray = (-dirToOpponent) + Vector3.up * 0.82f;
                Context.Actions.SpawnBloodBurst(hitPoint, hitSpray, Context.IsDuelWinner ? 0.95f : 1.55f);
                return;
            }

            if (_phase == DuelPhase.Grapple)
            {
                _phase = DuelPhase.Resolve;
                _phaseTimer = balance.DuelDuration * Context.NextRandomRange(0.22f, 0.34f);

                float opponentPower = Context.DuelOpponent != null ? Context.DuelOpponent.CombatPowerMultiplier : 1f;

                if (Context.IsDuelWinner)
                {
                    Context.Actions.AddDominance(balance.DominancePerDuelWin);
                    Context.Actions.ApplyDamage(balance.DuelWinnerDamage * opponentPower);
                    if (StateMachine.CurrentState != this)
                    {
                        Context.DuelOpponent?.AwardDuelKillBonus();
                        return;
                    }

                    Context.AnimatorView.CrossFade(GameConstants.AnimatorStates.ExRoar, 0.12f, true);
                }
                else
                {
                    Context.Actions.AddDominance(-balance.DominancePerDuelLoss);
                    Context.Actions.ApplyDamage(balance.DuelLoserDamage * opponentPower);
                    if (StateMachine.CurrentState != this)
                    {
                        Context.DuelOpponent?.AwardDuelKillBonus();
                        return;
                    }

                    int recoilHash = Context.AnimatorView.HasState(GameConstants.AnimatorStates.HitBackStep)
                        ? GameConstants.AnimatorStates.HitBackStep
                        : GameConstants.AnimatorStates.BackStep;
                    Context.AnimatorView.CrossFade(recoilHash, 0.10f, true);
                }

                return;
            }

            FinishDuel();
        }

        private void FinishDuel()
        {
            Context.MoveAgent.SetUpdateRotation(true);
            Context.AnimatorView.SetClampHorizontalMotion(false);
            Context.DuelOpponent = null;
            _idleState.SetAutoReturnToPatrol(true);
            StateMachine.ChangeState<WolfIdleState>();
        }
    }
}
