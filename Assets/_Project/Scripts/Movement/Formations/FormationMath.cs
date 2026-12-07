using System.Collections.Generic;
using UnityEngine;

namespace WolfPack.Movement
{
    public static class FormationMath
    {
        private const float ApproachDirectionEpsilonSqr = 0.01f;
        private const float RingSpacingExpansionFactor = 1.15f;
        private const int MinRingSlotCapacity = 4;
        private const float MinUnitSpacingDivisor = 0.5f;
        private const float RingAngleStaggerRad = 0.35f;

        public static Vector3 CalculateGroupCentroid(IReadOnlyList<MoveAgent> agents)
        {
            if (agents == null || agents.Count == 0)
            {
                return Vector3.zero;
            }

            Vector3 sum = Vector3.zero;
            for (int i = 0; i < agents.Count; i++)
            {
                sum += agents[i].Position;
            }

            return sum / agents.Count;
        }

        public static void CalculatePlatoonDestinations(
            IReadOnlyList<MoveAgent> agents,
            Vector3 targetCenter,
            float maxOffsetRadius,
            List<Vector3> results)
        {
            results.Clear();
            if (agents == null || agents.Count == 0)
            {
                return;
            }

            Vector3 centroid = CalculateGroupCentroid(agents);
            float maxRadiusSqr = maxOffsetRadius * maxOffsetRadius;

            for (int i = 0; i < agents.Count; i++)
            {
                Vector3 offset = agents[i].Position - centroid;
                offset.y = 0f;

                if (offset.sqrMagnitude > maxRadiusSqr)
                {
                    offset = offset.normalized * maxOffsetRadius;
                }

                Vector3 desired = targetCenter + offset;
                results.Add(NavMeshQueryHelper.SampleNavMeshOrFallback(desired, targetCenter));
            }
        }

        public static bool IsWithinChainStopDistance(
            MoveAgent activeAgent,
            MoveAgent completedAgent,
            float chainContactMultiplier)
        {
            float contactDistance = (activeAgent.Radius + completedAgent.Radius) * chainContactMultiplier;
            Vector3 delta = activeAgent.Position - completedAgent.Position;
            delta.y = 0f;
            return delta.sqrMagnitude <= contactDistance * contactDistance;
        }

        public static void CalculateRingSlotsAroundTarget(
            Vector3 targetCenter,
            int unitCount,
            float baseRadius,
            float unitSpacing,
            List<Vector3> results,
            Vector3? approachFromPosition = null)
        {
            results.Clear();
            if (unitCount <= 0)
            {
                return;
            }

            float frontAngle = 0f;
            if (approachFromPosition.HasValue)
            {
                Vector3 toApproach = approachFromPosition.Value - targetCenter;
                toApproach.y = 0f;
                if (toApproach.sqrMagnitude > ApproachDirectionEpsilonSqr)
                {
                    frontAngle = Mathf.Atan2(toApproach.z, toApproach.x);
                }
            }

            int assigned = 0;
            int ringIndex = 0;

            while (assigned < unitCount)
            {
                float ringRadius = baseRadius + ringIndex * (unitSpacing * RingSpacingExpansionFactor);
                float circumference = 2f * Mathf.PI * ringRadius;
                int capacityOnRing = Mathf.Max(MinRingSlotCapacity, Mathf.FloorToInt(circumference / Mathf.Max(MinUnitSpacingDivisor, unitSpacing)));
                int countOnThisRing = Mathf.Min(capacityOnRing, unitCount - assigned);

                float stepAngle = (Mathf.PI * 2f) / countOnThisRing;
                float ringStagger = ringIndex * RingAngleStaggerRad;

                // Alternate outward from front -> left/right flanks -> rear so closer wolves engage front
                // while trailing wolves naturally sweep around both flanks to encircle the target
                for (int i = 0; i < countOnThisRing; i++)
                {
                    int signedStep = i == 0 ? 0 : ((i % 2 == 1) ? ((i + 1) / 2) : -(i / 2));
                    float angle = frontAngle + ringStagger + signedStep * stepAngle;
                    Vector3 offset = new Vector3(Mathf.Cos(angle) * ringRadius, 0f, Mathf.Sin(angle) * ringRadius);
                    Vector3 desired = targetCenter + offset;
                    results.Add(NavMeshQueryHelper.SampleNavMeshOrFallback(desired, targetCenter));
                    assigned++;
                }

                ringIndex++;
            }
        }
    }
}
