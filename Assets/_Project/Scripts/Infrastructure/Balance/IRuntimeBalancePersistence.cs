namespace WolfPack.Infrastructure.Balance
{
    public interface IRuntimeBalancePersistence
    {
        bool CanSaveToAssets { get; }
        bool SaveToScriptableObjects();
    }
}
