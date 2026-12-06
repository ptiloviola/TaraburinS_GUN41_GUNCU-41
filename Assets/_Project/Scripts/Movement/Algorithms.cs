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
            // Only round simple open-field single-corner paths; never push waypoints outside multi-turn maze corridors
            if (corners == null || corners.Length != 3)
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
            if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, cornerRoundingOffset * 2f, NavMesh.AllAreas)
                && !NavMesh.Raycast(agentPosition, hit.position, out _, NavMesh.AllAreas)
                && NavMesh.FindClosestEdge(hit.position, out NavMeshHit wpEdge, NavMesh.AllAreas)
                && wpEdge.distance >= 0.85f)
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
                return PullAwayFromNavMeshEdge(hit.position, 0.95f);
            }

            if (NavMesh.SamplePosition(fallback, out NavMeshHit fallbackHit, GameConstants.Physics.NavMeshSampleDistance, NavMesh.AllAreas))
            {
                return PullAwayFromNavMeshEdge(fallbackHit.position, 0.95f);
            }

            return fallback;
        }

        public static Vector3 PullAwayFromNavMeshEdge(Vector3 navMeshPoint, float minClearance)
        {
            if (minClearance <= 0.05f)
            {
                return navMeshPoint;
            }

            if (!NavMesh.FindClosestEdge(navMeshPoint, out NavMeshHit edgeHit, NavMesh.AllAreas))
            {
                return navMeshPoint;
            }

            if (edgeHit.distance >= minClearance)
            {
                return navMeshPoint;
            }

            Vector3 inward = edgeHit.normal;
            inward.y = 0f;
            if (inward.sqrMagnitude < 0.001f)
            {
                return navMeshPoint;
            }

            inward.Normalize();
            float pullDist = minClearance - edgeHit.distance;
            Vector3 shifted = navMeshPoint + inward * pullDist;

            // Only accept the inward shift if it stays on the same open NavMesh without crossing another wall
            if (!NavMesh.Raycast(navMeshPoint, shifted, out _, NavMesh.AllAreas)
                && NavMesh.SamplePosition(shifted, out NavMeshHit shiftedHit, 0.6f, NavMesh.AllAreas))
            {
                return shiftedHit.position;
            }

            // Try half pull in narrow corridors
            Vector3 halfShifted = navMeshPoint + inward * (pullDist * 0.5f);
            if (!NavMesh.Raycast(navMeshPoint, halfShifted, out _, NavMesh.AllAreas)
                && NavMesh.SamplePosition(halfShifted, out NavMeshHit halfHit, 0.4f, NavMesh.AllAreas))
            {
                return halfHit.position;
            }

            return navMeshPoint;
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
                if (toApproach.sqrMagnitude > 0.01f)
                {
                    frontAngle = Mathf.Atan2(toApproach.z, toApproach.x);
                }
            }

            int assigned = 0;
            int ringIndex = 0;

            while (assigned < unitCount)
            {
                float ringRadius = baseRadius + ringIndex * (unitSpacing * 1.15f);
                float circumference = 2f * Mathf.PI * ringRadius;
                int capacityOnRing = Mathf.Max(4, Mathf.FloorToInt(circumference / Mathf.Max(0.5f, unitSpacing)));
                int countOnThisRing = Mathf.Min(capacityOnRing, unitCount - assigned);

                float stepAngle = (Mathf.PI * 2f) / countOnThisRing;
                float ringStagger = ringIndex * 0.35f;

                // Alternate outward from front -> left/right flanks -> rear so closer wolves engage front
                // while trailing wolves naturally sweep around both flanks to encircle the target
                for (int i = 0; i < countOnThisRing; i++)
                {
                    int signedStep = i == 0 ? 0 : ((i % 2 == 1) ? ((i + 1) / 2) : -(i / 2));
                    float angle = frontAngle + ringStagger + signedStep * stepAngle;
                    Vector3 offset = new Vector3(Mathf.Cos(angle) * ringRadius, 0f, Mathf.Sin(angle) * ringRadius);
                    Vector3 desired = targetCenter + offset;
                    results.Add(SampleNavMeshOrFallback(desired, targetCenter));
                    assigned++;
                }

                ringIndex++;
            }
        }

        public static bool TryCalculateFlankApproachWaypoint(
            Vector3 selfPos,
            Vector3 targetPos,
            Vector3 assignedSlot,
            float interactionRadius,
            float flankArcOffset,
            int centerCrowdCount,
            int leftFlankCrowdCount,
            int rightFlankCrowdCount,
            out Vector3 flankWaypoint)
        {
            flankWaypoint = assignedSlot;
            if (flankArcOffset < 0.25f)
            {
                return false;
            }

            Vector3 toTarget = targetPos - selfPos;
            toTarget.y = 0f;
            float distToTarget = toTarget.magnitude;
            if (distToTarget < interactionRadius + 3.2f)
            {
                return false;
            }

            Vector3 forward = toTarget / distToTarget;
            Vector3 right = Vector3.Cross(Vector3.up, forward);

            Vector3 slotFromTarget = assignedSlot - targetPos;
            slotFromTarget.y = 0f;
            bool slotIsOnSideOrRear = slotFromTarget.sqrMagnitude > 0.01f
                                      && Vector3.Dot(forward, slotFromTarget.normalized) > -0.15f;

            if (!slotIsOnSideOrRear && centerCrowdCount < 2)
            {
                return false;
            }

            // Pick side aligned with slot when flanking around the back, otherwise pick the less crowded flank
            float slotSideProj = Vector3.Dot(slotFromTarget, right);
            int chosenSign;
            if (Mathf.Abs(slotSideProj) > 0.45f)
            {
                chosenSign = slotSideProj >= 0f ? 1 : -1;
            }
            else if (leftFlankCrowdCount != rightFlankCrowdCount)
            {
                chosenSign = leftFlankCrowdCount < rightFlankCrowdCount ? -1 : 1;
            }
            else
            {
                chosenSign = 1;
            }

            float lateralSpan = interactionRadius + flankArcOffset;
            float forwardAnchorDist = slotIsOnSideOrRear ? 0.35f * interactionRadius : interactionRadius + 1.4f;
            Vector3 anchor = targetPos - forward * forwardAnchorDist + right * (chosenSign * lateralSpan);

            if (NavMesh.SamplePosition(anchor, out NavMeshHit hit, flankArcOffset + 1.5f, NavMesh.AllAreas))
            {
                flankWaypoint = hit.position;
                return true;
            }

            return false;
        }

        public static bool PushPointOutOfOrientedBoxXZ(
            Transform boxTransform,
            Vector3 boxHalfExtents,
            Vector3 point,
            float objectRadius,
            Vector3 velocityHint,
            out Vector3 pushVector)
        {
            pushVector = Vector3.zero;
            Vector3 localPos = boxTransform.InverseTransformPoint(point);

            // Convert world radius into local box space
            Vector3 lossyScale = boxTransform.lossyScale;
            float scaleX = Mathf.Max(0.01f, Mathf.Abs(lossyScale.x));
            float scaleZ = Mathf.Max(0.01f, Mathf.Abs(lossyScale.z));

            float halfX = boxHalfExtents.x + objectRadius / scaleX;
            float halfZ = boxHalfExtents.z + objectRadius / scaleZ;

            if (Mathf.Abs(localPos.x) >= halfX || Mathf.Abs(localPos.z) >= halfZ)
            {
                return false;
            }

            float penXWorld = (halfX - Mathf.Abs(localPos.x)) * scaleX;
            float penZWorld = (halfZ - Mathf.Abs(localPos.z)) * scaleZ;

            Vector3 localVel = boxTransform.InverseTransformDirection(velocityHint);
            Vector3 localPush;

            if (penXWorld < penZWorld)
            {
                float signX = localPos.x >= 0f ? 1f : -1f;
                if (Mathf.Abs(localVel.x) > 0.25f)
                {
                    signX = localVel.x >= 0f ? 1f : -1f;
                }

                localPush = new Vector3(signX * (halfX - Mathf.Abs(localPos.x) + 0.08f / scaleX), 0f, 0f);
            }
            else
            {
                float signZ = localPos.z >= 0f ? 1f : -1f;
                if (Mathf.Abs(localVel.z) > 0.25f)
                {
                    signZ = localVel.z >= 0f ? 1f : -1f;
                }

                localPush = new Vector3(0f, 0f, signZ * (halfZ - Mathf.Abs(localPos.z) + 0.08f / scaleZ));
            }

            pushVector = boxTransform.TransformVector(localPush);
            pushVector.y = 0f;
            return true;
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
