using System;
using UnityEngine;
using WolfPack.Infrastructure.Telemetry;
using Zenject;

namespace WolfPack.Ecs
{
    public sealed class EcsBenchmarkRunner : IBenchmarkRunner, ITickable
    {
        private const float BenchmarkOrderIntervalSeconds = 6.0f;

        // Identical 5 arena waypoints to OOP PackBenchmarkRunnerService for apples-to-apples comparison
        private static readonly Vector3[] BenchmarkWaypoints =
        {
            new Vector3(38f, 0f, 42f),
            new Vector3(-42f, 0f, 42f),
            new Vector3(-20f, 0f, -26f),
            new Vector3(42f, 0f, -24f),
            new Vector3(-4f, 0f, -4f)
        };

        private readonly PerformanceTelemetryService _telemetryService;
        private readonly EcsInputRequestBuffer _inputBuffer;

        private float _orderTimer;
        private int _waypointIndex;

        public bool IsBenchmarkRunning => _telemetryService.IsBenchmarkRunning;

        public EcsBenchmarkRunner(
            PerformanceTelemetryService telemetryService,
            EcsInputRequestBuffer inputBuffer)
        {
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _inputBuffer = inputBuffer ?? throw new ArgumentNullException(nameof(inputBuffer));
        }

        public void StartBenchmark()
        {
            if (_telemetryService.IsBenchmarkRunning)
            {
                return;
            }

            _waypointIndex = 0;
            _orderTimer = 0.05f;
            _telemetryService.StartBenchmark();
        }

        public void Tick()
        {
            if (!_telemetryService.IsBenchmarkRunning)
            {
                return;
            }

            _orderTimer -= Time.deltaTime;
            if (_orderTimer <= 0f)
            {
                _orderTimer = BenchmarkOrderIntervalSeconds;
                Vector3 target = BenchmarkWaypoints[_waypointIndex % BenchmarkWaypoints.Length];
                _waypointIndex++;
                _inputBuffer.EnqueueBenchmarkMoveOrder(target);
            }
        }
    }
}
