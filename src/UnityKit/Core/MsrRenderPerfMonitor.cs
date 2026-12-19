using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using ModularServerRack.UI;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace ModularServerRack
{
    internal struct MsrRenderCategoryStats
    {
        public int Renderers;
        public int ShadowCasters;
        public int ShadowSubmeshes;
        public int ShadowTris;
        public int VisibleSubmeshes;
        public int VisibleTris;

        public void Clear()
        {
            Renderers = 0;
            ShadowCasters = 0;
            ShadowSubmeshes = 0;
            ShadowTris = 0;
            VisibleSubmeshes = 0;
            VisibleTris = 0;
        }
    }

    internal struct MsrSceneRenderSnapshot
    {
        public bool HasData;
        public float ScanTime;

        // Quality & Display settings
        public string QualityName;
        public int VSyncCount;
        public int TargetFrameRate;
        public int ShadowCascades;
        public string ShadowResolutionName;

        // Active Unity Scene Lights
        public int TotalLights;
        public int ShadowLights;
        public int ShadowPointLights;
        public int ShadowSpotLights;
        public int ShadowDirLights;
        public int NearbyShadowLights;
        public int EstimatedShadowPasses;

        // ModularServerRack 3D Footprint
        public int ActiveRacks;
        public int NearbyRacks;
        public int Workbenches;
        public int MsrRenderers;
        public int MsrShadowCasters;
        public int MsrShadowSubmeshes;
        public int MsrShadowTris;
        public int MsrVisibleSubmeshes;
        public int MsrVisibleTris;
        public int MsrVisibleNameplates;
        public int MsrTotalNameplates;
        public int MsrLedRenderers;
        public int MsrLedSubmeshes;
        public int MsrLedTris;

        // Per-category MSR breakdown
        public MsrRenderCategoryStats CatRacks;
        public MsrRenderCategoryStats CatMountedUnits;
        public MsrRenderCategoryStats CatBlades;
        public MsrRenderCategoryStats CatSlottedParts;
        public MsrRenderCategoryStats CatWorkbenches;
    }

    internal struct MsrEngineCountersSnapshot
    {
        public bool HasDrawCalls;
        public long DrawCalls;
        public bool HasSetPass;
        public long SetPassCalls;
        public bool HasShadowCasters;
        public long ShadowCasters;
        public bool HasTriangles;
        public long Triangles;
        public bool HasVertices;
        public long Vertices;
        public bool HasGcAlloc;
        public float GcAllocKb;
        public bool HasMainThread;
        public float MainThreadMs;
        public bool HasRenderThread;
        public float RenderThreadMs;
    }

    internal struct MsrBenchmarkResult
    {
        public bool Valid;
        public int RunIndex;
        public string Label;
        public float DurationSec;
        public int FrameCount;
        public float AvgFrameMs;
        public float AvgFps;
        public float P95FrameMs;
        public float P99FrameMs;
        public float OnePercentLowFps;
        public float MaxFrameMs;

        // Averaged engine counters during benchmark (only valid where Has* is true)
        public bool HasDrawCalls;
        public float AvgDrawCalls;
        public bool HasSetPass;
        public float AvgSetPass;
        public bool HasShadowCasters;
        public float AvgShadowCasters;
        public bool HasTriangles;
        public float AvgTriangles;
        public bool HasGcAlloc;
        public float AvgGcAllocKb;
        public bool HasMainThread;
        public float AvgMainThreadMs;
        public bool HasRenderThread;
        public float AvgRenderThreadMs;

        // Scene & MSR snapshot captured right before recording started
        public int TotalLights;
        public int ShadowLights;
        public int ShadowPointLights;
        public int EstimatedShadowPasses;
        public int NearbyShadowLights;
        public int ActiveRacks;
        public int NearbyRacks;
        public int MsrShadowCasters;
        public int MsrShadowSubmeshes;
        public int MsrShadowTris;
        public int MsrVisibleSubmeshes;
        public int MsrVisibleTris;
        public int MsrLedSubmeshes;
        public int MsrCatRacksVisSub;
        public int MsrCatUnitsVisSub;
        public int MsrCatBladesVisSub;
        public int MsrCatPartsVisSub;
        public int MsrVisibleNameplates;
        public int MsrTotalNameplates;
        public int VSyncCount;
        public string QualityName;
    }

    /// <summary>
    /// Pure read-only 3D rendering, lighting, shadow-caster, and frame-time profiler for ModularServerRack.
    /// Zero overhead when <see cref="MsrConfig.EnablePerfDiagnostics"/> is OFF; never alters scene rendering,
    /// shadows, materials, or nameplates. Includes a controlled 5-second benchmark recorder (triggered via
    /// the Perf popup or F8 while the walk-around 3D HUD is open) for apples-to-apples Before vs After testing.
    /// </summary>
    internal static class MsrRenderPerfMonitor
    {
        private const int FrameRingSize = 240;
        private const float WarmupSeconds = 1.5f;
        private const float BenchmarkSeconds = 5.0f;
        private const int MaxBenchSamples = 4096;
        private const float SceneScanIntervalSec = 1.0f;

        // Rolling frame time ring
        private static readonly float[] FrameMsRing = new float[FrameRingSize];
        private static readonly float[] FrameSortScratch = new float[FrameRingSize];
        private static int _frameHead;
        private static int _frameCount;
        private static double _frameSumMs;

        public static readonly MsrRingSeries FrameMsSeries = new MsrRingSeries(120);

        public static float LastFrameMs { get; private set; }
        public static float AvgFrameMs { get; private set; }
        public static float AvgFps { get; private set; }
        public static float P95FrameMs { get; private set; }
        public static float P99FrameMs { get; private set; }
        public static float OnePercentLowFps { get; private set; }
        public static float MaxFrameMs { get; private set; }

        // Walk-around HUD toggle (toggled live from Perf Diagnostics popup)
        public static bool ShowWalkAroundHud;

        // Unity ProfilerRecorders
        private static bool _recordersStarted;
        private static ProfilerRecorder _recDrawCalls;
        private static ProfilerRecorder _recSetPass;
        private static ProfilerRecorder _recShadowCasters;
        private static ProfilerRecorder _recTriangles;
        private static ProfilerRecorder _recVertices;
        private static ProfilerRecorder _recGcAlloc;
        private static ProfilerRecorder _recMainThread;
        private static ProfilerRecorder _recRenderThread;

        private static MsrEngineCountersSnapshot _latestCounters;
        public static MsrEngineCountersSnapshot LatestCounters => _latestCounters;

        // Throttled 3D scene & MSR footprint snapshot
        private static MsrSceneRenderSnapshot _sceneSnap;
        public static MsrSceneRenderSnapshot SceneSnapshot => _sceneSnap;
        private static float _nextSceneScanTime;
        private static readonly List<MeshRenderer> RendererScratch = new List<MeshRenderer>(128);
        private static readonly HashSet<int> VisitedRendererIds = new HashSet<int>();

        // 5-second benchmark state machine (0 = Idle, 1 = Warmup countdown, 2 = Recording)
        private static int _benchState;
        private static float _benchTimer;
        private static string _benchLabel = string.Empty;
        private static readonly float[] BenchFrames = new float[MaxBenchSamples];
        private static int _benchSampleCount;
        private static double _benchFrameSum;
        private static double _benchDrawCallsSum;
        private static double _benchSetPassSum;
        private static double _benchShadowCastersSum;
        private static double _benchTrisSum;
        private static double _benchGcKbSum;
        private static double _benchMainMsSum;
        private static double _benchRenderMsSum;
        private static int _benchRunCounter;
        private static MsrSceneRenderSnapshot _benchSceneSnap;

        private static MsrBenchmarkResult _previousRun;
        private static MsrBenchmarkResult _lastRun;
        public static MsrBenchmarkResult PreviousRun => _previousRun;
        public static MsrBenchmarkResult LastRun => _lastRun;
        public static bool IsBenchmarkIdle => _benchState == 0;
        public static bool IsBenchmarkWarmup => _benchState == 1;
        public static bool IsBenchmarkRecording => _benchState == 2;
        public static float BenchmarkRemainingSec => _benchState == 1
            ? Mathf.Max(0f, WarmupSeconds - _benchTimer)
            : (_benchState == 2 ? Mathf.Max(0f, BenchmarkSeconds - _benchTimer) : 0f);

        internal static void TickFrame(bool perfPanelVisible)
        {
            if (MsrUiRuntime.IsPreviewMode) return;

            if (!MsrPerfProfiler.Enabled)
            {
                if (_recordersStarted)
                    DisposeRecorders();
                _benchState = 0;
                return;
            }

            if (GameManager.GameState != GameState.Running)
                return;

            EnsureRecordersStarted();
            TickFrameCore(perfPanelVisible);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TickFrameCore(bool perfPanelVisible)
        {
            float dtSec = Time.unscaledDeltaTime;
            float frameMs = Mathf.Clamp(dtSec * 1000f, 0.1f, 500f);
            LastFrameMs = frameMs;
            FrameMsSeries.Push(frameMs);

            if (_frameCount < FrameRingSize)
            {
                FrameMsRing[_frameHead] = frameMs;
                _frameSumMs += frameMs;
                _frameHead = (_frameHead + 1) % FrameRingSize;
                _frameCount++;
            }
            else
            {
                _frameSumMs -= FrameMsRing[_frameHead];
                FrameMsRing[_frameHead] = frameMs;
                _frameSumMs += frameMs;
                _frameHead = (_frameHead + 1) % FrameRingSize;
            }

            AvgFrameMs = _frameCount > 0 ? (float)(_frameSumMs / _frameCount) : frameMs;
            AvgFps = AvgFrameMs > 0.01f ? 1000f / AvgFrameMs : 0f;

            // Update percentile stats every 4 frames to keep overhead negligible
            if ((Time.frameCount & 3) == 0 && _frameCount > 0)
            {
                Array.Copy(FrameMsRing, 0, FrameSortScratch, 0, _frameCount);
                Array.Sort(FrameSortScratch, 0, _frameCount);
                int idx95 = Mathf.Clamp((int)Math.Ceiling(_frameCount * 0.95) - 1, 0, _frameCount - 1);
                int idx99 = Mathf.Clamp((int)Math.Ceiling(_frameCount * 0.99) - 1, 0, _frameCount - 1);
                P95FrameMs = FrameSortScratch[idx95];
                P99FrameMs = FrameSortScratch[idx99];
                MaxFrameMs = FrameSortScratch[_frameCount - 1];
                OnePercentLowFps = P99FrameMs > 0.01f ? 1000f / P99FrameMs : 0f;
            }

            SampleEngineCounters();

            // Hotkey: F8 triggers a 5s benchmark while the walk-around HUD is open (unbound in vanilla Stationeers)
            if (ShowWalkAroundHud && !MsrDatacenterConsole.IsCapturingInput && Input.GetKeyDown(KeyCode.F8))
            {
                if (_benchState == 0)
                    StartBenchmark();
                else
                    CancelBenchmark();
            }

            // Advance 5s benchmark state machine (NO scene scans run while recording!)
            if (_benchState == 1)
            {
                _benchTimer += dtSec;
                if (_benchTimer >= WarmupSeconds)
                {
                    _benchState = 2;
                    _benchTimer = 0f;
                    _benchSampleCount = 0;
                    _benchFrameSum = 0.0;
                    _benchDrawCallsSum = 0.0;
                    _benchSetPassSum = 0.0;
                    _benchShadowCastersSum = 0.0;
                    _benchTrisSum = 0.0;
                    _benchGcKbSum = 0.0;
                    _benchMainMsSum = 0.0;
                    _benchRenderMsSum = 0.0;
                }
                return;
            }

            if (_benchState == 2)
            {
                _benchTimer += dtSec;
                if (_benchSampleCount < MaxBenchSamples)
                {
                    BenchFrames[_benchSampleCount++] = frameMs;
                    _benchFrameSum += frameMs;
                    if (_latestCounters.HasDrawCalls) _benchDrawCallsSum += _latestCounters.DrawCalls;
                    if (_latestCounters.HasSetPass) _benchSetPassSum += _latestCounters.SetPassCalls;
                    if (_latestCounters.HasShadowCasters) _benchShadowCastersSum += _latestCounters.ShadowCasters;
                    if (_latestCounters.HasTriangles) _benchTrisSum += _latestCounters.Triangles;
                    if (_latestCounters.HasGcAlloc) _benchGcKbSum += _latestCounters.GcAllocKb;
                    if (_latestCounters.HasMainThread) _benchMainMsSum += _latestCounters.MainThreadMs;
                    if (_latestCounters.HasRenderThread) _benchRenderMsSum += _latestCounters.RenderThreadMs;
                }

                if (_benchTimer >= BenchmarkSeconds || _benchSampleCount >= MaxBenchSamples)
                    CompleteBenchmark();
                return;
            }

            // Throttled 1 Hz scene & MSR footprint scan ONLY while diagnostics UI is actually visible
            if ((perfPanelVisible || ShowWalkAroundHud) && Time.unscaledTime >= _nextSceneScanTime)
            {
                _nextSceneScanTime = Time.unscaledTime + SceneScanIntervalSec;
                ScanSceneNow();
            }
        }

        public static void StartBenchmark(string label = null)
        {
            if (MsrUiRuntime.IsPreviewMode || !MsrPerfProfiler.Enabled) return;
            ScanSceneNow();
            _benchSceneSnap = _sceneSnap;
            _benchLabel = string.IsNullOrWhiteSpace(label)
                ? $"Run #{_benchRunCounter + 1} ({_benchSceneSnap.ShadowLights} shadow lights)"
                : label.Trim();
            _benchState = 1;
            _benchTimer = 0f;
        }

        public static void CancelBenchmark()
        {
            _benchState = 0;
            _benchTimer = 0f;
        }

        public static void ResetStats()
        {
            _frameHead = 0;
            _frameCount = 0;
            _frameSumMs = 0.0;
            LastFrameMs = 0f;
            AvgFrameMs = 0f;
            AvgFps = 0f;
            P95FrameMs = 0f;
            P99FrameMs = 0f;
            OnePercentLowFps = 0f;
            MaxFrameMs = 0f;
            FrameMsSeries.Clear();
            _benchState = 0;
            _previousRun = default;
            _lastRun = default;
            _benchRunCounter = 0;
            _nextSceneScanTime = 0f;
        }

        private static void CompleteBenchmark()
        {
            _benchState = 0;
            int n = _benchSampleCount;
            if (n <= 0) return;

            Array.Sort(BenchFrames, 0, n);
            float avgMs = (float)(_benchFrameSum / n);
            int idx95 = Mathf.Clamp((int)Math.Ceiling(n * 0.95) - 1, 0, n - 1);
            int idx99 = Mathf.Clamp((int)Math.Ceiling(n * 0.99) - 1, 0, n - 1);
            float p95 = BenchFrames[idx95];
            float p99 = BenchFrames[idx99];
            float maxMs = BenchFrames[n - 1];

            _benchRunCounter++;
            if (_lastRun.Valid)
                _previousRun = _lastRun;

            _lastRun = new MsrBenchmarkResult
            {
                Valid = true,
                RunIndex = _benchRunCounter,
                Label = _benchLabel,
                DurationSec = _benchTimer,
                FrameCount = n,
                AvgFrameMs = avgMs,
                AvgFps = avgMs > 0.01f ? 1000f / avgMs : 0f,
                P95FrameMs = p95,
                P99FrameMs = p99,
                OnePercentLowFps = p99 > 0.01f ? 1000f / p99 : 0f,
                MaxFrameMs = maxMs,
                HasDrawCalls = _latestCounters.HasDrawCalls,
                AvgDrawCalls = (float)(_benchDrawCallsSum / n),
                HasSetPass = _latestCounters.HasSetPass,
                AvgSetPass = (float)(_benchSetPassSum / n),
                HasShadowCasters = _latestCounters.HasShadowCasters,
                AvgShadowCasters = (float)(_benchShadowCastersSum / n),
                HasTriangles = _latestCounters.HasTriangles,
                AvgTriangles = (float)(_benchTrisSum / n),
                HasGcAlloc = _latestCounters.HasGcAlloc,
                AvgGcAllocKb = (float)(_benchGcKbSum / n),
                HasMainThread = _latestCounters.HasMainThread,
                AvgMainThreadMs = (float)(_benchMainMsSum / n),
                HasRenderThread = _latestCounters.HasRenderThread,
                AvgRenderThreadMs = (float)(_benchRenderMsSum / n),
                TotalLights = _benchSceneSnap.TotalLights,
                ShadowLights = _benchSceneSnap.ShadowLights,
                ShadowPointLights = _benchSceneSnap.ShadowPointLights,
                EstimatedShadowPasses = _benchSceneSnap.EstimatedShadowPasses,
                NearbyShadowLights = _benchSceneSnap.NearbyShadowLights,
                ActiveRacks = _benchSceneSnap.ActiveRacks,
                NearbyRacks = _benchSceneSnap.NearbyRacks,
                MsrShadowCasters = _benchSceneSnap.MsrShadowCasters,
                MsrShadowSubmeshes = _benchSceneSnap.MsrShadowSubmeshes,
                MsrShadowTris = _benchSceneSnap.MsrShadowTris,
                MsrVisibleSubmeshes = _benchSceneSnap.MsrVisibleSubmeshes,
                MsrVisibleTris = _benchSceneSnap.MsrVisibleTris,
                MsrLedSubmeshes = _benchSceneSnap.MsrLedSubmeshes,
                MsrCatRacksVisSub = _benchSceneSnap.CatRacks.VisibleSubmeshes,
                MsrCatUnitsVisSub = _benchSceneSnap.CatMountedUnits.VisibleSubmeshes,
                MsrCatBladesVisSub = _benchSceneSnap.CatBlades.VisibleSubmeshes,
                MsrCatPartsVisSub = _benchSceneSnap.CatSlottedParts.VisibleSubmeshes,
                MsrVisibleNameplates = _benchSceneSnap.MsrVisibleNameplates,
                MsrTotalNameplates = _benchSceneSnap.MsrTotalNameplates,
                VSyncCount = _benchSceneSnap.VSyncCount,
                QualityName = _benchSceneSnap.QualityName
            };

            LogBenchmarkResult(_lastRun, _previousRun);
        }

        private static void LogBenchmarkResult(MsrBenchmarkResult cur, MsrBenchmarkResult prev)
        {
            if (ModularServerRackPlugin.Log == null) return;

            var sb = new StringBuilder(512);
            sb.Append($"[ModularServerRack 5sBench #{cur.RunIndex}] \"{cur.Label}\" ");
            sb.Append($"Frames={cur.FrameCount} ({cur.DurationSec:F2}s) | ");
            sb.Append($"FPS={cur.AvgFps:F1} (1%Low={cur.OnePercentLowFps:F1}) ");
            sb.Append($"FrameMs[avg={cur.AvgFrameMs:F2} p95={cur.P95FrameMs:F2} p99={cur.P99FrameMs:F2} max={cur.MaxFrameMs:F2}] | ");
            sb.Append($"Lights[tot={cur.TotalLights} shadow={cur.ShadowLights} nearby20m={cur.NearbyShadowLights} pt={cur.ShadowPointLights} estPasses={cur.EstimatedShadowPasses}] | ");
            sb.Append($"MSR[racks={cur.ActiveRacks}({cur.NearbyRacks} near) shadowCasters={cur.MsrShadowCasters} shadowSub={cur.MsrShadowSubmeshes} shadowTris={cur.MsrShadowTris:N0} visSub={cur.MsrVisibleSubmeshes}(R={cur.MsrCatRacksVisSub} U={cur.MsrCatUnitsVisSub} B={cur.MsrCatBladesVisSub} P={cur.MsrCatPartsVisSub} led={cur.MsrLedSubmeshes}) visTris={cur.MsrVisibleTris:N0} labels={cur.MsrVisibleNameplates}/{cur.MsrTotalNameplates}]");

            if (cur.HasDrawCalls || cur.HasSetPass || cur.HasShadowCasters || cur.HasTriangles || cur.HasGcAlloc || cur.HasMainThread || cur.HasRenderThread)
            {
                sb.Append(" | Engine[");
                bool first = true;
                void AppendSep() { if (!first) sb.Append(' '); first = false; }
                if (cur.HasDrawCalls)     { AppendSep(); sb.Append($"draws={cur.AvgDrawCalls:F0}"); }
                if (cur.HasSetPass)       { AppendSep(); sb.Append($"setPass={cur.AvgSetPass:F0}"); }
                if (cur.HasShadowCasters) { AppendSep(); sb.Append($"shCast={cur.AvgShadowCasters:F0}"); }
                if (cur.HasTriangles)     { AppendSep(); sb.Append($"tris={cur.AvgTriangles:N0}"); }
                if (cur.HasGcAlloc)       { AppendSep(); sb.Append($"gc={cur.AvgGcAllocKb:F1}KB/f"); }
                if (cur.HasMainThread)    { AppendSep(); sb.Append($"main={cur.AvgMainThreadMs:F2}ms"); }
                if (cur.HasRenderThread)  { AppendSep(); sb.Append($"render={cur.AvgRenderThreadMs:F2}ms"); }
                sb.Append(']');
            }

            sb.Append($" | Quality={cur.QualityName} VSync={cur.VSyncCount}");
            ModularServerRackPlugin.Log.LogInfo(sb.ToString());

            if (prev.Valid)
            {
                float dMs = cur.AvgFrameMs - prev.AvgFrameMs;
                float dP99 = cur.P99FrameMs - prev.P99FrameMs;
                float dFps = cur.AvgFps - prev.AvgFps;
                float pct = prev.AvgFrameMs > 0.01f ? (dMs / prev.AvgFrameMs) * 100f : 0f;
                ModularServerRackPlugin.Log.LogInfo(
                    $"[ModularServerRack 5sBench Delta #{prev.RunIndex}->#{cur.RunIndex}] " +
                    $"AvgMs={dMs:+0.00;-0.00;0.00}ms ({pct:+0.0;-0.0;0.0}%) | " +
                    $"P99Ms={dP99:+0.00;-0.00;0.00}ms | FPS={dFps:+0.0;-0.0;0.0} | " +
                    $"ShadowLights={cur.ShadowLights - prev.ShadowLights:+0;-0;0} | " +
                    $"EstPasses={cur.EstimatedShadowPasses - prev.EstimatedShadowPasses:+0;-0;0} | " +
                    $"MsrShadowTris={cur.MsrShadowTris - prev.MsrShadowTris:+#,0;-#,0;0}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ScanSceneNow()
        {
            if (MsrUiRuntime.IsPreviewMode) return;

            var snap = new MsrSceneRenderSnapshot
            {
                HasData = true,
                ScanTime = Time.unscaledTime,
                VSyncCount = QualitySettings.vSyncCount,
                TargetFrameRate = Application.targetFrameRate,
                ShadowCascades = QualitySettings.shadowCascades,
                ShadowResolutionName = QualitySettings.shadowResolution.ToString()
            };

            string[] qNames = QualitySettings.names;
            int qIdx = QualitySettings.GetQualityLevel();
            snap.QualityName = (qNames != null && qIdx >= 0 && qIdx < qNames.Length) ? qNames[qIdx] : $"Q{qIdx}";

            Camera cam = Camera.main;
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            bool hasCam = cam != null;

            // 1. Active Scene Lights
            Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>(includeInactive: false);
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l == null || !l.enabled || l.intensity <= 0.001f) continue;
                snap.TotalLights++;

                if (l.shadows != LightShadows.None)
                {
                    snap.ShadowLights++;
                    if (l.type == LightType.Point)
                    {
                        snap.ShadowPointLights++;
                        snap.EstimatedShadowPasses += 6;
                    }
                    else if (l.type == LightType.Spot)
                    {
                        snap.ShadowSpotLights++;
                        snap.EstimatedShadowPasses += 1;
                    }
                    else if (l.type == LightType.Directional)
                    {
                        snap.ShadowDirLights++;
                        snap.EstimatedShadowPasses += Math.Max(1, snap.ShadowCascades);
                    }

                    if (hasCam)
                    {
                        if (l.type == LightType.Directional ||
                            (l.transform.position - camPos).sqrMagnitude <= 400f) // 20m
                        {
                            snap.NearbyShadowLights++;
                        }
                    }
                }
            }

            // 2. ModularServerRack 3D Footprint (Racks + Mounted Units + Blades + SSDs/Modules + Workbenches)
            VisitedRendererIds.Clear();

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                snap.ActiveRacks++;
                if (hasCam && (rack.transform.position - camPos).sqrMagnitude <= 625f) // 25m
                    snap.NearbyRacks++;

                TallyRenderersUnder(rack.gameObject, ref snap, isWorkbench: false);

                if (rack.RailBoard != null && rack.RailBoard.Structures != null)
                {
                    var units = rack.RailBoard.Structures;
                    for (int u = 0; u < units.Count; u++)
                    {
                        if (units[u] is MsrRackUnit unit && unit != null && !unit.IsBeingDestroyed && !unit.IsCursor)
                            TallyRenderersUnder(unit.gameObject, ref snap, isWorkbench: false);
                    }
                }
            }

            MsrWorkbench[] wbs = UnityEngine.Object.FindObjectsOfType<MsrWorkbench>(includeInactive: false);
            for (int i = 0; i < wbs.Length; i++)
            {
                if (wbs[i] != null && !wbs[i].IsCursor)
                {
                    snap.Workbenches++;
                    TallyRenderersUnder(wbs[i].gameObject, ref snap, isWorkbench: true);
                }
            }

            MsrBladeWorkbench[] bwbs = UnityEngine.Object.FindObjectsOfType<MsrBladeWorkbench>(includeInactive: false);
            for (int i = 0; i < bwbs.Length; i++)
            {
                if (bwbs[i] != null && !bwbs[i].IsCursor)
                {
                    snap.Workbenches++;
                    TallyRenderersUnder(bwbs[i].gameObject, ref snap, isWorkbench: true);
                }
            }

            _sceneSnap = snap;
        }

        private static void TallyRenderersUnder(GameObject root, ref MsrSceneRenderSnapshot snap, bool isWorkbench)
        {
            if (root == null) return;
            RendererScratch.Clear();
            root.GetComponentsInChildren(includeInactive: true, RendererScratch);

            for (int i = 0; i < RendererScratch.Count; i++)
            {
                MeshRenderer mr = RendererScratch[i];
                if (mr == null) continue;
                int id = mr.GetInstanceID();
                if (!VisitedRendererIds.Add(id)) continue;

                bool isText = mr.GetComponent<TextMesh>() != null;
                if (isText)
                {
                    snap.MsrTotalNameplates++;
                    if (mr.enabled && mr.gameObject.activeInHierarchy)
                        snap.MsrVisibleNameplates++;
                    continue;
                }

                if (!mr.enabled || !mr.gameObject.activeInHierarchy)
                    continue;

                snap.MsrRenderers++;

                MeshFilter mf = mr.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                int subCount = mesh != null ? mesh.subMeshCount : 0;
                int triCount = 0;
                if (mesh != null)
                {
                    for (int s = 0; s < subCount; s++)
                        triCount += (int)(mesh.GetIndexCount(s) / 3u);
                }

                if (mr.gameObject.name == "DynamicLeds")
                {
                    snap.MsrLedRenderers++;
                    snap.MsrLedSubmeshes += subCount;
                    snap.MsrLedTris += triCount;
                }

                bool castsShadows = mr.shadowCastingMode != ShadowCastingMode.Off;
                bool visibleInMain = mr.shadowCastingMode != ShadowCastingMode.ShadowsOnly;

                if (visibleInMain)
                {
                    snap.MsrVisibleSubmeshes += subCount;
                    snap.MsrVisibleTris += triCount;
                }
                if (castsShadows)
                {
                    snap.MsrShadowCasters++;
                    snap.MsrShadowSubmeshes += subCount;
                    snap.MsrShadowTris += triCount;
                }

                // Classify owner category for the breakdown table
                if (isWorkbench)
                {
                    AccumCategory(ref snap.CatWorkbenches, castsShadows, visibleInMain, subCount, triCount);
                }
                else if (mr.GetComponentInParent<MsrComputeBladeItem>() != null)
                {
                    AccumCategory(ref snap.CatBlades, castsShadows, visibleInMain, subCount, triCount);
                }
                else if (mr.GetComponentInParent<MsrComponentItem>() != null)
                {
                    AccumCategory(ref snap.CatSlottedParts, castsShadows, visibleInMain, subCount, triCount);
                }
                else if (mr.GetComponentInParent<MsrRackUnit>() != null)
                {
                    AccumCategory(ref snap.CatMountedUnits, castsShadows, visibleInMain, subCount, triCount);
                }
                else
                {
                    AccumCategory(ref snap.CatRacks, castsShadows, visibleInMain, subCount, triCount);
                }
            }
        }

        private static void AccumCategory(
            ref MsrRenderCategoryStats cat,
            bool castsShadows,
            bool visibleInMain,
            int subCount,
            int triCount)
        {
            cat.Renderers++;
            if (visibleInMain)
            {
                cat.VisibleSubmeshes += subCount;
                cat.VisibleTris += triCount;
            }
            if (castsShadows)
            {
                cat.ShadowCasters++;
                cat.ShadowSubmeshes += subCount;
                cat.ShadowTris += triCount;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void EnsureRecordersStarted()
        {
            if (_recordersStarted) return;
            _recordersStarted = true;

            _recDrawCalls     = TryStartRecorder(ProfilerCategory.Render,   "Draw Calls Count");
            _recSetPass       = TryStartRecorder(ProfilerCategory.Render,   "SetPass Calls Count");
            _recShadowCasters = TryStartRecorder(ProfilerCategory.Render,   "Shadow Casters Count");
            _recTriangles     = TryStartRecorder(ProfilerCategory.Render,   "Triangles Count");
            _recVertices      = TryStartRecorder(ProfilerCategory.Render,   "Vertices Count");
            _recGcAlloc       = TryStartRecorder(ProfilerCategory.Memory,   "GC Allocated In Frame");
            _recMainThread    = TryStartRecorder(ProfilerCategory.Internal, "Main Thread");
            _recRenderThread  = TryStartRecorder(ProfilerCategory.Render,   "Render Thread");
            if (!_recRenderThread.Valid)
            {
                DisposeOne(ref _recRenderThread);
                _recRenderThread = TryStartRecorder(ProfilerCategory.Internal, "Render Thread");
            }
        }

        private static ProfilerRecorder TryStartRecorder(ProfilerCategory cat, string statName)
        {
            try
            {
                ProfilerRecorder rec = ProfilerRecorder.StartNew(cat, statName, 1);
                if (!rec.Valid)
                    rec.Dispose();
                return rec;
            }
            catch
            {
                return default;
            }
        }

        private static void SampleEngineCounters()
        {
            var c = default(MsrEngineCountersSnapshot);

            if (_recDrawCalls.Valid)     { c.HasDrawCalls = true;     c.DrawCalls     = _recDrawCalls.LastValue; }
            if (_recSetPass.Valid)       { c.HasSetPass = true;       c.SetPassCalls  = _recSetPass.LastValue; }
            if (_recShadowCasters.Valid) { c.HasShadowCasters = true; c.ShadowCasters = _recShadowCasters.LastValue; }
            if (_recTriangles.Valid)     { c.HasTriangles = true;     c.Triangles     = _recTriangles.LastValue; }
            if (_recVertices.Valid)      { c.HasVertices = true;      c.Vertices      = _recVertices.LastValue; }
            if (_recGcAlloc.Valid)       { c.HasGcAlloc = true;       c.GcAllocKb     = _recGcAlloc.LastValue / 1024f; }
            if (_recMainThread.Valid)    { c.HasMainThread = true;    c.MainThreadMs  = _recMainThread.LastValue * 1e-6f; }
            if (_recRenderThread.Valid)  { c.HasRenderThread = true;  c.RenderThreadMs = _recRenderThread.LastValue * 1e-6f; }

            _latestCounters = c;
        }

        public static void DisposeRecorders()
        {
            if (!_recordersStarted) return;
            _recordersStarted = false;
            DisposeOne(ref _recDrawCalls);
            DisposeOne(ref _recSetPass);
            DisposeOne(ref _recShadowCasters);
            DisposeOne(ref _recTriangles);
            DisposeOne(ref _recVertices);
            DisposeOne(ref _recGcAlloc);
            DisposeOne(ref _recMainThread);
            DisposeOne(ref _recRenderThread);
            _latestCounters = default;
        }

        private static void DisposeOne(ref ProfilerRecorder rec)
        {
            try
            {
                if (rec.Valid) rec.Dispose();
            }
            catch { }
            rec = default;
        }

        public static string FormatShortSummary()
        {
            if (!_sceneSnap.HasData)
                return $"Frame[fps={AvgFps:F1} avg={AvgFrameMs:F2}ms p99={P99FrameMs:F2}ms]";

            return $"Frame[fps={AvgFps:F1} avg={AvgFrameMs:F2}ms p99={P99FrameMs:F2}ms] " +
                   $"Lights[tot={_sceneSnap.TotalLights} sh={_sceneSnap.ShadowLights} near={_sceneSnap.NearbyShadowLights} passes={_sceneSnap.EstimatedShadowPasses}] " +
                   $"MSR3D[shCast={_sceneSnap.MsrShadowCasters} shSub={_sceneSnap.MsrShadowSubmeshes} shTris={_sceneSnap.MsrShadowTris:N0} labels={_sceneSnap.MsrVisibleNameplates}/{_sceneSnap.MsrTotalNameplates}]";
        }
    }
}
