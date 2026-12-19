using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Detachable floating Performance Diagnostics monitor (gated behind <see cref="MsrConfig.EnablePerfDiagnostics"/>).
    /// Displays live rolling ms plots, per-phase hypervisor / audio / atmo / UI timings (Avg, P95, Max),
    /// managed GC allocation pressure, HarmonyX cross-mod patch audit, and one-click BepInEx log dumps.
    /// </summary>
    internal sealed class MsrPerfPopupWindow : IMsrPopupWindow
    {
        private struct HarmonyAuditRow
        {
            public string TargetName;
            public string OurHooks;
            public string OtherOwners;
            public bool HasForeignOverlap;
        }

        private bool _isOpen;
        private int _focusVersion;
        private bool _auditCollapsed = true;
        private bool _auditScanned;
        private int _auditOverlapCount;
        private readonly List<HarmonyAuditRow> _auditRows = new List<HarmonyAuditRow>(32);
        private MsrTimedBanner _feedback;

        public string WindowId => "MsrPerfDiagnosticsPopup";
        public bool IsOpen => _isOpen && MsrPerfProfiler.Enabled;
        public int FocusVersion => _focusVersion;

        public void Open()
        {
            _isOpen = true;
            _focusVersion++;
        }

        public void Close() => _isOpen = false;

        public void Toggle()
        {
            _isOpen = !_isOpen;
            if (_isOpen) _focusVersion++;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || !MsrPerfProfiler.Enabled) return;

            float maxW = MsrUiRuntime.ScreenWidth * 0.85f;
            float maxH = MsrUiRuntime.ScreenHeight * 0.88f;
            float initW = Mathf.Clamp(MsrUiRuntime.ScreenWidth * 0.44f, 640f, Mathf.Min(820f, maxW));
            float initH = Mathf.Clamp(MsrUiRuntime.ScreenHeight * 0.64f, 520f, Mathf.Min(720f, maxH));

            ImGui.SetNextWindowSize(new Vector2(initW, initH), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowPos(
                new Vector2(Mathf.Max(20f, MsrUiRuntime.ScreenWidth - initW - 28f), 64f),
                ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSizeConstraints(new Vector2(540f, 440f), new Vector2(maxW, maxH));

            bool keepOpen = _isOpen;
            if (ImGui.Begin("Performance Diagnostics  —  Modular Server Rack###MsrPerfDiagnosticsPopup", ref keepOpen, ImGuiWindowFlags.NoSavedSettings))
            {
                if (!keepOpen)
                {
                    _isOpen = false;
                    ImGui.End();
                    return;
                }

                // 1. Scale Summary Badges + Right Controls
                MsrImGuiWidgets.Badge($"RACKS {MsrPerfProfiler.LastRackCount}", MsrImGuiStyle.AccentCyan);
                ImGui.SameLine();
                MsrImGuiWidgets.Badge($"SRV {MsrPerfProfiler.LastComputeCount}C / {MsrPerfProfiler.LastStorageCount}S", MsrImGuiStyle.UnitCompute);
                ImGui.SameLine();
                MsrImGuiWidgets.Badge($"CON {MsrPerfProfiler.LastContractCount}", MsrImGuiStyle.AccentOrange);
                ImGui.SameLine();
                MsrImGuiWidgets.Badge($"VMs {MsrPerfProfiler.LastVmCount}+{MsrPerfProfiler.LastRdVmCount}RD", MsrImGuiStyle.StatusOk);

                float sp = ImGui.GetStyle().ItemSpacing.x;
                float rightW = MsrImGuiWidgets.MeasureButtonWidth("3D HUD") + sp +
                               MsrImGuiWidgets.MeasureButtonWidth("UI Kit") + sp +
                               MsrImGuiWidgets.MeasureButtonWidth("Log Now") + sp +
                               MsrImGuiWidgets.MeasureButtonWidth("Reset") + sp +
                               MsrImGuiWidgets.MeasureButtonWidth("Close") + 4f;
                if (ImGui.GetContentRegionAvail().x >= rightW + 12f)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW, minGap: 6f);
                }

                if (MsrImGuiWidgets.Button("3D HUD##PerfWalkHud", MsrRenderPerfMonitor.ShowWalkAroundHud ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                {
                    MsrRenderPerfMonitor.ShowWalkAroundHud = !MsrRenderPerfMonitor.ShowWalkAroundHud;
                    if (MsrRenderPerfMonitor.ShowWalkAroundHud)
                    {
                        MsrRenderPerfMonitor.ScanSceneNow();
                        _feedback.Show("3D Perf HUD enabled — close Console, face your racks & press F8 for a clean 5s capture.", 5f, MsrImGuiStyle.AccentCyan);
                    }
                }
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Toggle compact click-through 3D Perf HUD so you can close the Console and press F8 to benchmark lights ON vs OFF.");
                ImGui.SameLine();

                // Developer UI Kit gallery (design tokens + every shared component, for in-game font checks)
                if (MsrImGuiWidgets.Button("UI Kit##PerfUiKit", ctx.ComponentGallery.IsOpen ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                    ctx.ComponentGallery.Toggle();
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Open the UI Kit gallery: design tokens, text roles, scaled-number test and all shared components.");
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Log Now##PerfLogNow", MsrImGuiStyle.TonePrimary))
                {
                    MsrPerfProfiler.LogSummaryNow("PerfSnapshot");
                    _feedback.Show("Logged perf summary to BepInEx/LogOutput.log.", 4f, MsrImGuiStyle.StatusOk);
                }
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Reset##PerfReset", MsrImGuiStyle.ToneDark))
                {
                    MsrPerfProfiler.ResetAll();
                    _feedback.Show("Reset rolling perf windows & GC deltas.", 3.5f, MsrImGuiStyle.AccentCyan);
                }
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Close##PerfClose", MsrImGuiStyle.ToneDark))
                    _isOpen = false;

                _feedback.Draw(spacingBefore: true);

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                // 2. Dual Rolling Latency Plots (Sim 0.5 s Tick | Per-Frame UI + Audio)
                float availW = ImGui.GetContentRegionAvail().x;
                float halfW = Mathf.Max(220f, Mathf.Floor((availW - sp) * 0.5f));
                const float plotH = 92f;

                if (ImGui.BeginChild("##PerfChartLeft", new Vector2(halfW, plotH + 40f), false))
                {
                    float simHi = Mathf.Max(4.5f, MsrPerfProfiler.SimTickMsSeries.Max * 1.25f);
                    MsrImGuiCharts.TimeSeriesPlot(
                        "PerfSimPlot",
                        "0.5 s Simulation Tick (4 ms Warn)",
                        plotH,
                        0f,
                        simHi,
                        " ms",
                        warnThreshold: 4.0f,
                        new MsrChartSeriesSpec("Sim Tick", MsrPerfProfiler.SimTickMsSeries, MsrImGuiStyle.AccentOrange));
                }
                ImGui.EndChild();

                ImGui.SameLine();

                if (ImGui.BeginChild("##PerfChartRight", new Vector2(0f, plotH + 40f), false))
                {
                    float uiHi = Mathf.Max(2.5f, Mathf.Max(MsrPerfProfiler.ConsoleUiMsSeries.Max, MsrPerfProfiler.AudioMsSeries.Max) * 1.25f);
                    MsrImGuiCharts.TimeSeriesPlot(
                        "PerfUiAudPlot",
                        "Per-Frame Console UI & Audio (2 ms Warn)",
                        plotH,
                        0f,
                        uiHi,
                        " ms",
                        warnThreshold: 2.0f,
                        new MsrChartSeriesSpec("Console UI", MsrPerfProfiler.ConsoleUiMsSeries, MsrImGuiStyle.AccentCyan),
                        new MsrChartSeriesSpec("3D Audio", MsrPerfProfiler.AudioMsSeries, MsrImGuiStyle.StatusOk));
                }
                ImGui.EndChild();

                // 3. Per-Section Timing Breakdown Table (60-sample rolling Avg / P95 / Max)
                MsrImGuiWidgets.SectionHeader(
                    "HOT-PATH TIMING BREAKDOWN (60-SAMPLE ROLLING)",
                    $"Ticks measured: {MsrPerfProfiler.TotalSimTicks}  ·  Atmo batch: {MsrPerfProfiler.LastAtmoRackTicks} rack(s)",
                    MsrImGuiStyle.AccentCyan);
                ImGui.Spacing();

                MsrPerfSectionSnapshot simTotal = MsrPerfProfiler.GetSnapshot(MsrPerfSection.SimTotal);
                ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                           ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

                if (ImGui.BeginTable("##PerfSectionsTbl", 6, tblFlags))
                {
                    ImGui.TableSetupColumn("Subsystem", ImGuiTableColumnFlags.WidthStretch, 1.55f);
                    ImGui.TableSetupColumn("Cadence / Share", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                    ImGui.TableSetupColumn("Last", ImGuiTableColumnFlags.WidthFixed, 78f);
                    ImGui.TableSetupColumn("Avg", ImGuiTableColumnFlags.WidthFixed, 78f);
                    ImGui.TableSetupColumn("P95", ImGuiTableColumnFlags.WidthFixed, 78f);
                    ImGui.TableSetupColumn("Max", ImGuiTableColumnFlags.WidthFixed, 78f);
                    ImGui.TableHeadersRow();

                    float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 6f);
                    for (int i = 0; i < (int)MsrPerfSection.Count; i++)
                    {
                        MsrPerfSection sec = (MsrPerfSection)i;
                        MsrPerfSectionSnapshot s = MsrPerfProfiler.GetSnapshot(sec);

                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                        ImGui.TableSetColumnIndex(0);
                        MsrImGuiWidgets.TextEllipsis(
                            s.IsSimSubPhase ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextPrimary,
                            s.Label);

                        ImGui.TableSetColumnIndex(1);
                        string cadTxt = s.IsSimSubPhase && simTotal.AvgMs > 0.0005f
                            ? $"{(s.AvgMs / simTotal.AvgMs) * 100f:F0}% of tick"
                            : s.Cadence;
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, cadTxt);

                        string fmt = sec == MsrPerfSection.RackAudio ? "F3" : "F2";
                        Vector4 avgCol = GetBudgetColor(sec, s.AvgMs);
                        Vector4 p95Col = GetBudgetColor(sec, s.P95Ms);

                        ImGui.TableSetColumnIndex(2);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, s.Samples > 0 ? $"{s.LastMs.ToString(fmt)} ms" : "—");

                        ImGui.TableSetColumnIndex(3);
                        MsrImGuiWidgets.TextColored(s.Samples > 0 ? avgCol : MsrImGuiStyle.TextMuted, s.Samples > 0 ? $"{s.AvgMs.ToString(fmt)} ms" : "—");

                        ImGui.TableSetColumnIndex(4);
                        MsrImGuiWidgets.TextColored(s.Samples > 0 ? p95Col : MsrImGuiStyle.TextMuted, s.Samples > 0 ? $"{s.P95Ms.ToString(fmt)} ms" : "—");

                        ImGui.TableSetColumnIndex(5);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, s.Samples > 0 ? $"{s.MaxMs.ToString(fmt)} ms" : "—");
                    }

                    ImGui.EndTable();
                }

                ImGui.Spacing();

                // 4. Managed Memory & GC Allocation Pressure Card
                Vector4 gcStripe = MsrPerfProfiler.AvgTickAllocKb > 128f ? MsrImGuiStyle.StatusErr
                                 : MsrPerfProfiler.AvgTickAllocKb > 48f ? MsrImGuiStyle.StatusWarn
                                 : MsrImGuiStyle.StatusOk;
                MsrImGuiWidgets.FramedCard(
                    "PerfGcCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.Border,
                    gcStripe,
                    4f,
                    padR =>
                    {
                        float w = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR);
                        MsrImGuiWidgets.Badge("MANAGED MEMORY & GC", gcStripe);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextPrimary,
                            $"Sim Tick Alloc: {MsrPerfProfiler.AvgTickAllocKb:F1} KB avg  (Last {MsrPerfProfiler.LastTickAllocKb:F1} KB · Peak {MsrPerfProfiler.MaxTickAllocKb:F1} KB)",
                            Mathf.Max(100f, w - MsrImGuiWidgets.MeasureBadgeWidth("MANAGED MEMORY & GC") - 14f));

                        string autoStr = MsrConfig.PerfAutoLogSeconds >= 1f
                            ? $"Auto-Log: every {MsrConfig.PerfAutoLogSeconds:F0} s"
                            : "Auto-Log: OFF (set Diagnostics -> PerfAutoLogSeconds in Mod Config)";
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextSecondary,
                            $"Managed Heap: {MsrPerfProfiler.TotalManagedMb:F1} MB  ·  GC Deltas: Gen0={MsrPerfProfiler.Gen0Delta} · Gen1={MsrPerfProfiler.Gen1Delta} · Gen2={MsrPerfProfiler.Gen2Delta}  ·  {autoStr}");
                    });

                ImGui.Spacing();
                DrawRenderAndLightingSection();

                ImGui.Spacing();
                DrawHarmonyPatchAuditSection();
            }

            ImGui.End();
        }

        private void DrawRenderAndLightingSection()
        {
            MsrSceneRenderSnapshot s = MsrRenderPerfMonitor.SceneSnapshot;
            MsrEngineCountersSnapshot c = MsrRenderPerfMonitor.LatestCounters;

            Vector4 stripe = MsrRenderPerfMonitor.AvgFrameMs > 20f ? MsrImGuiStyle.StatusErr
                           : MsrRenderPerfMonitor.AvgFrameMs > 12f ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.AccentCyan;

            MsrImGuiWidgets.FramedCard(
                "PerfRenderLightsCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                stripe,
                4f,
                padR =>
                {
                    float w = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR);
                    MsrImGuiWidgets.Badge("3D RENDERING, LIGHTS & SHADOWS", stripe);
                    ImGui.SameLine();

                    if (MsrUiRuntime.IsPreviewMode)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Live 3D scene counters run in-game.");
                        return;
                    }

                    string fpsText = $"{MsrRenderPerfMonitor.AvgFps:F1} FPS  ({MsrRenderPerfMonitor.AvgFrameMs:F2} ms avg · P95 {MsrRenderPerfMonitor.P95FrameMs:F2} · 1% {MsrRenderPerfMonitor.OnePercentLowFps:F0} FPS)";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, fpsText, Mathf.Max(120f, w - 260f));

                    // Action buttons: 5s Benchmark + Rescan
                    string benchLabel = MsrRenderPerfMonitor.IsBenchmarkWarmup
                        ? $"Warmup {MsrRenderPerfMonitor.BenchmarkRemainingSec:F1}s... (Cancel)##PerfBenchBtn"
                        : MsrRenderPerfMonitor.IsBenchmarkRecording
                            ? $"Recording {MsrRenderPerfMonitor.BenchmarkRemainingSec:F1}s... (Cancel)##PerfBenchBtn"
                            : "Start 5s Benchmark##PerfBenchBtn";
                    if (MsrImGuiWidgets.Button(benchLabel, MsrRenderPerfMonitor.IsBenchmarkIdle ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneOrange))
                    {
                        if (MsrRenderPerfMonitor.IsBenchmarkIdle)
                        {
                            MsrRenderPerfMonitor.StartBenchmark();
                            _feedback.Show("Starting 5s benchmark (1.5s warmup) — hold camera still or enable 3D HUD & close Console.", 4f, MsrImGuiStyle.AccentCyan);
                        }
                        else
                        {
                            MsrRenderPerfMonitor.CancelBenchmark();
                        }
                    }
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Rescan Scene##PerfRescan3D", MsrImGuiStyle.ToneDark))
                        MsrRenderPerfMonitor.ScanSceneNow();
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Tip: enable 3D HUD, close Console, press F8 for zero-UI captures.");

                    if (s.HasData)
                    {
                        if (s.VSyncCount > 0)
                        {
                            MsrImGuiWidgets.TextColored(
                                MsrImGuiStyle.StatusWarn,
                                $"VSync = {s.VSyncCount} (Quality: {s.QualityName}) — disable VSync/FPS cap temporarily so GPU gains aren't capped.");
                        }
                        else
                        {
                            MsrImGuiWidgets.TextColored(
                                MsrImGuiStyle.TextMuted,
                                $"Quality: {s.QualityName} · ShadowRes: {s.ShadowResolutionName} · Cascades: {s.ShadowCascades} · VSync: OFF");
                        }

                        MsrImGuiWidgets.TextColored(
                            s.ShadowPointLights >= 4 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextPrimary,
                            $"Active Scene Lights: {s.TotalLights} total · {s.ShadowLights} shadow-casting ({s.NearbyShadowLights} within 20m) — {s.ShadowPointLights} Point (×6) + {s.ShadowSpotLights} Spot + {s.ShadowDirLights} Dir (×{s.ShadowCascades}) ≈ {s.EstimatedShadowPasses} shadow passes/frame");

                        if (c.HasDrawCalls || c.HasSetPass || c.HasShadowCasters || c.HasTriangles || c.HasGcAlloc || c.HasMainThread || c.HasRenderThread)
                        {
                            string eng = "Unity Engine: ";
                            if (c.HasDrawCalls)     eng += $"Draws {c.DrawCalls} · ";
                            if (c.HasSetPass)       eng += $"SetPass {c.SetPassCalls} · ";
                            if (c.HasShadowCasters) eng += $"ShadowCasters {c.ShadowCasters} · ";
                            if (c.HasTriangles)     eng += $"Tris {c.Triangles:N0} · ";
                            if (c.HasGcAlloc)       eng += $"GC {c.GcAllocKb:F1} KB/f · ";
                            if (c.HasMainThread)    eng += $"Main {c.MainThreadMs:F2}ms · ";
                            if (c.HasRenderThread)  eng += $"Render {c.RenderThreadMs:F2}ms · ";
                            if (eng.EndsWith(" · ")) eng = eng.Substring(0, eng.Length - 3);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, eng);
                        }
                        else
                        {
                            MsrImGuiWidgets.TextColored(
                                MsrImGuiStyle.TextMuted,
                                "Unity ProfilerRecorder render counters not exposed in this player build — using Frame ms + live scene breakdown below.");
                        }

                        ImGui.Spacing();

                        // MSR Shadow & Geometry Breakdown Table
                        ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                                   ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
                        if (ImGui.BeginTable("##PerfMsr3dTbl", 6, tblFlags))
                        {
                            ImGui.TableSetupColumn("MSR Category", ImGuiTableColumnFlags.WidthStretch, 1.40f);
                            ImGui.TableSetupColumn("Renderers", ImGuiTableColumnFlags.WidthFixed, 72f);
                            ImGui.TableSetupColumn("Vis. Submesh", ImGuiTableColumnFlags.WidthFixed, 88f);
                            ImGui.TableSetupColumn("Sh. Casters", ImGuiTableColumnFlags.WidthFixed, 82f);
                            ImGui.TableSetupColumn("Sh. Submesh", ImGuiTableColumnFlags.WidthFixed, 88f);
                            ImGui.TableSetupColumn("Shadow Tris", ImGuiTableColumnFlags.WidthFixed, 96f);
                            ImGui.TableHeadersRow();

                            float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 5f);
                            DrawCategoryRow($"12U Racks ({s.ActiveRacks} tot / {s.NearbyRacks} near)", s.CatRacks, rowH, false);
                            DrawCategoryRow("Mounted Units (1U/2U/4U)", s.CatMountedUnits, rowH, false);
                            DrawCategoryRow("Seated Blades (S1/G1/H2)", s.CatBlades, rowH, false);
                            DrawCategoryRow("Slotted SSDs & Net Modules", s.CatSlottedParts, rowH, false);
                            DrawCategoryRow($"Workbenches ({s.Workbenches})", s.CatWorkbenches, rowH, false);

                            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
                            ImGui.TableSetColumnIndex(0); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "  ↳ DynamicLeds (subset above)");
                            ImGui.TableSetColumnIndex(1); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, s.MsrLedRenderers.ToString());
                            ImGui.TableSetColumnIndex(2); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, s.MsrLedSubmeshes.ToString());
                            ImGui.TableSetColumnIndex(3); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "0");
                            ImGui.TableSetColumnIndex(4); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "0");
                            ImGui.TableSetColumnIndex(5); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"{s.MsrLedTris:N0} vis");

                            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
                            ImGui.TableSetColumnIndex(0); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "3D TextMesh Nameplates");
                            ImGui.TableSetColumnIndex(1); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{s.MsrVisibleNameplates}/{s.MsrTotalNameplates}");
                            ImGui.TableSetColumnIndex(2); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, s.MsrVisibleNameplates.ToString());
                            ImGui.TableSetColumnIndex(3); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "0");
                            ImGui.TableSetColumnIndex(4); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "0");
                            ImGui.TableSetColumnIndex(5); MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Cutout PBR");

                            var totalCat = new MsrRenderCategoryStats
                            {
                                Renderers = s.MsrRenderers,
                                VisibleSubmeshes = s.MsrVisibleSubmeshes,
                                VisibleTris = s.MsrVisibleTris,
                                ShadowCasters = s.MsrShadowCasters,
                                ShadowSubmeshes = s.MsrShadowSubmeshes,
                                ShadowTris = s.MsrShadowTris
                            };
                            DrawCategoryRow("TOTAL MSR MESHES", totalCat, rowH, true);

                            ImGui.EndTable();
                        }
                    }

                    // Benchmark Run 1 vs Run 2 Comparison
                    MsrBenchmarkResult last = MsrRenderPerfMonitor.LastRun;
                    MsrBenchmarkResult prev = MsrRenderPerfMonitor.PreviousRun;
                    if (last.Valid)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextPrimary,
                            $"Last Bench #{last.RunIndex} ({last.FrameCount} frames): {last.AvgFrameMs:F2} ms avg · P95 {last.P95FrameMs:F2} · 1% Low {last.OnePercentLowFps:F1} FPS · {last.ShadowLights} shadow lights ({last.EstimatedShadowPasses} passes)");
                        if (prev.Valid)
                        {
                            float dMs = last.AvgFrameMs - prev.AvgFrameMs;
                            float dP99 = last.P99FrameMs - prev.P99FrameMs;
                            float pct = prev.AvgFrameMs > 0.01f ? (dMs / prev.AvgFrameMs) * 100f : 0f;
                            Vector4 dCol = dMs < -0.25f ? MsrImGuiStyle.StatusOk
                                         : dMs > 0.25f  ? MsrImGuiStyle.StatusErr
                                         : MsrImGuiStyle.TextSecondary;
                            MsrImGuiWidgets.TextColored(
                                dCol,
                                $"Delta #{prev.RunIndex} → #{last.RunIndex}: Avg {dMs:+0.00;-0.00;0.00} ms ({pct:+0.0;-0.0;0.0}%) · P99 {dP99:+0.00;-0.00;0.00} ms · Shadow Lights {last.ShadowLights - prev.ShadowLights:+0;-0;0} · MSR ShTris {last.MsrShadowTris - prev.MsrShadowTris:+#,0;-#,0;0}");
                        }
                    }
                });
        }

        private static void DrawCategoryRow(string label, MsrRenderCategoryStats cat, float rowH, bool boldHighlight)
        {
            Vector4 col = boldHighlight ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary;
            Vector4 valCol = boldHighlight ? MsrImGuiStyle.AccentOrange
                           : cat.ShadowTris >= 50000 ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.TextSecondary;

            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
            ImGui.TableSetColumnIndex(0); MsrImGuiWidgets.TextColored(col, label);
            ImGui.TableSetColumnIndex(1); MsrImGuiWidgets.TextColored(valCol, cat.Renderers.ToString());
            ImGui.TableSetColumnIndex(2); MsrImGuiWidgets.TextColored(valCol, cat.VisibleSubmeshes.ToString());
            ImGui.TableSetColumnIndex(3); MsrImGuiWidgets.TextColored(valCol, cat.ShadowCasters.ToString());
            ImGui.TableSetColumnIndex(4); MsrImGuiWidgets.TextColored(valCol, cat.ShadowSubmeshes.ToString());
            ImGui.TableSetColumnIndex(5); MsrImGuiWidgets.TextColored(valCol, $"{cat.ShadowTris:N0}");
        }

        private void RefreshHarmonyAudit()
        {
            _auditRows.Clear();
            _auditOverlapCount = 0;
            _auditScanned = true;

            Harmony harmony = ModularServerRackPlugin.HarmonyInstance;
            if (harmony == null) return;

            var foreignSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var foreignList = new List<string>(4);

            foreach (MethodBase orig in harmony.GetPatchedMethods())
            {
                if (orig == null) continue;
                Patches info = Harmony.GetPatchInfo(orig);
                if (info == null) continue;

                int ourPre = 0, ourPost = 0, ourOther = 0;
                foreignSet.Clear();
                foreignList.Clear();

                void Tally(IReadOnlyList<Patch> list, int kind)
                {
                    if (list == null) return;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Patch p = list[i];
                        if (p == null) continue;
                        if (string.Equals(p.owner, ModularServerRackPlugin.PluginGuid, StringComparison.OrdinalIgnoreCase))
                        {
                            if (kind == 0) ourPre++;
                            else if (kind == 1) ourPost++;
                            else ourOther++;
                        }
                        else if (!string.IsNullOrEmpty(p.owner) && foreignSet.Add(p.owner))
                        {
                            foreignList.Add(p.owner);
                        }
                    }
                }

                Tally(info.Prefixes, 0);
                Tally(info.Postfixes, 1);
                Tally(info.Transpilers, 2);
                Tally(info.Finalizers, 2);
                Tally(info.ILManipulators, 2);

                string decl = orig.DeclaringType != null ? orig.DeclaringType.Name : "?";
                string hooks = ourOther > 0
                    ? $"{ourPre} Pre / {ourPost} Post / {ourOther} Adv"
                    : $"{ourPre} Pre / {ourPost} Post";
                bool hasOverlap = foreignList.Count > 0;
                if (hasOverlap) _auditOverlapCount++;

                _auditRows.Add(new HarmonyAuditRow
                {
                    TargetName = $"{decl}.{orig.Name}",
                    OurHooks = hooks,
                    OtherOwners = hasOverlap ? string.Join(", ", foreignList) : "—",
                    HasForeignOverlap = hasOverlap
                });
            }

            _auditRows.Sort((a, b) =>
            {
                int ov = b.HasForeignOverlap.CompareTo(a.HasForeignOverlap);
                return ov != 0 ? ov : string.Compare(a.TargetName, b.TargetName, StringComparison.OrdinalIgnoreCase);
            });
        }

        private void DrawHarmonyPatchAuditSection()
        {
            if (!_auditScanned)
                RefreshHarmonyAudit();

            Harmony harmony = ModularServerRackPlugin.HarmonyInstance;
            string summary = harmony == null
                ? "Offline Preview (no live HarmonyX runtime)"
                : $"{ModularServerRackPlugin.PatchClassesOk} classes · {_auditRows.Count} methods · {(_auditOverlapCount > 0 ? $"{_auditOverlapCount} shared with other mods" : "0 mod overlaps")}";
            Vector4 hdrAccent = ModularServerRackPlugin.PatchClassesFailed > 0 ? MsrImGuiStyle.StatusErr
                              : _auditOverlapCount > 0 ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.AccentCyan;

            bool expanded = MsrImGuiWidgets.CollapsibleGroupHeader(
                "PerfHarmonyAuditHdr",
                "HARMONYX PATCH AUDIT & MOD CONFLICT DETECTOR",
                summary,
                hdrAccent,
                ref _auditCollapsed,
                highlightWhenCollapsed: ModularServerRackPlugin.PatchClassesFailed > 0 || _auditOverlapCount > 0);

            if (!expanded) return;

            ImGui.Spacing();
            if (harmony == null)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "HarmonyX runtime audit is active in-game (not attached in offline UiPreview).");
                return;
            }

            if (MsrImGuiWidgets.Button("Rescan Patches##PerfHarmRescan", MsrImGuiStyle.ToneDark))
                RefreshHarmonyAudit();
            ImGui.SameLine();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                $"Registered: {ModularServerRackPlugin.PatchClassesOk} ok / {ModularServerRackPlugin.PatchClassesFailed} failed · Shared methods are normal if compatible");
            ImGui.Spacing();

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##PerfHarmonyTbl", 4, flags))
            {
                float hookW = Mathf.Max(96f, ImGui.CalcTextSize("9 Pre / 9 Post").x + 12f);
                float stW = Mathf.Max(80f, MsrImGuiWidgets.MeasureBadgeWidth("EXCLUSIVE") + 4f);
                ImGui.TableSetupColumn("Patched Target", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Our Hooks", ImGuiTableColumnFlags.WidthFixed, hookW);
                ImGui.TableSetupColumn("Other Mods on Same Method", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("State", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 8f);
                for (int i = 0; i < _auditRows.Count; i++)
                {
                    HarmonyAuditRow row = _auditRows[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, row.TargetName);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, row.OurHooks);

                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextEllipsis(row.HasForeignOverlap ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted, row.OtherOwners);

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.Badge(row.HasForeignOverlap ? "SHARED" : "EXCLUSIVE", row.HasForeignOverlap ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk);
                }
                ImGui.EndTable();
            }
        }

        private static Vector4 GetBudgetColor(MsrPerfSection sec, float ms)
        {
            switch (sec)
            {
                case MsrPerfSection.RackAudio:
                    return ms > 0.50f ? MsrImGuiStyle.StatusErr : ms > 0.15f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;
                case MsrPerfSection.ConsoleUi:
                    return ms > 2.50f ? MsrImGuiStyle.StatusErr : ms > 1.00f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;
                case MsrPerfSection.SimTotal:
                case MsrPerfSection.RackAtmoBatch:
                case MsrPerfSection.SnapshotCapture:
                case MsrPerfSection.SimNetSync:
                    return ms > 3.00f ? MsrImGuiStyle.StatusErr : ms > 1.00f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;
                default:
                    return ms > 1.50f ? MsrImGuiStyle.StatusErr : ms > 0.50f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary;
            }
        }
    }
}
