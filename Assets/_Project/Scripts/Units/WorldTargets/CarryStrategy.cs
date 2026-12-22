using UnityEngine;
using WolfPack.Infrastructure;

namespace WolfPack.Units.WorldTargets
{
    /// <summary>
    /// Extensible physical transport strategy for carried items, prey &amp; carcasses (Phase 3+).
    /// Resolved dynamically from object mass/scale relative to carrier wolf scale so new objects
    /// (rabbits, burgers, sheep, wolf/hunter carcasses, crates) pick animations without hardcoded type checks.
    /// </summary>
    public enum CarryStrategyKind : byte
    {
        None = 0,
        MouthCarry = 1,
        HeavyDrag = 2
    }

    /// <summary>
    /// Immutable animation &amp; locomotion profile for a carry strategy (synced to ANIMATION_MANIFEST.json).
    /// </summary>
    public readonly struct CarryProfile
    {
        public readonly CarryStrategyKind Strategy;
        public readonly int PickupAnimHash;
        public readonly float PickupDuration;
        public readonly float GripAttachTime;
        public readonly float PickupPullStartTime;
        public readonly int CarryLoopAnimHash;
        public readonly float NaturalCarrySpeed;
        public readonly float DesiredCarrySpeed;
        public readonly bool MoveBackward;
        public readonly int DropAnimHash;
        public readonly float DropDuration;
        public readonly float GripReleaseTime;
        public readonly float DropBrakeEndTime;

        public CarryProfile(
            CarryStrategyKind strategy,
            int pickupAnimHash,
            float pickupDuration,
            float gripAttachTime,
            float pickupPullStartTime,
            int carryLoopAnimHash,
            float naturalCarrySpeed,
            float desiredCarrySpeed,
            bool moveBackward,
            int dropAnimHash,
            float dropDuration,
            float gripReleaseTime,
            float dropBrakeEndTime)
        {
            Strategy = strategy;
            PickupAnimHash = pickupAnimHash;
            PickupDuration = pickupDuration;
            GripAttachTime = gripAttachTime;
            PickupPullStartTime = pickupPullStartTime;
            CarryLoopAnimHash = carryLoopAnimHash;
            NaturalCarrySpeed = naturalCarrySpeed;
            DesiredCarrySpeed = desiredCarrySpeed;
            MoveBackward = moveBackward;
            DropAnimHash = dropAnimHash;
            DropDuration = dropDuration;
            GripReleaseTime = gripReleaseTime;
            DropBrakeEndTime = dropBrakeEndTime;
        }
    }

    /// <summary>
    /// Data-driven resolver mapping (object mass, object radius, carrier wolf scale) -&gt; CarryStrategyKind &amp; CarryProfile.
    /// Zero allocations, zero ECS dependencies.
    /// </summary>
    public static class CarryStrategyResolver
    {
        public const float LightMouthCarryMaxKg = 14.0f;
        public const float LightMouthCarryMaxRadiusMeters = 0.95f;
        public const float HeavyDragLoopDurationSeconds = 1.066667f;

        private static readonly CarryProfile MouthCarryProfile = new CarryProfile(
            strategy: CarryStrategyKind.MouthCarry,
            pickupAnimHash: GameConstants.AnimatorStates.T2PickupGrabMouth,
            pickupDuration: 1.300f,
            gripAttachTime: 0.600f,       // manifest: grip_set
            pickupPullStartTime: 0.967f,  // manifest: acceleration_begin
            carryLoopAnimHash: GameConstants.AnimatorStates.T2WalkCarryMouth,
            naturalCarrySpeed: 1.65f,     // manifest: 1.65 m/s forward
            desiredCarrySpeed: 2.05f,
            moveBackward: false,
            dropAnimHash: GameConstants.AnimatorStates.T2DropDepositMouth,
            dropDuration: 1.300f,
            gripReleaseTime: 0.933f,      // manifest: grip_release
            dropBrakeEndTime: 0.500f);    // manifest: stop

        private static readonly CarryProfile HeavyDragProfile = new CarryProfile(
            strategy: CarryStrategyKind.HeavyDrag,
            pickupAnimHash: GameConstants.AnimatorStates.T2DragHeavyStart,
            pickupDuration: 1.267f,
            gripAttachTime: 0.700f,       // manifest: grip_set
            pickupPullStartTime: 0.800f,  // manifest: pull_begin
            carryLoopAnimHash: GameConstants.AnimatorStates.T2DragHeavyLoop,
            naturalCarrySpeed: 0.45f,     // manifest: 0.45 m/s backward
            desiredCarrySpeed: 0.98f,     // average pulsed speed (~0.24 m/s in brace troughs .. ~1.72 m/s on heave surges)
            moveBackward: true,
            dropAnimHash: GameConstants.AnimatorStates.T2DragHeavyEnd,
            dropDuration: 1.100f,
            gripReleaseTime: 0.633f,      // manifest: grip_release
            dropBrakeEndTime: 0.467f);    // manifest: stop

        /// <summary>
        /// Evaluates an organic, non-uniform heave-and-brace velocity multiplier synced to T2_DragHeavy_Loop:
        /// - Peaks at cycle phases 0.25 (BR drive) and 0.75 (BL drive) as the wolf hauls the carcass over static snow friction;
        /// - Troughs at 0.00 and 0.50 as front paws replant and leverage resets (~0.24x speed);
        /// - Includes left/right pull asymmetry + slow multi-cycle effort wave seeded per wolf so packmates never sync.
        /// Average output across cycles is ~1.0.
        /// </summary>
        public static float EvaluateHeavyDragPulse(float totalCycles, float wolfSeed, out float shoulderSwayDeg)
        {
            float frac = totalCycles - Mathf.Floor(totalCycles);
            // Two heave peaks per 1.067s loop: cos(4*pi*p) == -1 at p=0.25 and p=0.75, +1 at p=0.00 and p=0.50
            float rawHeave = 0.5f * (1f - Mathf.Cos(frac * (4f * Mathf.PI)));
            // Sharpen heave peaks so resistance pauses feel heavy and pulls feel decisive
            float sharpHeave = rawHeave * Mathf.Sqrt(Mathf.Max(0f, rawHeave)); // pow(rawHeave, 1.5), mean ~0.424

            // Slight natural asymmetry between first (BR) and second (BL) half-cycle pull
            float sideAsym = 1f + 0.11f * Mathf.Sin(frac * (2f * Mathf.PI));
            // Slow organic effort / breath rhythm across ~3.3 cycles with per-wolf seed offset
            float effortWave = 1f + 0.16f * Mathf.Sin(totalCycles * 1.92f + wolfSeed * 6.283185f);

            // Base range ~0.24 (brace trough) .. ~1.76 (heave peak), mean ~1.00
            float pulse = (0.24f + 1.78f * sharpHeave) * sideAsym * effortWave;
            // Subtle body/carcass lateral tug sway (+/-3.2 deg) synchronized with left vs right heave
            shoulderSwayDeg = 3.2f * Mathf.Sin(frac * (2f * Mathf.PI)) * (0.45f + 0.55f * sharpHeave);
            return Mathf.Clamp(pulse, 0.16f, 2.05f);
        }

        public static CarryStrategyKind ResolveKind(float objectMassKg, float objectRadiusMeters, float carrierWolfScale = 1.0f)
        {
            if (objectMassKg <= 0.001f)
            {
                return CarryStrategyKind.None;
            }

            float safeScale = Mathf.Clamp(carrierWolfScale, 0.65f, 1.80f);
            float capacityFactor = safeScale * safeScale;
            bool fitsInMouth = objectMassKg <= LightMouthCarryMaxKg * capacityFactor
                               && objectRadiusMeters <= LightMouthCarryMaxRadiusMeters * safeScale;
            return fitsInMouth ? CarryStrategyKind.MouthCarry : CarryStrategyKind.HeavyDrag;
        }

        public static CarryProfile GetProfile(CarryStrategyKind kind)
        {
            return kind == CarryStrategyKind.HeavyDrag ? HeavyDragProfile : MouthCarryProfile;
        }
    }
}
