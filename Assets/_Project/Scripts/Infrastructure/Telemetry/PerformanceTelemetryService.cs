using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;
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
        private const int BenchmarkFrameReserve = 4096;
        private const int BenchmarkBucketCapacity = 32;
        private const float Target60FpsMs = 16.6667f;
        private const float Target30FpsMs = 33.3333f;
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

        private float _rawWolfFsmMs;
        private float _rawCrowdSteeringMs;
        private float _rawMoveAgentLateMs;
        private float _rawAnimatorSyncMs;
        private float _rawVfxDecalsMs;
        private float _rawBillboardsMs;

        private int _activeWolves;
        private int _persistedCorpses;
        private int _activeDecals;

        // Reproducible 30-second benchmark accumulators (zero-alloc during run)
        private readonly List<float> _benchmarkFrameTimes = new List<float>(BenchmarkFrameReserve);
        private readonly BenchmarkSecondBucket[] _benchmarkSecondBuckets = new BenchmarkSecondBucket[BenchmarkBucketCapacity];
        private bool _isBenchmarkRunning;
        private float _benchmarkElapsed;
        private int _benchmarkFrames;
        private int _benchmarkUsedBuckets;
        private int _benchmarkWolvesStart;
        private int _benchmarkWolvesPeak;
        private double _benchmarkDecalsSum;
        private int _benchmarkDecalsPeak;

        private double _benchmarkFrameMsSum;
        private float _benchmarkMinFrameMs;
        private float _benchmarkPeakFrameMs;
        private int _benchmarkFramesOver16Ms;
        private int _benchmarkFramesOver33Ms;

        private double _benchmarkMainThreadMsSum;
        private float _benchmarkMainThreadPeakMs;
        private double _benchmarkTrackedLogicMsSum;
        private float _benchmarkTrackedLogicPeakMs;
        private double _benchmarkWolfFsmMsSum;
        private float _benchmarkWolfFsmPeakMs;
        private double _benchmarkSteeringMsSum;
        private float _benchmarkSteeringPeakMs;
        private double _benchmarkMoveAgentMsSum;
        private float _benchmarkMoveAgentPeakMs;
        private double _benchmarkAnimatorMsSum;
        private float _benchmarkAnimatorPeakMs;
        private double _benchmarkVfxDecalsMsSum;
        private float _benchmarkVfxDecalsPeakMs;
        private double _benchmarkBillboardsMsSum;
        private float _benchmarkBillboardsPeakMs;

        private long _benchmarkDrawCallsSum;
        private long _benchmarkDrawCallsPeak;
        private long _benchmarkSetPassSum;
        private long _benchmarkSetPassPeak;
        private long _benchmarkTrianglesSum;
        private long _benchmarkTrianglesPeak;
        private double _benchmarkGcAllocKbSum;
        private float _benchmarkGcAllocPeakKb;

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

        public void RecordWolfFsmMs(float ms)
        {
            _rawWolfFsmMs = ms;
            _wolfFsmMs = Smooth(_wolfFsmMs, ms);
        }

        public void RecordCrowdSteeringMs(float ms)
        {
            _rawCrowdSteeringMs = ms;
            _crowdSteeringMs = Smooth(_crowdSteeringMs, ms);
        }

        public void RecordMoveAgentLateMs(float ms)
        {
            _rawMoveAgentLateMs = ms;
            _moveAgentLateMs = Smooth(_moveAgentLateMs, ms);
        }

        public void RecordAnimatorSyncMs(float ms)
        {
            _rawAnimatorSyncMs = ms;
            _animatorSyncMs = Smooth(_animatorSyncMs, ms);
        }

        public void RecordVfxDecalsMs(float ms)
        {
            _rawVfxDecalsMs = ms;
            _vfxDecalsMs = Smooth(_vfxDecalsMs, ms);
        }

        public void RecordBillboardsMs(float ms)
        {
            _rawBillboardsMs = ms;
            _billboardsMs = Smooth(_billboardsMs, ms);
        }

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
            _benchmarkUsedBuckets = 0;
            _benchmarkFrameTimes.Clear();
            Array.Clear(_benchmarkSecondBuckets, 0, _benchmarkSecondBuckets.Length);

            _benchmarkWolvesStart = _activeWolves;
            _benchmarkWolvesPeak = _activeWolves;
            _benchmarkDecalsSum = 0.0;
            _benchmarkDecalsPeak = _activeDecals;

            _benchmarkFrameMsSum = 0.0;
            _benchmarkMinFrameMs = float.PositiveInfinity;
            _benchmarkPeakFrameMs = 0f;
            _benchmarkFramesOver16Ms = 0;
            _benchmarkFramesOver33Ms = 0;

            _benchmarkMainThreadMsSum = 0.0;
            _benchmarkMainThreadPeakMs = 0f;
            _benchmarkTrackedLogicMsSum = 0.0;
            _benchmarkTrackedLogicPeakMs = 0f;
            _benchmarkWolfFsmMsSum = 0.0;
            _benchmarkWolfFsmPeakMs = 0f;
            _benchmarkSteeringMsSum = 0.0;
            _benchmarkSteeringPeakMs = 0f;
            _benchmarkMoveAgentMsSum = 0.0;
            _benchmarkMoveAgentPeakMs = 0f;
            _benchmarkAnimatorMsSum = 0.0;
            _benchmarkAnimatorPeakMs = 0f;
            _benchmarkVfxDecalsMsSum = 0.0;
            _benchmarkVfxDecalsPeakMs = 0f;
            _benchmarkBillboardsMsSum = 0.0;
            _benchmarkBillboardsPeakMs = 0f;

            _benchmarkDrawCallsSum = 0;
            _benchmarkDrawCallsPeak = 0;
            _benchmarkSetPassSum = 0;
            _benchmarkSetPassPeak = 0;
            _benchmarkTrianglesSum = 0;
            _benchmarkTrianglesPeak = 0;
            _benchmarkGcAllocKbSum = 0.0;
            _benchmarkGcAllocPeakKb = 0f;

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
                SampleBenchmarkFrame(dt, frameMs);

                if (_benchmarkElapsed >= BenchmarkDurationSeconds)
                {
                    FinishBenchmark();
                }
            }

            _rawWolfFsmMs = 0f;
            _rawCrowdSteeringMs = 0f;
            _rawMoveAgentLateMs = 0f;
            _rawAnimatorSyncMs = 0f;
            _rawVfxDecalsMs = 0f;
            _rawBillboardsMs = 0f;
        }

        private void SampleBenchmarkFrame(float dt, float frameMs)
        {
            int bucketIndex = Mathf.Clamp((int)_benchmarkElapsed, 0, BenchmarkBucketCapacity - 1);
            if (bucketIndex + 1 > _benchmarkUsedBuckets)
            {
                _benchmarkUsedBuckets = bucketIndex + 1;
            }

            _benchmarkElapsed += dt;
            _benchmarkFrames++;
            _benchmarkFrameTimes.Add(frameMs);
            _benchmarkFrameMsSum += frameMs;
            if (frameMs < _benchmarkMinFrameMs) _benchmarkMinFrameMs = frameMs;
            if (frameMs > _benchmarkPeakFrameMs) _benchmarkPeakFrameMs = frameMs;
            if (frameMs > Target60FpsMs) _benchmarkFramesOver16Ms++;
            if (frameMs > Target30FpsMs) _benchmarkFramesOver33Ms++;

            if (_activeWolves > _benchmarkWolvesPeak) _benchmarkWolvesPeak = _activeWolves;
            _benchmarkDecalsSum += _activeDecals;
            if (_activeDecals > _benchmarkDecalsPeak) _benchmarkDecalsPeak = _activeDecals;

            float mainThreadMs = _mainThreadRecorder.Valid ? _mainThreadRecorder.LastValue * 1e-6f : 0f;
            float fsmMs = _rawWolfFsmMs;
            float steerMs = _rawCrowdSteeringMs;
            float moveMs = _rawMoveAgentLateMs;
            float animMs = _rawAnimatorSyncMs;
            float vfxMs = _rawVfxDecalsMs;
            float billMs = _rawBillboardsMs;
            float logicTotalMs = fsmMs + steerMs + moveMs + animMs + vfxMs + billMs;

            _benchmarkMainThreadMsSum += mainThreadMs;
            if (mainThreadMs > _benchmarkMainThreadPeakMs) _benchmarkMainThreadPeakMs = mainThreadMs;
            _benchmarkTrackedLogicMsSum += logicTotalMs;
            if (logicTotalMs > _benchmarkTrackedLogicPeakMs) _benchmarkTrackedLogicPeakMs = logicTotalMs;

            _benchmarkWolfFsmMsSum += fsmMs;
            if (fsmMs > _benchmarkWolfFsmPeakMs) _benchmarkWolfFsmPeakMs = fsmMs;
            _benchmarkSteeringMsSum += steerMs;
            if (steerMs > _benchmarkSteeringPeakMs) _benchmarkSteeringPeakMs = steerMs;
            _benchmarkMoveAgentMsSum += moveMs;
            if (moveMs > _benchmarkMoveAgentPeakMs) _benchmarkMoveAgentPeakMs = moveMs;
            _benchmarkAnimatorMsSum += animMs;
            if (animMs > _benchmarkAnimatorPeakMs) _benchmarkAnimatorPeakMs = animMs;
            _benchmarkVfxDecalsMsSum += vfxMs;
            if (vfxMs > _benchmarkVfxDecalsPeakMs) _benchmarkVfxDecalsPeakMs = vfxMs;
            _benchmarkBillboardsMsSum += billMs;
            if (billMs > _benchmarkBillboardsPeakMs) _benchmarkBillboardsPeakMs = billMs;

            long drawCalls = _drawCallsRecorder.Valid ? _drawCallsRecorder.LastValue : 0;
            long setPassCalls = _setPassCallsRecorder.Valid ? _setPassCallsRecorder.LastValue : 0;
            long triangles = _trianglesRecorder.Valid ? _trianglesRecorder.LastValue : 0;
            float gcKb = _gcAllocRecorder.Valid ? _gcAllocRecorder.LastValue / 1024f : 0f;

            _benchmarkDrawCallsSum += drawCalls;
            if (drawCalls > _benchmarkDrawCallsPeak) _benchmarkDrawCallsPeak = drawCalls;
            _benchmarkSetPassSum += setPassCalls;
            if (setPassCalls > _benchmarkSetPassPeak) _benchmarkSetPassPeak = setPassCalls;
            _benchmarkTrianglesSum += triangles;
            if (triangles > _benchmarkTrianglesPeak) _benchmarkTrianglesPeak = triangles;
            _benchmarkGcAllocKbSum += gcKb;
            if (gcKb > _benchmarkGcAllocPeakKb) _benchmarkGcAllocPeakKb = gcKb;

            ref BenchmarkSecondBucket bucket = ref _benchmarkSecondBuckets[bucketIndex];
            bucket.Frames++;
            bucket.FrameMsSum += frameMs;
            bucket.MainThreadMsSum += mainThreadMs;
            bucket.LogicTotalMsSum += logicTotalMs;
            bucket.SteeringMsSum += steerMs;
            bucket.MoveMsSum += moveMs;
            bucket.AnimatorMsSum += animMs;
            bucket.GcKbSum += gcKb;
            bucket.DrawCallsSum += drawCalls;
            bucket.TrianglesSum += triangles;
        }

        public PerformanceTelemetrySnapshot CaptureSnapshot()
        {
            ComputeFpsStats(out float avgFps, out float onePctLowFps);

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
            double invFrames = 1.0 / frames;

            float avgMs = (float)(_benchmarkFrameMsSum * invFrames);
            float avgFps = avgMs > 0.01f ? 1000f / avgMs : 0f;

            _benchmarkFrameTimes.Sort();
            float p50Ms = GetPercentileMs(_benchmarkFrameTimes, 0.50f);
            float p95Ms = GetPercentileMs(_benchmarkFrameTimes, 0.95f);
            float p99Ms = GetPercentileMs(_benchmarkFrameTimes, 0.99f);
            float p999Ms = GetPercentileMs(_benchmarkFrameTimes, 0.999f);
            float lowFps = p99Ms > 0.01f ? 1000f / p99Ms : 0f;

            float mainThreadAvgMs = (float)(_benchmarkMainThreadMsSum * invFrames);
            float trackedLogicAvgMs = (float)(_benchmarkTrackedLogicMsSum * invFrames);
            float wolfFsmAvgMs = (float)(_benchmarkWolfFsmMsSum * invFrames);
            float steeringAvgMs = (float)(_benchmarkSteeringMsSum * invFrames);
            float moveAgentAvgMs = (float)(_benchmarkMoveAgentMsSum * invFrames);
            float animatorAvgMs = (float)(_benchmarkAnimatorMsSum * invFrames);
            float vfxDecalsAvgMs = (float)(_benchmarkVfxDecalsMsSum * invFrames);
            float billboardsAvgMs = (float)(_benchmarkBillboardsMsSum * invFrames);

            GetBuildModeInfo(out string buildMode, out string buildTag);

            var reportData = new BenchmarkReportData(
                timestamp: DateTime.Now,
                sceneName: SceneManager.GetActiveScene().name,
                buildMode: buildMode,
                buildTag: buildTag,
                unityVersion: Application.unityVersion,
                platform: Application.platform.ToString(),
                cpuName: SystemInfo.processorType,
                cpuCores: SystemInfo.processorCount,
                gpuName: SystemInfo.graphicsDeviceName,
                ramMb: SystemInfo.systemMemorySize,
                resolutionWidth: Screen.width,
                resolutionHeight: Screen.height,
                vSyncCount: QualitySettings.vSyncCount,
                targetFrameRate: Application.targetFrameRate,
                durationSeconds: _benchmarkElapsed,
                totalFrames: _benchmarkFrames,
                wolvesStart: _benchmarkWolvesStart,
                wolvesEnd: _activeWolves,
                wolvesPeak: _benchmarkWolvesPeak,
                persistedCorpsesEnd: _persistedCorpses,
                decalsAvg: (float)(_benchmarkDecalsSum * invFrames),
                decalsPeak: _benchmarkDecalsPeak,
                avgFrameMs: avgMs,
                avgFps: avgFps,
                minFrameMs: _benchmarkMinFrameMs < float.PositiveInfinity ? _benchmarkMinFrameMs : 0f,
                maxFrameMs: _benchmarkPeakFrameMs,
                p50FrameMs: p50Ms,
                p95FrameMs: p95Ms,
                p99FrameMs: p99Ms,
                p999FrameMs: p999Ms,
                framesOver16Ms: _benchmarkFramesOver16Ms,
                framesOver33Ms: _benchmarkFramesOver33Ms,
                mainThreadAvgMs: mainThreadAvgMs,
                mainThreadPeakMs: _benchmarkMainThreadPeakMs,
                trackedLogicAvgMs: trackedLogicAvgMs,
                trackedLogicPeakMs: _benchmarkTrackedLogicPeakMs,
                wolfFsmAvgMs: wolfFsmAvgMs,
                wolfFsmPeakMs: _benchmarkWolfFsmPeakMs,
                crowdSteeringAvgMs: steeringAvgMs,
                crowdSteeringPeakMs: _benchmarkSteeringPeakMs,
                moveAgentAvgMs: moveAgentAvgMs,
                moveAgentPeakMs: _benchmarkMoveAgentPeakMs,
                animatorAvgMs: animatorAvgMs,
                animatorPeakMs: _benchmarkAnimatorPeakMs,
                vfxDecalsAvgMs: vfxDecalsAvgMs,
                vfxDecalsPeakMs: _benchmarkVfxDecalsPeakMs,
                billboardsAvgMs: billboardsAvgMs,
                billboardsPeakMs: _benchmarkBillboardsPeakMs,
                drawCallsAvg: (float)(_benchmarkDrawCallsSum * invFrames),
                drawCallsPeak: _benchmarkDrawCallsPeak,
                setPassAvg: (float)(_benchmarkSetPassSum * invFrames),
                setPassPeak: _benchmarkSetPassPeak,
                trianglesAvg: (float)(_benchmarkTrianglesSum * invFrames),
                trianglesPeak: _benchmarkTrianglesPeak,
                gcAllocAvgKb: (float)(_benchmarkGcAllocKbSum * invFrames),
                gcAllocPeakKb: _benchmarkGcAllocPeakKb,
                gcAllocTotalMb: (float)(_benchmarkGcAllocKbSum / 1024.0),
                secondBuckets: _benchmarkSecondBuckets,
                secondBucketCount: _benchmarkUsedBuckets);

            string savedPath = BenchmarkReportWriter.SaveReport(in reportData);
            string savedSuffix = string.IsNullOrEmpty(savedPath) ? string.Empty : $"\nСохранено: {savedPath}";

            _lastBenchmarkSummary =
                $"30с итог ({_activeWolves} волков): Avg {avgFps:0.0} FPS | 1%L {lowFps:0.0} | Logic {trackedLogicAvgMs:0.00} / Main {mainThreadAvgMs:0.0} мс{savedSuffix}";
            OnBenchmarkFinished?.Invoke(_lastBenchmarkSummary);
        }

        private static float GetPercentileMs(List<float> sortedSamples, float percentile)
        {
            int count = sortedSamples.Count;
            if (count == 0)
            {
                return 0f;
            }

            int index = Mathf.Clamp(Mathf.FloorToInt(count * percentile), 0, count - 1);
            return sortedSamples[index];
        }

        private static void GetBuildModeInfo(out string buildMode, out string buildTag)
        {
#if UNITY_EDITOR
            buildMode = "Unity Editor";
            buildTag = "Editor";
#elif DEVELOPMENT_BUILD
            buildMode = "Development Build";
            buildTag = "DevBuild";
#else
            buildMode = "Release Build";
            buildTag = "Release";
#endif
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
