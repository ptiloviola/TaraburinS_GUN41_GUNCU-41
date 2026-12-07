using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    public sealed class NavDetourRecoveryController
    {
        private static readonly float[] DetourAnglesDeg = { 85f, -85f, 115f, -115f, 145f, -145f, 55f, -55f, 175f };
        private static readonly float[] DetourDistances = { 5.5f, 9.5f, 13.5f };

        private NavMeshPath _detourProbePath;
        private NavMeshPath _detourLeg2Path;
        private readonly Vector3[] _detourCornerBuffer = new Vector3[32];

        private float _dynamicRepathTimer = 0.25f;
        private float _progressCheckTimer = 0.75f;
        private Vector3 _lastProgressPosition;
        private float _stuckDuration;
        private float _nearGoalStallTimer;
        private float _unreachableDuration;
        private float _detourCooldown;
        private float _activeDetourTimer;
        private bool _isDetourWaypoint;

        public bool IsDetourWaypoint => _isDetourWaypoint;
        public float UnreachableDuration => _unreachableDuration;
        public float NearGoalStallTimer => _nearGoalStallTimer;

        public void ResetUnreachableTracking()
        {
            _unreachableDuration = 0f;
        }

        public void ResetProgressTracking(Vector3 currentPosition)
        {
            _stuckDuration = 0f;
            _nearGoalStallTimer = 0f;
            _unreachableDuration = 0f;
            _progressCheckTimer = 0.75f;
            _lastProgressPosition = currentPosition;
        }

        public void ClearDetourState()
        {
            _isDetourWaypoint = false;
            _activeDetourTimer = 0f;
        }

        public void ResetAll(Vector3 currentPosition)
        {
            _isDetourWaypoint = false;
            _activeDetourTimer = 0f;
            _stuckDuration = 0f;
            _nearGoalStallTimer = 0f;
            _unreachableDuration = 0f;
            _detourCooldown = 0f;
            _progressCheckTimer = 0.75f;
            _lastProgressPosition = currentPosition;
        }

        public void Tick(
            float dt,
            NavMeshAgent navMeshAgent,
            Vector3 selfPos,
            Vector3 selfForward,
            Vector3 finalDestination,
            float distanceToGoal,
            float realWorldSpeed,
            float perlinSeed,
            ref bool hasIntermediateWaypoint,
            ref Vector3 intermediateWaypoint,
            ref float cornerReachDistance)
        {
            if (_detourCooldown > 0f)
            {
                _detourCooldown -= dt;
            }

            // Expire active detour waypoint if it takes too long so the wolf re-evaluates direct/alternate exits
            if (_isDetourWaypoint)
            {
                _activeDetourTimer -= dt;
                if (_activeDetourTimer <= 0f)
                {
                    hasIntermediateWaypoint = false;
                    _isDetourWaypoint = false;
                    navMeshAgent.isStopped = false;
                    navMeshAgent.SetDestination(finalDestination);
                    ResetProgressTracking(selfPos);
                }
            }

            // Track stall very close to destination (e.g. player clicked right against a wall or map border
            // where wall-clearance keeps the wolf ~0.85m off the edge)
            if (!hasIntermediateWaypoint && distanceToGoal <= 1.85f && realWorldSpeed < 0.35f)
            {
                _nearGoalStallTimer += dt;
            }
            else
            {
                _nearGoalStallTimer = 0f;
            }

            // Monitor TRUE world displacement from anchor (never Euclidean distance to goal,
            // which temporarily grows in winding maze switchbacks and caused false 180-deg detour reversals!)
            if (distanceToGoal > 1.85f)
            {
                _progressCheckTimer -= dt;
                if (_progressCheckTimer <= 0f)
                {
                    _progressCheckTimer = 0.75f;
                    float movedFromAnchor = NavPathCornerAnalyzer.GetHorizontalDistanceBetween(selfPos, _lastProgressPosition);
                    bool pathComplete = navMeshAgent.hasPath && navMeshAgent.pathStatus == NavMeshPathStatus.PathComplete;

                    if (pathComplete && (movedFromAnchor >= 0.55f || realWorldSpeed >= 0.85f))
                    {
                        _stuckDuration = 0f;
                    }
                    else if (movedFromAnchor < 0.45f && realWorldSpeed < 0.70f)
                    {
                        _stuckDuration += 0.75f;
                    }
                    else
                    {
                        _stuckDuration = Mathf.Max(0f, _stuckDuration - 0.50f);
                    }

                    _lastProgressPosition = selfPos;
                }
            }
            else
            {
                _stuckDuration = 0f;
                _lastProgressPosition = selfPos;
            }

            _dynamicRepathTimer -= dt;
            if (_dynamicRepathTimer > 0f)
            {
                return;
            }

            // Per-wolf staggered repath cadence (0.24..0.40s) so packs re-evaluate carving obstacles (e.g. turnstiles & corpses)
            // without synchronized CPU spikes
            float stagger = Mathf.Repeat(perlinSeed * 0.37f, 1f);
            float repathStep = 0.24f + stagger * 0.16f;
            _dynamicRepathTimer = repathStep;

            if (navMeshAgent.pathPending)
            {
                return;
            }

            // Track continuous unreachability to final destination (e.g. trapped behind corpse wall in maze),
            // but never falsely trigger trapped-howl while the agent itself holds a valid PathComplete and is actively running!
            bool agentLacksCompletePath = !navMeshAgent.hasPath || navMeshAgent.pathStatus != NavMeshPathStatus.PathComplete;
            bool directComplete = true;
            if (distanceToGoal > 1.85f)
            {
                if (_detourProbePath == null) _detourProbePath = new NavMeshPath();
                directComplete = NavMesh.CalculatePath(selfPos, finalDestination, NavMesh.AllAreas, _detourProbePath)
                                 && _detourProbePath.status == NavMeshPathStatus.PathComplete;
                if (directComplete || (!agentLacksCompletePath && realWorldSpeed >= 1.25f))
                {
                    _unreachableDuration = 0f;
                }
                else if (agentLacksCompletePath || realWorldSpeed < 0.85f)
                {
                    _unreachableDuration += repathStep;
                }
            }
            else
            {
                _unreachableDuration = 0f;
            }

            bool pathBlockedOrMissing = !directComplete || agentLacksCompletePath;

            if (pathBlockedOrMissing && distanceToGoal > 1.8f)
            {
                _stuckDuration += 0.45f;
            }

            // Smart Alternate-Passage Detour: ONLY trigger when the NavMesh path is ACTUALLY blocked/incomplete
            // (never reverse wolves walking along a valid PathComplete inside a winding maze corridor!)
            if (pathBlockedOrMissing && _stuckDuration >= 1.05f && _detourCooldown <= 0f && distanceToGoal > 2.2f)
            {
                if (TryFindSmartDetourWaypoint(navMeshAgent, selfPos, selfForward, finalDestination, out Vector3 bestDetour))
                {
                    intermediateWaypoint = bestDetour;
                    hasIntermediateWaypoint = true;
                    _isDetourWaypoint = true;
                    cornerReachDistance = 2.2f;
                    _activeDetourTimer = 6.5f;
                    _stuckDuration = 0f;
                    _detourCooldown = 2.2f + Mathf.Repeat(perlinSeed * 0.53f, 1f) * 0.9f;
                    _lastProgressPosition = selfPos;
                    _progressCheckTimer = 0.75f;
                    navMeshAgent.isStopped = false;
                    navMeshAgent.SetDestination(bestDetour);
                    return;
                }

                // Back off briefly if no alternate passage is open at this exact instant (e.g. rotating blade crossing)
                _detourCooldown = 1.0f;
            }

            // ONLY re-issue SetDestination when the agent actually lacks a valid complete path
            if (agentLacksCompletePath)
            {
                if (hasIntermediateWaypoint)
                {
                    hasIntermediateWaypoint = false;
                    _isDetourWaypoint = false;
                }

                navMeshAgent.isStopped = false;
                navMeshAgent.SetDestination(finalDestination);
            }
        }

        private bool TryFindSmartDetourWaypoint(
            NavMeshAgent navMeshAgent,
            Vector3 selfPos,
            Vector3 selfForward,
            Vector3 finalDestination,
            out Vector3 bestWaypoint)
        {
            bestWaypoint = Vector3.zero;
            if (_detourProbePath == null) _detourProbePath = new NavMeshPath();
            if (_detourLeg2Path == null) _detourLeg2Path = new NavMeshPath();

            Vector3 blockedDir;
            if (navMeshAgent.hasPath && !navMeshAgent.pathPending)
            {
                blockedDir = navMeshAgent.steeringTarget - selfPos;
            }
            else
            {
                blockedDir = finalDestination - selfPos;
            }

            blockedDir.y = 0f;
            if (blockedDir.sqrMagnitude < 0.04f)
            {
                blockedDir = finalDestination - selfPos;
                blockedDir.y = 0f;
            }

            if (blockedDir.sqrMagnitude < 0.04f)
            {
                blockedDir = selfForward;
                blockedDir.y = 0f;
            }

            blockedDir.Normalize();
            float bestScore = float.NegativeInfinity;
            bool found = false;

            for (int d = 0; d < DetourDistances.Length; d++)
            {
                float dist = DetourDistances[d];
                for (int a = 0; a < DetourAnglesDeg.Length; a++)
                {
                    Vector3 dir = Quaternion.Euler(0f, DetourAnglesDeg[a], 0f) * blockedDir;
                    Vector3 rawCandidate = selfPos + dir * dist;

                    if (!NavMesh.SamplePosition(rawCandidate, out NavMeshHit navHit, 2.2f, NavMesh.AllAreas))
                    {
                        continue;
                    }

                    Vector3 candidate = navHit.position;
                    Vector3 toCand = candidate - selfPos;
                    toCand.y = 0f;
                    if (toCand.sqrMagnitude < 9.0f) // At least 3.0m away from the jammed pocket
                    {
                        continue;
                    }

                    if (!NavMesh.CalculatePath(selfPos, candidate, NavMesh.AllAreas, _detourProbePath)
                        || _detourProbePath.status != NavMeshPathStatus.PathComplete)
                    {
                        continue;
                    }

                    // Leg 1 must move AWAY from the jammed heading rather than pushing deeper into the same jam
                    int leg1Corners = _detourProbePath.GetCornersNonAlloc(_detourCornerBuffer);
                    if (leg1Corners >= 2)
                    {
                        Vector3 firstStep = _detourCornerBuffer[1] - selfPos;
                        firstStep.y = 0f;
                        if (firstStep.sqrMagnitude > 0.04f && Vector3.Dot(firstStep.normalized, blockedDir) > 0.50f)
                        {
                            continue;
                        }
                    }

                    float len1 = NavPathCornerAnalyzer.ComputePathLength(_detourCornerBuffer, leg1Corners);
                    if (len1 > dist * 2.15f)
                    {
                        continue;
                    }

                    // Check whether an open path exists from this flank/opposite side all the way to the goal
                    bool hasLeg2 = NavMesh.CalculatePath(candidate, finalDestination, NavMesh.AllAreas, _detourLeg2Path);
                    bool leg2Complete = hasLeg2 && _detourLeg2Path.status == NavMeshPathStatus.PathComplete;
                    int leg2Corners = hasLeg2 ? _detourLeg2Path.GetCornersNonAlloc(_detourCornerBuffer) : 0;
                    float len2 = leg2Corners >= 2
                        ? NavPathCornerAnalyzer.ComputePathLength(_detourCornerBuffer, leg2Corners)
                        : NavPathCornerAnalyzer.GetHorizontalDistanceBetween(candidate, finalDestination);

                    // Prefer open areas away from walls/corpse clusters and never pick a map-border lip as a detour
                    float edgeClearance = NavMesh.FindClosestEdge(candidate, out NavMeshHit edgeHit, NavMesh.AllAreas)
                        ? Mathf.Min(edgeHit.distance, 3.0f)
                        : 0f;
                    if (edgeClearance < 0.95f)
                    {
                        continue;
                    }

                    float score;
                    if (leg2Complete)
                    {
                        score = 120f - (len1 + len2) * 0.65f + edgeClearance * 3.5f;

                        // Heavily penalize detours whose second leg simply loops straight back through our jammed spot
                        if (NavPathCornerAnalyzer.PathPassesNearPoint(_detourCornerBuffer, leg2Corners, selfPos, 2.35f))
                        {
                            score -= 35f;
                        }
                    }
                    else
                    {
                        // Even if a rotating blade momentarily seals the alternate exit too, shift to the open
                        // opposite side of the arena so the wolf immediately streams out when the blade clears
                        float lateralSeparation = Vector3.Cross(blockedDir, toCand).magnitude;
                        score = lateralSeparation * 1.4f + edgeClearance * 4.0f - len1 * 0.35f - len2 * 0.25f;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestWaypoint = candidate;
                        found = true;
                    }
                }
            }

            return found;
        }
    }
}
