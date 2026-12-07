using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    public sealed class NavPathCornerAnalyzer
    {
        private readonly Vector3[] _pathCornerBuffer = new Vector3[32];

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
            cornerMaxSpeed = 999f;
            upcomingSharpBendDist = 999f;
            upcomingMaxBendDeg = 0f;
            Vector3 pathDir = Vector3.zero;

            if (navMeshAgent != null && navMeshAgent.hasPath)
            {
                // Anchor to Unity's live corridor steeringTarget (which advances automatically with nextPosition),
                // and NEVER select path.corners[0] (which stays pinned at the stale start point behind the wolf!).
                Vector3 liveSteerTarget = navMeshAgent.steeringTarget;
                int cornerCount = navMeshAgent.path.GetCornersNonAlloc(_pathCornerBuffer);
                int nextIdx = -1;
                float bestSteerMatchSqr = 0.65f * 0.65f;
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

                // If steeringTarget matched a valid forward corner, verify it isn't already under our feet
                if (nextIdx >= 1)
                {
                    Vector3 toMatched = _pathCornerBuffer[nextIdx] - currentPosition;
                    toMatched.y = 0f;
                    if (toMatched.sqrMagnitude < 0.04f && nextIdx + 1 < cornerCount)
                    {
                        nextIdx++;
                    }
                }

                if (nextIdx >= 1)
                {
                    // Skip corners we already passed wide (e.g. nudged by a packmate) whenever line-of-sight
                    // to the following corner is completely clear on NavMesh — prevents 180-deg loop-backs!
                    while (nextIdx < cornerCount - 1)
                    {
                        Vector3 currC = _pathCornerBuffer[nextIdx];
                        Vector3 afterC = _pathCornerBuffer[nextIdx + 1];
                        Vector3 toCurr = currC - currentPosition;
                        toCurr.y = 0f;
                        Vector3 seg = afterC - currC;
                        seg.y = 0f;
                        float currDistSqr = toCurr.sqrMagnitude;
                        bool passedCornerPlane = seg.sqrMagnitude > 0.01f
                                                 && Vector3.Dot(currentPosition - currC, seg) > -0.25f * seg.magnitude;
                        if ((currDistSqr < 2.25f || passedCornerPlane)
                            && !NavMesh.Raycast(currentPosition, afterC, out _, NavMesh.AllAreas))
                        {
                            nextIdx++;
                        }
                        else
                        {
                            break;
                        }
                    }

                    Vector3 rawC1 = _pathCornerBuffer[nextIdx];
                    Vector3 c1 = rawC1;

                    // NavMesh corner wall-offset: pull intermediate path corners slightly away from razor obstacle edges
                    // toward corridor center so wolves carve clean wide arcs instead of clipping box corners!
                    float desiredCornerOffset = Mathf.Clamp(cornerWallOffset, 0f, 1.0f);
                    float edgeProbeThreshold = desiredCornerOffset + 0.16f;
                    if (desiredCornerOffset > 0.01f
                        && nextIdx < cornerCount - 1
                        && NavMesh.FindClosestEdge(rawC1, out NavMeshHit cornerEdge, NavMesh.AllAreas)
                        && cornerEdge.distance < edgeProbeThreshold)
                    {
                        Vector3 edgeNorm = cornerEdge.normal;
                        edgeNorm.y = 0f;
                        if (edgeNorm.sqrMagnitude > 0.001f)
                        {
                            edgeNorm.Normalize();
                            float pushDist = Mathf.Min(desiredCornerOffset, edgeProbeThreshold - cornerEdge.distance);
                            Vector3 candidateC1 = rawC1 + edgeNorm * pushDist;
                            Vector3 toCand = candidateC1 - currentPosition;
                            toCand.y = 0f;
                            Vector3 toRaw = rawC1 - currentPosition;
                            toRaw.y = 0f;
                            if (toCand.sqrMagnitude >= 0.09f
                                && Vector3.Dot(toCand, toRaw) > 0.05f
                                && !NavMesh.Raycast(rawC1, candidateC1, out _, NavMesh.AllAreas))
                            {
                                c1 = candidateC1;
                            }
                        }
                    }

                    Vector3 toC1 = c1 - currentPosition;
                    toC1.y = 0f;
                    float distToC1 = toC1.magnitude;
                    if (distToC1 > 0.01f)
                    {
                        pathDir = toC1 / distToC1;

                        // Kinematic lookahead braking + upcoming bend scan (up to 3 bends within 8.5m)
                        float safeCornerDeg = Mathf.Clamp(sprintSafeTurnAngle, 12f, 65f);
                        float accumDist = distToC1;
                        Vector3 prevCorner = rawC1;
                        Vector3 prevLegDir = pathDir;
                        int maxScanIdx = Mathf.Min(cornerCount - 1, nextIdx + 3);
                        for (int idx = nextIdx + 1; idx <= maxScanIdx && accumDist < 8.5f; idx++)
                        {
                            Vector3 nextCorner = _pathCornerBuffer[idx];
                            Vector3 leg = nextCorner - prevCorner;
                            leg.y = 0f;
                            float legLen = leg.magnitude;
                            if (legLen > 0.15f)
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

                                    float bendSeverity = Mathf.Clamp01((bendDeg - safeCornerDeg) / Mathf.Max(20f, 96f - safeCornerDeg));
                                    float apexSpeed = Mathf.Lerp(4.8f, 2.75f, bendSeverity);
                                    float brakeDist = Mathf.Max(0f, accumDist - 0.75f);
                                    float safeCornerSpeed = Mathf.Sqrt(apexSpeed * apexSpeed + 2f * 9.0f * brakeDist);
                                    if (safeCornerSpeed < cornerMaxSpeed)
                                    {
                                        cornerMaxSpeed = safeCornerSpeed;
                                    }
                                }

                                // Smoothly bend heading toward the next corridor leg when line-of-sight on NavMesh is clear
                                if (idx == nextIdx + 1 && bendDeg > 22f && distToC1 < 2.25f)
                                {
                                    Vector3 carrot = c1 + legDir * Mathf.Min(1.30f, legLen * 0.45f);
                                    if (!NavMesh.Raycast(currentPosition, carrot, out _, NavMesh.AllAreas))
                                    {
                                        Vector3 toCarrot = carrot - currentPosition;
                                        toCarrot.y = 0f;
                                        if (toCarrot.sqrMagnitude > 0.04f)
                                        {
                                            float lookBlend = 1f - Mathf.Clamp01((distToC1 - 0.40f) / 1.85f);
                                            pathDir = Vector3.Lerp(pathDir, toCarrot.normalized, lookBlend * 0.72f).normalized;
                                        }
                                    }
                                }

                                prevLegDir = legDir;
                            }

                            accumDist += legLen;
                            prevCorner = nextCorner;
                        }
                    }
                }
                else
                {
                    Vector3 toSteer = navMeshAgent.steeringTarget - currentPosition;
                    toSteer.y = 0f;
                    if (toSteer.sqrMagnitude >= 0.04f)
                    {
                        pathDir = toSteer.normalized;
                    }
                }
            }

            if (pathDir.sqrMagnitude < 0.04f)
            {
                Vector3 toFallback = fallbackTarget - currentPosition;
                toFallback.y = 0f;
                if (toFallback.sqrMagnitude >= 0.04f)
                {
                    pathDir = toFallback.normalized;
                }
            }

            return pathDir;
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
