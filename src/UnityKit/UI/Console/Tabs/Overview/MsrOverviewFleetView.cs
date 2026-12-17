using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Overview Left Column (~58% width): compact 3-panel inline rolling telemetry strip
    /// (CPU/RAM %, Active Power kW, Peak Rack Temp °C) and the Rack Fleet Status &amp; Power Control table
    /// with 2-step confirmation on All Power OFF.
    /// </summary>
    internal sealed class MsrOverviewFleetView
    {
        private string _rackFilter = string.Empty;
        private bool _faultsOnly;
        private bool _inlineNetworkMode;
        private MsrInlineConfirmState _confirmAllOff;

        public void Reset()
        {
            _rackFilter = string.Empty;
            _faultsOnly = false;
            _inlineNetworkMode = false;
            _confirmAllOff.Clear();
        }

        public void ClearConfirmations()
        {
            _confirmAllOff.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_confirmAllOff.IsActive) return false;
            _confirmAllOff.Clear();
            return true;
        }

        public void Draw(MsrConsoleContext ctx, MsrTelemetrySampler sampler)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            _confirmAllOff.TickExpiry();

            // =================================================================
            // 1. INLINE LIVE TELEMETRY STRIP (3 ROLLING PLOTS)
            // =================================================================
            DrawInlineTelemetryStrip(snap, sampler);
            ImGui.Spacing();

            // =================================================================
            // 2. RACK FLEET HEADER + TOOLBAR (WITH 2-STEP ALL POWER OFF)
            // =================================================================
            int faultRacks = 0;
            for (int i = 0; i < snap.Racks.Count; i++)
                if (MsrConsoleFormatters.IsRackFaulted(snap.Racks[i])) faultRacks++;
            if (faultRacks == 0) _faultsOnly = false;

            MsrImGuiWidgets.BadgedSectionHeader(
                $"RACK FLEET ({snap.Racks.Count})",
                $"{snap.OnlineRacks}/{snap.TotalRacks} online · {snap.UsedU}/{snap.TotalU} U populated · Max {snap.MaxRackTempC:F1}°C",
                faultRacks > 0 ? $"{faultRacks} FAULT{(faultRacks == 1 ? "" : "S")}" : "FLEET OK",
                faultRacks > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk,
                "Click Inspect to open any rack in Hardware, or Locate to pulse its physical UID beacon.",
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            DrawRackToolbar(ctx, snap, faultRacks);
            ImGui.Spacing();

            if (snap.Racks.Count == 0)
            {
                ctx.DrawNoRacksNotice();
                return;
            }

            // =================================================================
            // 3. SCROLLABLE RACK FLEET TABLE
            // =================================================================
            ImGuiStylePtr st = ImGui.GetStyle();
            float colStatusW  = Mathf.Max(98f, MsrImGuiWidgets.MeasureBadgeWidth("OVERHEAT") + st.CellPadding.x * 2f);
            float colSlotsW   = Mathf.Max(118f, ImGui.CalcTextSize("12 / 12 U").x + 36f);
            float colTempW    = Mathf.Max(78f, ImGui.CalcTextSize("-99.9°C").x + st.CellPadding.x * 2f + 6f);
            float colPowerW   = Mathf.Max(88f, ImGui.CalcTextSize("99.99 kW").x + st.CellPadding.x * 2f + 6f);
            float locateW     = MsrImGuiWidgets.MeasureButtonWidth("Locate");
            float pwrBtnW     = Mathf.Max(MsrImGuiWidgets.MeasureButtonWidth("OFF"), MsrImGuiWidgets.MeasureButtonWidth("ON"));
            float inspectBtnW = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float colCtrlW    = locateW + st.ItemSpacing.x + pwrBtnW + st.ItemSpacing.x + inspectBtnW + st.CellPadding.x * 2f + st.ScrollbarSize + 10f;

            ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable("##RacksOverviewTable", 7, tblFlags))
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, colStatusW);
                ImGui.TableSetupColumn("Rack Name", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("U-Slots", ImGuiTableColumnFlags.WidthFixed, colSlotsW);
                ImGui.TableSetupColumn("Servers", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("Temp", ImGuiTableColumnFlags.WidthFixed, colTempW);
                ImGui.TableSetupColumn("Power", ImGuiTableColumnFlags.WidthFixed, colPowerW);
                ImGui.TableSetupColumn("Controls", ImGuiTableColumnFlags.WidthFixed, colCtrlW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);

                for (int i = 0; i < snap.Racks.Count; i++)
                {
                    MsrRackSnapshot rack = snap.Racks[i];
                    if (_faultsOnly && !MsrConsoleFormatters.IsRackFaulted(rack)) continue;
                    if (!MsrConsoleFormatters.RackMatchesFilter(rack, _rackFilter)) continue;

                    ImGui.PushID((int)(rack.ReferenceId & 0x7FFFFFFF));
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    (string stTxt, Vector4 stCol) = MsrConsoleFormatters.GetRackStatus(rack);
                    MsrImGuiWidgets.Badge(stTxt, stCol);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, rack.DisplayName);
                    if (ImGui.IsItemHovered() && MsrUiRuntime.CursorVisible)
                        MsrConsoleFormatters.DrawRackHoverTooltip(rack);

                    ImGui.TableSetColumnIndex(2);
                    Vector4 barCol = rack.UsedU >= 12 ? MsrImGuiStyle.AccentCyan
                                   : rack.UsedU > 0 ? MsrImGuiStyle.TonePrimary.Hover
                                   : MsrImGuiStyle.StatusOff;
                    MsrImGuiWidgets.UsageBar(rack.UsedU / 12f, $"{rack.UsedU} / 12 U", barCol);

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, MsrConsoleFormatters.FormatRackServerSummary(rack));
                    if (ImGui.IsItemHovered() && MsrUiRuntime.CursorVisible)
                        MsrConsoleFormatters.DrawRackHoverTooltip(rack);

                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextColored(MsrConsoleFormatters.GetThermalColor(rack.ThermalStatus), $"{rack.ChassisTempC:F1}°C");

                    ImGui.TableSetColumnIndex(5);
                    MsrImGuiWidgets.TextColored(rack.IsOnline ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                        MsrHardwareSpecs.FormatPower(rack.Watts));

                    ImGui.TableSetColumnIndex(6);
                    MsrLocateButton.DrawRackButton("OvRkLoc", rack, minWidth: locateW, compactStopLabel: true);
                    ImGui.SameLine();
                    if (rack.IsCompleted)
                    {
                        bool isOn = rack.IsOn;
                        if (ctx.ControlButton(isOn ? "OFF##rkpwr" : "ON##rkpwr",
                                isOn ? MsrImGuiStyle.ToneDanger : MsrImGuiStyle.ToneOk, minWidth: pwrBtnW))
                        {
                            MsrNetworkSnapshot.ToggleRackPower(rack.RackRef, ctx.Motherboard);
                            ctx.RequestRefresh();
                        }
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip(isOn ? "Switch rack power OFF." : "Switch rack power ON.");
                    }
                    else
                    {
                        MsrImGuiWidgets.Badge("FRAME", MsrImGuiStyle.StatusWarn);
                    }

                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Inspect", MsrImGuiStyle.TonePrimary, minWidth: inspectBtnW))
                        ctx.InspectRack(rack.ReferenceId);

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        private void DrawInlineTelemetryStrip(MsrNetworkSnapshot snap, MsrTelemetrySampler sampler)
        {
            if (sampler == null) return;

            float sp = ImGui.GetStyle().ItemSpacing.x;
            const string mode0Lbl = "Load & Thermal##OvTelMode0";
            const string mode1Lbl = "Network & Cr/hr##OvTelMode1";
            float toggleW = MsrImGuiWidgets.MeasureButtonWidth(mode0Lbl) + sp + MsrImGuiWidgets.MeasureButtonWidth(mode1Lbl) + 4f;

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "LIVE TELEMETRY (60s)");
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(toggleW, minGap: 8f);
            if (MsrImGuiWidgets.Button(mode0Lbl, !_inlineNetworkMode ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _inlineNetworkMode = false;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button(mode1Lbl, _inlineNetworkMode ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _inlineNetworkMode = true;

            const float plotH = 86f;
            ImGuiTableFlags chartTblFlags = ImGuiTableFlags.SizingStretchSame;
            if (ImGui.BeginTable("##OvInlineTelemetryTbl", 3, chartTblFlags))
            {
                ImGui.TableNextRow();

                if (!_inlineNetworkMode)
                {
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPlotUtil",
                        "Load",
                        plotH,
                        0f,
                        100f,
                        "%",
                        warnThreshold: 90f,
                        new MsrChartSeriesSpec("CPU", sampler.CpuUtilPct, MsrImGuiStyle.UnitCompute),
                        new MsrChartSeriesSpec("RAM", sampler.RamUtilPct, MsrImGuiStyle.AccentCyan));

                    ImGui.TableSetColumnIndex(1);
                    float peakKw = Mathf.Max(1f, snap.TotalPeakWatts / 1000f);
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPlotPower",
                        "Power",
                        plotH,
                        0f,
                        Mathf.Max(peakKw * 1.10f, sampler.PowerKw.Max * 1.15f),
                        " kW",
                        warnThreshold: float.NaN,
                        new MsrChartSeriesSpec("Draw", sampler.PowerKw, MsrImGuiStyle.AccentOrange));

                    ImGui.TableSetColumnIndex(2);
                    float tempHi = Mathf.Max(MsrRackThermalState.ShutdownTempC + 5f, sampler.MaxRackTempC.Max + 5f);
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPlotTemp",
                        "Peak Temp",
                        plotH,
                        0f,
                        tempHi,
                        "°C",
                        warnThreshold: MsrRackThermalState.ThrottleTempC,
                        new MsrChartSeriesSpec("Max", sampler.MaxRackTempC,
                            snap.MaxRackTempC >= MsrRackThermalState.ThrottleTempC ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk));
                }
                else
                {
                    ImGui.TableSetColumnIndex(0);
                    float netMax = Mathf.Max(1f, Mathf.Max(snap.TotalWanBandwidthGbps, Mathf.Max(sampler.WanGbps.Max, sampler.LanGbps.Max)) * 1.15f);
                    float wanWarn = snap.TotalWanBandwidthGbps > 0.01f ? snap.TotalWanBandwidthGbps : float.NaN;
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPlotNet",
                        "Network",
                        plotH,
                        0f,
                        netMax,
                        " Gbps",
                        warnThreshold: wanWarn,
                        new MsrChartSeriesSpec("WAN", sampler.WanGbps, MsrImGuiStyle.AccentCyan),
                        new MsrChartSeriesSpec("LAN", sampler.LanGbps, MsrImGuiStyle.UnitNetwork));

                    ImGui.TableSetColumnIndex(1);
                    float sanMax = Mathf.Max(1f, Mathf.Max(snap.TotalStorageThroughputGbps, sampler.SanIoGBps.Max) * 1.15f);
                    float sanWarn = snap.TotalStorageThroughputGbps > 0.01f ? snap.TotalStorageThroughputGbps * 0.90f : float.NaN;
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPlotSanIo",
                        "SAN I/O",
                        plotH,
                        0f,
                        sanMax,
                        " GB/s",
                        warnThreshold: sanWarn,
                        new MsrChartSeriesSpec("Disk I/O", sampler.SanIoGBps, MsrImGuiStyle.UnitStorage));

                    ImGui.TableSetColumnIndex(2);
                    float revMax = Mathf.Max(100f, sampler.SlaIncomePerHr.Max * 1.15f);
                    MsrImGuiCharts.TimeSeriesPlot(
                        "OvPlotRev",
                        "Revenue",
                        plotH,
                        0f,
                        revMax,
                        " Cr/hr",
                        warnThreshold: float.NaN,
                        valueFormat: "N0",
                        new MsrChartSeriesSpec("SLA", sampler.SlaIncomePerHr, MsrImGuiStyle.AccentOrange));
                }

                ImGui.EndTable();
            }
        }

        private void DrawRackToolbar(MsrConsoleContext ctx, MsrNetworkSnapshot snap, int faultRacks)
        {
            float sp = ImGui.GetStyle().ItemSpacing.x;
            bool confirmOff = _confirmAllOff.IsPending(1) && !ctx.ViewOnly;

            float onW = MsrImGuiWidgets.MeasureButtonWidth("All ON");
            float offBlockW = confirmOff
                ? MsrImGuiWidgets.MeasureButtonWidth("Confirm All OFF?") + sp + MsrImGuiWidgets.MeasureButtonWidth("Cancel")
                : MsrImGuiWidgets.MeasureButtonWidth("All OFF");
            float rightW = snap.Racks.Count > 0 ? (onW + sp + offBlockW + 4f) : 0f;

            float faultToggleW = faultRacks > 0
                ? MsrImGuiWidgets.MeasureButtonWidth($"Faults ({faultRacks})##OvRkFlt") + sp
                : 0f;
            float searchW = Mathf.Clamp(ImGui.GetContentRegionAvail().x - rightW - faultToggleW - 14f, 150f, 260f);

            MsrImGuiWidgets.SearchInput("OverviewRackFilter", ref _rackFilter, "Filter racks or groups...", width: searchW);

            if (faultRacks > 0)
            {
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button($"Faults ({faultRacks})##OvRkFlt", _faultsOnly ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    _faultsOnly = !_faultsOnly;
            }

            if (snap.Racks.Count > 0)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);

                if (ctx.ControlButton("All ON##OvAllOn", MsrImGuiStyle.ToneOk))
                {
                    _confirmAllOff.Clear();
                    for (int i = 0; i < snap.Racks.Count; i++)
                    {
                        MsrRackSnapshot r = snap.Racks[i];
                        if (r.IsCompleted && !r.IsOn) MsrNetworkSnapshot.ToggleRackPower(r.RackRef, ctx.Motherboard);
                    }
                    ctx.RequestRefresh();
                }

                ImGui.SameLine();
                if (confirmOff)
                {
                    if (ctx.ControlButton("Confirm All OFF?##OvAllOffConf", MsrImGuiStyle.ToneDanger))
                    {
                        _confirmAllOff.Clear();
                        for (int i = 0; i < snap.Racks.Count; i++)
                        {
                            MsrRackSnapshot r = snap.Racks[i];
                            if (r.IsCompleted && r.IsOn) MsrNetworkSnapshot.ToggleRackPower(r.RackRef, ctx.Motherboard);
                        }
                        ctx.RequestRefresh();
                    }
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Cancel##OvAllOffKeep", MsrImGuiStyle.ToneDark))
                        _confirmAllOff.Clear();
                }
                else if (ctx.ControlButton("All OFF##OvAllOff", MsrImGuiStyle.ToneDanger))
                {
                    _confirmAllOff.Arm(1, 6f);
                }
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.ShowTooltip("Switches OFF every rack on this Data Cable network (requires 2-step confirmation).");
            }
        }
    }
}
