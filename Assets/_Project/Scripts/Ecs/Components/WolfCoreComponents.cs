using Leopotam.EcsProto.QoL;
using UnityEngine;
using WolfPack.Units;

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

    public struct WolfVitals
    {
        public float Health;
        public float MaxHealth;
        public float Satiety;
        public float DuelCooldown;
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
        public float RepathTimer;
        public byte Phase;
        public bool IsSprint;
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

        public float TimeUntilNextActivity;
        public float AnimPhaseTimer;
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
        public const byte PhaseResting = 3;

        public Vector3 RetreatPoint;
        public Vector3 RetreatFromPos;
        public float PhaseTimer;
        public float RestTimer;
        public byte Phase;
        public bool IsLyingDown;
        public bool HasRetreatFromPos;
    }

    public struct AmbientAnimState
    {
        public int StateHash;
        public float CrossFadeDuration;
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
    }

    public struct PathGuidance
    {
        public Vector3 DesiredPathDir;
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

    public struct WolfViewRef
    {
        public WolfEcsView View;
    }
}
