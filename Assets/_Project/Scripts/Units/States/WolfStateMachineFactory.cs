using System;
using UnityEngine;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units.States
{
    public readonly struct WolfStateSet
    {
        public readonly WolfStateMachine Machine;
        public readonly WolfIdleState Idle;
        public readonly WolfAttackState Attack;
        public readonly WolfEatState Eat;
        public readonly WolfDuelState Duel;
        public readonly WolfRestState Rest;
        public readonly WolfHowlState Howl;
        public readonly WolfDeadState Dead;

        public WolfStateSet(
            WolfStateMachine machine,
            WolfIdleState idle,
            WolfAttackState attack,
            WolfEatState eat,
            WolfDuelState duel,
            WolfRestState rest,
            WolfHowlState howl,
            WolfDeadState dead)
        {
            Machine = machine;
            Idle = idle;
            Attack = attack;
            Eat = eat;
            Duel = duel;
            Rest = rest;
            Howl = howl;
            Dead = dead;
        }

        public WolfActivityStatus ResolveActivityStatus()
        {
            if (Machine == null || Machine.CurrentState == null)
            {
                return WolfActivityStatus.Idle;
            }

            IWolfState state = Machine.CurrentState;
            if (state == Dead) return WolfActivityStatus.Dead;
            if (state == Duel) return WolfActivityStatus.Dueling;
            if (state == Rest)
            {
                if (Rest.IsLyingDown) return WolfActivityStatus.LyingDown;
                return Rest.IsRestingInPlace ? WolfActivityStatus.Resting : WolfActivityStatus.SteppingAwayFromFood;
            }

            if (state == Attack) return Attack.IsWaitingForOpening ? WolfActivityStatus.ApproachingTarget : WolfActivityStatus.Attacking;
            if (state == Eat) return Eat.IsWaitingForOpening ? WolfActivityStatus.ApproachingFood : WolfActivityStatus.Eating;
            if (state is WolfMoveCommandState) return WolfActivityStatus.Moving;
            if (state == Howl) return Howl.IsTrappedHowl ? WolfActivityStatus.TrappedHowl : WolfActivityStatus.Howling;
            if (state is WolfPatrolState) return WolfActivityStatus.Patrol;
            if (state is WolfAppearState) return WolfActivityStatus.Appearing;
            return WolfActivityStatus.Idle;
        }
    }

    public static class WolfStateMachineFactory
    {
        public static WolfStateSet Create(
            WolfStateContext context,
            Action<AttackTargetView, Vector3, bool> onAttackMoveEnemySpotted)
        {
            WolfStateMachine machine = new WolfStateMachine();

            WolfIdleState idle = new WolfIdleState(context, machine);
            WolfAppearState appear = new WolfAppearState(context, machine);
            WolfHowlState howl = new WolfHowlState(context, machine, idle);
            WolfPatrolState patrol = new WolfPatrolState(context, machine, idle);
            WolfMoveCommandState moveCommand = new WolfMoveCommandState(context, machine, idle, onAttackMoveEnemySpotted);
            WolfAttackState attack = new WolfAttackState(context, machine, idle);
            WolfEatState eat = new WolfEatState(context, machine, idle);
            WolfDuelState duel = new WolfDuelState(context, machine, idle);
            WolfRestState rest = new WolfRestState(context, machine);
            WolfDeadState dead = new WolfDeadState(context, machine);

            machine.RegisterState(idle);
            machine.RegisterState(appear);
            machine.RegisterState(howl);
            machine.RegisterState(patrol);
            machine.RegisterState(moveCommand);
            machine.RegisterState(attack);
            machine.RegisterState(eat);
            machine.RegisterState(duel);
            machine.RegisterState(rest);
            machine.RegisterState(dead);

            return new WolfStateSet(machine, idle, attack, eat, duel, rest, howl, dead);
        }
    }
}
