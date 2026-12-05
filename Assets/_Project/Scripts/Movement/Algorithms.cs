using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;

namespace WolfPack.Movement
{
    public static class Algorithms
    {
        private static readonly NavMeshPath ReusablePath = new NavMeshPath();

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
                results.Add(SampleNavMeshOrFallback(desired, targetCenter));
            }
        }

        public static bool TryCalculateCornerRoundedWaypoint(
            Vector3 agentPosition,
            Vector3 groupCentroid,
            Vector3 destination,
            float cornerRoundingOffset,
            out Vector3 roundedWaypoint)
        {
            roundedWaypoint = destination;

            if (!NavMesh.CalculatePath(agentPosition, destination, NavMesh.AllAreas, ReusablePath))
            {
                return false;
            }

            Vector3[] corners = ReusablePath.corners;
            if (corners == null || corners.Length < 3)
            {
                return false;
            }

            Vector3 corner = corners[1];
            Vector3 incomingDir = corner - corners[0];
            Vector3 outgoingDir = corners[2] - corner;
            incomingDir.y = 0f;
            outgoingDir.y = 0f;

            if (incomingDir.sqrMagnitude < 0.01f || outgoingDir.sqrMagnitude < 0.01f)
            {
                return false;
            }

            incomingDir.Normalize();
            outgoingDir.Normalize();

            // Outer bisector points away from the obstacle corner
            Vector3 bisector = (incomingDir - outgoingDir);
            if (bisector.sqrMagnitude < 0.001f)
            {
                return false;
            }

            bisector.Normalize();

            // Spread units along the outer arc proportionally to their lateral offset from the group centroid
            Vector3 lateralOffset = agentPosition - groupCentroid;
            lateralOffset.y = 0f;
            float spreadFactor = 1f + Mathf.Clamp(Vector3.Dot(lateralOffset, bisector), 0f, 3f);

            Vector3 candidate = corner + bisector * (cornerRoundingOffset * spreadFactor);
            if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, cornerRoundingOffset * 2f, NavMesh.AllAreas))
            {
                roundedWaypoint = hit.position;
                return true;
            }

            return false;
        }

        public static bool TryCalculateObstacleDetour(
            Vector3 agentPosition,
            Vector3 destination,
            float probeDistance,
            float detourOffset,
            out Vector3 detourPoint)
        {
            detourPoint = destination;

            Vector3 toTarget = destination - agentPosition;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude < probeDistance * probeDistance)
            {
                return false;
            }

            Vector3 forward = toTarget.normalized;
            Vector3 probeTarget = agentPosition + forward * probeDistance;

            if (!NavMesh.Raycast(agentPosition, probeTarget, out NavMeshHit blockHit, NavMesh.AllAreas))
            {
                return false;
            }

            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 rightCandidate = blockHit.position + right * detourOffset;
            Vector3 leftCandidate = blockHit.position - right * detourOffset;

            NavMeshHit rightHit = default;
            NavMeshHit leftHit = default;

            bool rightClear = !NavMesh.Raycast(agentPosition, rightCandidate, out _, NavMesh.AllAreas)
                              && NavMesh.SamplePosition(rightCandidate, out rightHit, detourOffset, NavMesh.AllAreas);
            bool leftClear = !NavMesh.Raycast(agentPosition, leftCandidate, out _, NavMesh.AllAreas)
                             && NavMesh.SamplePosition(leftCandidate, out leftHit, detourOffset, NavMesh.AllAreas);

            if (rightClear && leftClear)
            {
                float rightDist = (destination - rightHit.position).sqrMagnitude;
                float leftDist = (destination - leftHit.position).sqrMagnitude;
                detourPoint = rightDist <= leftDist ? rightHit.position : leftHit.position;
                return true;
            }

            if (rightClear)
            {
                detourPoint = rightHit.position;
                return true;
            }

            if (leftClear)
            {
                detourPoint = leftHit.position;
                return true;
            }

            return false;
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

        public static Vector3 SampleNavMeshOrFallback(Vector3 point, Vector3 fallback)
        {
            if (NavMesh.SamplePosition(point, out NavMeshHit hit, GameConstants.Physics.NavMeshSampleDistance, NavMesh.AllAreas))
            {
                return hit.position;
            }

            if (NavMesh.SamplePosition(fallback, out NavMeshHit fallbackHit, GameConstants.Physics.NavMeshSampleDistance, NavMesh.AllAreas))
            {
                return fallbackHit.position;
            }

            return fallback;
        }

        public static void CalculateRingSlotsAroundTarget(
            Vector3 targetCenter,
            int unitCount,
            float baseRadius,
            float unitSpacing,
            List<Vector3> results)
        {
            results.Clear();
            if (unitCount <= 0)
            {
                return;
            }

            int assigned = 0;
            int ringIndex = 0;

            while (assigned < unitCount)
            {
                float ringRadius = baseRadius + ringIndex * (unitSpacing * 1.15f);
                float circumference = 2f * Mathf.PI * ringRadius;
                int capacityOnRing = Mathf.Max(4, Mathf.FloorToInt(circumference / Mathf.Max(0.5f, unitSpacing)));
                int countOnThisRing = Mathf.Min(capacityOnRing, unitCount - assigned);

                float angleOffset = ringIndex * 0.45f;
                for (int i = 0; i < countOnThisRing; i++)
                {
                    float angle = angleOffset + (i / (float)countOnThisRing) * Mathf.PI * 2f;
                    Vector3 offset = new Vector3(Mathf.Cos(angle) * ringRadius, 0f, Mathf.Sin(angle) * ringRadius);
                    Vector3 desired = targetCenter + offset;
                    results.Add(SampleNavMeshOrFallback(desired, targetCenter));
                    assigned++;
                }

                ringIndex++;
            }
        }

        public static void ApplyCrowdSeparation(
            IReadOnlyList<MoveAgent> agents,
            float minSeparationDistance,
            float separationStrength,
            float deltaTime)
        {
            int count = agents.Count;
            if (count < 2 || minSeparationDistance <= 0.01f)
            {
                return;
            }

            float minDistSqr = minSeparationDistance * minSeparationDistance;
            float maxStep = minSeparationDistance * 0.35f;

            for (int i = 0; i < count; i++)
            {
                MoveAgent agentA = agents[i];
                if (agentA == null || !agentA.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Vector3 posA = agentA.Position;

                for (int j = i + 1; j < count; j++)
                {
                    MoveAgent agentB = agents[j];
                    if (agentB == null || !agentB.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    Vector3 delta = posA - agentB.Position;
                    delta.y = 0f;
                    float sqrMag = delta.sqrMagnitude;

                    if (sqrMag >= minDistSqr)
                    {
                        continue;
                    }

                    Vector3 dir;
                    float dist;
                    if (sqrMag < 0.0001f)
                    {
                        float angle = (i * 1.618f + j) * Mathf.PI;
                        dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                        dist = 0.01f;
                    }
                    else
                    {
                        dist = Mathf.Sqrt(sqrMag);
                        dir = delta / dist;
                    }

                    float overlap = minSeparationDistance - dist;
                    float pushAmount = Mathf.Min(overlap * 0.5f * separationStrength * deltaTime, maxStep);
                    Vector3 push = dir * pushAmount;

                    agentA.ApplySeparationOffset(push);
                    agentB.ApplySeparationOffset(-push);
                }
            }
        }

        public static void ClosestPointsBetweenSegmentsXZ(
            Vector3 p1,
            Vector3 q1,
            Vector3 p2,
            Vector3 q2,
            out Vector3 closest1,
            out Vector3 closest2)
        {
            float d1x = q1.x - p1.x;
            float d1z = q1.z - p1.z;
            float d2x = q2.x - p2.x;
            float d2z = q2.z - p2.z;
            float rx = p1.x - p2.x;
            float rz = p1.z - p2.z;

            float a = d1x * d1x + d1z * d1z;
            float e = d2x * d2x + d2z * d2z;
            float f = d2x * rx + d2z * rz;

            float s;
            float t;

            if (a <= 1e-6f && e <= 1e-6f)
            {
                s = 0f;
                t = 0f;
            }
            else if (a <= 1e-6f)
            {
                s = 0f;
                t = Mathf.Clamp01(f / e);
            }
            else
            {
                float c = d1x * rx + d1z * rz;
                if (e <= 1e-6f)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else
                {
                    float b = d1x * d2x + d1z * d2z;
                    float denom = a * e - b * b;

                    if (denom > 1e-6f)
                    {
                        s = Mathf.Clamp01((b * f - c * e) / denom);
                    }
                    else
                    {
                        s = 0f;
                    }

                    t = (b * s + f) / e;

                    if (t < 0f)
                    {
                        t = 0f;
                        s = Mathf.Clamp01(-c / a);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Mathf.Clamp01((b - c) / a);
                    }
                }
            }

            closest1 = new Vector3(p1.x + d1x * s, 0f, p1.z + d1z * s);
            closest2 = new Vector3(p2.x + d2x * t, 0f, p2.z + d2z * t);
        }
    }
}
