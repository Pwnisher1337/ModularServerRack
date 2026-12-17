using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Detachable floating Performance Diagnostics monitor (gated behind <see cref="MsrConfig.EnablePerfDiagnostics"/>).
    /// Displays live rolling ms plots, per-phase hypervisor / audio / atmo / UI timings (Avg, P95, Max),
    /// managed GC allocation pressure, and one-click BepInEx log dumps.
    /// </summary>
    internal sealed class MsrPerfPopupWindow : IMsrPopupWindow
    {
        private bool _isOpen;
        private MsrTimedBanner _feedback;

        public string WindowId => "MsrPerfDiagnosticsPopup";
        public bool IsOpen => _isOpen && MsrPerfProfiler.Enabled;

        public void Open() => _isOpen = true;
        public void Close() => _isOpen = false;
        public void Toggle() => _isOpen = !_isOpen;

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
                float rightW = MsrImGuiWidgets.MeasureButtonWidth("Log Now") + sp +
                               MsrImGuiWidgets.MeasureButtonWidth("Reset") + sp +
                               MsrImGuiWidgets.MeasureButtonWidth("Close") + 4f;
                if (ImGui.GetContentRegionAvail().x >= rightW + 12f)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW, minGap: 6f);
                }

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
            }

            ImGui.End();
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
