using System;
using System.Collections.Generic;
using UnityEngine;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.UI.Views;
using WolfPack.Units;
using Zenject;

namespace WolfPack.UI.Presenters
{
    public sealed class PerformanceOverlayPresenter : IInitializable, ITickable, IDisposable
    {
        private const float UiRefreshIntervalSeconds = 0.20f;
        private const float BenchmarkOrderIntervalSeconds = 6.0f;

        private static readonly Color GoodColor = new Color(0.42f, 0.96f, 0.56f, 1f);
        private static readonly Color WarnColor = new Color(1.00f, 0.80f, 0.30f, 1f);
        private static readonly Color BadColor = new Color(0.98f, 0.36f, 0.36f, 1f);
        private static readonly Color MotionRecColorA = new Color(0.78f, 0.12f, 0.14f, 0.94f);
        private static readonly Color MotionRecColorB = new Color(0.95f, 0.22f, 0.18f, 0.96f);
        private static readonly Color MotionSavedColor = new Color(0.11f, 0.52f, 0.26f, 0.94f);

        private static readonly Vector3[] BenchmarkWaypoints =
        {
            new Vector3(17f, 0f, 20f),   // Turnstile courtyard
            new Vector3(-16f, 0f, 14f),  // NW snowdrift hill
            new Vector3(-12f, 0f, -14f), // Maze entrance corridor
            new Vector3(17f, 0f, -14f),  // SE snowdrift hill
            new Vector3(0f, 0f, -2f)     // Central arena
        };

        private readonly PerformanceOverlayView _view;
        private readonly PerformanceTelemetryService _telemetryService;
        private readonly WolfMotionDiagnosticsRecorder _motionDiagnosticsRecorder;
        private readonly IInputService _inputService;
        private readonly WolfSpawnerService _wolfSpawnerService;
        private readonly ObjectsMover _objectsMover;
        private readonly List<MovingGroupAgent> _benchmarkAgentBuffer = new List<MovingGroupAgent>(64);

        private float _refreshTimer;
        private float _benchmarkOrderTimer;
        private int _benchmarkWaypointIndex;

        public PerformanceOverlayPresenter(
            PerformanceOverlayView view,
            PerformanceTelemetryService telemetryService,
            WolfMotionDiagnosticsRecorder motionDiagnosticsRecorder,
            IInputService inputService,
            WolfSpawnerService wolfSpawnerService,
            ObjectsMover objectsMover)
        {
            _view = view != null ? view : throw new ArgumentNullException(nameof(view));
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _motionDiagnosticsRecorder = motionDiagnosticsRecorder ?? throw new ArgumentNullException(nameof(motionDiagnosticsRecorder));
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _wolfSpawnerService = wolfSpawnerService ?? throw new ArgumentNullException(nameof(wolfSpawnerService));
            _objectsMover = objectsMover ?? throw new ArgumentNullException(nameof(objectsMover));
        }

        public void Initialize()
        {
            _inputService.OnTelemetryOverlayHotkeyPressed += ToggleVisibility;
            _view.OnBenchmarkClicked += HandleBenchmarkClicked;
            _view.SetVisible(true);
            RefreshUi();
        }

        public void Dispose()
        {
            _inputService.OnTelemetryOverlayHotkeyPressed -= ToggleVisibility;
            _view.OnBenchmarkClicked -= HandleBenchmarkClicked;
        }

        public void Tick()
        {
            UpdateMotionDiagnosticsBanner();

            if (_telemetryService.IsBenchmarkRunning)
            {
                _benchmarkOrderTimer -= Time.deltaTime;
                if (_benchmarkOrderTimer <= 0f)
                {
                    _benchmarkOrderTimer = BenchmarkOrderIntervalSeconds;
                    IssueNextBenchmarkOrder();
                }
            }

            if (!_view.IsVisible)
            {
                return;
            }

            _refreshTimer -= Time.unscaledDeltaTime;
            if (_refreshTimer <= 0f)
            {
                _refreshTimer = UiRefreshIntervalSeconds;
                RefreshUi();
            }
        }

        private void UpdateMotionDiagnosticsBanner()
        {
            if (_motionDiagnosticsRecorder.IsRecording)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 8f);
                Color bg = Color.Lerp(MotionRecColorA, MotionRecColorB, pulse);
                string label = $"[REC] ЗАПИСЬ F3: {_motionDiagnosticsRecorder.ElapsedSeconds:F1} / {_motionDiagnosticsRecorder.CaptureDuration:F0} с   (F3 — стоп)";
                _view.SetMotionDiagnosticsBanner(true, label, bg);
            }
            else if (_motionDiagnosticsRecorder.IsSavedBannerActive)
            {
                _view.SetMotionDiagnosticsBanner(true, $"[OK] {_motionDiagnosticsRecorder.LastShortSummary}", MotionSavedColor);
            }
            else
            {
                _view.SetMotionDiagnosticsBanner(false, string.Empty, Color.clear);
            }
        }

        private void ToggleVisibility()
        {
            bool next = !_view.IsVisible;
            _view.SetVisible(next);
            if (next)
            {
                RefreshUi();
            }
        }

        private void HandleBenchmarkClicked()
        {
            if (_telemetryService.IsBenchmarkRunning)
            {
                return;
            }

            _benchmarkWaypointIndex = 0;
            _benchmarkOrderTimer = 0.05f;
            _telemetryService.StartBenchmark();
            RefreshUi();
        }

        private void IssueNextBenchmarkOrder()
        {
            IReadOnlyList<WolfUnitFacade> wolves = _wolfSpawnerService.ActiveWolves;
            _benchmarkAgentBuffer.Clear();
            Vector3 target = BenchmarkWaypoints[_benchmarkWaypointIndex % BenchmarkWaypoints.Length];
            _benchmarkWaypointIndex++;

            for (int i = 0; i < wolves.Count; i++)
            {
                WolfUnitFacade w = wolves[i];
                if (w != null && !w.IsDead)
                {
                    _benchmarkAgentBuffer.Add(w.GroupAgent);
                    w.EnterMoveCommandState(target, isSprint: true, isAttackMove: false);
                }
            }

            if (_benchmarkAgentBuffer.Count > 0)
            {
                _objectsMover.MoveGroup(_benchmarkAgentBuffer, target);
            }
        }

        private void RefreshUi()
        {
            PerformanceTelemetrySnapshot s = _telemetryService.CaptureSnapshot();

            Color fpsColor = s.FrameTimeMs <= 16.6f
                ? GoodColor
                : (s.FrameTimeMs <= 33.3f ? WarnColor : BadColor);

            _view.SetHeadline(
                $"FPS: {s.CurrentFps:0} (Avg {s.AverageFps:0} | 1%L {s.OnePercentLowFps:0}) | {s.FrameTimeMs:0.1} мс",
                fpsColor);

            float trackedCpu = s.WolfFsmMs + s.CrowdSteeringMs + s.MoveAgentLateMs + s.AnimatorSyncMs + s.VfxDecalsMs + s.BillboardsMs;
            _view.SetTimings(
                $"CPU слои ({trackedCpu:0.2} мс | Main {s.MainThreadMs:0.1} мс):\n"
                + $"  FSM/Логика: {s.WolfFsmMs:0.2} мс  |  Steering: {s.CrowdSteeringMs:0.2} мс\n"
                + $"  MoveAgent: {s.MoveAgentLateMs:0.2} мс  |  Animator: {s.AnimatorSyncMs:0.2} мс\n"
                + $"  VFX/Лужи: {s.VfxDecalsMs:0.2} мс  |  Бары: {s.BillboardsMs:0.2} мс");

            _view.SetEngineStats(
                $"GC/кадр: {s.GcAllocKb:0.1} KB | DC: {s.DrawCalls} | SP: {s.SetPassCalls} | Tris: {s.Triangles / 1000f:0.0}k\n"
                + $"Волки: {s.ActiveWolves} | Трупы: {s.PersistedCorpses} | Лужи: {s.ActiveDecals}  (F2 - скрыть)");

            string btnLabel = s.IsBenchmarkRunning
                ? $"Бенчмарк... {s.BenchmarkRemainingSeconds:0.0} с"
                : "Запустить 30с бенчмарк";
            _view.SetBenchmarkState(s.IsBenchmarkRunning, btnLabel, s.LastBenchmarkSummary);
        }
    }
}
