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
        void AddDominance(float delta);
        void AddSatiety(float rawAmount);
        void ApplyDamage(float amount);
        void EnterRestAfterFeeding();
        void NotifyOrderCompleted();
        void NotifyEnemyKilled();
        void NotifyDeathFinished();
    }
}
