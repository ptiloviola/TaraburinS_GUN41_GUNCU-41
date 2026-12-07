using UnityEngine;
using UnityEngine.AI;

namespace WolfPack.Movement
{
    public sealed class WolfGaitController
    {
        private const float MinClearSpaceMeters = 4.0f;
        private const float MaxClearSpaceMeters = 15.0f;
        private const float DefaultClearSpaceMeters = 7.5f;
        private const float MinSafeTurnAngleDeg = 12f;
        private const float MaxSafeTurnAngleDeg = 65f;
        private const float DefaultSafeTurnAngleDeg = 32f;
        private const float MinManeuverWalkMultiplier = 0.85f;
        private const float MaxManeuverWalkMultiplier = 1.75f;
        private const float DefaultManeuverWalkMultiplier = 1.18f;
        private const float MinCongestionLimit = 0.30f;
        private const float MaxCongestionLimit = 2.80f;
        private const float DefaultCongestionLimit = 1.15f;
        private const float MinHoldDurationSeconds = 0.20f;
        private const float MaxHoldDurationSeconds = 2.0f;
        private const float DefaultHoldDurationSeconds = 0.72f;

        private const float MinManeuverWalkSpeed = 2.6f;
        private const float SprintOrderMargin = 0.55f;
        private const float DropClearDistRatio = 0.70f;
        private const float MinDropClearDist = 3.0f;
        private const float DropHeadingExtraDeg = 6f;
        private const float ResumeHeadingRatio = 0.72f;
        private const float ResumeBendRatio = 0.80f;
        private const float EmergencyHeadingExtraDeg = 10f;
        private const float MinEmergencyHeadingDeg = 46f;
        private const float CongestionResumeRatio = 0.48f;
        private const float SprintHoldDurationRatio = 0.76f;
        private const float NoseProbeMinAngleDeg = 10f;
        private const float NoseProbeSprintRatio = 0.84f;
        private const float NoseProbeWalkRatio = 0.75f;
        private const float WhiskerAngleDeg = 15f;
        private const float SideProbeSprintRatio = 0.65f;
        private const float SideProbeWalkRatio = 0.62f;
        private const float MinSideProbeSprintMeters = 2.8f;
        private const float MinSideProbeWalkMeters = 3.6f;
        private const float ImminentWallForwardMeters = 3.0f;
        private const float ImminentWallNoseMeters = 2.6f;
        private const float EmergencyBendExtraDeg = 8f;
        private const float MinEmergencyBendDeg = 36f;
        private const float MaxEmergencyBendDistMeters = 5.0f;
        private const float EmergencyBendDistRatio = 0.92f;
        private const float DropBendDistRatio = 1.18f;
        private const float GoalApproachWalkDistMeters = 4.0f;
        private const float GoalResumeSprintDistMeters = 5.8f;
        private const float GaitDecelRampRate = 11.5f;
        private const float GaitAccelRampRate = 6.2f;

        private bool _isSprintGaitActive;
        private float _gaitHoldTimer;
        private float _gaitSpeedCap;

        private float _sprintClearSpaceDistance = DefaultClearSpaceMeters;
        private float _sprintSafeTurnAngle = DefaultSafeTurnAngleDeg;
        private float _maneuverWalkSpeedMultiplier = DefaultManeuverWalkMultiplier;
        private float _sprintCrowdCongestionLimit = DefaultCongestionLimit;
        private float _gaitHoldDuration = DefaultHoldDurationSeconds;

        public bool IsSprintGaitActive => _isSprintGaitActive;
        public float SprintSafeTurnAngle => _sprintSafeTurnAngle;

        public void Configure(
            float sprintClearSpaceDistance,
            float sprintSafeTurnAngle,
            float maneuverWalkSpeedMultiplier,
            float sprintCrowdCongestionLimit,
            float gaitHoldDuration)
        {
            _sprintClearSpaceDistance = Mathf.Clamp(sprintClearSpaceDistance, MinClearSpaceMeters, MaxClearSpaceMeters);
            _sprintSafeTurnAngle = Mathf.Clamp(sprintSafeTurnAngle, MinSafeTurnAngleDeg, MaxSafeTurnAngleDeg);
            _maneuverWalkSpeedMultiplier = Mathf.Clamp(maneuverWalkSpeedMultiplier, MinManeuverWalkMultiplier, MaxManeuverWalkMultiplier);
            _sprintCrowdCongestionLimit = Mathf.Clamp(sprintCrowdCongestionLimit, MinCongestionLimit, MaxCongestionLimit);
            _gaitHoldDuration = Mathf.Clamp(gaitHoldDuration, MinHoldDurationSeconds, MaxHoldDurationSeconds);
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
            float maneuverWalkCap = Mathf.Min(maxAllowedSpeed, Mathf.Max(MinManeuverWalkSpeed, patrolWalkSpeed * _maneuverWalkSpeedMultiplier));
            bool isSprintOrder = maxAllowedSpeed > maneuverWalkCap + SprintOrderMargin;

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

            float resumeClearDist = _sprintClearSpaceDistance;
            float dropClearDist = Mathf.Max(MinDropClearDist, resumeClearDist * DropClearDistRatio);
            float safeTurnDeg = _sprintSafeTurnAngle;
            float dropHeadingDeg = safeTurnDeg + DropHeadingExtraDeg;
            float resumeHeadingDeg = Mathf.Clamp(safeTurnDeg * ResumeHeadingRatio, MinSafeTurnAngleDeg, 45f);
            float dropBendDeg = safeTurnDeg;
            float resumeBendDeg = Mathf.Clamp(safeTurnDeg * ResumeBendRatio, MinSafeTurnAngleDeg, 50f);
            float emergencyHeadingDeg = Mathf.Max(MinEmergencyHeadingDeg, dropHeadingDeg + EmergencyHeadingExtraDeg);
            float congestionDropLimit = _sprintCrowdCongestionLimit;
            float congestionResumeLimit = congestionDropLimit * CongestionResumeRatio;
            float holdWalkDuration = _gaitHoldDuration;
            float holdSprintDuration = Mathf.Max(MinHoldDurationSeconds, holdWalkDuration * SprintHoldDurationRatio);

            Vector3 probeDir = rawPathAbsAngle < safeTurnDeg ? pathDir : currentFwd;
            float fwdProbeDist = _isSprintGaitActive ? dropClearDist : resumeClearDist;
            bool fwdBlocked = NavMesh.Raycast(posNow, posNow + probeDir * fwdProbeDist, out NavMeshHit gaitFwdHit, NavMesh.AllAreas);

            bool noseBlocked = false;
            float noseHitDist = float.MaxValue;
            if (rawPathAbsAngle >= NoseProbeMinAngleDeg)
            {
                float noseProbeDist = _isSprintGaitActive
                    ? dropClearDist * NoseProbeSprintRatio
                    : resumeClearDist * NoseProbeWalkRatio;
                noseBlocked = NavMesh.Raycast(posNow, posNow + currentFwd * noseProbeDist, out NavMeshHit noseHit, NavMesh.AllAreas);
                if (noseBlocked)
                {
                    noseHitDist = noseHit.distance;
                }
            }

            float sideProbeDist = _isSprintGaitActive
                ? Mathf.Max(MinSideProbeSprintMeters, dropClearDist * SideProbeSprintRatio)
                : Mathf.Max(MinSideProbeWalkMeters, resumeClearDist * SideProbeWalkRatio);
            Vector3 leftWhisker = (Quaternion.Euler(0f, -WhiskerAngleDeg, 0f) * probeDir).normalized;
            Vector3 rightWhisker = (Quaternion.Euler(0f, WhiskerAngleDeg, 0f) * probeDir).normalized;
            bool narrowCorridor = NavMesh.Raycast(posNow, posNow + leftWhisker * sideProbeDist, out _, NavMesh.AllAreas)
                                  && NavMesh.Raycast(posNow, posNow + rightWhisker * sideProbeDist, out _, NavMesh.AllAreas);

            bool imminentWall = (fwdBlocked && gaitFwdHit.distance < ImminentWallForwardMeters)
                                || (noseBlocked && noseHitDist < ImminentWallNoseMeters);
            bool emergencyBend = upcomingMaxBendDeg > Mathf.Max(MinEmergencyBendDeg, dropBendDeg + EmergencyBendExtraDeg)
                                 && upcomingSharpBendDist < Mathf.Min(MaxEmergencyBendDistMeters, dropClearDist * EmergencyBendDistRatio);
            bool emergencyManeuver = imminentWall
                                     || rawPathAbsAngle > emergencyHeadingDeg
                                     || hasDynamicObstacleThreat
                                     || hasForwardContact
                                     || emergencyBend;

            bool mustManeuver = emergencyManeuver
                                || fwdBlocked
                                || noseBlocked
                                || narrowCorridor
                                || (upcomingMaxBendDeg > dropBendDeg && upcomingSharpBendDist < dropClearDist * DropBendDistRatio)
                                || rawPathAbsAngle > dropHeadingDeg
                                || forwardCongestion > congestionDropLimit
                                || (!hasIntermediateWaypoint && distToGoal < GoalApproachWalkDistMeters);

            bool canResumeSprint = !fwdBlocked
                                   && !noseBlocked
                                   && !narrowCorridor
                                   && !hasForwardContact
                                   && (upcomingMaxBendDeg <= resumeBendDeg || upcomingSharpBendDist > resumeClearDist)
                                   && rawPathAbsAngle < resumeHeadingDeg
                                   && !hasDynamicObstacleThreat
                                   && forwardCongestion < congestionResumeLimit
                                   && (hasIntermediateWaypoint || distToGoal > GoalResumeSprintDistMeters);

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

            float gaitRampRate = desiredGaitCap < _gaitSpeedCap ? GaitDecelRampRate : GaitAccelRampRate;
            _gaitSpeedCap = Mathf.MoveTowards(_gaitSpeedCap, desiredGaitCap, gaitRampRate * deltaTime);

            return Mathf.Min(maxAllowedSpeed, _gaitSpeedCap);
        }
    }
}
