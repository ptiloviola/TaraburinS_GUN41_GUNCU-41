using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure;

namespace WolfPack.Movement
{
    public static class NavMeshQueryHelper
    {
        private const int SimpleSingleCornerPathLength = 3;
        private const float SegmentDirectionEpsilonSqr = 0.01f;
        private const float BisectorEpsilonSqr = 0.001f;
        private const float MaxCornerSpreadProjection = 3f;
        private const float CornerSampleRadiusMultiplier = 2f;
        private const float CornerMinWallClearance = 0.85f;

        private const float DefaultEdgeClearance = 0.95f;
        private const float MinPullClearanceThreshold = 0.05f;
        private const float EdgeNormalEpsilonSqr = 0.001f;
        private const float FullShiftSampleRadius = 0.6f;
        private const float HalfShiftFactor = 0.5f;
        private const float HalfShiftSampleRadius = 0.4f;

        private const float MinFlankArcOffset = 0.25f;
        private const float FlankMinActivationExtraDist = 3.2f;
        private const float FlankSideOrRearDotThreshold = -0.15f;
        private const int FlankMinCenterCrowdCount = 2;
        private const float FlankSlotSideProjThreshold = 0.45f;
        private const float FlankRearAnchorRadiusFactor = 0.35f;
        private const float FlankFrontAnchorExtraDist = 1.4f;
        private const float FlankSampleRadiusPadding = 1.5f;

        private static readonly NavMeshPath ReusablePath = new NavMeshPath();
        private static readonly Vector3[] ReusableCornerBuffer = new Vector3[8];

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

            int cornerCount = ReusablePath.GetCornersNonAlloc(ReusableCornerBuffer);
            // Only round simple open-field single-corner paths; never push waypoints outside multi-turn maze corridors
            if (cornerCount != SimpleSingleCornerPathLength)
            {
                return false;
            }

            Vector3 corner = ReusableCornerBuffer[1];
            Vector3 incomingDir = corner - ReusableCornerBuffer[0];
            Vector3 outgoingDir = ReusableCornerBuffer[2] - corner;
            incomingDir.y = 0f;
            outgoingDir.y = 0f;

            if (incomingDir.sqrMagnitude < SegmentDirectionEpsilonSqr || outgoingDir.sqrMagnitude < SegmentDirectionEpsilonSqr)
            {
                return false;
            }

            incomingDir.Normalize();
            outgoingDir.Normalize();

            Vector3 bisector = incomingDir - outgoingDir;
            if (bisector.sqrMagnitude < BisectorEpsilonSqr)
            {
                return false;
            }

            bisector.Normalize();

            Vector3 lateralOffset = agentPosition - groupCentroid;
            lateralOffset.y = 0f;
            float spreadFactor = 1f + Mathf.Clamp(Vector3.Dot(lateralOffset, bisector), 0f, MaxCornerSpreadProjection);

            Vector3 candidate = corner + bisector * (cornerRoundingOffset * spreadFactor);
            if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, cornerRoundingOffset * CornerSampleRadiusMultiplier, NavMesh.AllAreas)
                && !NavMesh.Raycast(agentPosition, hit.position, out _, NavMesh.AllAreas)
                && NavMesh.FindClosestEdge(hit.position, out NavMeshHit wpEdge, NavMesh.AllAreas)
                && wpEdge.distance >= CornerMinWallClearance)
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

        public static Vector3 SampleNavMeshOrFallback(Vector3 point, Vector3 fallback)
        {
            if (NavMesh.SamplePosition(point, out NavMeshHit hit, GameConstants.Physics.NavMeshSampleDistance, NavMesh.AllAreas))
            {
                return PullAwayFromNavMeshEdge(hit.position, DefaultEdgeClearance);
            }

            if (NavMesh.SamplePosition(fallback, out NavMeshHit fallbackHit, GameConstants.Physics.NavMeshSampleDistance, NavMesh.AllAreas))
            {
                return PullAwayFromNavMeshEdge(fallbackHit.position, DefaultEdgeClearance);
            }

            return fallback;
        }

        public static Vector3 PullAwayFromNavMeshEdge(Vector3 navMeshPoint, float minClearance)
        {
            if (minClearance <= MinPullClearanceThreshold)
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
            if (inward.sqrMagnitude < EdgeNormalEpsilonSqr)
            {
                return navMeshPoint;
            }

            inward.Normalize();
            float pullDist = minClearance - edgeHit.distance;
            Vector3 shifted = navMeshPoint + inward * pullDist;

            if (!NavMesh.Raycast(navMeshPoint, shifted, out _, NavMesh.AllAreas)
                && NavMesh.SamplePosition(shifted, out NavMeshHit shiftedHit, FullShiftSampleRadius, NavMesh.AllAreas))
            {
                return shiftedHit.position;
            }

            Vector3 halfShifted = navMeshPoint + inward * (pullDist * HalfShiftFactor);
            if (!NavMesh.Raycast(navMeshPoint, halfShifted, out _, NavMesh.AllAreas)
                && NavMesh.SamplePosition(halfShifted, out NavMeshHit halfHit, HalfShiftSampleRadius, NavMesh.AllAreas))
            {
                return halfHit.position;
            }

            return navMeshPoint;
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
            if (flankArcOffset < MinFlankArcOffset)
            {
                return false;
            }

            Vector3 toTarget = targetPos - selfPos;
            toTarget.y = 0f;
            float distToTarget = toTarget.magnitude;
            if (distToTarget < interactionRadius + FlankMinActivationExtraDist)
            {
                return false;
            }

            Vector3 forward = toTarget / distToTarget;
            Vector3 right = Vector3.Cross(Vector3.up, forward);

            Vector3 slotFromTarget = assignedSlot - targetPos;
            slotFromTarget.y = 0f;
            bool slotIsOnSideOrRear = slotFromTarget.sqrMagnitude > SegmentDirectionEpsilonSqr
                                      && Vector3.Dot(forward, slotFromTarget.normalized) > FlankSideOrRearDotThreshold;

            if (!slotIsOnSideOrRear && centerCrowdCount < FlankMinCenterCrowdCount)
            {
                return false;
            }

            float slotSideProj = Vector3.Dot(slotFromTarget, right);
            int chosenSign;
            if (Mathf.Abs(slotSideProj) > FlankSlotSideProjThreshold)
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
            float forwardAnchorDist = slotIsOnSideOrRear
                ? FlankRearAnchorRadiusFactor * interactionRadius
                : interactionRadius + FlankFrontAnchorExtraDist;
            Vector3 anchor = targetPos - forward * forwardAnchorDist + right * (chosenSign * lateralSpan);

            if (NavMesh.SamplePosition(anchor, out NavMeshHit hit, flankArcOffset + FlankSampleRadiusPadding, NavMesh.AllAreas))
            {
                flankWaypoint = hit.position;
                return true;
            }

            return false;
        }
    }
}
