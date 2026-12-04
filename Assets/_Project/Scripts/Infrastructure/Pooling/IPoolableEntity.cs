namespace WolfPack.Infrastructure.Pooling
{
    public interface IPoolableEntity
    {
        void OnSpawned();
        void OnDespawned();
    }
}
