using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 1: Executive Datacenter NOC Dashboard combining clickable health &amp; revenue KPIs,
    /// prioritized actionable incidents, an MSR-VE Infrastructure &amp; Cluster grid with compact
    /// Rack Health pills, and a Live Operations Pulse (Telemetry + Contracts + Living R&amp;D).
    /// </summary>
    internal sealed class MsrOverviewTab : IMsrConsoleTab
    {
        private readonly MsrOverviewCommissioningView _commissioningView = new MsrOverviewCommissioningView();
        private readonly MsrOverviewIncidentsView _incidentsView = new MsrOverviewIncidentsView();
        private readonly MsrOverviewInfraView _infraView = new MsrOverviewInfraView();
        private readonly MsrOverviewSidebarView _sidebarView = new MsrOverviewSidebarView();
        private bool _forceShowGuideLocal;

        public MsrConsoleTabId Id => MsrConsoleTabId.Overview;

        public bool IsVisible(MsrConsoleContext ctx) => true;

        public string GetTabLabel(MsrConsoleContext ctx) => "Overview";

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _forceShowGuideLocal = false;
            _incidentsView.Reset();
            _infraView.Reset();
            _sidebarView.Reset();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx)
        {
        }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx)
        {
            _infraView.ClearConfirmations();
        }

        public bool TryHandleEscape(MsrConsoleContext ctx)
        {
            return _infraView.TryHandleEscape();
        }

        public void OnClose(MsrConsoleContext ctx)
        {
            _infraView.ClearConfirmations();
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
            // 1. INTERACTIVE EXECUTIVE 5-CARD KPI STRIP
            // =================================================================
            DrawExecutiveKpiStrip(ctx, snap, live);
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
            // 2. PRIORITIZED INCIDENT FEED / QUIET NOMINAL STRIP
            // =================================================================
            bool showGuideBtn = !showGuide || _forceShowGuideLocal;
            _incidentsView.Draw(ctx, showGuideBtn, _forceShowGuideLocal, () => _forceShowGuideLocal = !_forceShowGuideLocal);
            ImGui.Spacing();

            // =================================================================
            // 3. 2-COLUMN NOC BODY (LEFT ~58%: MSR-VE INFRASTRUCTURE & RACKS, RIGHT ~42%: LIVE OPERATIONS PULSE)
            // =================================================================
            float totalAvailW = ImGui.GetContentRegionAvail().x;
            const float colGap = 10f;
            float leftW = Mathf.Clamp(Mathf.Floor((totalAvailW - colGap) * 0.58f), 420f, Mathf.Max(420f, totalAvailW - 340f));

            if (ImGui.BeginChild("##OverviewLeftCol", new Vector2(leftW, 0f), false))
            {
                _infraView.Draw(ctx);
            }
            ImGui.EndChild();

            ImGui.SameLine(0f, colGap);

            if (ImGui.BeginChild("##OverviewRightCol", Vector2.zero, true))
            {
                _sidebarView.Draw(ctx, live, netContracts);
            }
            ImGui.EndChild();
        }

        private void DrawExecutiveKpiStrip(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrNetworkLiveSummary live)
        {
            int upLinked = 0;
            int totalClusters = snap.Groups.Count;
            for (int i = 0; i < ctx.LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                if (ls != null && ls.IsUp && ls.Snapshot != null)
                {
                    upLinked++;
                    totalClusters += ls.Snapshot.Groups.Count;
                }
            }

            // Card 0: Health & MSR-VE Topology
            string statusVal = _incidentsView.CriticalCount > 0 ? $"{_incidentsView.CriticalCount} CRITICAL"
                             : _incidentsView.TotalCount > 0 ? $"{_incidentsView.TotalCount} ALERT{(_incidentsView.TotalCount == 1 ? "" : "S")}"
                             : snap.TotalRacks == 0 ? "NO RACKS"
                             : "NOMINAL";
            Vector4 statusAcc = _incidentsView.CriticalCount > 0 ? MsrImGuiStyle.StatusErr
                              : _incidentsView.TotalCount > 0 ? MsrImGuiStyle.StatusWarn
                              : snap.TotalRacks == 0 ? MsrImGuiStyle.TextMuted
                              : MsrImGuiStyle.StatusOk;
            string statusSub = upLinked > 0
                ? $"{1 + upLinked} Sites · {totalClusters} Clusters · {snap.OnlineRacks}/{snap.TotalRacks}R"
                : $"{totalClusters} Cluster{(totalClusters == 1 ? "" : "s")} · {snap.OnlineRacks}/{snap.TotalRacks} Racks";

            // Card 1: Revenue & Credits
            long acctCr = MsrHypervisorEngine.AccountCredits;
            string crTitle = acctCr < 0L ? "SLA DEBT" : "REVENUE & CREDITS";
            string crVal = $"{acctCr:N0} Cr";
            string crSub = acctCr < 0L
                ? $"{live.ActiveContracts} contracts · paying debt"
                : live.PausedSlaCount > 0
                    ? $"+{live.SlaIncomePerHr:N0} Cr/hr ({live.PausedSlaCount} paused)"
                    : live.ActiveContracts > 0
                        ? $"+{live.SlaIncomePerHr:N0} Cr/hr · Mkt {MsrGlobalMarketEngine.CompositeMarketMultiplier:F2}x"
                        : $"0 active · Mkt {MsrGlobalMarketEngine.CompositeMarketMultiplier:F2}x";
            Vector4 crAcc = acctCr < 0L ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange;

            // Card 2: Compute, GPU & VMs (keep Customer VMs distinct from R&D Lab VMs!)
            string compVal = snap.TotalCpuCores > 0
                ? $"CPU {live.CpuUtilPct:F0}% · RAM {live.RamUtilPct:F0}%"
                : "0 Compute";
            string vmPart = live.RdVmCount > 0
                ? $"{live.RunningVms}/{live.TotalVms} Cust · {live.RdVmCount} R&D"
                : $"{live.RunningVms}/{live.TotalVms} VMs";
            string gpuPart = snap.TotalGpuCores > 0 ? $" · GPU {live.GpuUtilPct:F0}%" : $" · {snap.TotalCpuCores} pCPU";
            string compSub = $"{vmPart}{gpuPart}";
            Vector4 compAcc = live.CpuContention ? MsrImGuiStyle.StatusErr
                            : (live.CpuUtilPct > 85f || live.RamUtilPct > 90f) ? MsrImGuiStyle.StatusWarn
                            : MsrImGuiStyle.UnitCompute;

            // Card 3: SAN Storage & WAN Fabric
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
                                ? $"WAN {live.LiveWanGbps:F1}/{snap.TotalWanBandwidthGbps:F0}G · LAN {snap.ManagedServers}/{snap.TotalLanMaxServers}"
                                : "No WAN Uplink";
            Vector4 sanAcc = (zeroLan || snap.LanCapacityShortfall || live.AnySanFull) ? MsrImGuiStyle.StatusErr
                           : live.AnySanHigh ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.UnitStorage;

            // Card 4: Active Power & Thermal
            string pwrVal = $"{MsrHardwareSpecs.FormatPower(snap.TotalWatts)} · {snap.MaxRackTempC:F0}°C";
            string pwrSub = snap.EnvFaultRacks > 0 ? $"{snap.EnvFaultRacks} RACK ENV FAULT!"
                          : snap.ThermalShutdownRacks > 0 ? $"{snap.ThermalShutdownRacks} RACK OVERHEAT!"
                          : snap.ThrottlingRacks > 0 ? $"{snap.ThrottlingRacks} throttling · Peak {MsrHardwareSpecs.FormatPower(snap.TotalPeakWatts)}"
                          : $"Peak {MsrHardwareSpecs.FormatPower(snap.TotalPeakWatts)} · {snap.UsedU}/{snap.TotalU} U";
            Vector4 pwrAcc = (snap.EnvFaultRacks > 0 || snap.ThermalShutdownRacks > 0 || snap.UnpoweredRacks > 0) ? MsrImGuiStyle.StatusErr
                           : (snap.ThrottlingRacks > 0 || snap.WarmRacks > 0) ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.StatusOk;

            int clicked = MsrImGuiWidgets.KpiStripInteractive(
                "OvKpi",
                new MsrKpiItem("HEALTH & SITES", statusVal, statusSub, statusAcc),
                new MsrKpiItem(crTitle, crVal, crSub, crAcc),
                new MsrKpiItem("COMPUTE & VMs", compVal, compSub, compAcc),
                new MsrKpiItem("SAN & FABRIC", sanVal, sanSub, sanAcc),
                new MsrKpiItem("POWER & THERMAL", pwrVal, pwrSub, pwrAcc));

            if (clicked == 0)
            {
                if (_incidentsView.TotalCount > 0)
                    ctx.OpenMonitoring(MsrMonitoringSubTab.HealthAndTriage);
                else
                    ctx.SwitchTab(MsrConsoleTabId.MsrVe);
            }
            else if (clicked == 1)
            {
                ctx.OpenContracts(MsrContractsSubTab.Active);
            }
            else if (clicked == 2)
            {
                ctx.OpenMonitoring(MsrMonitoringSubTab.AllVms);
            }
            else if (clicked == 3)
            {
                ctx.OpenSiteSecurity(snap.ScopeId);
            }
            else if (clicked == 4)
            {
                ctx.SwitchTab(MsrConsoleTabId.Hardware);
            }
        }
    }
}
