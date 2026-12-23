using Leopotam.EcsProto;
using Leopotam.EcsProto.QoL;

namespace WolfPack.Ecs
{
    public sealed class WolfPackAspect : ProtoAspectInject
    {
        public ProtoPool<WolfTag> WolfTag = new ProtoPool<WolfTag>(600);
        public ProtoPool<SelectedTag> SelectedTag = new ProtoPool<SelectedTag>(600);
        public ProtoPool<MovingTag> MovingTag = new ProtoPool<MovingTag>(600);
        public ProtoPool<MoveOrderTag> MoveOrderTag = new ProtoPool<MoveOrderTag>(600);
        public ProtoPool<ObstacleDodgeTag> ObstacleDodgeTag = new ProtoPool<ObstacleDodgeTag>(600);
        public ProtoPool<EnemyTag> EnemyTag = new ProtoPool<EnemyTag>(64);
        public ProtoPool<FoodTag> FoodTag = new ProtoPool<FoodTag>(64);
        public ProtoPool<CorpseTag> CorpseTag = new ProtoPool<CorpseTag>(256);
        public ProtoPool<HunterCorpseTag> HunterCorpseTag = new ProtoPool<HunterCorpseTag>(64);
        public ProtoPool<TeamId> TeamId = new ProtoPool<TeamId>(700);
        public ProtoPool<AggroSensor> AggroSensor = new ProtoPool<AggroSensor>(600);
        public ProtoPool<HunterAiState> HunterAiState = new ProtoPool<HunterAiState>(64);
        public ProtoPool<DeadEnemyState> DeadEnemyState = new ProtoPool<DeadEnemyState>(64);
        public ProtoPool<HunterShotEvent> HunterShotEvent = new ProtoPool<HunterShotEvent>(64);
        public ProtoPool<Position> Position = new ProtoPool<Position>(700);
        public ProtoPool<Heading> Heading = new ProtoPool<Heading>(600);
        public ProtoPool<Velocity> Velocity = new ProtoPool<Velocity>(600);
        public ProtoPool<ExternalPhysics> ExternalPhysics = new ProtoPool<ExternalPhysics>(600);
        public ProtoPool<BodyCapsule> BodyCapsule = new ProtoPool<BodyCapsule>(600);
        public ProtoPool<WolfIdentity> WolfIdentity = new ProtoPool<WolfIdentity>(600);
        public ProtoPool<WolfVitals> WolfVitals = new ProtoPool<WolfVitals>(600);
        public ProtoPool<HomeAnchor> HomeAnchor = new ProtoPool<HomeAnchor>(600);
        public ProtoPool<IdleState> IdleState = new ProtoPool<IdleState>(600);
        public ProtoPool<WanderState> WanderState = new ProtoPool<WanderState>(600);
        public ProtoPool<RestState> RestState = new ProtoPool<RestState>(600);
        public ProtoPool<HowlState> HowlState = new ProtoPool<HowlState>(128);
        public ProtoPool<SocialActionState> SocialActionState = new ProtoPool<SocialActionState>(256);
        public ProtoPool<DuelState> DuelState = new ProtoPool<DuelState>(64);
        public ProtoPool<DeadWolfState> DeadWolfState = new ProtoPool<DeadWolfState>(128);
        public ProtoPool<AttackTargetRef> AttackTargetRef = new ProtoPool<AttackTargetRef>(600);
        public ProtoPool<EatTargetRef> EatTargetRef = new ProtoPool<EatTargetRef>(600);
        public ProtoPool<AttackMoveOrder> AttackMoveOrder = new ProtoPool<AttackMoveOrder>(600);
        public ProtoPool<BloodPawSmear> BloodPawSmear = new ProtoPool<BloodPawSmear>(600);
        public ProtoPool<AmbientAnimState> AmbientAnimState = new ProtoPool<AmbientAnimState>(600);
        public ProtoPool<MoveIntent> MoveIntent = new ProtoPool<MoveIntent>(600);
        public ProtoPool<PathGuidance> PathGuidance = new ProtoPool<PathGuidance>(600);
        public ProtoPool<SteeringState> SteeringState = new ProtoPool<SteeringState>(600);
        public ProtoPool<SteeringOutput> SteeringOutput = new ProtoPool<SteeringOutput>(600);
        public ProtoPool<LocomotionManeuverState> LocomotionManeuverState = new ProtoPool<LocomotionManeuverState>(600);
        public ProtoPool<WolfLookState> WolfLookState = new ProtoPool<WolfLookState>(600);
        public ProtoPool<WolfViewRef> WolfViewRef = new ProtoPool<WolfViewRef>(600);

        public ProtoPool<EnemyHealth> EnemyHealth = new ProtoPool<EnemyHealth>(64);
        public ProtoPool<InteractionRing> InteractionRing = new ProtoPool<InteractionRing>(128);
        public ProtoPool<EnemyViewRef> EnemyViewRef = new ProtoPool<EnemyViewRef>(64);
        public ProtoPool<FoodAmount> FoodAmount = new ProtoPool<FoodAmount>(64);
        public ProtoPool<FoodViewRef> FoodViewRef = new ProtoPool<FoodViewRef>(64);
        public ProtoPool<SheepAiState> SheepAiState = new ProtoPool<SheepAiState>(64);
        public ProtoPool<CorpseMeat> CorpseMeat = new ProtoPool<CorpseMeat>(256);
        public ProtoPool<LairTag> LairTag = new ProtoPool<LairTag>(4);
        public ProtoPool<LairStorage> LairStorage = new ProtoPool<LairStorage>(4);
        public ProtoPool<MovingToResourceState> MovingToResourceState = new ProtoPool<MovingToResourceState>(256);
        public ProtoPool<HarvestingResourceState> HarvestingResourceState = new ProtoPool<HarvestingResourceState>(256);
        public ProtoPool<ReturningToBaseState> ReturningToBaseState = new ProtoPool<ReturningToBaseState>(256);
        public ProtoPool<DepositingResourceState> DepositingResourceState = new ProtoPool<DepositingResourceState>(256);
        public ProtoPool<EatCorpseRef> EatCorpseRef = new ProtoPool<EatCorpseRef>(256);
        public ProtoPool<PatrolRouteState> PatrolRouteState = new ProtoPool<PatrolRouteState>(256);
        public ProtoPool<HowlAlertWave> HowlAlertWave = new ProtoPool<HowlAlertWave>(32);
        public ProtoPool<DamageEvent> DamageEvent = new ProtoPool<DamageEvent>(256);
        public ProtoPool<DeathEvent> DeathEvent = new ProtoPool<DeathEvent>(64);

        public ProtoIt AllWolves = new ProtoIt(It.Inc<WolfTag, Position, Heading, Velocity, BodyCapsule>());
        public ProtoIt SelectedWolves = new ProtoIt(It.Inc<WolfTag, SelectedTag, Position>());
        public ProtoIt MovingWolves = new ProtoIt(It.Inc<WolfTag, MovingTag, Position, MoveIntent>());
        public ProtoIt WolvesWithView = new ProtoIt(It.Inc<WolfTag, Position, Heading, Velocity, WolfViewRef>());

        // Pure idiomatic ECS behavioral filters (zero wasted iterations on unrelated entities!)
        public ProtoItExc StationaryUnorderedWolves = new ProtoItExc(
            It.Inc<WolfTag, Position>(),
            new[] { typeof(MoveOrderTag), typeof(MovingTag), typeof(AttackTargetRef), typeof(EatTargetRef), typeof(EatCorpseRef), typeof(MovingToResourceState), typeof(HarvestingResourceState), typeof(ReturningToBaseState), typeof(DepositingResourceState), typeof(PatrolRouteState), typeof(DuelState), typeof(SocialActionState), typeof(DeadWolfState) });
        public ProtoItExc NewlyStoppedWolves = new ProtoItExc(
            It.Inc<WolfTag, Position>(),
            new[] { typeof(MovingTag), typeof(IdleState), typeof(RestState), typeof(AttackTargetRef), typeof(EatTargetRef), typeof(EatCorpseRef), typeof(MovingToResourceState), typeof(HarvestingResourceState), typeof(ReturningToBaseState), typeof(DepositingResourceState), typeof(PatrolRouteState), typeof(DuelState), typeof(HowlState), typeof(SocialActionState), typeof(DeadWolfState) });
        public ProtoItExc IdleWolves = new ProtoItExc(
            It.Inc<WolfTag, IdleState, Position>(),
            new[] { typeof(MovingTag), typeof(AttackTargetRef), typeof(EatTargetRef), typeof(EatCorpseRef), typeof(MovingToResourceState), typeof(HarvestingResourceState), typeof(ReturningToBaseState), typeof(DepositingResourceState), typeof(PatrolRouteState), typeof(DuelState), typeof(SocialActionState), typeof(DeadWolfState) });
        public ProtoIt WanderingWolves = new ProtoIt(It.Inc<WolfTag, WanderState, MovingTag>());
        public ProtoIt RestingWolves = new ProtoIt(It.Inc<WolfTag, RestState, Position>());
        public ProtoIt ActiveSocialWolves = new ProtoIt(It.Inc<WolfTag, SocialActionState, Position, Heading>());
        public ProtoItExc SocialCandidateWolves = new ProtoItExc(
            It.Inc<WolfTag, IdleState, Position, Heading, WolfIdentity, WolfVitals>(),
            new[] { typeof(MovingTag), typeof(MoveOrderTag), typeof(RestState), typeof(DuelState), typeof(HowlState), typeof(SocialActionState), typeof(DeadWolfState), typeof(AttackTargetRef), typeof(EatTargetRef), typeof(EatCorpseRef), typeof(MovingToResourceState), typeof(HarvestingResourceState), typeof(ReturningToBaseState), typeof(DepositingResourceState), typeof(PatrolRouteState) });

        // Stage 2, 3A, 3.5, P0.1 & P0.2: Combat, Hunters, 3 Resources + Lair, Gather Cycle, Corpses, Duels & Blood Smearing
        public ProtoItExc ActiveEnemies = new ProtoItExc(
            It.Inc<EnemyTag, Position, EnemyHealth, InteractionRing, EnemyViewRef>(),
            It.Exc<DeadEnemyState>());
        public ProtoItExc LivingHunters = new ProtoItExc(
            It.Inc<EnemyTag, HunterAiState, Position, Heading, EnemyHealth, EnemyViewRef>(),
            It.Exc<DeadEnemyState>());
        public ProtoIt DyingEnemies = new ProtoIt(It.Inc<EnemyTag, DeadEnemyState, EnemyViewRef>());
        public ProtoIt HunterCorpses = new ProtoIt(It.Inc<HunterCorpseTag, Position, Heading, EnemyViewRef>());
        public ProtoIt HunterShotEvents = new ProtoIt(It.Inc<HunterShotEvent>());
        public ProtoIt ActiveFoods = new ProtoIt(It.Inc<FoodTag, Position, FoodAmount, InteractionRing, FoodViewRef>());
        public ProtoIt ActiveSheep = new ProtoIt(It.Inc<FoodTag, SheepAiState, Position, Heading, FoodViewRef>());
        public ProtoIt EdibleCorpses = new ProtoIt(It.Inc<CorpseMeat, Position>());
        public ProtoIt Lairs = new ProtoIt(It.Inc<LairTag, Position, LairStorage>());
        public ProtoIt WorkersMovingToResource = new ProtoIt(It.Inc<WolfTag, MovingToResourceState, Position>());
        public ProtoIt WorkersHarvesting = new ProtoIt(It.Inc<WolfTag, HarvestingResourceState, Position, Heading>());
        public ProtoIt WorkersReturningToBase = new ProtoIt(It.Inc<WolfTag, ReturningToBaseState, Position, Heading>());
        public ProtoIt WorkersDepositing = new ProtoIt(It.Inc<WolfTag, DepositingResourceState, Position>());
        public ProtoIt CorpseEatingWolves = new ProtoIt(It.Inc<WolfTag, EatCorpseRef, Position, Heading>());
        public ProtoIt PatrollingWolves = new ProtoIt(It.Inc<WolfTag, PatrolRouteState, Position, Heading>());
        public ProtoIt AttackingWolves = new ProtoIt(It.Inc<WolfTag, AttackTargetRef, Position, Heading>());
        public ProtoIt EatingWolves = new ProtoIt(It.Inc<WolfTag, EatTargetRef, Position, Heading>());
        public ProtoIt DuelingWolves = new ProtoIt(It.Inc<WolfTag, DuelState, Position, Heading>());
        public ProtoIt DyingWolves = new ProtoIt(It.Inc<WolfTag, DeadWolfState, Position>());
        public ProtoIt Corpses = new ProtoIt(It.Inc<CorpseTag, Position, Heading, WolfViewRef>());
        public ProtoItExc DuelCandidateWolves = new ProtoItExc(
            It.Inc<WolfTag, Position, WolfIdentity, WolfVitals>(),
            new[] { typeof(RestState), typeof(DuelState), typeof(HowlState), typeof(SocialActionState), typeof(DeadWolfState), typeof(ReturningToBaseState), typeof(HarvestingResourceState), typeof(DepositingResourceState), typeof(EatCorpseRef), typeof(PatrolRouteState) });
        public ProtoItExc WolvesWithVitals = new ProtoItExc(
            It.Inc<WolfTag, WolfVitals, WolfIdentity>(),
            It.Exc<DeadWolfState>());
        public ProtoItExc AttackMoveWolves = new ProtoItExc(
            It.Inc<WolfTag, AttackMoveOrder, Position>(),
            new[] { typeof(AttackTargetRef), typeof(DeadWolfState) });
        public ProtoItExc AutoAggroIdleWolves = new ProtoItExc(
            It.Inc<WolfTag, Position>(),
            new[] { typeof(MoveOrderTag), typeof(AttackTargetRef), typeof(EatTargetRef), typeof(EatCorpseRef), typeof(MovingToResourceState), typeof(HarvestingResourceState), typeof(ReturningToBaseState), typeof(DepositingResourceState), typeof(PatrolRouteState), typeof(RestState), typeof(DuelState), typeof(HowlState), typeof(DeadWolfState) });
        public ProtoIt HowlingWolves = new ProtoIt(It.Inc<WolfTag, HowlState>());
        public ProtoIt ActiveHowlWaves = new ProtoIt(It.Inc<HowlAlertWave>());
        public ProtoIt MovingBloodSmearWolves = new ProtoIt(It.Inc<WolfTag, MovingTag, Position, Heading, BloodPawSmear>());
        public ProtoIt DamageEvents = new ProtoIt(It.Inc<DamageEvent>());
        public ProtoIt DeathEvents = new ProtoIt(It.Inc<DeathEvent>());
    }
}
