using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    public sealed class NavPathCornerAnalyzer
    {
        private const int PathCornerBufferCapacity = 32;
        private const float UnboundedSpeedCap = 999f;
        private const float SteeringTargetMatchRadius = 0.65f;
        private const float UnderfootCornerSkipDistSqr = 0.04f;
        private const float WidePassSkipDistSqr = 2.25f;
        private const float PassedCornerPlaneBias = -0.25f;
        private const float CornerEdgeProbeExtraMargin = 0.16f;
        private const float MinShiftedCornerDistSqr = 0.09f;
        private const float MaxCornerOffsetMeters = 1.0f;
        private const int MaxUpcomingBendScanCorners = 3;
        private const float MaxUpcomingBendScanDistance = 8.5f;
        private const float MinBendLegLength = 0.15f;
        private const float SevereBendReferenceDeg = 96f;
        private const float MinBendSeveritySpanDeg = 20f;
        private const float GentleApexSpeed = 4.8f;
        private const float SharpApexSpeed = 2.75f;
        private const float BrakeMarginBeforeApex = 0.75f;
        private const float CornerDecelerationRate = 9.0f;
        private const float CarrotLookaheadMinBendDeg = 22f;
        private const float CarrotLookaheadMaxCornerDist = 2.25f;
        private const float CarrotLookaheadNearCornerDist = 0.40f;
        private const float CarrotMaxAdvanceMeters = 1.30f;
        private const float CarrotLegFraction = 0.45f;
        private const float CarrotBlendMaxWeight = 0.72f;

        private readonly Vector3[] _pathCornerBuffer = new Vector3[PathCornerBufferCapacity];

        public Vector3 ComputePathHeadingAndCornerSpeed(
            NavMeshAgent navMeshAgent,
            Vector3 currentPosition,
            Vector3 fallbackTarget,
            float cornerWallOffset,
            float sprintSafeTurnAngle,
            out float cornerMaxSpeed,
            out float upcomingSharpBendDist,
            out float upcomingMaxBendDeg)
        {
            cornerMaxSpeed = UnboundedSpeedCap;
            upcomingSharpBendDist = UnboundedSpeedCap;
            upcomingMaxBendDeg = 0f;
            Vector3 pathDir = Vector3.zero;

            if (navMeshAgent != null && navMeshAgent.hasPath)
            {
                Vector3 liveSteerTarget = navMeshAgent.steeringTarget;
                int cornerCount = navMeshAgent.path.GetCornersNonAlloc(_pathCornerBuffer);
                int nextIdx = FindMatchingForwardCornerIndex(cornerCount, liveSteerTarget, currentPosition);

                if (nextIdx >= 1)
                {
                    nextIdx = SkipAlreadyPassedCorners(nextIdx, cornerCount, currentPosition);
                    Vector3 rawC1 = _pathCornerBuffer[nextIdx];
                    Vector3 c1 = ComputeWallOffsetCorner(rawC1, nextIdx, cornerCount, currentPosition, cornerWallOffset);

                    Vector3 toC1 = c1 - currentPosition;
                    toC1.y = 0f;
                    float distToC1 = toC1.magnitude;
                    if (distToC1 > 0.01f)
                    {
                        pathDir = toC1 / distToC1;
                        ScanUpcomingBends(
                            currentPosition,
                            rawC1,
                            c1,
                            distToC1,
                            nextIdx,
                            cornerCount,
                            sprintSafeTurnAngle,
                            ref pathDir,
                            ref cornerMaxSpeed,
                            ref upcomingSharpBendDist,
                            ref upcomingMaxBendDeg);
                    }
                }
                else
                {
                    Vector3 toSteer = liveSteerTarget - currentPosition;
                    toSteer.y = 0f;
                    if (toSteer.sqrMagnitude >= UnderfootCornerSkipDistSqr)
                    {
                        pathDir = toSteer.normalized;
                    }
                }
            }

            if (pathDir.sqrMagnitude < UnderfootCornerSkipDistSqr)
            {
                Vector3 toFallback = fallbackTarget - currentPosition;
                toFallback.y = 0f;
                if (toFallback.sqrMagnitude >= UnderfootCornerSkipDistSqr)
                {
                    pathDir = toFallback.normalized;
                }
            }

            return pathDir;
        }

        private int FindMatchingForwardCornerIndex(int cornerCount, Vector3 liveSteerTarget, Vector3 currentPosition)
        {
            // Anchor to live steeringTarget and NEVER pick path.corners[0] (stale start point behind the wolf)
            int nextIdx = -1;
            float bestSteerMatchSqr = SteeringTargetMatchRadius * SteeringTargetMatchRadius;
            for (int i = 1; i < cornerCount; i++)
            {
                Vector3 dSteer = _pathCornerBuffer[i] - liveSteerTarget;
                dSteer.y = 0f;
                float sqr = dSteer.sqrMagnitude;
                if (sqr < bestSteerMatchSqr)
                {
                    bestSteerMatchSqr = sqr;
                    nextIdx = i;
                }
            }

            if (nextIdx >= 1)
            {
                Vector3 toMatched = _pathCornerBuffer[nextIdx] - currentPosition;
                toMatched.y = 0f;
                if (toMatched.sqrMagnitude < UnderfootCornerSkipDistSqr && nextIdx + 1 < cornerCount)
                {
                    nextIdx++;
                }
            }

            return nextIdx;
        }

        private int SkipAlreadyPassedCorners(int nextIdx, int cornerCount, Vector3 currentPosition)
        {
            while (nextIdx < cornerCount - 1)
            {
                Vector3 currC = _pathCornerBuffer[nextIdx];
                Vector3 afterC = _pathCornerBuffer[nextIdx + 1];
                Vector3 toCurr = currC - currentPosition;
                toCurr.y = 0f;
                Vector3 seg = afterC - currC;
                seg.y = 0f;
                bool passedCornerPlane = seg.sqrMagnitude > 0.01f
                                         && Vector3.Dot(currentPosition - currC, seg) > PassedCornerPlaneBias * seg.magnitude;
                if ((toCurr.sqrMagnitude < WidePassSkipDistSqr || passedCornerPlane)
                    && !NavMesh.Raycast(currentPosition, afterC, out _, NavMesh.AllAreas))
                {
                    nextIdx++;
                }
                else
                {
                    break;
                }
            }

            return nextIdx;
        }

        private static Vector3 ComputeWallOffsetCorner(
            Vector3 rawCorner,
            int nextIdx,
            int cornerCount,
            Vector3 currentPosition,
            float cornerWallOffset)
        {
            float desiredCornerOffset = Mathf.Clamp(cornerWallOffset, 0f, MaxCornerOffsetMeters);
            float edgeProbeThreshold = desiredCornerOffset + CornerEdgeProbeExtraMargin;
            if (desiredCornerOffset <= 0.01f
                || nextIdx >= cornerCount - 1
                || !NavMesh.FindClosestEdge(rawCorner, out NavMeshHit cornerEdge, NavMesh.AllAreas)
                || cornerEdge.distance >= edgeProbeThreshold)
            {
                return rawCorner;
            }

            Vector3 edgeNorm = cornerEdge.normal;
            edgeNorm.y = 0f;
            if (edgeNorm.sqrMagnitude <= 0.001f)
            {
                return rawCorner;
            }

            edgeNorm.Normalize();
            float pushDist = Mathf.Min(desiredCornerOffset, edgeProbeThreshold - cornerEdge.distance);
            Vector3 candidate = rawCorner + edgeNorm * pushDist;
            Vector3 toCand = candidate - currentPosition;
            toCand.y = 0f;
            Vector3 toRaw = rawCorner - currentPosition;
            toRaw.y = 0f;
            if (toCand.sqrMagnitude >= MinShiftedCornerDistSqr
                && Vector3.Dot(toCand, toRaw) > 0.05f
                && !NavMesh.Raycast(rawCorner, candidate, out _, NavMesh.AllAreas))
            {
                return candidate;
            }

            return rawCorner;
        }

        private void ScanUpcomingBends(
            Vector3 currentPosition,
            Vector3 rawC1,
            Vector3 c1,
            float distToC1,
            int nextIdx,
            int cornerCount,
            float sprintSafeTurnAngle,
            ref Vector3 pathDir,
            ref float cornerMaxSpeed,
            ref float upcomingSharpBendDist,
            ref float upcomingMaxBendDeg)
        {
            float safeCornerDeg = Mathf.Clamp(sprintSafeTurnAngle, 12f, 65f);
            float accumDist = distToC1;
            Vector3 prevCorner = rawC1;
            Vector3 prevLegDir = pathDir;
            int maxScanIdx = Mathf.Min(cornerCount - 1, nextIdx + MaxUpcomingBendScanCorners);

            for (int idx = nextIdx + 1; idx <= maxScanIdx && accumDist < MaxUpcomingBendScanDistance; idx++)
            {
                Vector3 nextCorner = _pathCornerBuffer[idx];
                Vector3 leg = nextCorner - prevCorner;
                leg.y = 0f;
                float legLen = leg.magnitude;
                if (legLen > MinBendLegLength)
                {
                    Vector3 legDir = leg / legLen;
                    float bendDeg = Vector3.Angle(prevLegDir, legDir);
                    if (bendDeg > upcomingMaxBendDeg)
                    {
                        upcomingMaxBendDeg = bendDeg;
                    }

                    if (bendDeg > safeCornerDeg)
                    {
                        if (accumDist < upcomingSharpBendDist)
                        {
                            upcomingSharpBendDist = accumDist;
                        }

                        float bendSeverity = Mathf.Clamp01((bendDeg - safeCornerDeg) / Mathf.Max(MinBendSeveritySpanDeg, SevereBendReferenceDeg - safeCornerDeg));
                        float apexSpeed = Mathf.Lerp(GentleApexSpeed, SharpApexSpeed, bendSeverity);
                        float brakeDist = Mathf.Max(0f, accumDist - BrakeMarginBeforeApex);
                        float safeCornerSpeed = Mathf.Sqrt(apexSpeed * apexSpeed + 2f * CornerDecelerationRate * brakeDist);
                        if (safeCornerSpeed < cornerMaxSpeed)
                        {
                            cornerMaxSpeed = safeCornerSpeed;
                        }
                    }

                    if (idx == nextIdx + 1 && bendDeg > CarrotLookaheadMinBendDeg && distToC1 < CarrotLookaheadMaxCornerDist)
                    {
                        Vector3 carrot = c1 + legDir * Mathf.Min(CarrotMaxAdvanceMeters, legLen * CarrotLegFraction);
                        if (!NavMesh.Raycast(currentPosition, carrot, out _, NavMesh.AllAreas))
                        {
                            Vector3 toCarrot = carrot - currentPosition;
                            toCarrot.y = 0f;
                            if (toCarrot.sqrMagnitude > UnderfootCornerSkipDistSqr)
                            {
                                float span = CarrotLookaheadMaxCornerDist - CarrotLookaheadNearCornerDist;
                                float lookBlend = 1f - Mathf.Clamp01((distToC1 - CarrotLookaheadNearCornerDist) / span);
                                pathDir = Vector3.Lerp(pathDir, toCarrot.normalized, lookBlend * CarrotBlendMaxWeight).normalized;
                            }
                        }
                    }

                    prevLegDir = legDir;
                }

                accumDist += legLen;
                prevCorner = nextCorner;
            }
        }

        public static float GetHorizontalDistanceBetween(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            d.y = 0f;
            return d.magnitude;
        }

        public static float ComputePathLength(Vector3[] corners, int count)
        {
            if (corners == null || count < 2)
            {
                return 0f;
            }

            float total = 0f;
            for (int i = 1; i < count; i++)
            {
                total += Vector3.Distance(corners[i - 1], corners[i]);
            }

            return total;
        }

        public static bool PathPassesNearPoint(Vector3[] corners, int count, Vector3 point, float radius)
        {
            if (corners == null || count < 2)
            {
                return false;
            }

            float radSqr = radius * radius;
            for (int i = 1; i < count; i++)
            {
                Vector3 a = corners[i - 1];
                Vector3 b = corners[i];
                a.y = 0f;
                b.y = 0f;
                Vector3 p = new Vector3(point.x, 0f, point.z);
                Vector3 ab = b - a;
                float lenSqr = ab.sqrMagnitude;
                float t = lenSqr > 0.0001f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSqr) : 0f;
                Vector3 closest = a + ab * t;
                if ((p - closest).sqrMagnitude <= radSqr)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
