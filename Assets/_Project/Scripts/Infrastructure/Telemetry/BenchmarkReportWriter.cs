using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace WolfPack.Infrastructure.Telemetry
{
    public struct BenchmarkSecondBucket
    {
        public int Frames;
        public double FrameMsSum;
        public double MainThreadMsSum;
        public double LogicTotalMsSum;
        public double SteeringMsSum;
        public double MoveMsSum;
        public double AnimatorMsSum;
        public double GcKbSum;
        public long DrawCallsSum;
        public long TrianglesSum;
    }

    public readonly struct BenchmarkReportData
    {
        public readonly DateTime Timestamp;
        public readonly string SceneName;
        public readonly string BuildMode;
        public readonly string BuildTag;
        public readonly string UnityVersion;
        public readonly string Platform;
        public readonly string CpuName;
        public readonly int CpuCores;
        public readonly string GpuName;
        public readonly int RamMb;
        public readonly int ResolutionWidth;
        public readonly int ResolutionHeight;
        public readonly int VSyncCount;
        public readonly int TargetFrameRate;
        public readonly float DurationSeconds;
        public readonly int TotalFrames;

        public readonly int WolvesStart;
        public readonly int WolvesEnd;
        public readonly int WolvesPeak;
        public readonly int PersistedCorpsesEnd;
        public readonly float DecalsAvg;
        public readonly int DecalsPeak;

        public readonly float AvgFrameMs;
        public readonly float AvgFps;
        public readonly float MinFrameMs;
        public readonly float MaxFrameMs;
        public readonly float P50FrameMs;
        public readonly float P95FrameMs;
        public readonly float P99FrameMs;
        public readonly float P999FrameMs;
        public readonly int FramesOver16Ms;
        public readonly int FramesOver33Ms;

        public readonly float MainThreadAvgMs;
        public readonly float MainThreadPeakMs;
        public readonly float TrackedLogicAvgMs;
        public readonly float TrackedLogicPeakMs;
        public readonly float WolfFsmAvgMs;
        public readonly float WolfFsmPeakMs;
        public readonly float CrowdSteeringAvgMs;
        public readonly float CrowdSteeringPeakMs;
        public readonly float MoveAgentAvgMs;
        public readonly float MoveAgentPeakMs;
        public readonly float AnimatorAvgMs;
        public readonly float AnimatorPeakMs;
        public readonly float VfxDecalsAvgMs;
        public readonly float VfxDecalsPeakMs;
        public readonly float BillboardsAvgMs;
        public readonly float BillboardsPeakMs;

        public readonly float DrawCallsAvg;
        public readonly long DrawCallsPeak;
        public readonly float SetPassAvg;
        public readonly long SetPassPeak;
        public readonly float TrianglesAvg;
        public readonly long TrianglesPeak;
        public readonly float GcAllocAvgKb;
        public readonly float GcAllocPeakKb;
        public readonly float GcAllocTotalMb;

        public readonly BenchmarkSecondBucket[] SecondBuckets;
        public readonly int SecondBucketCount;

        public BenchmarkReportData(
            DateTime timestamp,
            string sceneName,
            string buildMode,
            string buildTag,
            string unityVersion,
            string platform,
            string cpuName,
            int cpuCores,
            string gpuName,
            int ramMb,
            int resolutionWidth,
            int resolutionHeight,
            int vSyncCount,
            int targetFrameRate,
            float durationSeconds,
            int totalFrames,
            int wolvesStart,
            int wolvesEnd,
            int wolvesPeak,
            int persistedCorpsesEnd,
            float decalsAvg,
            int decalsPeak,
            float avgFrameMs,
            float avgFps,
            float minFrameMs,
            float maxFrameMs,
            float p50FrameMs,
            float p95FrameMs,
            float p99FrameMs,
            float p999FrameMs,
            int framesOver16Ms,
            int framesOver33Ms,
            float mainThreadAvgMs,
            float mainThreadPeakMs,
            float trackedLogicAvgMs,
            float trackedLogicPeakMs,
            float wolfFsmAvgMs,
            float wolfFsmPeakMs,
            float crowdSteeringAvgMs,
            float crowdSteeringPeakMs,
            float moveAgentAvgMs,
            float moveAgentPeakMs,
            float animatorAvgMs,
            float animatorPeakMs,
            float vfxDecalsAvgMs,
            float vfxDecalsPeakMs,
            float billboardsAvgMs,
            float billboardsPeakMs,
            float drawCallsAvg,
            long drawCallsPeak,
            float setPassAvg,
            long setPassPeak,
            float trianglesAvg,
            long trianglesPeak,
            float gcAllocAvgKb,
            float gcAllocPeakKb,
            float gcAllocTotalMb,
            BenchmarkSecondBucket[] secondBuckets,
            int secondBucketCount)
        {
            Timestamp = timestamp;
            SceneName = sceneName;
            BuildMode = buildMode;
            BuildTag = buildTag;
            UnityVersion = unityVersion;
            Platform = platform;
            CpuName = cpuName;
            CpuCores = cpuCores;
            GpuName = gpuName;
            RamMb = ramMb;
            ResolutionWidth = resolutionWidth;
            ResolutionHeight = resolutionHeight;
            VSyncCount = vSyncCount;
            TargetFrameRate = targetFrameRate;
            DurationSeconds = durationSeconds;
            TotalFrames = totalFrames;
            WolvesStart = wolvesStart;
            WolvesEnd = wolvesEnd;
            WolvesPeak = wolvesPeak;
            PersistedCorpsesEnd = persistedCorpsesEnd;
            DecalsAvg = decalsAvg;
            DecalsPeak = decalsPeak;
            AvgFrameMs = avgFrameMs;
            AvgFps = avgFps;
            MinFrameMs = minFrameMs;
            MaxFrameMs = maxFrameMs;
            P50FrameMs = p50FrameMs;
            P95FrameMs = p95FrameMs;
            P99FrameMs = p99FrameMs;
            P999FrameMs = p999FrameMs;
            FramesOver16Ms = framesOver16Ms;
            FramesOver33Ms = framesOver33Ms;
            MainThreadAvgMs = mainThreadAvgMs;
            MainThreadPeakMs = mainThreadPeakMs;
            TrackedLogicAvgMs = trackedLogicAvgMs;
            TrackedLogicPeakMs = trackedLogicPeakMs;
            WolfFsmAvgMs = wolfFsmAvgMs;
            WolfFsmPeakMs = wolfFsmPeakMs;
            CrowdSteeringAvgMs = crowdSteeringAvgMs;
            CrowdSteeringPeakMs = crowdSteeringPeakMs;
            MoveAgentAvgMs = moveAgentAvgMs;
            MoveAgentPeakMs = moveAgentPeakMs;
            AnimatorAvgMs = animatorAvgMs;
            AnimatorPeakMs = animatorPeakMs;
            VfxDecalsAvgMs = vfxDecalsAvgMs;
            VfxDecalsPeakMs = vfxDecalsPeakMs;
            BillboardsAvgMs = billboardsAvgMs;
            BillboardsPeakMs = billboardsPeakMs;
            DrawCallsAvg = drawCallsAvg;
            DrawCallsPeak = drawCallsPeak;
            SetPassAvg = setPassAvg;
            SetPassPeak = setPassPeak;
            TrianglesAvg = trianglesAvg;
            TrianglesPeak = trianglesPeak;
            GcAllocAvgKb = gcAllocAvgKb;
            GcAllocPeakKb = gcAllocPeakKb;
            GcAllocTotalMb = gcAllocTotalMb;
            SecondBuckets = secondBuckets;
            SecondBucketCount = secondBucketCount;
        }
    }

    public static class BenchmarkReportWriter
    {
        private const string BenchmarksFolderName = "Benchmarks";
        private const string LatestFileName = "latest_benchmark.txt";
        private const string SummaryFileName = "benchmarks_summary.md";

        public static string SaveReport(in BenchmarkReportData data)
        {
            string safeScene = SanitizeFileNameSegment(string.IsNullOrWhiteSpace(data.SceneName) ? "UnknownScene" : data.SceneName);
            string fileName = string.Format(
                CultureInfo.InvariantCulture,
                "bench_{0:yyyy-MM-dd_HH-mm-ss}_{1}_{2}w_{3}.txt",
                data.Timestamp,
                safeScene,
                data.WolvesEnd,
                data.BuildTag);

            string reportContent = BuildFullReport(in data);
            string summaryRow = BuildSummaryMarkdownRow(in data, fileName);

            string primaryDir = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), BenchmarksFolderName);
            if (TryWriteFiles(primaryDir, fileName, reportContent, summaryRow, out string savedFullPath))
            {
                GameLogger.Log($"[Benchmark] Отчёт сохранён: {savedFullPath}");
                return $"{BenchmarksFolderName}/{fileName}";
            }

            string fallbackDir = Path.Combine(Application.persistentDataPath, BenchmarksFolderName);
            if (TryWriteFiles(fallbackDir, fileName, reportContent, summaryRow, out savedFullPath))
            {
                GameLogger.Log($"[Benchmark] Отчёт сохранён (fallback): {savedFullPath}");
                return savedFullPath;
            }

            return string.Empty;
        }

        private static bool TryWriteFiles(
            string directory,
            string fileName,
            string reportContent,
            string summaryRow,
            out string savedFullPath)
        {
            savedFullPath = Path.Combine(directory, fileName);
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(savedFullPath, reportContent, Encoding.UTF8);
                File.WriteAllText(Path.Combine(directory, LatestFileName), reportContent, Encoding.UTF8);

                string summaryPath = Path.Combine(directory, SummaryFileName);
                if (!File.Exists(summaryPath))
                {
                    File.WriteAllText(summaryPath, BuildSummaryMarkdownHeader() + summaryRow, Encoding.UTF8);
                }
                else
                {
                    File.AppendAllText(summaryPath, summaryRow, Encoding.UTF8);
                }

                return true;
            }
            catch (Exception ex)
            {
                GameLogger.LogWarning($"[Benchmark] Не удалось записать отчёт в '{directory}': {ex.Message}");
                return false;
            }
        }

        private static string BuildFullReport(in BenchmarkReportData d)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(4096);

            float p50Fps = MsToFps(d.P50FrameMs);
            float p95Fps = MsToFps(d.P95FrameMs);
            float p99Fps = MsToFps(d.P99FrameMs);
            float p999Fps = MsToFps(d.P999FrameMs);
            float bestFps = MsToFps(d.MinFrameMs);
            float worstFps = MsToFps(d.MaxFrameMs);

            float pctOver16 = d.TotalFrames > 0 ? (d.FramesOver16Ms * 100f / d.TotalFrames) : 0f;
            float pctOver33 = d.TotalFrames > 0 ? (d.FramesOver33Ms * 100f / d.TotalFrames) : 0f;

            float mainBase = d.MainThreadAvgMs > 0.001f ? d.MainThreadAvgMs : d.AvgFrameMs;
            float logicSharePct = mainBase > 0.001f ? (d.TrackedLogicAvgMs * 100f / mainBase) : 0f;
            float engineRenderAvgMs = Mathf.Max(0f, mainBase - d.TrackedLogicAvgMs);
            float engineRenderSharePct = mainBase > 0.001f ? (engineRenderAvgMs * 100f / mainBase) : 0f;

            sb.AppendLine("========================================================================");
            sb.AppendLine("                  WOLFPACK RTS — PERFORMANCE BENCHMARK                  ");
            sb.AppendLine("========================================================================");
            sb.AppendFormat(inv, "Date / Time      : {0:yyyy-MM-dd HH:mm:ss}\n", d.Timestamp);
            sb.AppendFormat(inv, "Scene            : {0}\n", d.SceneName);
            sb.AppendFormat(inv, "Build Mode       : {0} (Unity {1}, {2})\n", d.BuildMode, d.UnityVersion, d.Platform);
            sb.AppendFormat(inv, "Wolves           : {0} (Start: {1}, Peak: {2}) | Corpses: {3} | Decals Avg/Peak: {4:F1} / {5}\n",
                d.WolvesEnd, d.WolvesStart, d.WolvesPeak, d.PersistedCorpsesEnd, d.DecalsAvg, d.DecalsPeak);
            sb.AppendFormat(inv, "Duration / Frames: {0:F2} s | {1} frames\n", d.DurationSeconds, d.TotalFrames);
            sb.AppendFormat(inv, "Display / Sync   : {0}x{1} | VSync={2} | TargetFPS={3}\n",
                d.ResolutionWidth, d.ResolutionHeight, d.VSyncCount, d.TargetFrameRate);
            sb.AppendFormat(inv, "Hardware         : CPU={0} ({1} cores) | RAM={2} MB\n", d.CpuName, d.CpuCores, d.RamMb);
            sb.AppendFormat(inv, "GPU              : {0}\n", d.GpuName);

            sb.AppendLine();
            sb.AppendLine("--- 1. FRAME TIME & FPS (EXACT ACROSS ALL FRAMES) ----------------------");
            sb.AppendFormat(inv, "Avg FPS / Frame  : {0:F1} FPS  ({1:F2} ms)\n", d.AvgFps, d.AvgFrameMs);
            sb.AppendFormat(inv, "Median (P50)     : {0:F1} FPS  ({1:F2} ms)\n", p50Fps, d.P50FrameMs);
            sb.AppendFormat(inv, "P95              : {0:F1} FPS  ({1:F2} ms)\n", p95Fps, d.P95FrameMs);
            sb.AppendFormat(inv, "1% Low (P99)     : {0:F1} FPS  ({1:F2} ms)\n", p99Fps, d.P99FrameMs);
            sb.AppendFormat(inv, "0.1% Low (P99.9) : {0:F1} FPS  ({1:F2} ms)\n", p999Fps, d.P999FrameMs);
            sb.AppendFormat(inv, "Best / Worst     : {0:F1} FPS ({1:F2} ms)  /  {2:F1} FPS ({3:F2} ms)\n",
                bestFps, d.MinFrameMs, worstFps, d.MaxFrameMs);
            sb.AppendFormat(inv, "Frame Drops      : >16.67ms (<60 FPS): {0} ({1:F1}%) | >33.33ms (<30 FPS): {2} ({3:F1}%)\n",
                d.FramesOver16Ms, pctOver16, d.FramesOver33Ms, pctOver33);

            sb.AppendLine();
            sb.AppendLine("--- 2. CPU LOGIC vs ENGINE/RENDER BREAKDOWN (ms) -----------------------");
            sb.AppendLine("Layer                     |   Avg (ms) |  Peak (ms) | Share of Main");
            sb.AppendLine("--------------------------+------------+------------+--------------");
            sb.AppendFormat(inv, "Main Thread (Profiler)    | {0,10:F2} | {1,10:F2} |       100.0%\n", d.MainThreadAvgMs, d.MainThreadPeakMs);
            sb.AppendFormat(inv, "Tracked Logic Total       | {0,10:F2} | {1,10:F2} | {2,11:F1}%\n", d.TrackedLogicAvgMs, d.TrackedLogicPeakMs, logicSharePct);
            sb.AppendFormat(inv, "Engine / Render / Other   | {0,10:F2} |        n/a | {1,11:F1}%\n", engineRenderAvgMs, engineRenderSharePct);
            sb.AppendLine("--------------------------+------------+------------+--------------");
            AppendLayerRow(sb, inv, "FSM / Logic", d.WolfFsmAvgMs, d.WolfFsmPeakMs, mainBase);
            AppendLayerRow(sb, inv, "Crowd Steering", d.CrowdSteeringAvgMs, d.CrowdSteeringPeakMs, mainBase);
            AppendLayerRow(sb, inv, "MoveAgent / Locomotion", d.MoveAgentAvgMs, d.MoveAgentPeakMs, mainBase);
            AppendLayerRow(sb, inv, "Animator / View Sync", d.AnimatorAvgMs, d.AnimatorPeakMs, mainBase);
            AppendLayerRow(sb, inv, "VFX / Decals", d.VfxDecalsAvgMs, d.VfxDecalsPeakMs, mainBase);
            AppendLayerRow(sb, inv, "Billboards / HealthBars", d.BillboardsAvgMs, d.BillboardsPeakMs, mainBase);

            sb.AppendLine();
            sb.AppendLine("--- 3. RENDERING & MEMORY ----------------------------------------------");
            sb.AppendFormat(inv, "Draw Calls       : Avg {0:F0}  | Peak {1}\n", d.DrawCallsAvg, d.DrawCallsPeak);
            sb.AppendFormat(inv, "SetPass Calls    : Avg {0:F0}  | Peak {1}\n", d.SetPassAvg, d.SetPassPeak);
            sb.AppendFormat(inv, "Triangles        : Avg {0:F1}k | Peak {1:F1}k\n", d.TrianglesAvg / 1000f, d.TrianglesPeak / 1000f);
            sb.AppendFormat(inv, "GC Alloc / Frame : Avg {0:F2} KB | Peak {1:F2} KB | Total {2:F2} MB\n",
                d.GcAllocAvgKb, d.GcAllocPeakKb, d.GcAllocTotalMb);

            if (d.SecondBuckets != null && d.SecondBucketCount > 0)
            {
                sb.AppendLine();
                sb.AppendLine("--- 4. PER-SECOND TIMELINE ---------------------------------------------");
                sb.AppendLine("Sec |   FPS | FrameMs | MainMs | LogicMs | SteerMs | MoveMs | AnimMs |   DC | Tris(k) |  GC(KB)");
                sb.AppendLine("----+-------+---------+--------+---------+---------+--------+--------+------+---------+--------");

                for (int i = 0; i < d.SecondBucketCount; i++)
                {
                    BenchmarkSecondBucket b = d.SecondBuckets[i];
                    if (b.Frames <= 0)
                    {
                        continue;
                    }

                    double invFrames = 1.0 / b.Frames;
                    float fMs = (float)(b.FrameMsSum * invFrames);
                    float fps = MsToFps(fMs);
                    float mMs = (float)(b.MainThreadMsSum * invFrames);
                    float lMs = (float)(b.LogicTotalMsSum * invFrames);
                    float sMs = (float)(b.SteeringMsSum * invFrames);
                    float mvMs = (float)(b.MoveMsSum * invFrames);
                    float aMs = (float)(b.AnimatorMsSum * invFrames);
                    float dc = (float)(b.DrawCallsSum * invFrames);
                    float trisK = (float)(b.TrianglesSum * invFrames) / 1000f;
                    float gcKb = (float)(b.GcKbSum * invFrames);

                    sb.AppendFormat(
                        inv,
                        "{0,3} | {1,5:F1} | {2,7:F2} | {3,6:F2} | {4,7:F2} | {5,7:F2} | {6,6:F2} | {7,6:F2} | {8,4:F0} | {9,7:F1} | {10,7:F1}\n",
                        i + 1, fps, fMs, mMs, lMs, sMs, mvMs, aMs, dc, trisK, gcKb);
                }
            }

            return sb.ToString();
        }

        private static string BuildSummaryMarkdownHeader()
        {
            return "# WolfPack Benchmarks Summary\n\n"
                 + "| Date | Scene | Mode | Wolves | Avg FPS | 1% Low | 0.1% Low | Frame (ms) | Main (ms) | Logic Total (ms) | Steering (ms) | Move (ms) | Anim (ms) | DC | SP | Tris (k) | GC/frame (KB) | Report |\n"
                 + "| :--- | :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |\n";
        }

        private static string BuildSummaryMarkdownRow(in BenchmarkReportData d, string fileName)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            return string.Format(
                inv,
                "| {0:yyyy-MM-dd HH:mm} | {1} | {2} | {3} | {4:F1} | {5:F1} | {6:F1} | {7:F2} | {8:F2} | {9:F2} | {10:F2} | {11:F2} | {12:F2} | {13:F0} | {14:F0} | {15:F1} | {16:F1} | `{17}` |\n",
                d.Timestamp,
                d.SceneName,
                d.BuildTag,
                d.WolvesEnd,
                d.AvgFps,
                MsToFps(d.P99FrameMs),
                MsToFps(d.P999FrameMs),
                d.AvgFrameMs,
                d.MainThreadAvgMs,
                d.TrackedLogicAvgMs,
                d.CrowdSteeringAvgMs,
                d.MoveAgentAvgMs,
                d.AnimatorAvgMs,
                d.DrawCallsAvg,
                d.SetPassAvg,
                d.TrianglesAvg / 1000f,
                d.GcAllocAvgKb,
                fileName);
        }

        private static void AppendLayerRow(StringBuilder sb, CultureInfo inv, string name, float avgMs, float peakMs, float mainBase)
        {
            float sharePct = mainBase > 0.001f ? (avgMs * 100f / mainBase) : 0f;
            sb.AppendFormat(inv, "{0,-25} | {1,10:F2} | {2,10:F2} | {3,11:F1}%\n", name, avgMs, peakMs, sharePct);
        }

        private static float MsToFps(float ms)
        {
            return ms > 0.01f ? 1000f / ms : 0f;
        }

        private static string SanitizeFileNameSegment(string value)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool isInvalid = c == ' ' || c == '/' || c == '\\';
                if (!isInvalid)
                {
                    for (int j = 0; j < invalid.Length; j++)
                    {
                        if (c == invalid[j])
                        {
                            isInvalid = true;
                            break;
                        }
                    }
                }

                sb.Append(isInvalid ? '_' : c);
            }

            return sb.ToString();
        }
    }
}
