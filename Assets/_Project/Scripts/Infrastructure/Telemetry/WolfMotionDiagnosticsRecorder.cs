using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using WolfPack.Commands;
using WolfPack.Input;
using WolfPack.Movement;
using WolfPack.UI;
using WolfPack.Units;
using Zenject;

namespace WolfPack.Infrastructure.Telemetry
{
    /// <summary>
    /// On-demand F3 locomotion diagnostics recorder.
    /// Zero allocations and zero per-wolf work while idle. When triggered via F3:
    /// - Buffers 20 Hz motion samples for EVERY active wolf in the pack for 6 seconds (or until F3 is pressed again).
    /// - Automatically selects the worst spinner/twister, worst foot-slider, worst staller, and a clean reference wolf
    ///   after the capture finishes, so you never have to guess which wolf will glitch.
    /// - Saves every clip to a separate chronologically sorted file (Logs/wolf_motion_yyyy-MM-dd_HH-mm-ss_c01.txt, c02, c03...)
    ///   AND updates Logs/wolf_motion_telemetry.txt with the latest capture.
    /// </summary>
    public sealed class WolfMotionDiagnosticsRecorder : IInitializable, ILateTickable, IDisposable
    {
        private const float CaptureDurationSeconds = 6.0f;
        private const float SampleIntervalSeconds = 0.05f;
        private const float SavedBannerDurationSeconds = 5.0f;
        private const int MaxTimelineWolves = 5;

        private struct SampleFrame
        {
            public float Time;
            public string State;
            public string PathFlag;
            public float PosX;
            public float PosZ;
            public float GoalX;
            public float GoalZ;
            public float DistToGoal;
            public float NavSpeed;
            public float RealSpeed;
            public float FwdSpeed;
            public float LatSpeed;
            public float SlipPct;
            public float SteerAngle;
            public float AngularVel;
            public bool IsPivoting;
            public float ReverseStep;
            public float Unreachable;
        }

        private sealed class WolfTrackStats
        {
            public int InstanceId;
            public readonly List<SampleFrame> Frames = new List<SampleFrame>(128);
            public float PreviousYaw;
            public bool HasPreviousYaw;
            public float RollingSignedYaw;
            public float RollingAbsYaw;
            public float RollingWindowTimer;
            public float PeakSignedYaw1s;
            public float PeakAbsYaw1s;
            public int SpinEventCount;
            public float SlipRatioSum;
            public int MovingSampleCount;
            public int PivotSampleCount;
            public int StallSampleCount;
            public float MaxAngularVelDeg;
            public bool WasMovingToGoal;
            public Vector3 LastGoalPosition;
            public int UnexpectedOrderDropCount;
            public float LastDistanceToGoal;
            public string LastStateLabel = string.Empty;

            public float AvgSlipPct => MovingSampleCount > 0 ? (SlipRatioSum / MovingSampleCount) * 100f : 0f;
        }

        private readonly IInputService _inputService;
        private readonly WolfSpawnerService _spawnerService;
        private readonly SelectionService _selectionService;

        private readonly Dictionary<int, WolfTrackStats> _statsById = new Dictionary<int, WolfTrackStats>(64);
        private readonly List<WolfTrackStats> _statsList = new List<WolfTrackStats>(64);
        private readonly List<(string Role, WolfTrackStats Stats)> _selectedTimelines = new List<(string, WolfTrackStats)>(MaxTimelineWolves);
        private readonly StringBuilder _reportBuilder = new StringBuilder(65536);

        private bool _isRecording;
        private int _clipSequenceNumber;
        private float _elapsedSeconds;
        private float _sampleTimer;
        private float _savedBannerTimer;
        private string _lastShortSummary = string.Empty;
        private int _totalSamples;
        private int _peakMovingCount;
        private int _peakPivotingCount;
        private int _peakStalledFarCount;
        private int _peakPathPendingCount;
        private int _peakPathIncompleteCount;

        public bool IsRecording => _isRecording;
        public float ElapsedSeconds => _elapsedSeconds;
        public float CaptureDuration => CaptureDurationSeconds;
        public bool IsSavedBannerActive => !_isRecording && _savedBannerTimer > 0f;
        public string LastShortSummary => _lastShortSummary;

        public WolfMotionDiagnosticsRecorder(
            IInputService inputService,
            WolfSpawnerService spawnerService,
            SelectionService selectionService)
        {
            _inputService = inputService ?? throw new ArgumentNullException(nameof(inputService));
            _spawnerService = spawnerService ?? throw new ArgumentNullException(nameof(spawnerService));
            _selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
        }

        public void Initialize()
        {
            _inputService.OnMotionDiagnosticsHotkeyPressed += HandleHotkeyPressed;
        }

        public void Dispose()
        {
            _inputService.OnMotionDiagnosticsHotkeyPressed -= HandleHotkeyPressed;
            if (_isRecording)
            {
                FinishAndWriteReport();
            }
        }

        public void LateTick()
        {
            if (!_isRecording)
            {
                if (_savedBannerTimer > 0f)
                {
                    _savedBannerTimer = Mathf.Max(0f, _savedBannerTimer - Time.unscaledDeltaTime);
                }

                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0.0001f)
            {
                return;
            }

            _elapsedSeconds += dt;
            _sampleTimer -= dt;

            if (_sampleTimer <= 0f)
            {
                _sampleTimer += SampleIntervalSeconds;
                CaptureSample();
            }

            if (_elapsedSeconds >= CaptureDurationSeconds)
            {
                FinishAndWriteReport();
            }
        }

        private void HandleHotkeyPressed()
        {
            if (_isRecording)
            {
                FinishAndWriteReport();
                return;
            }

            StartRecording();
        }

        private void StartRecording()
        {
            _isRecording = true;
            _elapsedSeconds = 0f;
            _sampleTimer = 0f;
            _savedBannerTimer = 0f;
            _totalSamples = 0;
            _peakMovingCount = 0;
            _peakPivotingCount = 0;
            _peakStalledFarCount = 0;
            _peakPathPendingCount = 0;
            _peakPathIncompleteCount = 0;

            _statsById.Clear();
            _statsList.Clear();
            _selectedTimelines.Clear();

            GameLogger.Log($"[MotionTelemetry] F3 clip #{_clipSequenceNumber + 1} started ({CaptureDurationSeconds:F0}s, 20 Hz, buffering ALL wolves -> auto Top-5 offenders). Press F3 again to stop early.");
        }

        private void CaptureSample()
        {
            IReadOnlyList<WolfUnitFacade> activeWolves = _spawnerService.ActiveWolves;
            if (activeWolves == null)
            {
                return;
            }

            _totalSamples++;
            int movingCount = 0;
            int pivotingCount = 0;
            int stalledFarCount = 0;
            int pathPendingCount = 0;
            int pathIncompleteCount = 0;

            for (int i = 0; i < activeWolves.Count; i++)
            {
                WolfUnitFacade wolf = activeWolves[i];
                if (wolf == null || !wolf.gameObject.activeInHierarchy || wolf.IsDead || wolf.GroupAgent == null)
                {
                    continue;
                }

                MoveAgent agent = wolf.GroupAgent.MoveAgent;
                if (agent == null)
                {
                    continue;
                }

                int id = wolf.GetInstanceID();
                if (!_statsById.TryGetValue(id, out WolfTrackStats stats))
                {
                    stats = new WolfTrackStats { InstanceId = id };
                    _statsById[id] = stats;
                    _statsList.Add(stats);
                }

                WolfActivityStatus activityStatus = wolf.CurrentActivityStatus;
                string stateLabel = WolfUiTextFormatter.FormatActivityStatus(activityStatus);
                float realSpeed = agent.RealWorldSpeed;
                float fwdSpeed = agent.SignedForwardWorldSpeed;
                float latSpeed = agent.LateralWorldSpeed;
                float slipRatio = realSpeed > 0.35f ? latSpeed / Mathf.Max(0.5f, realSpeed) : 0f;
                float distToGoal = agent.DistanceToGoal;
                bool hasDest = agent.HasActiveDestination;
                bool isPivoting = agent.IsPivotingInPlace;
                bool isPending = agent.IsPathPending;
                bool hasPath = agent.HasNavMeshPath;
                bool isStopped = agent.IsAgentStopped;
                NavMeshPathStatus pathStatus = agent.CurrentPathStatus;

                // Track both signed yaw (full 360 spin) and unsigned yaw (rapid back-and-forth twisting) in 1s window
                float yaw = wolf.transform.eulerAngles.y;
                if (stats.HasPreviousYaw)
                {
                    float deltaYaw = Mathf.DeltaAngle(stats.PreviousYaw, yaw);
                    stats.RollingSignedYaw += deltaYaw;
                    stats.RollingAbsYaw += Mathf.Abs(deltaYaw);
                    stats.RollingWindowTimer += SampleIntervalSeconds;

                    float absSigned = Mathf.Abs(stats.RollingSignedYaw);
                    if (absSigned > stats.PeakSignedYaw1s)
                    {
                        stats.PeakSignedYaw1s = absSigned;
                    }

                    if (stats.RollingAbsYaw > stats.PeakAbsYaw1s)
                    {
                        stats.PeakAbsYaw1s = stats.RollingAbsYaw;
                    }

                    if (absSigned >= 195f)
                    {
                        stats.SpinEventCount++;
                        stats.RollingSignedYaw = 0f;
                        stats.RollingAbsYaw = 0f;
                        stats.RollingWindowTimer = 0f;
                    }
                    else if (stats.RollingWindowTimer >= 1.0f)
                    {
                        stats.RollingSignedYaw *= 0.35f;
                        stats.RollingAbsYaw *= 0.35f;
                        stats.RollingWindowTimer = 0f;
                    }
                }

                stats.PreviousYaw = yaw;
                stats.HasPreviousYaw = true;

                float absAngVel = Mathf.Abs(agent.CurrentAngularVelocity);
                if (absAngVel > stats.MaxAngularVelDeg)
                {
                    stats.MaxAngularVelDeg = absAngVel;
                }

                if (realSpeed > 0.35f)
                {
                    stats.MovingSampleCount++;
                    stats.SlipRatioSum += slipRatio;
                    movingCount++;
                }

                if (isPivoting)
                {
                    stats.PivotSampleCount++;
                    pivotingCount++;
                }

                if (hasDest && isPending)
                {
                    pathPendingCount++;
                }

                if (hasDest && !isPending && (!hasPath || pathStatus != NavMeshPathStatus.PathComplete))
                {
                    pathIncompleteCount++;
                }

                if (hasDest && distToGoal > 2.5f && realSpeed < 0.35f && !isPivoting)
                {
                    stats.StallSampleCount++;
                    stalledFarCount++;
                }

                bool isMoveOrderNow = activityStatus == WolfActivityStatus.Moving;
                if (stats.WasMovingToGoal && activityStatus == WolfActivityStatus.Idle)
                {
                    Vector3 delta = stats.LastGoalPosition - wolf.Position;
                    delta.y = 0f;
                    if (delta.magnitude > 3.5f)
                    {
                        stats.UnexpectedOrderDropCount++;
                    }
                }

                stats.WasMovingToGoal = isMoveOrderNow && hasDest;
                if (hasDest)
                {
                    stats.LastGoalPosition = agent.FinalDestination;
                }

                stats.LastDistanceToGoal = distToGoal;
                stats.LastStateLabel = stateLabel;

                Vector3 pos = wolf.Position;
                Vector3 goal = agent.FinalDestination;
                Vector3 toSteer = agent.SteeringTarget - pos;
                toSteer.y = 0f;
                Vector3 fwd = wolf.transform.forward;
                fwd.y = 0f;
                float steerAngle = (toSteer.sqrMagnitude > 0.01f && fwd.sqrMagnitude > 0.001f)
                    ? Vector3.SignedAngle(fwd.normalized, toSteer.normalized, Vector3.up)
                    : 0f;

                string pathFlag;
                if (!hasDest) pathFlag = "-";
                else if (isPending) pathFlag = "PEND";
                else if (!hasPath) pathFlag = "NOPATH";
                else if (pathStatus == NavMeshPathStatus.PathPartial) pathFlag = "PART";
                else if (pathStatus == NavMeshPathStatus.PathInvalid) pathFlag = "INV";
                else if (isStopped && !isPivoting) pathFlag = "STOP";
                else pathFlag = "OK";

                stats.Frames.Add(new SampleFrame
                {
                    Time = _elapsedSeconds,
                    State = stateLabel,
                    PathFlag = pathFlag,
                    PosX = pos.x,
                    PosZ = pos.z,
                    GoalX = goal.x,
                    GoalZ = goal.z,
                    DistToGoal = distToGoal,
                    NavSpeed = agent.CurrentSpeed,
                    RealSpeed = realSpeed,
                    FwdSpeed = fwdSpeed,
                    LatSpeed = latSpeed,
                    SlipPct = slipRatio * 100f,
                    SteerAngle = steerAngle,
                    AngularVel = agent.CurrentAngularVelocity,
                    IsPivoting = isPivoting,
                    ReverseStep = agent.ReverseStepIntensity,
                    Unreachable = agent.UnreachableDuration
                });
            }

            if (movingCount > _peakMovingCount) _peakMovingCount = movingCount;
            if (pivotingCount > _peakPivotingCount) _peakPivotingCount = pivotingCount;
            if (stalledFarCount > _peakStalledFarCount) _peakStalledFarCount = stalledFarCount;
            if (pathPendingCount > _peakPathPendingCount) _peakPathPendingCount = pathPendingCount;
            if (pathIncompleteCount > _peakPathIncompleteCount) _peakPathIncompleteCount = pathIncompleteCount;
        }

        private void SelectAutoOffenderTimelines()
        {
            _selectedTimelines.Clear();
            if (_statsList.Count == 0)
            {
                return;
            }

            // 1) Worst Spinner / Twister (by SpinEvents, then PeakAbsYaw1s, then PeakSignedYaw1s)
            WolfTrackStats worstSpinner = FindBestNotSelected((a, b) =>
            {
                int cmp = b.SpinEventCount.CompareTo(a.SpinEventCount);
                if (cmp != 0) return cmp;
                cmp = b.PeakAbsYaw1s.CompareTo(a.PeakAbsYaw1s);
                if (cmp != 0) return cmp;
                return b.PeakSignedYaw1s.CompareTo(a.PeakSignedYaw1s);
            });
            if (worstSpinner != null) _selectedTimelines.Add(("WORST_SPIN", worstSpinner));

            // 2) Worst Foot-Slider (among wolves that actually moved >= 8 samples)
            WolfTrackStats worstSlider = FindBestNotSelected((a, b) =>
            {
                float aScore = a.MovingSampleCount >= 8 ? a.AvgSlipPct : -1f;
                float bScore = b.MovingSampleCount >= 8 ? b.AvgSlipPct : -1f;
                return bScore.CompareTo(aScore);
            });
            if (worstSlider != null) _selectedTimelines.Add(("WORST_SLIP", worstSlider));

            // 3) Worst Staller / Order-Dropper
            WolfTrackStats worstStaller = FindBestNotSelected((a, b) =>
            {
                int cmp = b.UnexpectedOrderDropCount.CompareTo(a.UnexpectedOrderDropCount);
                if (cmp != 0) return cmp;
                return b.StallSampleCount.CompareTo(a.StallSampleCount);
            });
            if (worstStaller != null) _selectedTimelines.Add(("WORST_STALL", worstStaller));

            // 4) 2nd Worst Spinner/Twister (catches multi-wolf spin events!)
            WolfTrackStats secondSpinner = FindBestNotSelected((a, b) =>
            {
                int cmp = b.SpinEventCount.CompareTo(a.SpinEventCount);
                if (cmp != 0) return cmp;
                return b.PeakAbsYaw1s.CompareTo(a.PeakAbsYaw1s);
            });
            if (secondSpinner != null) _selectedTimelines.Add(("SPIN_2", secondSpinner));

            // 5) Clean Reference Mover (most moving samples + lowest slip)
            WolfTrackStats cleanRef = FindBestNotSelected((a, b) =>
            {
                bool aMoved = a.MovingSampleCount >= 10;
                bool bMoved = b.MovingSampleCount >= 10;
                if (aMoved != bMoved) return bMoved.CompareTo(aMoved);
                return a.AvgSlipPct.CompareTo(b.AvgSlipPct);
            });
            if (cleanRef != null) _selectedTimelines.Add(("REF_CLEAN", cleanRef));
        }

        private WolfTrackStats FindBestNotSelected(Comparison<WolfTrackStats> comparison)
        {
            WolfTrackStats best = null;
            for (int i = 0; i < _statsList.Count; i++)
            {
                WolfTrackStats candidate = _statsList[i];
                bool alreadyPicked = false;
                for (int s = 0; s < _selectedTimelines.Count; s++)
                {
                    if (_selectedTimelines[s].Stats == candidate)
                    {
                        alreadyPicked = true;
                        break;
                    }
                }

                if (alreadyPicked)
                {
                    continue;
                }

                if (best == null || comparison(candidate, best) < 0)
                {
                    best = candidate;
                }
            }

            return best;
        }

        private void FinishAndWriteReport()
        {
            _isRecording = false;
            _clipSequenceNumber++;
            CultureInfo inv = CultureInfo.InvariantCulture;

            int totalSpinEvents = 0;
            int totalOrderDrops = 0;
            float totalSlipSum = 0f;
            int totalMovingSamples = 0;
            float maxSignedYaw = 0f;
            float maxAbsYaw = 0f;

            for (int i = 0; i < _statsList.Count; i++)
            {
                WolfTrackStats s = _statsList[i];
                totalSpinEvents += s.SpinEventCount;
                totalOrderDrops += s.UnexpectedOrderDropCount;
                totalSlipSum += s.SlipRatioSum;
                totalMovingSamples += s.MovingSampleCount;
                if (s.PeakSignedYaw1s > maxSignedYaw) maxSignedYaw = s.PeakSignedYaw1s;
                if (s.PeakAbsYaw1s > maxAbsYaw) maxAbsYaw = s.PeakAbsYaw1s;
            }

            float packAvgSlipPct = totalMovingSamples > 0 ? (totalSlipSum / totalMovingSamples) * 100f : 0f;

            SelectAutoOffenderTimelines();

            _reportBuilder.Clear();
            _reportBuilder.AppendFormat(inv, "=== WOLF PACK MOTION TELEMETRY REPORT (F3 CLIP #{0:D2}) ===\n", _clipSequenceNumber);
            _reportBuilder.AppendFormat(inv, "Timestamp: {0:yyyy-MM-dd HH:mm:ss}\n", DateTime.Now);
            _reportBuilder.AppendFormat(inv, "Duration: {0:F2}s | Samples: {1} | Tracked Pack Size: {2}\n", _elapsedSeconds, _totalSamples, _statsList.Count);
            _reportBuilder.AppendFormat(inv, "Pack Summary: SpinEvents(>=195deg/s)={0} | MaxSignedYaw1s={1:F0}deg | MaxAbsTwist1s={2:F0}deg | AvgFootSlip={3:F1}% | UnexpectedOrderDrops={4}\n",
                totalSpinEvents, maxSignedYaw, maxAbsYaw, packAvgSlipPct, totalOrderDrops);
            _reportBuilder.AppendFormat(inv, "Peak Concurrent Counts: Moving={0} | Pivoting={1} | StalledFar={2} | PathPending={3} | PathIncomplete={4}\n",
                _peakMovingCount, _peakPivotingCount, _peakStalledFarCount, _peakPathPendingCount, _peakPathIncompleteCount);
            _reportBuilder.AppendLine();

            _reportBuilder.AppendLine("--- TOP 10 OFFENDERS (sorted by SpinEvents, PeakAbsTwist1s, AvgSlip, Stalls) ---");
            _statsList.Sort((a, b) =>
            {
                int cmp = b.SpinEventCount.CompareTo(a.SpinEventCount);
                if (cmp != 0) return cmp;
                cmp = b.PeakAbsYaw1s.CompareTo(a.PeakAbsYaw1s);
                if (cmp != 0) return cmp;
                cmp = b.AvgSlipPct.CompareTo(a.AvgSlipPct);
                if (cmp != 0) return cmp;
                return b.StallSampleCount.CompareTo(a.StallSampleCount);
            });

            int topCount = Mathf.Min(10, _statsList.Count);
            for (int i = 0; i < topCount; i++)
            {
                WolfTrackStats s = _statsList[i];
                _reportBuilder.AppendFormat(
                    inv,
                    "#{0} id={1} | spins={2} | signedYaw1s={3:F0}deg | absTwist1s={4:F0}deg | maxAngVel={5:F0}deg/s | avgSlip={6:F1}% | pivots={7} | stalls={8} | drops={9} | endState={10} (dist={11:F1}m)\n",
                    i + 1,
                    s.InstanceId,
                    s.SpinEventCount,
                    s.PeakSignedYaw1s,
                    s.PeakAbsYaw1s,
                    s.MaxAngularVelDeg,
                    s.AvgSlipPct,
                    s.PivotSampleCount,
                    s.StallSampleCount,
                    s.UnexpectedOrderDropCount,
                    s.LastStateLabel,
                    s.LastDistanceToGoal);
            }

            _reportBuilder.AppendLine();
            _reportBuilder.AppendLine("--- AUTO-SELECTED OFFENDER TIMELINES (20 Hz, grouped per wolf) ---");
            _reportBuilder.AppendLine("t | state | path | pos(x,z) | goal(x,z) | dist | navSpd | realSpd | fwdSpd | latSpd | slip% | steerAng | angVel | pivot | rev | unreach");

            for (int w = 0; w < _selectedTimelines.Count; w++)
            {
                (string role, WolfTrackStats s) = _selectedTimelines[w];
                _reportBuilder.AppendFormat(
                    inv,
                    "\n>> [{0}] id={1} (spins={2}, signed1s={3:F0}deg, twist1s={4:F0}deg, avgSlip={5:F1}%, stalls={6}, drops={7})\n",
                    role, s.InstanceId, s.SpinEventCount, s.PeakSignedYaw1s, s.PeakAbsYaw1s, s.AvgSlipPct, s.StallSampleCount, s.UnexpectedOrderDropCount);

                // Sample every 2nd frame if capture has > 80 frames so 5 wolves stay crisp and compact (~10 Hz)
                int stride = s.Frames.Count > 80 ? 2 : 1;
                for (int f = 0; f < s.Frames.Count; f += stride)
                {
                    SampleFrame fr = s.Frames[f];
                    _reportBuilder.AppendFormat(
                        inv,
                        "{0:F2} | {1} | {2} | ({3:F1},{4:F1}) | ({5:F1},{6:F1}) | {7:F1} | {8:F2} | {9:F2} | {10:F2} | {11:F2} | {12:F0}% | {13:F0} | {14:F0} | {15} | {16:F2} | {17:F1}\n",
                        fr.Time,
                        fr.State,
                        fr.PathFlag,
                        fr.PosX,
                        fr.PosZ,
                        fr.GoalX,
                        fr.GoalZ,
                        fr.DistToGoal,
                        fr.NavSpeed,
                        fr.RealSpeed,
                        fr.FwdSpeed,
                        fr.LatSpeed,
                        fr.SlipPct,
                        fr.SteerAngle,
                        fr.AngularVel,
                        fr.IsPivoting ? "PIV" : ".",
                        fr.ReverseStep,
                        fr.Unreachable);
                }
            }

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string logsDir = Path.Combine(projectRoot, "Logs");
            string latestPath = Path.Combine(logsDir, "wolf_motion_telemetry.txt");
            string clipFileName = string.Format(inv, "wolf_motion_{0:yyyy-MM-dd_HH-mm-ss}_c{1:D2}.txt", DateTime.Now, _clipSequenceNumber);
            string numberedPath = Path.Combine(logsDir, clipFileName);

            try
            {
                Directory.CreateDirectory(logsDir);
                string reportText = _reportBuilder.ToString();
                File.WriteAllText(numberedPath, reportText, Encoding.UTF8);
                File.WriteAllText(latestPath, reportText, Encoding.UTF8);
                _lastShortSummary = string.Format(
                    inv,
                    "F3 #{0:D2} ({1:F1}с): Крут={2} Twist={3:F0}deg | Slip={4:F1}% | Drops={5}",
                    _clipSequenceNumber,
                    _elapsedSeconds,
                    totalSpinEvents,
                    maxAbsYaw,
                    packAvgSlipPct,
                    totalOrderDrops);
                _savedBannerTimer = SavedBannerDurationSeconds;
                GameLogger.Log($"[MotionTelemetry] Saved clip #{_clipSequenceNumber:D2} -> {numberedPath} (and latest -> {latestPath})");
            }
            catch (Exception ex)
            {
                _lastShortSummary = $"F3 ОШИБКА записи: {ex.Message}";
                _savedBannerTimer = SavedBannerDurationSeconds;
                Debug.LogException(ex);
            }
        }
    }
}
