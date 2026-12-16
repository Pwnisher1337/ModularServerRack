using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 1: Executive Datacenter NOC Dashboard combining live health &amp; revenue KPIs,
    /// prioritized actionable incidents, live rolling telemetry charts (+ detachable popup monitor),
    /// Rack Fleet controls, Server Groups at-a-glance, R&amp;D pipeline status, and Security posture.
    /// </summary>
    internal sealed class MsrOverviewTab : IMsrConsoleTab
    {
        private readonly MsrOverviewCommissioningView _commissioningView = new MsrOverviewCommissioningView();
        private readonly MsrOverviewIncidentsView _incidentsView = new MsrOverviewIncidentsView();
        private readonly MsrOverviewFleetView _fleetView = new MsrOverviewFleetView();
        private readonly MsrOverviewSidebarView _sidebarView = new MsrOverviewSidebarView();
        private bool _forceShowGuideLocal;

        public MsrConsoleTabId Id => MsrConsoleTabId.Overview;

        public bool IsVisible(MsrConsoleContext ctx) => true;

        public string GetTabLabel(MsrConsoleContext ctx) => "Overview";

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _forceShowGuideLocal = false;
            _incidentsView.Reset();
            _fleetView.Reset();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx)
        {
        }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx)
        {
            _fleetView.ClearConfirmations();
        }

        public bool TryHandleEscape(MsrConsoleContext ctx)
        {
            return _fleetView.TryHandleEscape();
        }

        public void OnClose(MsrConsoleContext ctx)
        {
            _fleetView.ClearConfirmations();
        }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            List<MsrActiveContract> netContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            List<MsrHypervisorEngine.MsrRdVmEntry> netRdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(snap);
            MsrNetworkLiveSummary live = ctx.Telemetry.SampleCount > 0
                ? ctx.Telemetry.Latest
                : MsrTelemetrySampler.ComputeSummary(snap, netContracts, netRdVms);

            _incidentsView.Collect(snap, netContracts);

            // =================================================================
            // 1. EXECUTIVE 5-CARD KPI STRIP
            // =================================================================
            DrawExecutiveKpiStrip(snap, live);
            ImGui.Spacing();

            // =================================================================
            // 1B. FIRST-BOOT COMMISSIONING CHECKLIST (AUTO-RETIRES ON VETERAN SAVES)
            // =================================================================
            bool showGuide = MsrOnboardingAdvisor.ShouldShowCommissioningGuide(snap, _forceShowGuideLocal);
            if (showGuide)
            {
                _commissioningView.Draw(ctx, live, ref _forceShowGuideLocal);
                ImGui.Spacing();
            }

            // =================================================================
            // 2. PRIORITIZED INCIDENT FEED / NOMINAL STRIP + TELEMETRY POP-OUT
            // =================================================================
            bool showGuideBtn = !showGuide || _forceShowGuideLocal;
            _incidentsView.Draw(ctx, ctx.TelemetryPopup, showGuideBtn, _forceShowGuideLocal, () => _forceShowGuideLocal = !_forceShowGuideLocal);
            ImGui.Spacing();

            // =================================================================
            // 3. 2-COLUMN NOC BODY (LEFT ~58%: TELEMETRY + RACK FLEET, RIGHT ~42%: CLUSTERS + R&D + POSTURE)
            // =================================================================
            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float leftW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.58f), 420f, Mathf.Max(420f, totalAvailW - 310f));

            if (ImGui.BeginChild("##OverviewLeftCol", new Vector2(leftW, 0f), false))
            {
                _fleetView.Draw(ctx, ctx.Telemetry);
            }
            ImGui.EndChild();

            ImGui.SameLine();

            if (ImGui.BeginChild("##OverviewRightCol", Vector2.zero, true))
            {
                _sidebarView.Draw(ctx, live);
            }
            ImGui.EndChild();
        }

        private void DrawExecutiveKpiStrip(MsrNetworkSnapshot snap, MsrNetworkLiveSummary live)
        {
            // Card 1: Datacenter Health / Status
            string statusVal = _incidentsView.CriticalCount > 0 ? $"{_incidentsView.CriticalCount} CRITICAL"
                             : _incidentsView.TotalCount > 0 ? $"{_incidentsView.TotalCount} ALERT{(_incidentsView.TotalCount == 1 ? "" : "S")}"
                             : snap.TotalRacks == 0 ? "NO RACKS"
                             : "NOMINAL";
            Vector4 statusAcc = _incidentsView.CriticalCount > 0 ? MsrImGuiStyle.StatusErr
                              : _incidentsView.TotalCount > 0 ? MsrImGuiStyle.StatusWarn
                              : snap.TotalRacks == 0 ? MsrImGuiStyle.TextMuted
                              : MsrImGuiStyle.StatusOk;
            string statusSub = $"{snap.OnlineRacks}/{snap.TotalRacks} Racks online · {snap.UsedU}/{snap.TotalU} U";

            // Card 2: Revenue & Credits
            long acctCr = MsrHypervisorEngine.AccountCredits;
            string crTitle = acctCr < 0L ? "SLA DEBT" : "REVENUE & CREDITS";
            string crVal = $"{acctCr:N0} Cr";
            string crSub = acctCr < 0L
                ? $"{live.ActiveContracts} contracts · paying debt"
                : live.PausedSlaCount > 0
                    ? $"+{live.SlaIncomePerHr:N0} Cr/hr ({live.PausedSlaCount} paused)"
                    : live.ActiveContracts > 0
                        ? $"+{live.SlaIncomePerHr:N0} Cr/hr · {live.ActiveContracts} active"
                        : "0 active contracts";
            Vector4 crAcc = acctCr < 0L ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange;

            // Card 3: Compute & GPU Utilization
            string compVal = snap.TotalCpuCores > 0
                ? $"CPU {live.CpuUtilPct:F0}% · RAM {live.RamUtilPct:F0}%"
                : "0 Compute";
            string gpuSub = snap.TotalGpuCores > 0 ? $" · GPU {live.GpuUtilPct:F0}%" : string.Empty;
            int allVms = live.TotalVms + live.RdVmCount;
            string compSub = $"{live.RunningVms}/{allVms} VMs{gpuSub} · {snap.TotalCpuCores} pCPU";
            Vector4 compAcc = live.CpuContention ? MsrImGuiStyle.StatusErr
                            : (live.CpuUtilPct > 85f || live.RamUtilPct > 90f) ? MsrImGuiStyle.StatusWarn
                            : MsrImGuiStyle.UnitCompute;

            // Card 4: SAN Storage & WAN Fabric
            bool zeroLan = snap.ManagedServers > 0 && snap.TotalLanMaxServers == 0;
            string sanVal = snap.TotalStorageTb > 0.01f
                ? $"{MsrHardwareSpecs.FormatStorageTb(live.LiveSanTb)} / {MsrHardwareSpecs.FormatStorageTb(snap.TotalStorageTb)}"
                : "0 TB SAN";
            string sanSub = zeroLan
                ? $"LAN 0 Switches ({snap.ManagedServers} Srv)!"
                : snap.LanCapacityShortfall
                    ? $"LAN {snap.ManagedServers}/{snap.TotalLanMaxServers} OVER!"
                    : live.AnySanFull
                        ? $"SAN FULL · Res {MsrHardwareSpecs.FormatStorageTb(live.UsedSanTb)}"
                        : live.AnySanHigh
                            ? $"SAN HIGH · Virt {MsrHardwareSpecs.FormatStorageTb(live.UsedSanTb)}"
                            : snap.TotalWanBandwidthGbps > 0.01f
                                ? (live.UsedSanTb > snap.TotalStorageTb + 0.5f
                                    ? $"Virt {MsrHardwareSpecs.FormatStorageTb(live.UsedSanTb)} · WAN {live.LiveWanGbps:F1}/{snap.TotalWanBandwidthGbps:F0}G"
                                    : $"WAN {live.LiveWanGbps:F1}/{snap.TotalWanBandwidthGbps:F0} Gbps · T{snap.BestWanTier}")
                                : "No WAN Uplink";
            Vector4 sanAcc = (zeroLan || snap.LanCapacityShortfall || live.AnySanFull) ? MsrImGuiStyle.StatusErr
                           : live.AnySanHigh ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.UnitStorage;

            // Card 5: Active Power & Thermal
            string pwrSub = snap.EnvFaultRacks > 0 ? $"{snap.EnvFaultRacks} RACK ENV FAULT!"
                          : snap.ThermalShutdownRacks > 0 ? $"{snap.ThermalShutdownRacks} RACK OVERHEAT!"
                          : snap.ThrottlingRacks > 0 ? $"{snap.ThrottlingRacks} throttling · Max {snap.MaxRackTempC:F0}°C"
                          : $"Peak {MsrHardwareSpecs.FormatPower(snap.TotalPeakWatts)} · Max {snap.MaxRackTempC:F0}°C";
            Vector4 pwrAcc = (snap.EnvFaultRacks > 0 || snap.ThermalShutdownRacks > 0 || snap.UnpoweredRacks > 0) ? MsrImGuiStyle.StatusErr
                           : (snap.ThrottlingRacks > 0 || snap.WarmRacks > 0) ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("DATACENTER STATUS", statusVal, statusSub, statusAcc),
                new MsrKpiItem(crTitle, crVal, crSub, crAcc),
                new MsrKpiItem("COMPUTE & GPU", compVal, compSub, compAcc),
                new MsrKpiItem("SAN & FABRIC", sanVal, sanSub, sanAcc),
                new MsrKpiItem("ACTIVE POWER", MsrHardwareSpecs.FormatPower(snap.TotalWatts), pwrSub, pwrAcc));
        }
    }
}
