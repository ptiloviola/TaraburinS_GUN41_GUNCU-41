using System;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;
using Zenject;

namespace WolfPack.Infrastructure.Telemetry
{
    public readonly struct PerformanceTelemetrySnapshot
    {
        public readonly float CurrentFps;
        public readonly float AverageFps;
        public readonly float OnePercentLowFps;
        public readonly float FrameTimeMs;
        public readonly float MainThreadMs;
        public readonly float WolfFsmMs;
        public readonly float CrowdSteeringMs;
        public readonly float MoveAgentLateMs;
        public readonly float AnimatorSyncMs;
        public readonly float VfxDecalsMs;
        public readonly float BillboardsMs;
        public readonly float GcAllocKb;
        public readonly long DrawCalls;
        public readonly long SetPassCalls;
        public readonly long Triangles;
        public readonly int ActiveWolves;
        public readonly int PersistedCorpses;
        public readonly int ActiveDecals;
        public readonly bool IsBenchmarkRunning;
        public readonly float BenchmarkRemainingSeconds;
        public readonly string LastBenchmarkSummary;

        public PerformanceTelemetrySnapshot(
            float currentFps,
            float averageFps,
            float onePercentLowFps,
            float frameTimeMs,
            float mainThreadMs,
            float wolfFsmMs,
            float crowdSteeringMs,
            float moveAgentLateMs,
            float animatorSyncMs,
            float vfxDecalsMs,
            float billboardsMs,
            float gcAllocKb,
            long drawCalls,
            long setPassCalls,
            long triangles,
            int activeWolves,
            int persistedCorpses,
            int activeDecals,
            bool isBenchmarkRunning,
            float benchmarkRemainingSeconds,
            string lastBenchmarkSummary)
        {
            CurrentFps = currentFps;
            AverageFps = averageFps;
            OnePercentLowFps = onePercentLowFps;
            FrameTimeMs = frameTimeMs;
            MainThreadMs = mainThreadMs;
            WolfFsmMs = wolfFsmMs;
            CrowdSteeringMs = crowdSteeringMs;
            MoveAgentLateMs = moveAgentLateMs;
            AnimatorSyncMs = animatorSyncMs;
            VfxDecalsMs = vfxDecalsMs;
            BillboardsMs = billboardsMs;
            GcAllocKb = gcAllocKb;
            DrawCalls = drawCalls;
            SetPassCalls = setPassCalls;
            Triangles = triangles;
            ActiveWolves = activeWolves;
            PersistedCorpses = persistedCorpses;
            ActiveDecals = activeDecals;
            IsBenchmarkRunning = isBenchmarkRunning;
            BenchmarkRemainingSeconds = benchmarkRemainingSeconds;
            LastBenchmarkSummary = lastBenchmarkSummary;
        }
    }

    public sealed class PerformanceTelemetryService : IInitializable, ITickable, IDisposable
    {
        private const int FrameHistoryCapacity = 180;
        private const float BenchmarkDurationSeconds = 30f;
        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

        private readonly float[] _frameTimeRing = new float[FrameHistoryCapacity];
        private readonly float[] _sortScratch = new float[FrameHistoryCapacity];
        private int _frameHistoryCount;
        private int _frameWriteCursor;

        private ProfilerRecorder _mainThreadRecorder;
        private ProfilerRecorder _gcAllocRecorder;
        private ProfilerRecorder _drawCallsRecorder;
        private ProfilerRecorder _setPassCallsRecorder;
        private ProfilerRecorder _trianglesRecorder;

        private float _smoothedFrameMs = 16.6f;
        private float _wolfFsmMs;
        private float _crowdSteeringMs;
        private float _moveAgentLateMs;
        private float _animatorSyncMs;
        private float _vfxDecalsMs;
        private float _billboardsMs;

        private int _activeWolves;
        private int _persistedCorpses;
        private int _activeDecals;

        // Reproducible 30-second benchmark accumulator
        private bool _isBenchmarkRunning;
        private float _benchmarkElapsed;
        private int _benchmarkFrames;
        private double _benchmarkFrameMsSum;
        private double _benchmarkSteeringMsSum;
        private float _benchmarkPeakFrameMs;
        private float _benchmarkWorstOnePctLow;
        private string _lastBenchmarkSummary = "Бенчмарк не запускался";

        public event Action OnBenchmarkStarted;
        public event Action<string> OnBenchmarkFinished;

        public bool IsBenchmarkRunning => _isBenchmarkRunning;

        public void Initialize()
        {
            _mainThreadRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 15);
            _gcAllocRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 15);
            _drawCallsRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            _setPassCallsRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            _trianglesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        }

        public void Dispose()
        {
            DisposeRecorder(ref _mainThreadRecorder);
            DisposeRecorder(ref _gcAllocRecorder);
            DisposeRecorder(ref _drawCallsRecorder);
            DisposeRecorder(ref _setPassCallsRecorder);
            DisposeRecorder(ref _trianglesRecorder);
        }

        public static long BeginSample()
        {
            return Stopwatch.GetTimestamp();
        }

        public static float EndSampleMs(long startTimestamp)
        {
            return (float)((Stopwatch.GetTimestamp() - startTimestamp) * TicksToMs);
        }

        public void RecordWolfFsmMs(float ms) => _wolfFsmMs = Smooth(_wolfFsmMs, ms);
        public void RecordCrowdSteeringMs(float ms) => _crowdSteeringMs = Smooth(_crowdSteeringMs, ms);
        public void RecordMoveAgentLateMs(float ms) => _moveAgentLateMs = Smooth(_moveAgentLateMs, ms);
        public void RecordAnimatorSyncMs(float ms) => _animatorSyncMs = Smooth(_animatorSyncMs, ms);
        public void RecordVfxDecalsMs(float ms) => _vfxDecalsMs = Smooth(_vfxDecalsMs, ms);
        public void RecordBillboardsMs(float ms) => _billboardsMs = Smooth(_billboardsMs, ms);

        public void RecordEntityCounts(int activeWolves, int persistedCorpses)
        {
            _activeWolves = activeWolves;
            _persistedCorpses = persistedCorpses;
        }

        public void RecordDecalCount(int activeDecals)
        {
            _activeDecals = activeDecals;
        }

        public void StartBenchmark()
        {
            _isBenchmarkRunning = true;
            _benchmarkElapsed = 0f;
            _benchmarkFrames = 0;
            _benchmarkFrameMsSum = 0.0;
            _benchmarkSteeringMsSum = 0.0;
            _benchmarkPeakFrameMs = 0f;
            _benchmarkWorstOnePctLow = float.PositiveInfinity;
            _lastBenchmarkSummary = "Идёт 30-сек прогон...";
            OnBenchmarkStarted?.Invoke();
        }

        public void Tick()
        {
            float dt = Time.unscaledDeltaTime;
            float frameMs = Mathf.Clamp(dt * 1000f, 0.1f, 250f);
            _smoothedFrameMs = Smooth(_smoothedFrameMs, frameMs);

            _frameTimeRing[_frameWriteCursor] = frameMs;
            _frameWriteCursor = (_frameWriteCursor + 1) % FrameHistoryCapacity;
            if (_frameHistoryCount < FrameHistoryCapacity)
            {
                _frameHistoryCount++;
            }

            if (_isBenchmarkRunning)
            {
                _benchmarkElapsed += dt;
                _benchmarkFrames++;
                _benchmarkFrameMsSum += frameMs;
                _benchmarkSteeringMsSum += _crowdSteeringMs;
                if (frameMs > _benchmarkPeakFrameMs)
                {
                    _benchmarkPeakFrameMs = frameMs;
                }

                if (_benchmarkElapsed >= BenchmarkDurationSeconds)
                {
                    FinishBenchmark();
                }
            }
        }

        public PerformanceTelemetrySnapshot CaptureSnapshot()
        {
            ComputeFpsStats(out float avgFps, out float onePctLowFps);
            if (_isBenchmarkRunning && onePctLowFps > 0.1f && onePctLowFps < _benchmarkWorstOnePctLow)
            {
                _benchmarkWorstOnePctLow = onePctLowFps;
            }

            float currentFps = _smoothedFrameMs > 0.01f ? 1000f / _smoothedFrameMs : 0f;
            float mainThreadMs = GetRecorderAverageNs(_mainThreadRecorder) * 1e-6f;
            float gcAllocKb = GetRecorderAverageRaw(_gcAllocRecorder) / 1024f;
            long drawCalls = _drawCallsRecorder.Valid ? _drawCallsRecorder.LastValue : 0;
            long setPassCalls = _setPassCallsRecorder.Valid ? _setPassCallsRecorder.LastValue : 0;
            long triangles = _trianglesRecorder.Valid ? _trianglesRecorder.LastValue : 0;

            return new PerformanceTelemetrySnapshot(
                currentFps,
                avgFps,
                onePctLowFps,
                _smoothedFrameMs,
                mainThreadMs,
                _wolfFsmMs,
                _crowdSteeringMs,
                _moveAgentLateMs,
                _animatorSyncMs,
                _vfxDecalsMs,
                _billboardsMs,
                gcAllocKb,
                drawCalls,
                setPassCalls,
                triangles,
                _activeWolves,
                _persistedCorpses,
                _activeDecals,
                _isBenchmarkRunning,
                _isBenchmarkRunning ? Mathf.Max(0f, BenchmarkDurationSeconds - _benchmarkElapsed) : 0f,
                _lastBenchmarkSummary);
        }

        private void FinishBenchmark()
        {
            _isBenchmarkRunning = false;
            int frames = Mathf.Max(1, _benchmarkFrames);
            float avgMs = (float)(_benchmarkFrameMsSum / frames);
            float avgFps = avgMs > 0.01f ? 1000f / avgMs : 0f;
            float avgSteeringMs = (float)(_benchmarkSteeringMsSum / frames);
            ComputeFpsStats(out _, out float finalLow);
            float lowFps = _benchmarkWorstOnePctLow < float.PositiveInfinity ? _benchmarkWorstOnePctLow : finalLow;

            _lastBenchmarkSummary =
                $"30с итог ({_activeWolves} волков): Avg {avgFps:0.0} FPS | 1% Low {lowFps:0.0} | Peak {_benchmarkPeakFrameMs:0.1} мс | Steering {avgSteeringMs:0.2} мс";
            OnBenchmarkFinished?.Invoke(_lastBenchmarkSummary);
        }

        private void ComputeFpsStats(out float avgFps, out float onePercentLowFps)
        {
            if (_frameHistoryCount == 0)
            {
                avgFps = 0f;
                onePercentLowFps = 0f;
                return;
            }

            float sum = 0f;
            for (int i = 0; i < _frameHistoryCount; i++)
            {
                float ms = _frameTimeRing[i];
                _sortScratch[i] = ms;
                sum += ms;
            }

            float avgMs = sum / _frameHistoryCount;
            avgFps = avgMs > 0.01f ? 1000f / avgMs : 0f;

            Array.Sort(_sortScratch, 0, _frameHistoryCount);
            int lowIndex = Mathf.Clamp(Mathf.FloorToInt(_frameHistoryCount * 0.99f), 0, _frameHistoryCount - 1);
            float lowMs = _sortScratch[lowIndex];
            onePercentLowFps = lowMs > 0.01f ? 1000f / lowMs : 0f;
        }

        private static float Smooth(float current, float sample)
        {
            return current <= 0.0001f ? sample : current * 0.88f + sample * 0.12f;
        }

        private static float GetRecorderAverageNs(ProfilerRecorder recorder)
        {
            if (!recorder.Valid || recorder.Count == 0)
            {
                return 0f;
            }

            long sum = 0;
            int count = recorder.Count;
            for (int i = 0; i < count; i++)
            {
                sum += recorder.GetSample(i).Value;
            }

            return (float)sum / count;
        }

        private static float GetRecorderAverageRaw(ProfilerRecorder recorder)
        {
            return GetRecorderAverageNs(recorder);
        }

        private static void DisposeRecorder(ref ProfilerRecorder recorder)
        {
            if (recorder.Valid)
            {
                recorder.Dispose();
            }
        }
    }
}
