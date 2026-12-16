using System;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal enum MsrTelemetryChartCategory
    {
        All = 0,
        ComputeAndSan = 1,
        NetworkAndSla = 2,
        PowerAndThermal = 3,
        MarketAndReputation = 4
        // Milestone G slot: PlatformsAndAi = 5
    }

    /// <summary>
    /// Shared multi-series rolling telemetry category bar and 6-chart suite rendered identically
    /// inside both the detachable <see cref="MsrTelemetryPopupWindow"/> and inline inside
    /// <see cref="MsrMonitoringTelemetryView"/>.
    /// </summary>
    internal static class MsrTelemetryChartsView
    {
        private static readonly MsrChartSeriesSpec[] MarketPlotSeries = new MsrChartSeriesSpec[2];

        public static void DrawCategoryBarAndCharts(
            MsrNetworkSnapshot snap,
            MsrTelemetrySampler sampler,
            ref MsrTelemetryChartCategory category,
            string idPrefix,
            float allModePlotHeight = 118f,
            float filteredPlotHeight = 155f,
            Action drawTrailingToolbarControls = null,
            bool wrapPlotsInChild = false)
        {
            if (snap == null || sampler == null) return;

            if (MsrImGuiWidgets.Button($"All (6)##{idPrefix}Cat0", category == MsrTelemetryChartCategory.All ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                category = MsrTelemetryChartCategory.All;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"Compute & SAN##{idPrefix}Cat1", category == MsrTelemetryChartCategory.ComputeAndSan ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                category = MsrTelemetryChartCategory.ComputeAndSan;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"Network & SLA##{idPrefix}Cat2", category == MsrTelemetryChartCategory.NetworkAndSla ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                category = MsrTelemetryChartCategory.NetworkAndSla;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"Power & Thermal##{idPrefix}Cat3", category == MsrTelemetryChartCategory.PowerAndThermal ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                category = MsrTelemetryChartCategory.PowerAndThermal;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"Market & Yield##{idPrefix}Cat4", category == MsrTelemetryChartCategory.MarketAndReputation ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                category = MsrTelemetryChartCategory.MarketAndReputation;

            if (drawTrailingToolbarControls != null)
            {
                ImGui.SameLine();
                drawTrailingToolbarControls.Invoke();
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (wrapPlotsInChild)
            {
                if (ImGui.BeginChild($"##{idPrefix}Plots", Vector2.zero, false))
                    DrawPlotsBody(snap, sampler, category, idPrefix, allModePlotHeight, filteredPlotHeight);
                ImGui.EndChild();
            }
            else
            {
                DrawPlotsBody(snap, sampler, category, idPrefix, allModePlotHeight, filteredPlotHeight);
            }
        }

        private static void DrawPlotsBody(
            MsrNetworkSnapshot snap,
            MsrTelemetrySampler sampler,
            MsrTelemetryChartCategory category,
            string idPrefix,
            float allModePlotHeight,
            float filteredPlotHeight)
        {
            bool showComputeSan = category == MsrTelemetryChartCategory.All || category == MsrTelemetryChartCategory.ComputeAndSan;
            bool showNetworkSla = category == MsrTelemetryChartCategory.All || category == MsrTelemetryChartCategory.NetworkAndSla;
            bool showPowerThermal = category == MsrTelemetryChartCategory.All || category == MsrTelemetryChartCategory.PowerAndThermal;
            bool showMarketRep = category == MsrTelemetryChartCategory.All || category == MsrTelemetryChartCategory.MarketAndReputation;
            float plotH = category == MsrTelemetryChartCategory.All ? allModePlotHeight : filteredPlotHeight;
            bool wide = ImGui.GetContentRegionAvail().x >= 560f;

            // Plot 1: Multi-Series Pool Utilization %
            if (showComputeSan)
            {
                MsrImGuiCharts.TimeSeriesPlot(
                    $"{idPrefix}Pools",
                    "Resource Pool Utilization",
                    plotH,
                    0f,
                    100f,
                    "%",
                    warnThreshold: 90f,
                    new MsrChartSeriesSpec("CPU", sampler.CpuUtilPct, MsrImGuiStyle.UnitCompute),
                    new MsrChartSeriesSpec("RAM", sampler.RamUtilPct, MsrImGuiStyle.AccentCyan),
                    new MsrChartSeriesSpec("GPU", sampler.GpuUtilPct, MsrImGuiStyle.AccentOrange),
                    new MsrChartSeriesSpec("SAN", sampler.SanUtilPct, MsrImGuiStyle.UnitStorage));
                ImGui.Spacing();
            }

            // Plot 2: Network Fabric (Gbps) & SAN Disk I/O (GB/s)
            if (showNetworkSla && showComputeSan && wide)
            {
                if (ImGui.BeginTable($"##{idPrefix}NetSanTbl", 2, ImGuiTableFlags.SizingStretchSame))
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    DrawNetworkFabricPlot(snap, sampler, idPrefix, plotH);
                    ImGui.TableSetColumnIndex(1);
                    DrawSanIoPlot(snap, sampler, idPrefix, plotH);
                    ImGui.EndTable();
                }
                ImGui.Spacing();
            }
            else
            {
                if (showNetworkSla)
                {
                    DrawNetworkFabricPlot(snap, sampler, idPrefix, plotH);
                    ImGui.Spacing();
                }
                if (showComputeSan || showNetworkSla)
                {
                    DrawSanIoPlot(snap, sampler, idPrefix, plotH);
                    ImGui.Spacing();
                }
            }

            // Plot 3: SLA Revenue (Cr/hr) & Min SLA Health (%)
            if (showNetworkSla)
            {
                if (wide)
                {
                    if (ImGui.BeginTable($"##{idPrefix}SlaTbl", 2, ImGuiTableFlags.SizingStretchSame))
                    {
                        ImGui.TableNextRow();
                        ImGui.TableSetColumnIndex(0);
                        DrawSlaRevenuePlot(sampler, idPrefix, plotH);
                        ImGui.TableSetColumnIndex(1);
                        DrawSlaHealthPlot(sampler, idPrefix, plotH);
                        ImGui.EndTable();
                    }
                }
                else
                {
                    DrawSlaRevenuePlot(sampler, idPrefix, plotH);
                    ImGui.Spacing();
                    DrawSlaHealthPlot(sampler, idPrefix, plotH);
                }
                ImGui.Spacing();
            }

            // Plots 4 & 5: Power Draw (kW) & Peak Rack Temp (C)
            if (showPowerThermal)
            {
                float peakKw = Mathf.Max(1f, snap.TotalPeakWatts / 1000f);
                MsrImGuiCharts.TimeSeriesPlot(
                    $"{idPrefix}Power",
                    "Datacenter Power Draw",
                    plotH,
                    0f,
                    Mathf.Max(peakKw * 1.10f, sampler.PowerKw.Max * 1.15f),
                    " kW",
                    warnThreshold: float.NaN,
                    new MsrChartSeriesSpec("Active", sampler.PowerKw, MsrImGuiStyle.AccentOrange));

                ImGui.Spacing();

                float tempHi = Mathf.Max(MsrRackThermalState.ShutdownTempC + 5f, sampler.MaxRackTempC.Max + 5f);
                MsrImGuiCharts.TimeSeriesPlot(
                    $"{idPrefix}Temp",
                    "Peak Rack Temperature (60°C Throttle Line)",
                    plotH,
                    0f,
                    tempHi,
                    "°C",
                    warnThreshold: MsrRackThermalState.ThrottleTempC,
                    new MsrChartSeriesSpec("Max Rack", sampler.MaxRackTempC,
                        snap.MaxRackTempC >= MsrRackThermalState.ThrottleTempC ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk));
            }

            // Plot 6: Global Market Index vs. Locked Portfolio (%)
            if (showMarketRep)
            {
                if (showComputeSan || showNetworkSla || showPowerThermal)
                    ImGui.Spacing();
                DrawMarketIndexPlot(sampler, idPrefix, plotH);
            }
        }

        private static void DrawMarketIndexPlot(MsrTelemetrySampler sampler, string idPrefix, float plotH)
        {
            MarketPlotSeries[0] = new MsrChartSeriesSpec("Market Index", sampler.MarketIndexPct, MsrImGuiStyle.AccentCyan);
            MarketPlotSeries[1] = new MsrChartSeriesSpec("Portfolio Lock", sampler.PortfolioLockPct, MsrImGuiStyle.AccentOrange);
            float maxPct = Mathf.Max(135f, Mathf.Max(sampler.MarketIndexPct.Max, sampler.PortfolioLockPct.Max) + 5f);
            float minPct = Mathf.Min(70f, Mathf.Min(sampler.MarketIndexPct.Min, sampler.PortfolioLockPct.Min) - 5f);
            MsrImGuiCharts.TimeSeriesPlot(
                $"{idPrefix}Market",
                "Global Market Index vs. Locked Portfolio (100% Par)",
                plotH,
                minPct,
                maxPct,
                "%",
                warnThreshold: 100f,
                valueFormat: "F0",
                MarketPlotSeries);
        }

        private static void DrawNetworkFabricPlot(MsrNetworkSnapshot snap, MsrTelemetrySampler sampler, string idPrefix, float plotH)
        {
            float netMax = Mathf.Max(1f, Mathf.Max(snap.TotalWanBandwidthGbps, Mathf.Max(sampler.WanGbps.Max, sampler.LanGbps.Max)) * 1.15f);
            float wanWarn = snap.TotalWanBandwidthGbps > 0.01f ? snap.TotalWanBandwidthGbps : float.NaN;
            MsrImGuiCharts.TimeSeriesPlot(
                $"{idPrefix}Net",
                "Network Fabric",
                plotH,
                0f,
                netMax,
                " Gbps",
                warnThreshold: wanWarn,
                new MsrChartSeriesSpec("WAN", sampler.WanGbps, MsrImGuiStyle.AccentCyan),
                new MsrChartSeriesSpec("LAN", sampler.LanGbps, MsrImGuiStyle.UnitNetwork));
        }

        private static void DrawSanIoPlot(MsrNetworkSnapshot snap, MsrTelemetrySampler sampler, string idPrefix, float plotH)
        {
            float sanMax = Mathf.Max(1f, Mathf.Max(snap.TotalStorageThroughputGbps, sampler.SanIoGBps.Max) * 1.15f);
            float sanWarn = snap.TotalStorageThroughputGbps > 0.01f ? snap.TotalStorageThroughputGbps * 0.90f : float.NaN;
            MsrImGuiCharts.TimeSeriesPlot(
                $"{idPrefix}SanIo",
                "SAN Disk I/O",
                plotH,
                0f,
                sanMax,
                " GB/s",
                warnThreshold: sanWarn,
                new MsrChartSeriesSpec("Disk I/O", sampler.SanIoGBps, MsrImGuiStyle.UnitStorage));
        }

        private static void DrawSlaRevenuePlot(MsrTelemetrySampler sampler, string idPrefix, float plotH)
        {
            float revMax = Mathf.Max(100f, sampler.SlaIncomePerHr.Max * 1.15f);
            MsrImGuiCharts.TimeSeriesPlot(
                $"{idPrefix}Rev",
                "SLA Revenue",
                plotH,
                0f,
                revMax,
                " Cr/hr",
                warnThreshold: float.NaN,
                valueFormat: "N0",
                new MsrChartSeriesSpec("Rate", sampler.SlaIncomePerHr, MsrImGuiStyle.AccentOrange));
        }

        private static void DrawSlaHealthPlot(MsrTelemetrySampler sampler, string idPrefix, float plotH)
        {
            MsrImGuiCharts.TimeSeriesPlot(
                $"{idPrefix}SlaHealth",
                "Min SLA Health (80% Gate)",
                plotH,
                0f,
                100f,
                "%",
                warnThreshold: MsrHypervisorEngine.SlaPayoutMinHealth,
                new MsrChartSeriesSpec("Worst SLA", sampler.WorstSlaPct, MsrImGuiStyle.StatusOk));
        }
    }
}
