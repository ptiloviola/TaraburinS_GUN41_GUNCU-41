using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    public sealed class WolfGaitController
    {
        private bool _isSprintGaitActive;
        private float _gaitHoldTimer;
        private float _gaitSpeedCap;

        private float _sprintClearSpaceDistance = 7.5f;
        private float _sprintSafeTurnAngle = 32f;
        private float _maneuverWalkSpeedMultiplier = 1.18f;
        private float _sprintCrowdCongestionLimit = 1.15f;
        private float _gaitHoldDuration = 0.72f;

        public bool IsSprintGaitActive => _isSprintGaitActive;
        public float SprintSafeTurnAngle => _sprintSafeTurnAngle;

        public void Configure(
            float sprintClearSpaceDistance,
            float sprintSafeTurnAngle,
            float maneuverWalkSpeedMultiplier,
            float sprintCrowdCongestionLimit,
            float gaitHoldDuration)
        {
            _sprintClearSpaceDistance = sprintClearSpaceDistance > 0.5f
                ? Mathf.Clamp(sprintClearSpaceDistance, 4.0f, 15.0f)
                : 7.5f;
            _sprintSafeTurnAngle = sprintSafeTurnAngle > 1.0f
                ? Mathf.Clamp(sprintSafeTurnAngle, 12.0f, 65.0f)
                : 32.0f;
            _maneuverWalkSpeedMultiplier = maneuverWalkSpeedMultiplier > 0.1f
                ? Mathf.Clamp(maneuverWalkSpeedMultiplier, 0.85f, 1.75f)
                : 1.18f;
            _sprintCrowdCongestionLimit = sprintCrowdCongestionLimit > 0.05f
                ? Mathf.Clamp(sprintCrowdCongestionLimit, 0.30f, 2.80f)
                : 1.15f;
            _gaitHoldDuration = gaitHoldDuration > 0.05f
                ? Mathf.Clamp(gaitHoldDuration, 0.20f, 2.0f)
                : 0.72f;
        }

        public void ForceManeuverWalk(float holdSeconds)
        {
            _isSprintGaitActive = false;
            _gaitHoldTimer = Mathf.Max(_gaitHoldTimer, holdSeconds);
        }

        public void ClearHoldTimer()
        {
            _gaitHoldTimer = 0f;
        }

        public void Reset()
        {
            _isSprintGaitActive = false;
            _gaitHoldTimer = 0f;
            _gaitSpeedCap = 0f;
        }

        public float EvaluateGaitBoundedMaxSpeed(
            float deltaTime,
            Vector3 posNow,
            Vector3 currentFwd,
            Vector3 pathDir,
            float rawPathAbsAngle,
            float upcomingMaxBendDeg,
            float upcomingSharpBendDist,
            bool hasDynamicObstacleThreat,
            bool hasForwardContact,
            float forwardCongestion,
            bool hasIntermediateWaypoint,
            float distToGoal,
            float maxAllowedSpeed,
            float patrolWalkSpeed,
            float currentMotorSpeed)
        {
            float maneuverWalkCap = Mathf.Min(maxAllowedSpeed, Mathf.Max(2.6f, patrolWalkSpeed * _maneuverWalkSpeedMultiplier));
            bool isSprintOrder = maxAllowedSpeed > maneuverWalkCap + 0.55f;

            if (!isSprintOrder)
            {
                _isSprintGaitActive = false;
                _gaitHoldTimer = 0f;
                _gaitSpeedCap = maxAllowedSpeed;
                return maxAllowedSpeed;
            }

            if (_gaitHoldTimer > 0f)
            {
                _gaitHoldTimer = Mathf.Max(0f, _gaitHoldTimer - deltaTime);
            }

            float resumeClearDist = Mathf.Clamp(_sprintClearSpaceDistance, 4.0f, 15.0f);
            float dropClearDist = Mathf.Max(3.0f, resumeClearDist * 0.70f);
            float safeTurnDeg = Mathf.Clamp(_sprintSafeTurnAngle, 12f, 65f);
            float dropHeadingDeg = safeTurnDeg + 6f;
            float resumeHeadingDeg = Mathf.Clamp(safeTurnDeg * 0.72f, 12f, 45f);
            float dropBendDeg = safeTurnDeg;
            float resumeBendDeg = Mathf.Clamp(safeTurnDeg * 0.80f, 12f, 50f);
            float emergencyHeadingDeg = Mathf.Max(46f, dropHeadingDeg + 10f);
            float congestionDropLimit = Mathf.Clamp(_sprintCrowdCongestionLimit, 0.30f, 2.80f);
            float congestionResumeLimit = congestionDropLimit * 0.48f;
            float holdWalkDuration = Mathf.Clamp(_gaitHoldDuration, 0.20f, 2.0f);
            float holdSprintDuration = Mathf.Max(0.20f, holdWalkDuration * 0.76f);

            Vector3 probeDir = rawPathAbsAngle < safeTurnDeg ? pathDir : currentFwd;
            float fwdProbeDist = _isSprintGaitActive ? dropClearDist : resumeClearDist;
            bool fwdBlocked = NavMesh.Raycast(posNow, posNow + probeDir * fwdProbeDist, out NavMeshHit gaitFwdHit, NavMesh.AllAreas);

            bool noseBlocked = false;
            float noseHitDist = 999f;
            if (rawPathAbsAngle >= 10f)
            {
                float noseProbeDist = _isSprintGaitActive ? dropClearDist * 0.84f : resumeClearDist * 0.75f;
                noseBlocked = NavMesh.Raycast(posNow, posNow + currentFwd * noseProbeDist, out NavMeshHit noseHit, NavMesh.AllAreas);
                if (noseBlocked)
                {
                    noseHitDist = noseHit.distance;
                }
            }

            float sideProbeDist = _isSprintGaitActive ? Mathf.Max(2.8f, dropClearDist * 0.65f) : Mathf.Max(3.6f, resumeClearDist * 0.62f);
            Vector3 leftWhisker = (Quaternion.Euler(0f, -15f, 0f) * probeDir).normalized;
            Vector3 rightWhisker = (Quaternion.Euler(0f, 15f, 0f) * probeDir).normalized;
            bool leftWhiskerHit = NavMesh.Raycast(posNow, posNow + leftWhisker * sideProbeDist, out _, NavMesh.AllAreas);
            bool rightWhiskerHit = NavMesh.Raycast(posNow, posNow + rightWhisker * sideProbeDist, out _, NavMesh.AllAreas);
            bool narrowCorridor = leftWhiskerHit && rightWhiskerHit;

            bool imminentWall = (fwdBlocked && gaitFwdHit.distance < 3.0f) || (noseBlocked && noseHitDist < 2.6f);
            bool emergencyManeuver = imminentWall
                                     || rawPathAbsAngle > emergencyHeadingDeg
                                     || hasDynamicObstacleThreat
                                     || hasForwardContact
                                     || (upcomingMaxBendDeg > Mathf.Max(36f, dropBendDeg + 8f) && upcomingSharpBendDist < Mathf.Min(5.0f, dropClearDist * 0.92f));

            bool mustManeuver = emergencyManeuver
                                || fwdBlocked
                                || noseBlocked
                                || narrowCorridor
                                || (upcomingMaxBendDeg > dropBendDeg && upcomingSharpBendDist < dropClearDist * 1.18f)
                                || rawPathAbsAngle > dropHeadingDeg
                                || forwardCongestion > congestionDropLimit
                                || (!hasIntermediateWaypoint && distToGoal < 4.0f);

            bool canResumeSprint = !fwdBlocked
                                   && !noseBlocked
                                   && !narrowCorridor
                                   && !hasForwardContact
                                   && (upcomingMaxBendDeg <= resumeBendDeg || upcomingSharpBendDist > resumeClearDist)
                                   && rawPathAbsAngle < resumeHeadingDeg
                                   && !hasDynamicObstacleThreat
                                   && forwardCongestion < congestionResumeLimit
                                   && (hasIntermediateWaypoint || distToGoal > 5.8f);

            if (_isSprintGaitActive)
            {
                if (emergencyManeuver || (mustManeuver && _gaitHoldTimer <= 0f))
                {
                    _isSprintGaitActive = false;
                    _gaitHoldTimer = holdWalkDuration;
                }
            }
            else if (canResumeSprint && _gaitHoldTimer <= 0f)
            {
                _isSprintGaitActive = true;
                _gaitHoldTimer = holdSprintDuration;
            }

            float desiredGaitCap = _isSprintGaitActive ? maxAllowedSpeed : maneuverWalkCap;
            if (_gaitSpeedCap <= 0.1f)
            {
                _gaitSpeedCap = Mathf.Clamp(Mathf.Max(currentMotorSpeed, maneuverWalkCap), maneuverWalkCap, maxAllowedSpeed);
            }

            float gaitRampRate = desiredGaitCap < _gaitSpeedCap ? 11.5f : 6.2f;
            _gaitSpeedCap = Mathf.MoveTowards(_gaitSpeedCap, desiredGaitCap, gaitRampRate * deltaTime);

            return Mathf.Min(maxAllowedSpeed, _gaitSpeedCap);
        }
    }
}
