using System;
using UnityEngine;
using WolfPack.Movement;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units.States
{
    public sealed class WolfStateContext
    {
        public WolfUnitConfig Config { get; }
        public MoveAgent MoveAgent { get; }
        public MovingGroupAgent GroupAgent { get; }
        public WolfAnimatorView AnimatorView { get; }
        public Transform RootTransform { get; }
        public System.Random Rng { get; }
        public Func<float, WolfUnitFacade> FindNearbyEatingNeighbor { get; }
        public Func<Vector3, float, AttackTargetView> FindNearestEnemy { get; }
        public Action OnOrderCompleted { get; }
        public Action OnEnemyKilled { get; }
        public Action<float> AddDominance { get; }
        public Action<float> AddSatiety { get; }
        public Func<float> GetSatiety { get; }
        public Func<float> GetCombatPowerMultiplier { get; }
        public Func<bool> IsFullSatiety { get; }
        public Action EnterRestAfterFeeding { get; }
        public Action<float> ApplyDamage { get; }
        public Action OnDeathFinished { get; }

        public Vector3 PatrolOrigin { get; set; }
        public Vector3 CommandTargetPosition { get; set; }
        public Vector3 AssignedSlotPosition { get; set; }
        public InteractableTargetBase InteractionTarget { get; set; }
        public WolfUnitFacade DuelOpponent { get; set; }
        public bool IsDuelWinner { get; set; }
        public WolfTraits Traits { get; set; }
        public bool ShouldSprint { get; set; }
        public bool IsAttackMoveActive { get; set; }

        public WolfStateContext(
            WolfUnitConfig config,
            MoveAgent moveAgent,
            MovingGroupAgent groupAgent,
            WolfAnimatorView animatorView,
            Transform rootTransform,
            int rngSeed,
            Func<float, WolfUnitFacade> findNearbyEatingNeighbor,
            Func<Vector3, float, AttackTargetView> findNearestEnemy,
            Action onOrderCompleted,
            Action onEnemyKilled,
            Action<float> addDominance,
            Action<float> addSatiety,
            Func<float> getSatiety,
            Func<float> getCombatPowerMultiplier,
            Func<bool> isFullSatiety,
            Action enterRestAfterFeeding,
            Action<float> applyDamage,
            Action onDeathFinished)
        {
            Config = config != null ? config : throw new ArgumentNullException(nameof(config));
            MoveAgent = moveAgent != null ? moveAgent : throw new ArgumentNullException(nameof(moveAgent));
            GroupAgent = groupAgent != null ? groupAgent : throw new ArgumentNullException(nameof(groupAgent));
            AnimatorView = animatorView != null ? animatorView : throw new ArgumentNullException(nameof(animatorView));
            RootTransform = rootTransform != null ? rootTransform : throw new ArgumentNullException(nameof(rootTransform));
            Rng = new System.Random(rngSeed);
            FindNearbyEatingNeighbor = findNearbyEatingNeighbor;
            FindNearestEnemy = findNearestEnemy;
            OnOrderCompleted = onOrderCompleted;
            OnEnemyKilled = onEnemyKilled;
            AddDominance = addDominance;
            AddSatiety = addSatiety;
            GetSatiety = getSatiety;
            GetCombatPowerMultiplier = getCombatPowerMultiplier;
            IsFullSatiety = isFullSatiety;
            EnterRestAfterFeeding = enterRestAfterFeeding;
            ApplyDamage = applyDamage;
            OnDeathFinished = onDeathFinished;
        }

        public float NextRandomRange(float min, float max)
        {
            return min + (float)Rng.NextDouble() * (max - min);
        }

        public void RotateTowards(Vector3 worldTarget, float deltaTime, float turnSpeed = 8f)
        {
            Vector3 direction = worldTarget - RootTransform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.001f)
            {
                return;
            }

            Quaternion targetRotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
            RootTransform.rotation = Quaternion.Slerp(RootTransform.rotation, targetRotation, turnSpeed * deltaTime);
        }
    }
}
