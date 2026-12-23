using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Units;
using WolfPack.Units.WorldTargets;

namespace WolfPack.Ecs
{
    public struct WolfTag { }

    public struct SelectedTag { }

    public struct MovingTag { }

    public struct MoveOrderTag { }

    public struct ObstacleDodgeTag { }

    public struct EnemyTag { }

    public struct FoodTag { }

    public struct CorpseTag { }

    public struct HunterCorpseTag { }

    public struct TeamId
    {
        public const byte TeamPlayer = 0;
        public const byte TeamEnemy = 1;

        public byte Value;
    }

    public struct AggroSensor
    {
        public float ScanTimer;
    }

    public struct HunterAiState
    {
        public const byte ModeHunting = 0;
        public const byte ModeKiting = 1;
        public const byte ModeFleeingToPortal = 2;
        public const byte ModeCornered = 3;
        public const byte ModeAiming = 4;

        public Vector3 PortalPosition;
        public Vector3 MoveTarget;
        public ProtoPackedEntity AimTarget;
        public float FireCooldown;
        public float AimTimer;
        public float DamageFlinchTimer;
        public float RepathTimer;
        public float ShootAnimTimer;
        public float RecoilStepTimer;
        public int AnimHash;
        public uint AnimRevision;
        public bool AnimForceRestart;
        public byte Mode;
    }

    public struct DeadEnemyState
    {
        public float DespawnTimer;
    }

    public struct HunterShotEvent
    {
        public ProtoPackedEntity Shooter;
        public ProtoPackedEntity TargetWolf;
        public Vector3 ImpactPoint;
        public Vector3 ShotDirection;
        public float Damage;
        public float Knockback;
    }

    public struct LairTag { }

    public struct LairStorage
    {
        public int Burgers;
        public int WhiteSheep;
        public int GreySheep;
    }

    public struct CorpseMeat
    {
        public float Current;
        public float Max;
        public bool IsWolfCorpse;
        public float DecayTimer;
    }

    public struct SheepAiState
    {
        public const byte ModeIdle = 0;
        public const byte ModeWander = 1;
        public const byte ModeGrazing = 2;
        public const byte ModeCarried = 3;
        public const byte ModeDead = 4;

        public Vector3 MoveTarget;
        public ProtoPackedEntity CarrierWolf;
        public float StateTimer;
        public int AnimHash;
        public uint AnimRevision;
        public byte Mode;
        // Ground blood smearing state (carried heavy-drag streaks + wandering wool/hoof smears)
        public float SmearCharge;
        public float SmearStepAccum;
        public float SmearPickupTimer;
        public Color SmearPaintColor;
        public Vector3 LastSmearPos;
        public bool LastSmearPosInit;
    }

    // Strict TZ 4-stage worker resource cycle: each stage is its own ECS component!
    public struct MovingToResourceState
    {
        public ProtoPackedEntity TargetResource;
        public ResourceType DesiredType;
        public float RepathTimer;
    }

    public struct HarvestingResourceState
    {
        public ProtoPackedEntity TargetResource;
        public ResourceType DesiredType;
        public CarryStrategyKind CarryStrategy;
        public float HarvestTimer;
        public float Elapsed;
        public bool GripAttached;
        public uint AnimRevision;
    }

    public struct ReturningToBaseState
    {
        public const byte DragPauseNone = 0;
        public const byte DragPauseReleasing = 1;
        public const byte DragPausePivotToLair = 2;
        public const byte DragPauseSurveying = 3;
        public const byte DragPausePivotToCarcass = 4;
        public const byte DragPauseRegrabbing = 5;

        public ResourceType CarriedType;
        public CarryStrategyKind CarryStrategy;
        public ProtoPackedEntity CarriedSheepEntity;
        public bool HasCarriedSheep;
        public uint AnimRevision;
        public float DragCyclePhase;
        public float DragAnimSpeed;
        public float DragSwayDeg;
        public Vector3 DraggedItemWorldPos;
        public float DraggedItemYawDeg;
        public bool DraggedItemPosInit;
        public byte DragPausePhase;
        public float DragPauseTimer;
        public float DragPauseElapsed;
        public float DragPauseDuration;
        public float DragDistanceUntilPause;
        public float DragSurveyYawDeg;
        public float DragSurveyTurnSign;
        public int DragPivotAnimHash;
        public float DragPivotStartYawDeg;
        public float DragPivotDeltaYawDeg;
        public Vector3 DragSurveyLookTarget;
    }

    public struct DepositingResourceState
    {
        public ResourceType CarriedType;
        public CarryStrategyKind CarryStrategy;
        public ProtoPackedEntity CarriedSheepEntity;
        public Vector3 DropGroundPos;
        public bool HasCarriedSheep;
        public bool GripReleased;
        public float DepositTimer;
        public float Elapsed;
        public uint AnimRevision;
    }

    public struct EatCorpseRef
    {
        public const byte PhaseApproaching = 0;
        public const byte PhaseStarting = 1;
        public const byte PhaseEating = 2;

        public ProtoPackedEntity CorpseEntity;
        public Vector3 AssignedSlot;
        public float PhaseTimer;
        public float BiteVfxTimer;
        public byte Phase;
    }

    public struct WolfVitals
    {
        public float Health;
        public float MaxHealth;
        public float Satiety;
        public float DuelCooldown;
        public float SocialCooldown;
        // Socio-psychological hooks for future pack psychology / Utility AI
        public int CannibalismCount;
        public float DarkStress;
        // Per-wolf coat & blood presentation state (synced via MaterialPropertyBlock, 0 GC)
        public float CoatBloodAmount;
        public float CoatBloodFreshness;
        public float HitFlash;
        public float CoatVariation;
    }

    public struct EnemyHealth
    {
        public float Current;
        public float Max;
    }

    public struct InteractionRing
    {
        public float Radius;
    }

    public struct EnemyViewRef
    {
        public WolfPack.Units.WorldTargets.AttackTargetView View;
    }

    public struct FoodAmount
    {
        public float Current;
        public float Max;
        public Color SurfaceColor;
        public ResourceType ResourceType;
        public bool IsCarriableWhole;
        // Data-driven carry physical properties (Phase 3+): resolved dynamically against carrier wolf scale
        public float CarryMassKg;
        public float CarryRadiusMeters;
    }

    public struct FoodViewRef
    {
        public WolfPack.Units.WorldTargets.ResourcePointView View;
    }

    public struct AttackTargetRef
    {
        public const byte PhaseApproaching = 0;
        public const byte PhaseWaitingForOpening = 1;
        public const byte PhaseWindUp = 2;
        public const byte PhaseStriking = 3;

        public ProtoPackedEntity TargetEntity;
        public Vector3 AssignedSlot;
        public float PhaseTimer;
        public float ImpactTimer;
        public float RepathTimer;
        public byte Phase;
        public bool IsSprint;
        public bool ImpactDealt;
        public bool UseLongNext;
    }

    public struct EatTargetRef
    {
        public const byte PhaseApproaching = 0;
        public const byte PhaseWaitingForOpening = 1;
        public const byte PhaseStarting = 2;
        public const byte PhaseEatingLoop = 3;
        public const byte PhaseSnarling = 4;

        public ProtoPackedEntity TargetEntity;
        public Vector3 AssignedSlot;
        public Vector3 SnarlLookPos;
        public float PhaseTimer;
        public float RepathTimer;
        public float EatFlakeTimer;
        public float SnarlCheckTimer;
        public float SnarlCooldownTimer;
        public byte Phase;
        public bool IsSprint;
    }

    public struct AttackMoveOrder
    {
        public Vector3 Destination;
        public bool IsSprint;
    }

    public struct HowlState
    {
        public float RemainingTimer;
        public bool HasTriggeredChorus;
    }

    /// <summary>
    /// Phase 4 non-lethal social &amp; chorus animations (0 GC):
    /// - Hierarchy intimidation (T3_Alpha_Intimidate vs T3_Submissive_Cower / T3_Submissive_Cower_Tremble)
    /// - Friendly peer invitation (T4_PlayBow)
    /// - Staggered pack chorus howl (ChorusHowlDelay -&gt; T4_Howl_Chorus_B)
    /// Instantly cancelled by any player order or combat threat.
    /// </summary>
    public struct SocialActionState
    {
        public const byte KindIntimidate = 1;
        public const byte KindCower = 2;
        public const byte KindCowerTremble = 3;
        public const byte KindPlayBow = 4;
        public const byte KindChorusHowlDelay = 5;
        public const byte KindChorusHowl = 6;

        public ProtoPackedEntity Partner;
        public float RemainingTimer;
        public float Elapsed;
        public int AnimHash;
        public byte Kind;
        public bool HasPartner;
    }

    public struct DuelState
    {
        public const byte PhaseStandoff = 0;
        public const byte PhaseLunge = 1;
        public const byte PhaseGrapple = 2;
        public const byte PhaseResolve = 3;

        public ProtoPackedEntity Opponent;
        public float PhaseTimer;
        public float SideSign;
        public byte Phase;
        public bool IsWinner;
    }

    public struct DeadWolfState
    {
        public float DespawnTimer;
        public bool IsCorpseFrozen;
    }

    public struct BloodPawSmear
    {
        public float Charge;
        public float StepAccum;
        public float PickupTimer;
        public Color PaintColor;
    }

    public struct DamageEvent
    {
        public ProtoPackedEntity Attacker;
        public ProtoPackedEntity Target;
        public float Amount;
        public Vector3 HitPoint;
        public Vector3 SprayDirection;
    }

    public struct DeathEvent
    {
        public ProtoPackedEntity Entity;
        public Vector3 Position;
        public bool IsWolf;
    }

    public struct HomeAnchor
    {
        public Vector3 Origin;
    }

    public struct IdleState
    {
        public const byte PhaseBaseWait = 0;
        public const byte PhaseOneShotVariant = 1;
        public const byte PhaseLieDownStart = 2;
        public const byte PhaseLieDownLoop = 3;
        public const byte PhaseLieDownEnd = 4;
        public const byte PhaseAlertStance = 5;
        public const byte PhaseDigSnow = 6;
        public const byte PhaseShakeSnow = 7;

        public float TimeUntilNextActivity;
        public float AnimPhaseTimer;
        public float VfxElapsed;
        public byte AnimPhase;
        public sbyte LastVariantIndex;
        public bool IsPostCommand;
    }

    public struct WanderState
    {
        public float Timeout;
    }

    public struct RestState
    {
        public const byte PhaseInitializing = 0;
        public const byte PhaseSteppingAway = 1;
        public const byte PhaseSettling = 2;
        public const byte PhaseLyingDown = 3;
        public const byte PhaseResting = 4;
        public const byte PhaseWakingUp = 5;
        public const byte PhasePostWakeShake = 6;

        public Vector3 RetreatPoint;
        public Vector3 RetreatFromPos;
        public float PhaseTimer;
        public float RestTimer;
        public byte Phase;
        public bool IsLyingDown;
        public bool HasRetreatFromPos;
        public bool ShakeVfxSpawned;
    }

    public struct AmbientAnimState
    {
        public int StateHash;
        public float CrossFadeDuration;
        public float StartTimeOffsetSeconds;
        public bool ForceRestart;
        public bool IsLyingPose;
        public bool ClampHorizontalMotion;
        public float MaxHorizontalOffset;
        public uint Revision;
    }

    public struct Position
    {
        public Vector3 Value;
    }

    public struct Heading
    {
        public Vector3 Forward;
        public float YawDeg;
    }

    public struct Velocity
    {
        public Vector3 Value;
        public float ForwardSpeed;
        public float LinearAcceleration;
        public float RealWorldSpeed;
        public float SignedForwardGroundSpeed;
        public float LateralGroundSpeed;
        public float SignedLateralGroundSpeed;
        public float AngularVelocity;
        public float TurnNormalized;
        public float TurnSharpness;
        public float ReverseStepIntensity;
        public float BackwardPushSpeed;
    }

    public struct ExternalPhysics
    {
        public Vector3 ExternalVelocity;
        public float GroundFriction;
        public float StaggerTimer;
    }

    public struct BodyCapsule
    {
        public float Radius;
        public float LengthFront;
        public float LengthBack;
        public float VisualScale;
    }

    public struct WolfIdentity
    {
        public float Dominance;
        public float SpeedMultiplier;
        public bool IsAlpha;
        public float WanderSeed;
        // Per-wolf locomotion individuality (Phase 1.5, 0 GC):
        // CadenceTrait in [-1..+1], GaitPhaseOffset in [0..1]
        public float CadenceTrait;
        public float GaitPhaseOffset;
        // Social / activity spacing hooks for future Utility AI, duels, eating rings & resting:
        // PersonalSpaceScale: 1.0 = normal, ~0.65 = tight duel/eating ring, ~1.35 = sleeping/resting
        // YieldResistance: 0.0 = yields easily to pack, 1.0 = anchored (eating/sleeping/attacking)
        public float PersonalSpaceScale;
        public float YieldResistance;
    }

    public struct MoveIntent
    {
        public Vector3 Destination;
        public Vector3 GroupTargetCenter;
        public float StoppingDistance;
        public float DesiredSpeed;
        public int FlowFieldId;
        public int GroupId;
        public bool IsSprint;
        public float LastSteerAngleDeg;
        public float ClosestDistToGoal;
        public float ReactionDelay;
    }

    public struct PathGuidance
    {
        public Vector3 DesiredPathDir;
        public Vector3 RawTargetPathDir;
        public float UpcomingBendDeg;
        public float UpcomingBendDist;
        public float FrontalWallDist;
        public bool HasDirectLineOfSight;
    }

    public struct SteeringState
    {
        public Vector3 SmoothedSteering;
        public Vector3 SmoothedPathDir;
        public Vector3 ContextChosenDir;
        public Vector3 LockedTurnTargetDir;
        public Vector3 EscapeWaypoint;
        public Vector3 LastProgressPos;
        public float EscapeTimer;
        public float StuckProgressTimer;
        public float LockedTurnTimer;
        public float ForwardCongestion;
        public float CorridorSteerScale;
        public bool IsPivotingInPlace;
        public float LockedPivotSign;
        public float TurnEntrySpeed;
        public float ContinuousPivotTimer;
        public float CumulativeTurnDegrees;
        public float SpinFuseTimer;
        public float TurnSpeedMultiplier;
        public bool IsSprintGaitActive;
        public float GaitHoldTimer;
        public float GaitSpeedCap;
        public int PreferredOvertakeSign;
        public float OvertakeCommitTimer;
    }

    public struct SteeringOutput
    {
        public Vector3 VelocityOffset;
        public Vector3 ContextSteerDir;
        public Vector3 HardDepenetration;
        public float SpeedCapMultiplier;
        public float TrafficSpeedCap;
        public bool HasDynamicObstacleThreat;
        public bool IsOvertakingClearFlank;
        public bool HasForwardContact;
        public float ForwardContactSpeedCap;
    }

    /// <summary>
    /// Extended locomotion & maneuver synchronization state (WolfPack_Animations_v1 / v1.1 Stage 1).
    /// Drives phase-locked one-shots (Run_Stop_Skid, Run_BrakeToWalk, Pivot_90_L/R, Pivot_180_L/R, SideHop_L/R)
    /// and directional/contextual loops (SideStep_L/R r03, Sniff_Walk) with zero GC allocations.
    /// </summary>
    public struct LocomotionManeuverState
    {
        public const byte ModeNone = 0;
        public const byte ModeRunStopSkid = 1;
        public const byte ModePivot180R = 2;
        public const byte ModePivot180L = 3;
        public const byte ModeSideStepL = 4;
        public const byte ModeSideStepR = 5;
        public const byte ModeSniffWalk = 6;
        public const byte ModePivot90R = 7;
        public const byte ModePivot90L = 8;
        public const byte ModeRunBrakeToWalk = 9;
        public const byte ModeSideHopL = 10;
        public const byte ModeSideHopR = 11;
        public const byte ModeBulletStagger = 12;
        public const byte ModePounceLunge = 13;
        public const byte ModeStandUpCurl = 14;
        public const byte ModeStandUpChest = 15;
        public const byte ModeStandUpStartled = 16;

        public byte Mode;
        public float Elapsed;
        public float Duration;
        public float StartYawDeg;
        public float TargetDeltaYawDeg;
        public float EntrySpeed;
        public float ExitSpeed;
        public float PostBrakeSpeedCap;
        public Vector3 PostBrakeGoalSnapshot;
        public float Cooldown;
        public float PounceCooldown;
        public float SniffCooldown;
        public float SideStepHoldTimer;
        public Vector3 HopDir;
        public uint Revision;
    }

    /// <summary>
    /// Patrol route state component (P0.3): cycles through 5 arena perimeter waypoints,
    /// howls on enemy detection, engages in combat, and automatically resumes patrolling afterward!
    /// </summary>
    public struct PatrolRouteState
    {
        public const byte PhasePatrolling = 0;
        public const byte PhaseAlertHowl = 1;
        public const byte PhaseEngaging = 2;

        public int CurrentWaypointIndex;
        public byte Phase;
        public float PhaseTimer;
        public int LastRouteRevision;
        public ProtoPackedEntity AlertTarget;
    }

    /// <summary>
    /// Expanding pack alert howl wave entity (F5 debug viz):
    /// spreads outward at HowlAlertWaveSpeed up to HowlAlertRadius; free wolves without player orders
    /// inside CurrentRadius hear the howl and join the attack against TargetEnemy!
    /// </summary>
    public struct HowlAlertWave
    {
        public Vector3 Origin;
        public float CurrentRadius;
        public float MaxRadius;
        public ProtoPackedEntity TargetEnemy;
    }

    public enum WolfAttentionStimulus : byte
    {
        None = 0,
        AmbientCuriosity = 1,
        LivingInterest = 2,
        OrderAnticipation = 3,
        ThreatHazard = 4,
        ThreatEnemy = 5
    }

    public enum WolfLookPostureTier : byte
    {
        Suppressed = 0,
        LowHead = 1,
        AlertLevel = 2
    }

    /// <summary>
    /// Extensible ECS attention, posture-tier &amp; procedural head aim state (Phase 1.5b+, 0 GC).
    /// Decouples stimulus perception (WolfLookAtEcsSystem) from behavioral posture reactions
    /// (WolfIdleWanderEcsSystem alert stance / WolfLocomotionEcsSystem sniff interrupt) and View Aim-IK.
    /// </summary>
    public struct WolfLookState
    {
        public float CurrentYawDeg;
        public float CurrentPitchDeg;
        public float CurrentWeight;
        public float CurrentMaxLiftDeg;
        public float TargetYawDeg;
        public float TargetPitchDeg;
        public float TargetWeight;
        public float TargetMaxLiftDeg;
        public float AlertHoldTimer;
        public WolfAttentionStimulus StimulusKind;
        public WolfLookPostureTier PostureTier;
        public bool WantsAlertStance;
    }

    public struct WolfViewRef
    {
        public WolfEcsView View;
    }
}
