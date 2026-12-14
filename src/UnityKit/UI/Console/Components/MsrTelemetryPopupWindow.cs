using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Detachable floating NOC Telemetry Monitor window (<see cref="IMsrPopupWindow"/>) displaying
    /// live rolling multi-series charts for Pool Utilization, Power Draw, and Peak Rack Thermal.
    /// Stays visible across tab switches and while walking around in Resume/Pinned mode.
    /// </summary>
    internal sealed class MsrTelemetryPopupWindow : IMsrPopupWindow
    {
        private readonly MsrTelemetrySampler _sampler;
        private bool _isOpen;

        public MsrTelemetryPopupWindow(MsrTelemetrySampler sampler)
        {
            _sampler = sampler;
        }

        public string WindowId => "MsrTelemetryPopup";
        public bool IsOpen => _isOpen;

        public void Open() => _isOpen = true;
        public void Close() => _isOpen = false;
        public void Toggle() => _isOpen = !_isOpen;

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null || ctx.Snapshot == null || _sampler == null) return;

            MsrNetworkSnapshot snap = ctx.Snapshot;
            MsrNetworkLiveSummary live = _sampler.Latest;

            float maxW = Screen.width * 0.75f;
            float maxH = Screen.height * 0.85f;
            float initW = Mathf.Clamp(640f, 440f, maxW);
            float initH = Mathf.Clamp(560f, 380f, maxH);

            ImGui.SetNextWindowSize(new Vector2(initW, initH), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowPos(
                new Vector2(Mathf.Max(24f, Screen.width - initW - 40f), 64f),
                ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSizeConstraints(new Vector2(400f, 340f), new Vector2(maxW, maxH));

            bool keepOpen = _isOpen;
            string title = $"Live Telemetry Monitor  —  {snap.NetworkName}###MsrTelemetryPopup";
            bool expanded = ImGui.Begin(title, ref keepOpen, ImGuiWindowFlags.NoSavedSettings);
            if (!keepOpen)
            {
                _isOpen = false;
                ImGui.End();
                return;
            }

            if (expanded)
            {
                // Top compact summary badges
                MsrImGuiWidgets.Badge($"{snap.OnlineRacks}/{snap.TotalRacks} RACKS", snap.OnlineRacks > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusOff);
                ImGui.SameLine();
                MsrImGuiWidgets.Badge($"{live.RunningVms}/{live.TotalVms} VMs", MsrImGuiStyle.UnitCompute);
                ImGui.SameLine();
                MsrImGuiWidgets.Badge($"+{live.SlaIncomePerHr:N0} Cr/hr", MsrImGuiStyle.AccentOrange);
                ImGui.SameLine();
                Vector4 slaCol = live.WorstSlaPct < 50f ? MsrImGuiStyle.StatusErr
                               : live.WorstSlaPct < MsrHypervisorEngine.SlaPayoutMinHealth ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.StatusOk;
                MsrImGuiWidgets.Badge(live.HasSlaContract ? $"MIN SLA {live.WorstSlaPct:F0}%" : "NO SLA", slaCol);

                float closeW = MsrImGuiWidgets.MeasureButtonWidth("Clear##TelPopClr") + 4f;
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(closeW, minGap: 8f);
                if (MsrImGuiWidgets.Button("Clear##TelPopClr", MsrImGuiStyle.ToneDark))
                    _sampler.Clear();

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                float availH = Mathf.Max(220f, ImGui.GetContentRegionAvail().y - 8f);
                float plotH = Mathf.Clamp(Mathf.Floor((availH - 96f) / 3f), 84f, 180f);

                // Chart 1: Multi-Series Pool Utilization %
                MsrImGuiCharts.TimeSeriesPlot(
                    "TelPopPools",
                    "Resource Pool Utilization",
                    plotH,
                    0f,
                    100f,
                    "%",
                    warnThreshold: 90f,
                    new MsrChartSeriesSpec("CPU", _sampler.CpuUtilPct, MsrImGuiStyle.UnitCompute),
                    new MsrChartSeriesSpec("RAM", _sampler.RamUtilPct, MsrImGuiStyle.AccentCyan),
                    new MsrChartSeriesSpec("GPU", _sampler.GpuUtilPct, MsrImGuiStyle.AccentOrange),
                    new MsrChartSeriesSpec("SAN", _sampler.SanUtilPct, MsrImGuiStyle.UnitStorage));

                ImGui.Spacing();

                // Chart 2: Active Power Draw (kW)
                float peakKw = Mathf.Max(1f, snap.TotalPeakWatts / 1000f);
                MsrImGuiCharts.TimeSeriesPlot(
                    "TelPopPower",
                    "Datacenter Power Draw",
                    plotH,
                    0f,
                    Mathf.Max(peakKw * 1.10f, _sampler.PowerKw.Max * 1.15f),
                    " kW",
                    warnThreshold: float.NaN,
                    new MsrChartSeriesSpec("Active", _sampler.PowerKw, MsrImGuiStyle.AccentOrange));

                ImGui.Spacing();

                // Chart 3: Peak Rack Chassis Temperature (C) with 60C Throttle Warning Line
                float tempHi = Mathf.Max(MsrRackThermalState.ShutdownTempC + 5f, _sampler.MaxRackTempC.Max + 5f);
                MsrImGuiCharts.TimeSeriesPlot(
                    "TelPopTemp",
                    "Peak Rack Temperature (60°C Throttle Line)",
                    plotH,
                    0f,
                    tempHi,
                    "°C",
                    warnThreshold: MsrRackThermalState.ThrottleTempC,
                    new MsrChartSeriesSpec("Max Rack", _sampler.MaxRackTempC,
                        snap.MaxRackTempC >= MsrRackThermalState.ThrottleTempC ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk));
            }

            ImGui.End();
        }
    }
}
