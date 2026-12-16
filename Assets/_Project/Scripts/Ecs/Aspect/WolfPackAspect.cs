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
        public ProtoPool<Position> Position = new ProtoPool<Position>(600);
        public ProtoPool<Heading> Heading = new ProtoPool<Heading>(600);
        public ProtoPool<Velocity> Velocity = new ProtoPool<Velocity>(600);
        public ProtoPool<ExternalPhysics> ExternalPhysics = new ProtoPool<ExternalPhysics>(600);
        public ProtoPool<BodyCapsule> BodyCapsule = new ProtoPool<BodyCapsule>(600);
        public ProtoPool<WolfIdentity> WolfIdentity = new ProtoPool<WolfIdentity>(600);
        public ProtoPool<HomeAnchor> HomeAnchor = new ProtoPool<HomeAnchor>(600);
        public ProtoPool<IdleState> IdleState = new ProtoPool<IdleState>(600);
        public ProtoPool<WanderState> WanderState = new ProtoPool<WanderState>(600);
        public ProtoPool<RestState> RestState = new ProtoPool<RestState>(600);
        public ProtoPool<AmbientAnimState> AmbientAnimState = new ProtoPool<AmbientAnimState>(600);
        public ProtoPool<MoveIntent> MoveIntent = new ProtoPool<MoveIntent>(600);
        public ProtoPool<PathGuidance> PathGuidance = new ProtoPool<PathGuidance>(600);
        public ProtoPool<SteeringState> SteeringState = new ProtoPool<SteeringState>(600);
        public ProtoPool<SteeringOutput> SteeringOutput = new ProtoPool<SteeringOutput>(600);
        public ProtoPool<WolfViewRef> WolfViewRef = new ProtoPool<WolfViewRef>(600);

        public ProtoIt AllWolves = new ProtoIt(It.Inc<WolfTag, Position, Heading, Velocity, BodyCapsule>());
        public ProtoIt SelectedWolves = new ProtoIt(It.Inc<WolfTag, SelectedTag, Position>());
        public ProtoIt MovingWolves = new ProtoIt(It.Inc<WolfTag, MovingTag, Position, MoveIntent>());
        public ProtoIt WolvesWithView = new ProtoIt(It.Inc<WolfTag, Position, Heading, Velocity, WolfViewRef>());

        // Pure idiomatic ECS behavioral filters (zero wasted iterations on unrelated entities!)
        public ProtoItExc StationaryUnorderedWolves = new ProtoItExc(It.Inc<WolfTag, Position>(), It.Exc<MoveOrderTag, MovingTag>());
        public ProtoItExc NewlyStoppedWolves = new ProtoItExc(It.Inc<WolfTag, Position>(), It.Exc<MovingTag, IdleState, RestState>());
        public ProtoItExc IdleWolves = new ProtoItExc(It.Inc<WolfTag, IdleState, Position>(), It.Exc<MovingTag>());
        public ProtoIt WanderingWolves = new ProtoIt(It.Inc<WolfTag, WanderState, MovingTag>());
        public ProtoIt RestingWolves = new ProtoIt(It.Inc<WolfTag, RestState, Position>());
    }
}
