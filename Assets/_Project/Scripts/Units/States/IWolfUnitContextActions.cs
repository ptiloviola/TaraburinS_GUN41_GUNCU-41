using UnityEngine;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units.States
{
    public interface IWolfUnitContextActions
    {
        float Satiety { get; }
        float CombatPowerMultiplier { get; }
        bool IsFullSatiety { get; }

        WolfUnitFacade FindNearbyEatingNeighbor(float maxDistance);
        AttackTargetView FindNearestEnemy(Vector3 fromPosition, float maxRange);
        int CountNearbyActiveWolves(Vector3 worldPosition, float radius);
        bool TryFindLeastCrowdedFoodSlot(InteractableTargetBase foodTarget, out Vector3 bestSlot);
        void NotifyFeedingSlotVacated(InteractableTargetBase foodTarget, Vector3 vacatedSlotPosition);
        void AddDominance(float delta);
        void AddSatiety(float rawAmount);
        void ApplyDamage(float amount);
        void EnterRestAfterFeeding();
        void NotifyOrderCompleted();
        void NotifyEnemyKilled();
        void NotifyDeathFinished();
        void SpawnBloodBurst(Vector3 worldPosition, Vector3 sprayDirection, float intensity = 1f);
        void SpawnFoodBurst(Vector3 worldPosition, Vector3 sprayDirection, Color foodColor, float intensity = 1f);
    }
}
