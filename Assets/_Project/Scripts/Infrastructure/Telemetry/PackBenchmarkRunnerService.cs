using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Movement;
using WolfPack.Units;
using Zenject;

namespace WolfPack.Infrastructure.Telemetry
{
    public sealed class PackBenchmarkRunnerService : IBenchmarkRunner, ITickable
    {
        private const float BenchmarkOrderIntervalSeconds = 6.0f;

        private static readonly Vector3[] BenchmarkWaypoints =
        {
            new Vector3(38f, 0f, 42f),   // Large NE turnstile courtyard
            new Vector3(-42f, 0f, 42f),  // NW snowdrift hill (past open west turnstile)
            new Vector3(-20f, 0f, -26f), // Expanded SW maze entrance corridor
            new Vector3(42f, 0f, -24f),  // SE open turnstiles zone
            new Vector3(-4f, 0f, -4f)    // Central arena
        };

        private readonly PerformanceTelemetryService _telemetryService;
        private readonly WolfSpawnerService _wolfSpawnerService;
        private readonly ObjectsMover _objectsMover;
        private readonly List<MovingGroupAgent> _benchmarkAgentBuffer = new List<MovingGroupAgent>(64);

        private float _benchmarkOrderTimer;
        private int _benchmarkWaypointIndex;

        public bool IsBenchmarkRunning => _telemetryService.IsBenchmarkRunning;

        public PackBenchmarkRunnerService(
            PerformanceTelemetryService telemetryService,
            WolfSpawnerService wolfSpawnerService,
            ObjectsMover objectsMover)
        {
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _wolfSpawnerService = wolfSpawnerService ?? throw new ArgumentNullException(nameof(wolfSpawnerService));
            _objectsMover = objectsMover ?? throw new ArgumentNullException(nameof(objectsMover));
        }

        public void StartBenchmark()
        {
            if (_telemetryService.IsBenchmarkRunning)
            {
                return;
            }

            _benchmarkWaypointIndex = 0;
            _benchmarkOrderTimer = 0.05f;
            _telemetryService.StartBenchmark();
        }

        public void Tick()
        {
            if (!_telemetryService.IsBenchmarkRunning)
            {
                return;
            }

            _benchmarkOrderTimer -= Time.deltaTime;
            if (_benchmarkOrderTimer <= 0f)
            {
                _benchmarkOrderTimer = BenchmarkOrderIntervalSeconds;
                IssueNextBenchmarkOrder();
            }
        }

        private void IssueNextBenchmarkOrder()
        {
            IReadOnlyList<WolfUnitFacade> wolves = _wolfSpawnerService.ActiveWolves;
            _benchmarkAgentBuffer.Clear();
            Vector3 target = BenchmarkWaypoints[_benchmarkWaypointIndex % BenchmarkWaypoints.Length];
            _benchmarkWaypointIndex++;

            for (int i = 0; i < wolves.Count; i++)
            {
                WolfUnitFacade wolf = wolves[i];
                if (wolf != null && !wolf.IsDead)
                {
                    _benchmarkAgentBuffer.Add(wolf.GroupAgent);
                    wolf.EnterMoveCommandState(target, isSprint: true, isAttackMove: false);
                }
            }

            if (_benchmarkAgentBuffer.Count > 0)
            {
                _objectsMover.MoveGroup(_benchmarkAgentBuffer, target);
            }
        }
    }
}
