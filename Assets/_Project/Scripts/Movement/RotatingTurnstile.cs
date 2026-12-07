using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Infrastructure.Balance;
using WolfPack.Units;
using WolfPack.Units.Vfx;
using Zenject;

namespace WolfPack.Movement
{
    public sealed class RotatingTurnstile : MonoBehaviour
    {
        private const int ArmCount = 4;
        private const float CorpseBodyRadius = 0.72f;
        private const float LiveWolfBodyRadius = 0.62f;
        private const float HeadOnRecoilMinClosingSpeed = 2.8f;
        private const float MinSmearRadius = 1.15f;
        private static readonly Vector3 UnitCubeHalfExtents = new Vector3(0.5f, 0.5f, 0.5f);

        private struct ArmSmearState
        {
            public float Charge;
            public float Radius;
            public float StepAccum;
            public float NextStepSpacing;
            public float FlingAccum;
            public float NextFlingSpacing;
            public Color Color;
        }

        [SerializeField] private Transform _rotorTransform;
        [SerializeField] private Transform[] _bladeTransforms;
        [SerializeField] private int _turnstileSlotIndex;
        [SerializeField] private float _fallbackRotationSpeedDegPerSec = 20f;

        private readonly ArmSmearState[] _armSmears = new ArmSmearState[ArmCount];
        private System.Random _rng;

        private WolfSpawnerService _spawnerService;
        private RuntimeBalanceService _balanceService;
        private PackVfxService _vfxService;
        private NavMeshObstacle[] _bladeObstacles;
        private bool _bladesCarvingActive;
        private float _maxBladeRadius = 5.5f;
        private float _bladeCullRadiusSqr = 64f;
        private float _carvingActivationRadiusSqr = 225f;

        public int TurnstileSlotIndex => _turnstileSlotIndex;

        [Inject]
        public void Construct(
            WolfSpawnerService spawnerService,
            RuntimeBalanceService balanceService,
            PackVfxService vfxService)
        {
            _spawnerService = spawnerService;
            _balanceService = balanceService;
            _vfxService = vfxService;
        }

        private void Awake()
        {
            if (_rotorTransform == null)
            {
                _rotorTransform = transform;
            }

            float detectedMaxHalfLength = 5.5f;
            if (_bladeTransforms != null && _bladeTransforms.Length > 0)
            {
                _bladeObstacles = new NavMeshObstacle[_bladeTransforms.Length];
                for (int i = 0; i < _bladeTransforms.Length; i++)
                {
                    Transform blade = _bladeTransforms[i];
                    if (blade == null) continue;

                    Vector3 lossy = blade.lossyScale;
                    float halfLen = Mathf.Max(Mathf.Abs(lossy.x), Mathf.Abs(lossy.z)) * 0.5f;
                    if (halfLen > detectedMaxHalfLength)
                    {
                        detectedMaxHalfLength = halfLen;
                    }

                    NavMeshObstacle obs = blade.GetComponent<NavMeshObstacle>();
                    if (obs != null)
                    {
                        obs.carvingMoveThreshold = 0.50f;
                        obs.carvingTimeToStationary = 0.15f;
                        obs.carving = false;
                        _bladeObstacles[i] = obs;
                    }
                }
            }

            _maxBladeRadius = Mathf.Max(2.5f, detectedMaxHalfLength);
            float cullRadius = _maxBladeRadius + 2.2f;
            float carveRadius = _maxBladeRadius + 9.5f;
            _bladeCullRadiusSqr = cullRadius * cullRadius;
            _carvingActivationRadiusSqr = carveRadius * carveRadius;
            _bladesCarvingActive = false;
            _rng = new System.Random(7919 + _turnstileSlotIndex * 1009 + GetInstanceID());
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            float speedDegPerSec = _balanceService != null
                ? _balanceService.Environment.GetTurnstileSpeed(_turnstileSlotIndex)
                : _fallbackRotationSpeedDegPerSec;

            if (Mathf.Abs(speedDegPerSec) > 0.001f)
            {
                float deltaAngle = speedDegPerSec * dt;
                _rotorTransform.Rotate(0f, deltaAngle, 0f, Space.Self);
            }

            UpdateProximityBladeCarving();

            float spinDir = Mathf.Abs(speedDegPerSec) > 0.001f ? Mathf.Sign(speedDegPerSec) : 1f;
            SweepOverlappingLiveWolves(speedDegPerSec, spinDir, dt);
            PushOverlappingCorpses(spinDir);
            UpdateRotationalBloodSmearing(speedDegPerSec, spinDir, dt);
        }

        private void UpdateProximityBladeCarving()
        {
            if (_bladeObstacles == null || _bladeObstacles.Length == 0 || _spawnerService == null)
            {
                return;
            }

            bool shouldCarve = false;
            Vector3 hubPos = _rotorTransform.position;
            IReadOnlyList<WolfUnitFacade> wolves = _spawnerService.ActiveWolves;
            if (wolves != null)
            {
                for (int i = 0; i < wolves.Count; i++)
                {
                    WolfUnitFacade wolf = wolves[i];
                    if (wolf == null || wolf.IsDead || !wolf.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    Vector3 toWolf = wolf.Position - hubPos;
                    toWolf.y = 0f;
                    if (toWolf.sqrMagnitude <= _carvingActivationRadiusSqr)
                    {
                        shouldCarve = true;
                        break;
                    }

                    MoveAgent agent = wolf.GroupAgent != null ? wolf.GroupAgent.MoveAgent : null;
                    if (agent != null && agent.HasActiveDestination)
                    {
                        Vector3 toGoal = agent.FinalDestination - hubPos;
                        toGoal.y = 0f;
                        if (toGoal.sqrMagnitude <= _carvingActivationRadiusSqr)
                        {
                            shouldCarve = true;
                            break;
                        }
                    }
                }
            }

            if (shouldCarve != _bladesCarvingActive)
            {
                _bladesCarvingActive = shouldCarve;
                for (int i = 0; i < _bladeObstacles.Length; i++)
                {
                    if (_bladeObstacles[i] != null)
                    {
                        _bladeObstacles[i].carving = shouldCarve;
                    }
                }
            }
        }

        private void SweepOverlappingLiveWolves(float speedDegPerSec, float spinDir, float dt)
        {
            if (_spawnerService == null || _bladeTransforms == null || _bladeTransforms.Length == 0)
            {
                return;
            }

            IReadOnlyList<WolfUnitFacade> wolves = _spawnerService.ActiveWolves;
            if (wolves == null || wolves.Count == 0)
            {
                return;
            }

            Vector3 hubPos = _rotorTransform.position;
            float angularRadPerSec = speedDegPerSec * Mathf.Deg2Rad;

            for (int b = 0; b < _bladeTransforms.Length; b++)
            {
                Transform blade = _bladeTransforms[b];
                if (blade == null)
                {
                    continue;
                }

                for (int i = 0; i < wolves.Count; i++)
                {
                    WolfUnitFacade wolf = wolves[i];
                    if (wolf == null || wolf.IsDead || !wolf.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    Vector3 wolfPos = wolf.Position;
                    Vector3 radiusVec = wolfPos - hubPos;
                    radiusVec.y = 0f;
                    if (radiusVec.sqrMagnitude > _bladeCullRadiusSqr)
                    {
                        continue;
                    }

                    Vector3 tangentHint = radiusVec.sqrMagnitude > 0.001f
                        ? Vector3.Cross(Vector3.up * spinDir, radiusVec).normalized
                        : Vector3.zero;

                    if (Algorithms.PushPointOutOfOrientedBoxXZ(
                            blade,
                            UnitCubeHalfExtents,
                            wolfPos,
                            LiveWolfBodyRadius,
                            tangentHint,
                            out Vector3 push))
                    {
                        MoveAgent moveAgent = wolf.GroupAgent.MoveAgent;
                        Vector3 bladeVelocity = Vector3.Cross(Vector3.up * angularRadPerSec, radiusVec);
                        Vector3 pushDir = push.sqrMagnitude > 0.0001f ? push.normalized : tangentHint;

                        // Guide live wolves cleanly along the spinning blade's open pocket & peel heading off the face
                        moveAgent.ApplySeparationOffset(push + tangentHint * (push.magnitude * 0.35f));
                        if (pushDir.sqrMagnitude > 0.0001f)
                        {
                            moveAgent.ApplyDynamicObstacleDeflection(pushDir, bladeVelocity, dt);
                        }

                        // High-speed head-on impact against an oncoming spinning blade triggers controlled recoil
                        Vector3 wolfFwd = moveAgent.Forward;
                        wolfFwd.y = 0f;
                        if (wolfFwd.sqrMagnitude > 0.001f && bladeVelocity.sqrMagnitude > 0.25f)
                        {
                            wolfFwd.Normalize();
                            bool frontalHit = Vector3.Dot(wolfFwd, pushDir) < -0.30f;
                            bool oncomingBlade = Vector3.Dot(bladeVelocity.normalized, wolfFwd) < -0.30f;
                            float closingSpeed = Vector3.Dot(bladeVelocity - moveAgent.Velocity, pushDir);
                            if (frontalHit && oncomingBlade && closingSpeed >= HeadOnRecoilMinClosingSpeed)
                            {
                                wolf.TriggerImpactRecoil(pushDir, closingSpeed);
                            }
                        }
                    }
                }
            }
        }

        private void PushOverlappingCorpses(float spinDir)
        {
            if (_spawnerService == null || _bladeTransforms == null || _bladeTransforms.Length == 0)
            {
                return;
            }

            IReadOnlyList<WolfUnitFacade> corpses = _spawnerService.PersistedCorpses;
            if (corpses == null || corpses.Count == 0)
            {
                return;
            }

            Vector3 hubPos = _rotorTransform.position;

            for (int b = 0; b < _bladeTransforms.Length; b++)
            {
                Transform blade = _bladeTransforms[b];
                if (blade == null)
                {
                    continue;
                }

                for (int i = 0; i < corpses.Count; i++)
                {
                    WolfUnitFacade corpse = corpses[i];
                    if (corpse == null || !corpse.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    Transform corpseTransform = corpse.transform;
                    Vector3 radiusVec = corpseTransform.position - hubPos;
                    radiusVec.y = 0f;
                    if (radiusVec.sqrMagnitude > _bladeCullRadiusSqr)
                    {
                        continue;
                    }

                    Vector3 tangentHint = radiusVec.sqrMagnitude > 0.001f
                        ? Vector3.Cross(Vector3.up * spinDir, radiusVec).normalized
                        : Vector3.zero;

                    if (Algorithms.PushPointOutOfOrientedBoxXZ(
                            blade,
                            UnitCubeHalfExtents,
                            corpseTransform.position,
                            CorpseBodyRadius,
                            tangentHint,
                            out Vector3 push))
                    {
                        Vector3 pushedPos = corpseTransform.position + push;
                        if (NavMesh.SamplePosition(pushedPos, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                        {
                            pushedPos.y = hit.position.y;
                        }

                        corpseTransform.position = pushedPos;
                        corpseTransform.Rotate(0f, spinDir * push.magnitude * 32f, 0f, Space.World);

                        // Dragging a corpse across snow immediately charges the sweeping arm with blood!
                        if (_vfxService != null)
                        {
                            ChargeArmFromWorldPoint(pushedPos, _vfxService.GetCurrentBloodColor(), 1.0f);
                        }
                    }
                }
            }
        }

        private void UpdateRotationalBloodSmearing(float speedDegPerSec, float spinDir, float dt)
        {
            if (_vfxService == null || _balanceService == null || _bladeTransforms == null || _bladeTransforms.Length == 0)
            {
                return;
            }

            ref readonly PackVfxBalanceData vfxCfg = ref _balanceService.Vfx;
            if (vfxCfg.ObstacleSmearStrength <= 0.01f)
            {
                for (int a = 0; a < ArmCount; a++)
                {
                    _armSmears[a].Charge = 0f;
                }

                return;
            }

            float absSpeedDeg = Mathf.Abs(speedDegPerSec);
            if (absSpeedDeg < 0.5f || dt <= 0.0001f)
            {
                return;
            }

            Vector3 hubPos = _rotorTransform.position;
            hubPos.y = 0f;

            // 1) Sample EACH of the 4 radial arms along inner, mid, and outer zones so settled blood pools
            // anywhere inside the turnstile circle get cleanly picked up and smeared by every sweeping blade!
            for (int a = 0; a < ArmCount; a++)
            {
                Vector3 armDir = GetArmWorldDirectionXZ(a);
                for (int seg = 0; seg < 3; seg++)
                {
                    float sampleFrac = seg == 0 ? 0.34f : (seg == 1 ? 0.64f : 0.90f);
                    float sampleR = Mathf.Lerp(MinSmearRadius, _maxBladeRadius - 0.15f, sampleFrac);
                    Vector3 samplePoint = hubPos + armDir * sampleR;
                    if (_vfxService.TryPickUpSmearPaintAtPoint(samplePoint, 0.72f, out Color pickedColor))
                    {
                        ref ArmSmearState arm = ref _armSmears[a];
                        arm.Color = arm.Charge > 0.12f ? Color.Lerp(arm.Color, pickedColor, 0.50f) : pickedColor;
                        arm.Radius = arm.Charge > 0.25f ? Mathf.Lerp(arm.Radius, sampleR, 0.45f) : sampleR;
                        arm.Charge = Mathf.Max(arm.Charge, 0.95f);
                    }
                }
            }

            // 2) Advance organic curved smears & physics-based randomized centrifugal droplet dispersal per arm
            float angularRadPerSec = speedDegPerSec * Mathf.Deg2Rad;
            float absOmega = Mathf.Abs(angularRadPerSec);
            float smearDistance = Mathf.Max(1.5f, vfxCfg.ObstacleSmearDistanceMeters > 0.5f ? vfxCfg.ObstacleSmearDistanceMeters : 7.5f);
            float baseStepSpacing = Mathf.Clamp(vfxCfg.ObstacleSmearStepSpacing > 0.1f ? vfxCfg.ObstacleSmearStepSpacing : 0.62f, 0.25f, 2.0f);
            float centrifugal01 = Mathf.Clamp01((absSpeedDeg - 26f) / 115f);

            for (int a = 0; a < ArmCount; a++)
            {
                ref ArmSmearState arm = ref _armSmears[a];
                if (arm.Charge <= 0.04f)
                {
                    continue;
                }

                Vector3 armDir = GetArmWorldDirectionXZ(a);
                Vector3 tangentDir = Vector3.Cross(Vector3.up * spinDir, armDir);
                tangentDir.y = 0f;
                if (tangentDir.sqrMagnitude < 0.001f)
                {
                    continue;
                }

                tangentDir.Normalize();

                float radius = Mathf.Clamp(arm.Radius, MinSmearRadius, _maxBladeRadius - 0.15f);
                float tangentialSpeed = absOmega * radius;
                float arcStep = tangentialSpeed * dt;

                // Gentle centrifugal outward migration along the blade (omega^2 * r) so inner pools smear visibly
                // across the ice circle while gradually spiralling outward at high RPM
                float centrifugalAccel = absOmega * absOmega * radius;
                if (centrifugalAccel > 0.55f)
                {
                    float outwardSlide = Mathf.Min(2.4f, (centrifugalAccel - 0.55f) * 0.28f) * dt;
                    radius = Mathf.Min(_maxBladeRadius - 0.12f, radius + outwardSlide);
                    arm.Radius = radius;
                }

                // Organic curved rotational smear along the swept circular arc (with subtle jitter to avoid mechanical compass lines)
                if (arm.NextStepSpacing <= 0.05f)
                {
                    arm.NextStepSpacing = baseStepSpacing * NextRange(0.75f, 1.28f);
                }

                arm.StepAccum += arcStep;
                if (arm.StepAccum >= arm.NextStepSpacing)
                {
                    arm.StepAccum -= arm.NextStepSpacing;
                    arm.NextStepSpacing = baseStepSpacing * NextRange(0.75f, 1.28f);

                    float radialJitter = NextRange(-0.24f, 0.24f);
                    float stampRadius = Mathf.Clamp(radius + radialJitter, MinSmearRadius * 0.85f, _maxBladeRadius + 0.12f);
                    Vector3 smearDir = (tangentDir + armDir * (centrifugal01 * NextRange(0.22f, 0.52f))).normalized;
                    Vector3 trailPos = hubPos + armDir * stampRadius - tangentDir * NextRange(0.32f, 0.54f);
                    _vfxService.SpawnSmearTrailDecal(trailPos, smearDir, arm.Color, arm.Charge);
                }

                // Natural randomized centrifugal liquid dispersal (tangential release + varied droplet mass/drag -> no uniform ring!)
                if (centrifugal01 > 0.10f && arm.Charge > 0.14f)
                {
                    float tipSpeed = absOmega * _maxBladeRadius;
                    float baseFlingSpacing = Mathf.Lerp(2.15f, 0.88f, centrifugal01);
                    if (arm.NextFlingSpacing <= 0.05f)
                    {
                        arm.NextFlingSpacing = baseFlingSpacing * NextRange(0.55f, 1.55f);
                    }

                    arm.FlingAccum += tipSpeed * dt;
                    if (arm.FlingAccum >= arm.NextFlingSpacing)
                    {
                        arm.FlingAccum -= arm.NextFlingSpacing;
                        arm.NextFlingSpacing = baseFlingSpacing * NextRange(0.50f, 1.65f);

                        // Launch 3D droplet spray tangentially with slight radial bias
                        float launchRadius = Mathf.Lerp(radius, _maxBladeRadius, NextRange(0.45f, 1.0f));
                        Vector3 launchPos = hubPos + armDir * launchRadius + Vector3.up * NextRange(0.28f, 0.58f);
                        float sprayAngleJitter = NextRange(-12f, 12f);
                        Vector3 baseFlingDir = (tangentDir * 0.86f + armDir * 0.51f).normalized;
                        Vector3 sprayDir = (Quaternion.Euler(0f, sprayAngleJitter, 0f) * baseFlingDir).normalized;

                        float burstIntensity = Mathf.Clamp(centrifugal01 * arm.Charge * NextRange(0.55f, 0.95f), 0.18f, 1.0f);
                        _vfxService.SpawnCentrifugalBloodSpray(launchPos, sprayDir, arm.Color, burstIntensity, centrifugal01);

                        // Scatter 2-3 varied fluid droplets along the tangential flight cone:
                        // fine mist lands near the rim, heavier drops carry farther along the tangent!
                        int dropCount = centrifugal01 > 0.45f ? 3 : 2;
                        float maxReach = Mathf.Lerp(1.6f, 6.2f, centrifugal01);
                        for (int d = 0; d < dropCount; d++)
                        {
                            // Skewed distribution: more drops near/mid-range, occasional long flyers -> organic spray fan!
                            float u = NextRange(0f, 1f);
                            float distFactor = Mathf.Pow(u, 1.35f);
                            float flightDist = Mathf.Lerp(0.35f, maxReach, distFactor) * (0.65f + 0.35f * arm.Charge);

                            float dropAngleJitter = NextRange(-18f, 18f);
                            Vector3 dropDir = (Quaternion.Euler(0f, dropAngleJitter, 0f) * baseFlingDir).normalized;
                            float releaseR = Mathf.Lerp(radius, _maxBladeRadius, NextRange(0.55f, 1.0f));
                            Vector3 releasePos = hubPos + armDir * releaseR;
                            Vector3 landingPos = releasePos + dropDir * flightDist;

                            // Heavier far-flying droplets are slightly larger; close mist drops are smaller
                            float sizeMult = Mathf.Lerp(0.55f, 1.25f, NextRange(0.2f, 0.7f) + distFactor * 0.45f);
                            _vfxService.SpawnCentrifugalDropletDecal(landingPos, dropDir, arm.Color, arm.Charge, centrifugal01, sizeMult);
                        }
                    }
                }

                // Drain charge faster at very high centrifugal speeds (paint flings off sooner)
                float drainMult = 1f + centrifugal01 * 0.55f;
                arm.Charge = Mathf.Max(0f, arm.Charge - (arcStep * drainMult) / smearDistance);
            }
        }

        private float NextRange(float min, float max)
        {
            if (_rng == null)
            {
                _rng = new System.Random(7919 + _turnstileSlotIndex * 1009);
            }

            return min + (float)_rng.NextDouble() * (max - min);
        }

        private void ChargeArmFromWorldPoint(Vector3 worldPos, Color paintColor, float targetCharge)
        {
            Vector3 local = _rotorTransform.InverseTransformPoint(worldPos);
            local.y = 0f;
            float dist = Mathf.Clamp(local.magnitude, MinSmearRadius, _maxBladeRadius - 0.15f);

            int armIndex;
            if (Mathf.Abs(local.x) >= Mathf.Abs(local.z))
            {
                armIndex = local.x >= 0f ? 0 : 1; // +X or -X
            }
            else
            {
                armIndex = local.z >= 0f ? 2 : 3; // +Z or -Z
            }

            ref ArmSmearState arm = ref _armSmears[armIndex];
            arm.Color = arm.Charge > 0.1f ? Color.Lerp(arm.Color, paintColor, 0.55f) : paintColor;
            arm.Radius = arm.Charge > 0.25f ? Mathf.Lerp(arm.Radius, dist, 0.50f) : dist;
            arm.Charge = Mathf.Max(arm.Charge, targetCharge);
        }

        private Vector3 GetArmWorldDirectionXZ(int armIndex)
        {
            Vector3 dir;
            switch (armIndex)
            {
                case 0: dir = _rotorTransform.right; break;
                case 1: dir = -_rotorTransform.right; break;
                case 2: dir = _rotorTransform.forward; break;
                default: dir = -_rotorTransform.forward; break;
            }

            dir.y = 0f;
            return dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.forward;
        }
    }
}
