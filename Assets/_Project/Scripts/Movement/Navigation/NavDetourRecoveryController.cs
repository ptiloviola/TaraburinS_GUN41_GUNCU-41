using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    public sealed class NavDetourRecoveryController
    {
        private const int CornerBufferCapacity = 32;
        private const int MaxDetourSearchesPerFrame = 2;
        private const float DefaultRepathTimerSeconds = 0.25f;
        private const float ProgressCheckIntervalSeconds = 0.75f;
        private const float NearGoalDistanceMeters = 1.85f;
        private const float NearGoalStallSpeedThreshold = 0.35f;
        private const float ProgressMovedGoodMeters = 0.55f;
        private const float ProgressSpeedGood = 0.85f;
        private const float ProgressMovedStuckMeters = 0.45f;
        private const float ProgressSpeedStuck = 0.70f;
        private const float StuckDecayPerCheck = 0.50f;
        private const float BlockedPathStuckPenalty = 0.45f;
        private const float RepathBaseIntervalSeconds = 0.24f;
        private const float RepathStaggerRangeSeconds = 0.16f;
        private const float ActiveRunningSpeedFloor = 1.25f;

        private const float BlockedDetourTriggerStuckSeconds = 1.05f;
        private const float BlockedDetourMinGoalDistance = 2.2f;
        private const float BlockedDetourCornerReach = 2.2f;
        private const float BlockedDetourMaxDuration = 6.5f;
        private const float BlockedDetourCooldownBase = 2.2f;
        private const float BlockedDetourCooldownJitter = 0.9f;
        private const float BlockedDetourFailBackoff = 1.0f;
        private const float BlockedDetourSampleRadius = 2.2f;
        private const float BlockedDetourMinDistSqr = 9.0f;
        private const float BlockedDetourMaxLeg1Ratio = 2.15f;
        private const float BlockedDetourMinEdgeClearance = 0.95f;
        private const float BlockedDetourCompleteBaseScore = 120f;
        private const float BlockedDetourSelfLoopRadius = 2.35f;
        private const float BlockedDetourSelfLoopPenalty = 35f;

        private const float CrowdQueueMinGoalDistance = 5.0f;
        private const float CrowdQueueMaxSpeed = 2.25f;
        private const float CrowdQueueClearSpeed = 2.85f;
        private const float CrowdQueueMinCongestion = 0.78f;
        private const float CrowdQueueClearCongestion = 0.40f;
        private const float CrowdQueueDecayRate = 1.5f;
        private const float CongestionBypassTriggerSeconds = 1.05f;
        private const float CongestionBypassMinGoalDistance = 5.5f;
        private const float CongestionBypassCornerReach = 2.6f;
        private const float CongestionBypassMaxDuration = 10.5f;
        private const float CongestionBypassCooldownBase = 4.2f;
        private const float CongestionBypassCooldownJitter = 2.2f;
        private const float CongestionBypassFailBackoffBase = 1.4f;
        private const float CongestionBypassFailBackoffJitter = 0.6f;
        private const float CongestionJamProbeDistance = 4.5f;
        private const float CongestionDensityRadius = 3.6f;
        private const int CongestionMinJammedAgents = 3;
        private const float CongestionBypassSampleRadius = 2.5f;
        private const float CongestionBypassMinDistSqr = 20.25f;
        private const float CongestionBypassMinEdgeClearance = 0.85f;
        private const float CongestionBypassMaxDetourRatio = 2.35f;
        private const float CongestionBypassExtraLengthSlack = 26f;
        private const float CongestionBypassMinScore = 0.5f;
        private const float MaxForwardDivergenceDot = 0.45f;

        private static readonly float[] DetourAnglesDeg = { 85f, -85f, 115f, -115f, 145f, -145f, 55f, -55f, 175f };
        private static readonly float[] DetourDistances = { 5.5f, 9.5f, 13.5f };
        private static readonly float[] BypassAnglesDeg = { 70f, -70f, 105f, -105f, 140f, -140f, 45f, -45f };
        private static readonly float[] BypassDistances = { 9.0f, 17.5f };

        private static int _lastBudgetFrame = -1;
        private static int _detourSearchesThisFrame;

        private NavMeshPath _detourProbePath;
        private NavMeshPath _detourLeg2Path;
        private readonly Vector3[] _detourCornerBuffer = new Vector3[CornerBufferCapacity];

        private float _dynamicRepathTimer = DefaultRepathTimerSeconds;
        private float _progressCheckTimer = ProgressCheckIntervalSeconds;
        private Vector3 _lastProgressPosition;
        private float _stuckDuration;
        private float _nearGoalStallTimer;
        private float _unreachableDuration;
        private float _detourCooldown;
        private float _activeDetourTimer;
        private float _crowdQueueDuration;
        private float _congestionBypassCooldown;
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
            _crowdQueueDuration = 0f;
            _progressCheckTimer = ProgressCheckIntervalSeconds;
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
            _crowdQueueDuration = 0f;
            _congestionBypassCooldown = 0f;
            _progressCheckTimer = ProgressCheckIntervalSeconds;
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
            float forwardCongestion,
            bool hasForwardContact,
            CrowdSteeringSystem crowdSteering,
            ref bool hasIntermediateWaypoint,
            ref Vector3 intermediateWaypoint,
            ref float cornerReachDistance)
        {
            if (_detourCooldown > 0f) _detourCooldown -= dt;
            if (_congestionBypassCooldown > 0f) _congestionBypassCooldown -= dt;

            UpdateCrowdQueueTimer(dt, distanceToGoal, realWorldSpeed, forwardCongestion, hasForwardContact);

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

            if (!hasIntermediateWaypoint && distanceToGoal <= NearGoalDistanceMeters && realWorldSpeed < NearGoalStallSpeedThreshold)
            {
                _nearGoalStallTimer += dt;
            }
            else
            {
                _nearGoalStallTimer = 0f;
            }

            UpdateDisplacementProgress(dt, navMeshAgent, selfPos, distanceToGoal, realWorldSpeed);

            _dynamicRepathTimer -= dt;
            if (_dynamicRepathTimer > 0f)
            {
                return;
            }

            float stagger = Mathf.Repeat(perlinSeed * 0.37f, 1f);
            float repathStep = RepathBaseIntervalSeconds + stagger * RepathStaggerRangeSeconds;
            _dynamicRepathTimer = repathStep;

            if (navMeshAgent.pathPending)
            {
                return;
            }

            bool agentLacksCompletePath = !navMeshAgent.hasPath || navMeshAgent.pathStatus != NavMeshPathStatus.PathComplete;
            bool wantsCongestionBypass = !agentLacksCompletePath
                                         && !_isDetourWaypoint
                                         && crowdSteering != null
                                         && _crowdQueueDuration >= CongestionBypassTriggerSeconds
                                         && _congestionBypassCooldown <= 0f
                                         && _detourCooldown <= 0f
                                         && distanceToGoal > CongestionBypassMinGoalDistance;

            // Fast path: healthy moving wolf with a valid complete path doesn't need a synchronous NavMesh.CalculatePath probe every 0.24s
            bool needsDirectPathProbe = distanceToGoal > NearGoalDistanceMeters
                                        && (agentLacksCompletePath
                                            || _stuckDuration > 0.10f
                                            || _unreachableDuration > 0f
                                            || _isDetourWaypoint
                                            || wantsCongestionBypass
                                            || realWorldSpeed < ActiveRunningSpeedFloor);

            bool directComplete = true;
            bool hasFreshDirectProbe = false;
            if (needsDirectPathProbe)
            {
                if (_detourProbePath == null) _detourProbePath = new NavMeshPath();
                directComplete = NavMesh.CalculatePath(selfPos, finalDestination, NavMesh.AllAreas, _detourProbePath)
                                 && _detourProbePath.status == NavMeshPathStatus.PathComplete;
                hasFreshDirectProbe = true;
                if (directComplete || (!agentLacksCompletePath && realWorldSpeed >= ActiveRunningSpeedFloor))
                {
                    _unreachableDuration = 0f;
                }
                else if (agentLacksCompletePath || realWorldSpeed < ProgressSpeedGood)
                {
                    _unreachableDuration += repathStep;
                }
            }
            else
            {
                _unreachableDuration = 0f;
            }

            bool pathBlockedOrMissing = !directComplete || agentLacksCompletePath;
            if (pathBlockedOrMissing && distanceToGoal > NearGoalDistanceMeters)
            {
                _stuckDuration += BlockedPathStuckPenalty;
            }

            if (pathBlockedOrMissing
                && _stuckDuration >= BlockedDetourTriggerStuckSeconds
                && _detourCooldown <= 0f
                && distanceToGoal > BlockedDetourMinGoalDistance
                && TryConsumeDetourSearchBudget())
            {
                if (TryFindSmartDetourWaypoint(navMeshAgent, selfPos, selfForward, finalDestination, out Vector3 bestDetour))
                {
                    intermediateWaypoint = bestDetour;
                    hasIntermediateWaypoint = true;
                    _isDetourWaypoint = true;
                    cornerReachDistance = BlockedDetourCornerReach;
                    _activeDetourTimer = BlockedDetourMaxDuration;
                    _stuckDuration = 0f;
                    _detourCooldown = BlockedDetourCooldownBase + Mathf.Repeat(perlinSeed * 0.53f, 1f) * BlockedDetourCooldownJitter;
                    _lastProgressPosition = selfPos;
                    _progressCheckTimer = ProgressCheckIntervalSeconds;
                    navMeshAgent.isStopped = false;
                    navMeshAgent.SetDestination(bestDetour);
                    return;
                }

                _detourCooldown = BlockedDetourFailBackoff;
            }

            if (!pathBlockedOrMissing
                && wantsCongestionBypass
                && TryConsumeDetourSearchBudget())
            {
                int directCorners = hasFreshDirectProbe && _detourProbePath != null
                    ? _detourProbePath.GetCornersNonAlloc(_detourCornerBuffer)
                    : 0;
                float directLen = directCorners >= 2
                    ? NavPathCornerAnalyzer.ComputePathLength(_detourCornerBuffer, directCorners)
                    : distanceToGoal;

                if (TryFindCongestionBypassWaypoint(
                        navMeshAgent,
                        selfPos,
                        selfForward,
                        finalDestination,
                        directLen,
                        crowdSteering,
                        out Vector3 bestBypass))
                {
                    intermediateWaypoint = bestBypass;
                    hasIntermediateWaypoint = true;
                    _isDetourWaypoint = true;
                    cornerReachDistance = CongestionBypassCornerReach;
                    _activeDetourTimer = CongestionBypassMaxDuration;
                    _crowdQueueDuration = 0f;
                    _stuckDuration = 0f;
                    _congestionBypassCooldown = CongestionBypassCooldownBase + Mathf.Repeat(perlinSeed * 0.61f, 1f) * CongestionBypassCooldownJitter;
                    _lastProgressPosition = selfPos;
                    _progressCheckTimer = ProgressCheckIntervalSeconds;
                    navMeshAgent.isStopped = false;
                    navMeshAgent.SetDestination(bestBypass);
                    return;
                }

                _congestionBypassCooldown = CongestionBypassFailBackoffBase + Mathf.Repeat(perlinSeed * 0.29f, 1f) * CongestionBypassFailBackoffJitter;
                _crowdQueueDuration *= 0.45f;
            }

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

        private void UpdateCrowdQueueTimer(
            float dt,
            float distanceToGoal,
            float realWorldSpeed,
            float forwardCongestion,
            bool hasForwardContact)
        {
            if (!_isDetourWaypoint
                && distanceToGoal > CrowdQueueMinGoalDistance
                && realWorldSpeed < CrowdQueueMaxSpeed
                && (forwardCongestion > CrowdQueueMinCongestion || hasForwardContact))
            {
                _crowdQueueDuration += dt;
            }
            else if (realWorldSpeed >= CrowdQueueClearSpeed || (forwardCongestion < CrowdQueueClearCongestion && !hasForwardContact))
            {
                _crowdQueueDuration = Mathf.Max(0f, _crowdQueueDuration - CrowdQueueDecayRate * dt);
            }
        }

        private void UpdateDisplacementProgress(
            float dt,
            NavMeshAgent navMeshAgent,
            Vector3 selfPos,
            float distanceToGoal,
            float realWorldSpeed)
        {
            if (distanceToGoal <= NearGoalDistanceMeters)
            {
                _stuckDuration = 0f;
                _lastProgressPosition = selfPos;
                return;
            }

            _progressCheckTimer -= dt;
            if (_progressCheckTimer > 0f)
            {
                return;
            }

            _progressCheckTimer = ProgressCheckIntervalSeconds;
            float movedFromAnchor = NavPathCornerAnalyzer.GetHorizontalDistanceBetween(selfPos, _lastProgressPosition);
            bool pathComplete = navMeshAgent.hasPath && navMeshAgent.pathStatus == NavMeshPathStatus.PathComplete;

            if (pathComplete && (movedFromAnchor >= ProgressMovedGoodMeters || realWorldSpeed >= ProgressSpeedGood))
            {
                _stuckDuration = 0f;
            }
            else if (movedFromAnchor < ProgressMovedStuckMeters && realWorldSpeed < ProgressSpeedStuck)
            {
                _stuckDuration += ProgressCheckIntervalSeconds;
            }
            else
            {
                _stuckDuration = Mathf.Max(0f, _stuckDuration - StuckDecayPerCheck);
            }

            _lastProgressPosition = selfPos;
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

            Vector3 blockedDir = ResolveBlockedDirection(navMeshAgent, selfPos, selfForward, finalDestination);
            if (blockedDir.sqrMagnitude < 0.04f)
            {
                return false;
            }

            float bestScore = float.NegativeInfinity;
            bool found = false;

            for (int d = 0; d < DetourDistances.Length; d++)
            {
                float dist = DetourDistances[d];
                for (int a = 0; a < DetourAnglesDeg.Length; a++)
                {
                    Vector3 dir = Quaternion.Euler(0f, DetourAnglesDeg[a], 0f) * blockedDir;
                    if (!NavMesh.SamplePosition(selfPos + dir * dist, out NavMeshHit navHit, BlockedDetourSampleRadius, NavMesh.AllAreas))
                    {
                        continue;
                    }

                    Vector3 candidate = navHit.position;
                    Vector3 toCand = candidate - selfPos;
                    toCand.y = 0f;
                    if (toCand.sqrMagnitude < BlockedDetourMinDistSqr)
                    {
                        continue;
                    }

                    if (!NavMesh.CalculatePath(selfPos, candidate, NavMesh.AllAreas, _detourProbePath)
                        || _detourProbePath.status != NavMeshPathStatus.PathComplete)
                    {
                        continue;
                    }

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
                    if (len1 > dist * BlockedDetourMaxLeg1Ratio)
                    {
                        continue;
                    }

                    bool hasLeg2 = NavMesh.CalculatePath(candidate, finalDestination, NavMesh.AllAreas, _detourLeg2Path);
                    bool leg2Complete = hasLeg2 && _detourLeg2Path.status == NavMeshPathStatus.PathComplete;
                    int leg2Corners = hasLeg2 ? _detourLeg2Path.GetCornersNonAlloc(_detourCornerBuffer) : 0;
                    float len2 = leg2Corners >= 2
                        ? NavPathCornerAnalyzer.ComputePathLength(_detourCornerBuffer, leg2Corners)
                        : NavPathCornerAnalyzer.GetHorizontalDistanceBetween(candidate, finalDestination);

                    float edgeClearance = NavMesh.FindClosestEdge(candidate, out NavMeshHit edgeHit, NavMesh.AllAreas)
                        ? Mathf.Min(edgeHit.distance, 3.0f)
                        : 0f;
                    if (edgeClearance < BlockedDetourMinEdgeClearance)
                    {
                        continue;
                    }

                    float score;
                    if (leg2Complete)
                    {
                        score = BlockedDetourCompleteBaseScore - (len1 + len2) * 0.65f + edgeClearance * 3.5f;
                        if (NavPathCornerAnalyzer.PathPassesNearPoint(_detourCornerBuffer, leg2Corners, selfPos, BlockedDetourSelfLoopRadius))
                        {
                            score -= BlockedDetourSelfLoopPenalty;
                        }
                    }
                    else
                    {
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

        private bool TryFindCongestionBypassWaypoint(
            NavMeshAgent navMeshAgent,
            Vector3 selfPos,
            Vector3 selfForward,
            Vector3 finalDestination,
            float directPathLength,
            CrowdSteeringSystem crowdSteering,
            out Vector3 bestWaypoint)
        {
            bestWaypoint = Vector3.zero;
            if (_detourProbePath == null) _detourProbePath = new NavMeshPath();
            if (_detourLeg2Path == null) _detourLeg2Path = new NavMeshPath();

            Vector3 blockedDir = ResolveBlockedDirection(navMeshAgent, selfPos, selfForward, finalDestination);
            if (blockedDir.sqrMagnitude < 0.04f)
            {
                return false;
            }

            Vector3 jamPoint = selfPos + blockedDir * Mathf.Min(CongestionJamProbeDistance, directPathLength * 0.40f);
            int jammedAgents = crowdSteering.CountAgentsNear(jamPoint, CongestionDensityRadius);
            if (jammedAgents < CongestionMinJammedAgents)
            {
                return false;
            }

            float maxAllowedTotalLen = Mathf.Max(directPathLength * CongestionBypassMaxDetourRatio, directPathLength + CongestionBypassExtraLengthSlack);
            float bestScore = CongestionBypassMinScore;
            bool found = false;

            for (int d = 0; d < BypassDistances.Length; d++)
            {
                float dist = BypassDistances[d];
                for (int a = 0; a < BypassAnglesDeg.Length; a++)
                {
                    Vector3 dir = Quaternion.Euler(0f, BypassAnglesDeg[a], 0f) * blockedDir;
                    if (!NavMesh.SamplePosition(selfPos + dir * dist, out NavMeshHit navHit, CongestionBypassSampleRadius, NavMesh.AllAreas))
                    {
                        continue;
                    }

                    Vector3 candidate = navHit.position;
                    Vector3 toCand = candidate - selfPos;
                    toCand.y = 0f;
                    if (toCand.sqrMagnitude < CongestionBypassMinDistSqr)
                    {
                        continue;
                    }

                    // Cheap SpatialHashGrid pre-filter BEFORE expensive NavMesh.CalculatePath calls
                    int crowdAtCand = crowdSteering.CountAgentsNear(candidate, CongestionDensityRadius);
                    if (crowdAtCand >= jammedAgents)
                    {
                        continue;
                    }

                    float edgeClearance = NavMesh.FindClosestEdge(candidate, out NavMeshHit edgeHit, NavMesh.AllAreas)
                        ? Mathf.Min(edgeHit.distance, 3.0f)
                        : 0f;
                    if (edgeClearance < CongestionBypassMinEdgeClearance)
                    {
                        continue;
                    }

                    if (!NavMesh.CalculatePath(selfPos, candidate, NavMesh.AllAreas, _detourProbePath)
                        || _detourProbePath.status != NavMeshPathStatus.PathComplete)
                    {
                        continue;
                    }

                    int leg1Corners = _detourProbePath.GetCornersNonAlloc(_detourCornerBuffer);
                    if (leg1Corners >= 2)
                    {
                        Vector3 firstStep = _detourCornerBuffer[1] - selfPos;
                        firstStep.y = 0f;
                        if (firstStep.sqrMagnitude > 0.04f && Vector3.Dot(firstStep.normalized, blockedDir) > MaxForwardDivergenceDot)
                        {
                            continue;
                        }
                    }

                    float len1 = NavPathCornerAnalyzer.ComputePathLength(_detourCornerBuffer, leg1Corners);
                    if (len1 > dist * BlockedDetourMaxLeg1Ratio)
                    {
                        continue;
                    }

                    if (!NavMesh.CalculatePath(candidate, finalDestination, NavMesh.AllAreas, _detourLeg2Path)
                        || _detourLeg2Path.status != NavMeshPathStatus.PathComplete)
                    {
                        continue;
                    }

                    int leg2Corners = _detourLeg2Path.GetCornersNonAlloc(_detourCornerBuffer);
                    if (leg2Corners < 2)
                    {
                        continue;
                    }

                    if (NavPathCornerAnalyzer.PathPassesNearPoint(_detourCornerBuffer, leg2Corners, jamPoint, CongestionDensityRadius)
                        || NavPathCornerAnalyzer.PathPassesNearPoint(_detourCornerBuffer, leg2Corners, selfPos, 2.5f))
                    {
                        continue;
                    }

                    float len2 = NavPathCornerAnalyzer.ComputePathLength(_detourCornerBuffer, leg2Corners);
                    float totalLen = len1 + len2;
                    if (totalLen > maxAllowedTotalLen)
                    {
                        continue;
                    }

                    Vector3 leg2MidPoint = _detourCornerBuffer[leg2Corners / 2];
                    int crowdAtMid = crowdSteering.CountAgentsNear(leg2MidPoint, CongestionDensityRadius);
                    float crowdAdvantage = (jammedAgents - crowdAtCand) * 14f - (crowdAtCand + crowdAtMid) * 4.0f;
                    float detourCost = Mathf.Max(0f, totalLen - directPathLength) * 0.78f;
                    float score = crowdAdvantage - detourCost + edgeClearance * 2.0f;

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

        private static bool TryConsumeDetourSearchBudget()
        {
            int frame = Time.frameCount;
            if (frame != _lastBudgetFrame)
            {
                _lastBudgetFrame = frame;
                _detourSearchesThisFrame = 0;
            }

            if (_detourSearchesThisFrame >= MaxDetourSearchesPerFrame)
            {
                return false;
            }

            _detourSearchesThisFrame++;
            return true;
        }

        private static Vector3 ResolveBlockedDirection(
            NavMeshAgent navMeshAgent,
            Vector3 selfPos,
            Vector3 selfForward,
            Vector3 finalDestination)
        {
            Vector3 blockedDir = navMeshAgent.hasPath && !navMeshAgent.pathPending
                ? navMeshAgent.steeringTarget - selfPos
                : finalDestination - selfPos;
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

            return blockedDir.sqrMagnitude >= 0.04f ? blockedDir.normalized : Vector3.zero;
        }
    }
}
