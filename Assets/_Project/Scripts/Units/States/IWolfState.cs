namespace WolfPack.Units.States
{
    public interface IWolfState
    {
        void Enter();
        void Tick(float deltaTime);
        void Exit();
    }
}
