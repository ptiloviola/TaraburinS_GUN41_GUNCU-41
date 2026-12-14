namespace WolfPack.Infrastructure.Telemetry
{
    public interface IBenchmarkRunner
    {
        bool IsBenchmarkRunning { get; }
        void StartBenchmark();
    }
}
