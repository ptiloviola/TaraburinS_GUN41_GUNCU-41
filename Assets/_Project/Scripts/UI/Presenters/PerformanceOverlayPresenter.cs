using System;
using UnityEngine;
using WolfPack.Infrastructure.Telemetry;
using WolfPack.Input;
using WolfPack.UI.Views;
using Zenject;

namespace WolfPack.UI.Presenters
{
    public sealed class PerformanceOverlayPresenter : IInitializable, ITickable, IDisposable
    {
        private const float UiRefreshIntervalSeconds = 0.20f;

        private static readonly Color GoodColor = new Color(0.42f, 0.96f, 0.56f, 1f);
        private static readonly Color WarnColor = new Color(1.00f, 0.80f, 0.30f, 1f);
        private static readonly Color BadColor = new Color(0.98f, 0.36f, 0.36f, 1f);
        private static readonly Color MotionRecColorA = new Color(0.78f, 0.12f, 0.14f, 0.94f);
        private static readonly Color MotionRecColorB = new Color(0.95f, 0.22f, 0.18f, 0.96f);
        private static readonly Color MotionSavedColor = new Color(0.11f, 0.52f, 0.26f, 0.94f);

        private readonly PerformanceOverlayView _view;
        private readonly PerformanceTelemetryService _telemetryService;
        private readonly WolfMotionDiagnosticsRecorder _motionDiagnosticsRecorder;
        private readonly IBenchmarkRunner _benchmarkRunner;
        private readonly IInputService _inputService;

        private float _refreshTimer;
        private bool _lastBannerVisible;
        private string _lastBannerText = string.Empty;

        public PerformanceOverlayPresenter(
            PerformanceOverlayView view,
            PerformanceTelemetryService telemetryService,
            IBenchmarkRunner benchmarkRunner,
            IInputService inputService,
            [Inject(Optional = true)] WolfMotionDiagnosticsRecorder motionDiagnosticsRecorder = null)
        {
            _view = view != null ? view : throw new ArgumentNullException(nameof(view));
            _telemetryService = telemetryService ?? throw new ArgumentNullException(nameof(telemetryService));
            _benchmarkRunner = benchmarkRunner ?? throw new ArgumentNullException(nameof(benchmarkRunner));
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _motionDiagnosticsRecorder = motionDiagnosticsRecorder;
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
            if (_motionDiagnosticsRecorder == null)
            {
                return;
            }

            if (_motionDiagnosticsRecorder.IsRecording)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 8f);
                Color bg = Color.Lerp(MotionRecColorA, MotionRecColorB, pulse);
                string label = $"[REC] ЗАПИСЬ F3: {_motionDiagnosticsRecorder.ElapsedSeconds:F1} / {_motionDiagnosticsRecorder.CaptureDuration:F0} с   (F3 — стоп)";
                _lastBannerVisible = true;
                _lastBannerText = label;
                _view.SetMotionDiagnosticsBanner(true, label, bg);
            }
            else if (_motionDiagnosticsRecorder.IsSavedBannerActive)
            {
                string label = $"[OK] {_motionDiagnosticsRecorder.LastShortSummary}";
                if (!_lastBannerVisible || _lastBannerText != label)
                {
                    _lastBannerVisible = true;
                    _lastBannerText = label;
                    _view.SetMotionDiagnosticsBanner(true, label, MotionSavedColor);
                }
            }
            else if (_lastBannerVisible)
            {
                _lastBannerVisible = false;
                _lastBannerText = string.Empty;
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
            if (_benchmarkRunner.IsBenchmarkRunning)
            {
                return;
            }

            _benchmarkRunner.StartBenchmark();
            RefreshUi();
        }

        private void RefreshUi()
        {
            PerformanceTelemetrySnapshot s = _telemetryService.CaptureSnapshot();

            Color fpsColor = s.FrameTimeMs <= 16.6f
                ? GoodColor
                : (s.FrameTimeMs <= 33.3f ? WarnColor : BadColor);

            _view.SetHeadline(
                $"FPS: {s.CurrentFps:0} (Avg {s.AverageFps:0} | 1%L {s.OnePercentLowFps:0}) | {s.FrameTimeMs:0.0} мс",
                fpsColor);

            float trackedCpu = s.WolfFsmMs + s.CrowdSteeringMs + s.MoveAgentLateMs + s.AnimatorSyncMs + s.VfxDecalsMs + s.BillboardsMs;
            _view.SetTimings(
                $"CPU слои ({trackedCpu:0.00} мс | Main {s.MainThreadMs:0.0} мс):\n"
                + $"  FSM/Логика: {s.WolfFsmMs:0.00} мс  |  Steering: {s.CrowdSteeringMs:0.00} мс\n"
                + $"  MoveAgent: {s.MoveAgentLateMs:0.00} мс  |  Animator: {s.AnimatorSyncMs:0.00} мс\n"
                + $"  VFX/Лужи: {s.VfxDecalsMs:0.00} мс  |  Бары: {s.BillboardsMs:0.00} мс");

            _view.SetEngineStats(
                $"GC/кадр: {s.GcAllocKb:0.0} KB | DC: {s.DrawCalls} | SP: {s.SetPassCalls} | Tris: {s.Triangles / 1000f:0.0}k\n"
                + $"Волки: {s.ActiveWolves} | Трупы: {s.PersistedCorpses} | Лужи: {s.ActiveDecals}  (F2 - скрыть)");

            string btnLabel = s.IsBenchmarkRunning
                ? $"Бенчмарк... {s.BenchmarkRemainingSeconds:0.0} с"
                : "Запустить 30с бенчмарк";
            _view.SetBenchmarkState(s.IsBenchmarkRunning, btnLabel, s.LastBenchmarkSummary);
        }
    }
}
