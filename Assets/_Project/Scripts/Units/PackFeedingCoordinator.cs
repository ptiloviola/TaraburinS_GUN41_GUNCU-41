using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Units
{
    public sealed class PackFeedingCoordinator
    {
        private const int FeedingRngSeed = 5113;
        private const int FoodSlotRingSampleCount = 10;
        private const float FoodSlotNavMeshSampleRadius = 1.8f;
        private const float InitialNeighborDistSqr = 999f;
        private const float OpenSpaceScoreWeight = 2.4f;
        private const float TravelDistanceScoreWeight = 0.45f;

        private readonly WolfSpawnerService _spawnerService;
        private readonly System.Random _rng = new System.Random(FeedingRngSeed);

        public PackFeedingCoordinator(WolfSpawnerService spawnerService)
        {
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
        }

        public WolfUnitFacade FindNearbyEatingWolf(WolfUnitFacade requester, float maxDistance)
        {
            IReadOnlyList<WolfUnitFacade> activeWolves = _spawnerService.ActiveWolves;
            float maxDistSqr = maxDistance * maxDistance;
            Vector3 reqPos = requester.Position;

            for (int i = 0; i < activeWolves.Count; i++)
            {
                WolfUnitFacade other = activeWolves[i];
                if (other == null || other == requester || !other.IsCurrentlyEating)
                {
                    continue;
                }

                Vector3 delta = other.Position - reqPos;
                delta.y = 0f;
                if (delta.sqrMagnitude <= maxDistSqr)
                {
                    return other;
                }
            }

            return null;
        }

        public int CountNearbyActiveWolves(Vector3 worldPosition, float radius, WolfUnitFacade excludeWolf)
        {
            IReadOnlyList<WolfUnitFacade> activeWolves = _spawnerService.ActiveWolves;
            float radSqr = radius * radius;
            int count = 0;

            for (int i = 0; i < activeWolves.Count; i++)
            {
                WolfUnitFacade other = activeWolves[i];
                if (other == null || other == excludeWolf || other.IsDead)
                {
                    continue;
                }

                Vector3 delta = other.Position - worldPosition;
                delta.y = 0f;
                if (delta.sqrMagnitude <= radSqr)
                {
                    count++;
                }
            }

            return count;
        }

        public void NotifyFeedingSlotVacated(
            InteractableTargetBase foodTarget,
            Vector3 vacatedSlotPosition,
            WolfUnitFacade leavingWolf)
        {
            if (foodTarget == null || foodTarget.IsDepleted)
            {
                return;
            }

            IReadOnlyList<WolfUnitFacade> activeWolves = _spawnerService.ActiveWolves;
            WolfUnitFacade bestWaiter = null;
            float bestDistSqr = float.PositiveInfinity;

            for (int i = 0; i < activeWolves.Count; i++)
            {
                WolfUnitFacade candidate = activeWolves[i];
                if (candidate == null || candidate == leavingWolf || candidate.IsDead || !candidate.CanClaimVacatedFoodSlot(foodTarget))
                {
                    continue;
                }

                Vector3 delta = candidate.Position - vacatedSlotPosition;
                delta.y = 0f;
                float distSqr = delta.sqrMagnitude;
                if (distSqr < bestDistSqr)
                {
                    bestDistSqr = distSqr;
                    bestWaiter = candidate;
                }
            }

            if (bestWaiter != null)
            {
                bestWaiter.ClaimVacatedFoodSlot(vacatedSlotPosition);
            }
        }

        public bool TryFindLeastCrowdedFoodSlot(
            InteractableTargetBase foodTarget,
            WolfUnitFacade requester,
            out Vector3 bestSlot)
        {
            bestSlot = Vector3.zero;
            if (foodTarget == null || foodTarget.IsDepleted)
            {
                return false;
            }

            IReadOnlyList<WolfUnitFacade> activeWolves = _spawnerService.ActiveWolves;
            Vector3 center = foodTarget.Position;
            float ringRadius = foodTarget.InteractionRadius;
            float baseAngleOffset = (float)(_rng.NextDouble() * Math.PI * 2.0);
            float bestScore = float.NegativeInfinity;
            bool found = false;

            for (int s = 0; s < FoodSlotRingSampleCount; s++)
            {
                float angle = baseAngleOffset + (Mathf.PI * 2f * s) / FoodSlotRingSampleCount;
                Vector3 candidate = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ringRadius;
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, FoodSlotNavMeshSampleRadius, NavMesh.AllAreas))
                {
                    continue;
                }

                float minNeighborDistSqr = InitialNeighborDistSqr;
                for (int i = 0; i < activeWolves.Count; i++)
                {
                    WolfUnitFacade other = activeWolves[i];
                    if (other == null || other == requester || other.IsDead || !other.IsCurrentlyEating)
                    {
                        continue;
                    }

                    Vector3 d = other.Position - hit.position;
                    d.y = 0f;
                    if (d.sqrMagnitude < minNeighborDistSqr)
                    {
                        minNeighborDistSqr = d.sqrMagnitude;
                    }
                }

                Vector3 toReq = hit.position - requester.Position;
                toReq.y = 0f;
                float score = Mathf.Sqrt(minNeighborDistSqr) * OpenSpaceScoreWeight - toReq.magnitude * TravelDistanceScoreWeight;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestSlot = hit.position;
                    found = true;
                }
            }

            return found;
        }
    }
}
