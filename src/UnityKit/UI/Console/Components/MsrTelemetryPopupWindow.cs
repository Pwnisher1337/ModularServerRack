using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Detachable floating NOC Telemetry Monitor window (<see cref="IMsrPopupWindow"/>) displaying
    /// live rolling multi-series charts for Pool Utilization, Network &amp; SAN I/O, SLA Revenue &amp; Health,
    /// Power Draw, and Peak Rack Thermal.
    /// Stays visible across tab switches and while walking around in Resume/Pinned mode.
    /// </summary>
    internal sealed class MsrTelemetryPopupWindow : IMsrPopupWindow
    {
        private readonly MsrTelemetrySampler _sampler;
        private bool _isOpen;
        private int _focusVersion;
        private MsrTelemetryChartCategory _category = MsrTelemetryChartCategory.All;

        public MsrTelemetryPopupWindow(MsrTelemetrySampler sampler)
        {
            _sampler = sampler;
        }

        public string WindowId => "MsrTelemetryPopup";
        public bool IsOpen => _isOpen;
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
            if (!_isOpen || ctx == null || ctx.Snapshot == null || _sampler == null) return;

            MsrNetworkSnapshot snap = ctx.Snapshot;
            MsrNetworkLiveSummary live = _sampler.Latest;

            float maxW = MsrUiRuntime.ScreenWidth * 0.80f;
            float maxH = MsrUiRuntime.ScreenHeight * 0.88f;
            float initW = Mathf.Clamp(680f, 460f, maxW);
            float initH = Mathf.Clamp(640f, 400f, maxH);

            ImGui.SetNextWindowSize(new Vector2(initW, initH), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowPos(
                new Vector2(Mathf.Max(24f, MsrUiRuntime.ScreenWidth - initW - 40f), 64f),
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

                MsrTelemetryChartsView.DrawCategoryBarAndCharts(
                    snap,
                    _sampler,
                    ref _category,
                    "TelPop",
                    allModePlotHeight: 118f,
                    filteredPlotHeight: 155f,
                    wrapPlotsInChild: true);
            }

            ImGui.End();
        }
    }
}
