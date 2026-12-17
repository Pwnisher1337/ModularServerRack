using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 5: Live NOC Monitoring &amp; Root-Cause Health Triage (evolved from Workloads).
    /// Orchestrates Health &amp; Triage (Bottlenecks + Heatmap), All VMs Explorer, and Telemetry &amp; Capacity,
    /// caching bottlenecks, tiles, KPI strings, and VM triage indices per 0.5s snapshot refresh for 0 B/frame UI draw.
    /// </summary>
    internal sealed class MsrMonitoringTab : IMsrConsoleTab
    {
        private readonly MsrBottleneckCollector _bottlenecks = new MsrBottleneckCollector();
        private readonly MsrMonitoringTriageView _triageView = new MsrMonitoringTriageView();
        private readonly MsrHostHeatmapView _heatmapView = new MsrHostHeatmapView();
        private readonly MsrMonitoringAllVmsView _allVmsView = new MsrMonitoringAllVmsView();
        private readonly MsrMonitoringTelemetryView _telemetryView = new MsrMonitoringTelemetryView();

        private readonly List<MsrNetworkSnapshot> _scopeSnaps = new List<MsrNetworkSnapshot>(8);
        private readonly List<MsrActiveContract> _scopeContracts = new List<MsrActiveContract>(32);
        private readonly List<MsrHypervisorEngine.MsrRdVmEntry> _scopeRdVms = new List<MsrHypervisorEngine.MsrRdVmEntry>(32);

        private bool _allLinkedSites;
        private string _tabLabel = "Monitoring";
        private string _kpiBnVal = "0 NOMINAL";
        private string _kpiBnSub = "All hosts & queues healthy";
        private Vector4 _kpiBnCol = MsrImGuiStyle.StatusOk;

        private string _kpiDelayVal = "0 ms";
        private string _kpiDelaySub = "No active hosts";
        private Vector4 _kpiDelayCol = MsrImGuiStyle.StatusOk;

        private string _kpiVmVal = "0/0 VMs";
        private string _kpiVmSub = "0 Issue · 0 Pinned · 0 R&D";
        private Vector4 _kpiVmCol = MsrImGuiStyle.StatusOk;

        private string _kpiSanVal = "0 ms wait";
        private string _kpiSanSub = "0.0/0.0 GB/s · OK";
        private Vector4 _kpiSanCol = MsrImGuiStyle.StatusOk;

        private string _kpiFabVal = "0.0°C peak";
        private string _kpiFabSub = "WAN 0.0/0G · LAN 0/0 srv";
        private Vector4 _kpiFabCol = MsrImGuiStyle.StatusOk;

        private string _subTabHealthLabel = "Health & Triage";
        private string _subTabVmsLabel = "All VMs (0)";

        public MsrConsoleTabId Id => MsrConsoleTabId.Monitoring;

        public bool IsVisible(MsrConsoleContext ctx) => true;

        public string GetTabLabel(MsrConsoleContext ctx) => _tabLabel;

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _allLinkedSites = false;
            _scopeSnaps.Clear();
            _scopeContracts.Clear();
            _scopeRdVms.Clear();
            _bottlenecks.Reset();
            _triageView.Reset();
            _heatmapView.Reset();
            _allVmsView.Reset();
            _telemetryView.Reset();
            _tabLabel = "Monitoring";
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx?.Snapshot;
            if (snap == null) return;

            if (!ctx.HasUpLinkedSites)
                _allLinkedSites = false;

            RebuildScopeCollections(ctx);
            _bottlenecks.CollectMultiSite(ctx, _scopeSnaps, _scopeContracts, _scopeRdVms);
            _heatmapView.MarkDirty();
            _allVmsView.MarkDirty();

            RebuildCachedLabels(ctx, snap);
        }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx) { }

        public bool TryHandleEscape(MsrConsoleContext ctx) => false;

        public void OnClose(MsrConsoleContext ctx) { }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx?.Snapshot;
            if (snap == null) return;

            if (snap.TotalRacks == 0)
            {
                ctx.DrawNoRacksNotice();
                return;
            }

            // 1. 5-Card Interactive Operational Triage KPI Strip
            int clickedCard = MsrImGuiWidgets.KpiStripInteractive(
                "MonKpi",
                new MsrKpiItem("ACTIVE BOTTLENECKS", _kpiBnVal, _kpiBnSub, _kpiBnCol),
                new MsrKpiItem("WORST HOST DELAY", _kpiDelayVal, _kpiDelaySub, _kpiDelayCol),
                new MsrKpiItem("VM FLEET HEALTH", _kpiVmVal, _kpiVmSub, _kpiVmCol),
                new MsrKpiItem("SAN & DISK I/O", _kpiSanVal, _kpiSanSub, _kpiSanCol),
                new MsrKpiItem("FABRIC & THERMAL", _kpiFabVal, _kpiFabSub, _kpiFabCol));

            if (clickedCard == 0 || clickedCard == 4)
            {
                ctx.MonitoringSubTab = MsrMonitoringSubTab.HealthAndTriage;
            }
            else if (clickedCard == 1)
            {
                MsrVmTriageFilter f = _bottlenecks.MaxHostDelayMs < 12f && _bottlenecks.ClockCappedVmCount > 0
                    ? MsrVmTriageFilter.ClockCapped
                    : MsrVmTriageFilter.HighDelay;
                ctx.OpenMonitoringVms(f);
            }
            else if (clickedCard == 2)
            {
                ctx.OpenMonitoringVms(_bottlenecks.IssueVmCount > 0 ? MsrVmTriageFilter.IssuesOnly : MsrVmTriageFilter.All);
            }
            else if (clickedCard == 3)
            {
                ctx.MonitoringSubTab = MsrMonitoringSubTab.TelemetryAndCapacity;
            }

            ImGui.Spacing();

            // 2. Sub-Tab Bar + Right-Aligned Pop-Out Telemetry Toggle
            if (MsrImGuiWidgets.Button($"{_subTabHealthLabel}##mon_st0",
                    ctx.MonitoringSubTab == MsrMonitoringSubTab.HealthAndTriage ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                ctx.MonitoringSubTab = MsrMonitoringSubTab.HealthAndTriage;

            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"{_subTabVmsLabel}##mon_st1",
                    ctx.MonitoringSubTab == MsrMonitoringSubTab.AllVms ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                ctx.MonitoringSubTab = MsrMonitoringSubTab.AllVms;

            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Telemetry & Capacity##mon_st2",
                    ctx.MonitoringSubTab == MsrMonitoringSubTab.TelemetryAndCapacity ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                ctx.MonitoringSubTab = MsrMonitoringSubTab.TelemetryAndCapacity;

            if (ctx.LinkedSites.Count > 0)
            {
                int upLinked = CountUpLinkedSites(ctx);
                ImGui.SameLine(0f, 14f);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Scope:");
                ImGui.SameLine(0f, 4f);
                if (MsrImGuiWidgets.Button("Local Site##mon_sc_loc", !_allLinkedSites ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                {
                    if (_allLinkedSites)
                    {
                        _allLinkedSites = false;
                        OnSnapshotRefreshed(ctx);
                    }
                }
                ImGui.SameLine(0f, 4f);
                bool canAll = upLinked > 0;
                string allLbl = $"All Linked Sites ({upLinked + 1})##mon_sc_all";
                if (MsrImGuiWidgets.ControlButton(allLbl, _allLinkedSites && canAll ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark, !canAll))
                {
                    if (!_allLinkedSites)
                    {
                        _allLinkedSites = true;
                        OnSnapshotRefreshed(ctx);
                    }
                }
                if (ImGui.IsItemHovered() && !canAll)
                    MsrImGuiWidgets.SetHoverHint("All paired site tunnels are currently DOWN/BLOCKED — only Local Site metrics are live.", MsrHintTone.Warn, "TUNNELS");
            }

            string popLbl = ctx.TelemetryPopup.IsOpen ? "Close Telemetry Popup##MonPopOut" : "Pop Out Telemetry##MonPopOut";
            float popW = MsrImGuiWidgets.MeasureButtonWidth(popLbl) + 4f;
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(popW, minGap: 8f);
            if (MsrImGuiWidgets.Button(popLbl, ctx.TelemetryPopup.IsOpen ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.TelemetryPopup.Toggle();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // 3. Active Sub-Tab Body
            if (_scopeSnaps.Count == 0)
                RebuildScopeCollections(ctx);

            switch (ctx.MonitoringSubTab)
            {
                case MsrMonitoringSubTab.AllVms:
                    _allVmsView.Draw(ctx, _scopeContracts, _scopeRdVms);
                    break;
                case MsrMonitoringSubTab.TelemetryAndCapacity:
                    _telemetryView.Draw(ctx, _scopeSnaps, _scopeContracts, _scopeRdVms);
                    break;
                default:
                    _triageView.Draw(ctx, _bottlenecks, _heatmapView, _scopeSnaps);
                    break;
            }
        }

        private static int CountUpLinkedSites(MsrConsoleContext ctx)
        {
            int count = 0;
            if (ctx == null) return 0;
            for (int i = 0; i < ctx.LinkedSites.Count; i++)
            {
                if (ctx.LinkedSites[i].IsUp && ctx.LinkedSites[i].Snapshot != null)
                    count++;
            }
            return count;
        }

        private void RebuildScopeCollections(MsrConsoleContext ctx)
        {
            _scopeSnaps.Clear();
            _scopeContracts.Clear();
            _scopeRdVms.Clear();
            if (ctx?.Snapshot == null) return;

            _scopeSnaps.Add(ctx.Snapshot);
            if (_allLinkedSites && ctx.HasUpLinkedSites)
            {
                for (int i = 0; i < ctx.LinkedSites.Count; i++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                    if (ls.IsUp && ls.Snapshot != null)
                        _scopeSnaps.Add(ls.Snapshot);
                }
            }

            for (int si = 0; si < _scopeSnaps.Count; si++)
            {
                MsrNetworkSnapshot sn = _scopeSnaps[si];
                List<MsrActiveContract> sc = MsrHypervisorEngine.GetContractsForSnapshot(sn);
                for (int ci = 0; ci < sc.Count; ci++)
                {
                    MsrActiveContract c = sc[ci];
                    bool dup = false;
                    for (int k = 0; k < _scopeContracts.Count; k++)
                    {
                        if (_scopeContracts[k].ContractId == c.ContractId) { dup = true; break; }
                    }
                    if (!dup) _scopeContracts.Add(c);
                }

                List<MsrHypervisorEngine.MsrRdVmEntry> rd = MsrHypervisorEngine.GetRdVmsForSnapshot(sn);
                for (int ri = 0; ri < rd.Count; ri++)
                {
                    MsrHypervisorEngine.MsrRdVmEntry re = rd[ri];
                    bool dup = false;
                    if (re.Vm != null)
                    {
                        for (int k = 0; k < _scopeRdVms.Count; k++)
                        {
                            if (_scopeRdVms[k].Vm != null && _scopeRdVms[k].Vm.VmId == re.Vm.VmId) { dup = true; break; }
                        }
                    }
                    if (!dup) _scopeRdVms.Add(re);
                }
            }
        }

        private void RebuildCachedLabels(MsrConsoleContext ctx, MsrNetworkSnapshot snap)
        {
            if (snap.TotalRacks == 0)
            {
                _tabLabel = "Monitoring";
                return;
            }

            int crit = _bottlenecks.CriticalCount;
            int warn = _bottlenecks.WarningCount;

            _tabLabel = crit > 0 ? $"Monitoring (!{crit})"
                      : warn > 0 ? $"Monitoring ({warn})"
                      : "Monitoring";

            _subTabHealthLabel = crit > 0 ? $"Health & Triage (!{crit})"
                               : warn > 0 ? $"Health & Triage ({warn})"
                               : "Health & Triage";

            int allVms = _bottlenecks.TotalCustomerVms + _bottlenecks.RdVmCount;
            _subTabVmsLabel = _bottlenecks.IssueVmCount > 0
                ? $"All VMs ({allVms}) [!{_bottlenecks.IssueVmCount}]"
                : $"All VMs ({allVms})";

            // KPI 1: Active Bottlenecks
            if (crit > 0)
            {
                _kpiBnVal = $"{crit} CRITICAL";
                _kpiBnSub = warn > 0 ? $"{warn} warning(s) · Click to triage" : "Click to triage root causes";
                _kpiBnCol = MsrImGuiStyle.StatusErr;
            }
            else if (warn > 0)
            {
                _kpiBnVal = $"{warn} WARN";
                _kpiBnSub = "Click to triage warnings";
                _kpiBnCol = MsrImGuiStyle.StatusWarn;
            }
            else if (_bottlenecks.AdvisoryCount > 0)
            {
                _kpiBnVal = $"{_bottlenecks.AdvisoryCount} ADVISORY";
                _kpiBnSub = "Pre-throttle thermal notices";
                _kpiBnCol = MsrImGuiStyle.AccentOrange;
            }
            else
            {
                _kpiBnVal = "0 NOMINAL";
                _kpiBnSub = "All hosts & queues healthy";
                _kpiBnCol = MsrImGuiStyle.StatusOk;
            }

            // KPI 2: Worst Host Delay
            float delay = _bottlenecks.MaxHostDelayMs;
            _kpiDelayVal = $"{delay:F0} ms";
            string hostTxt = string.IsNullOrEmpty(_bottlenecks.WorstHostName) ? "No active load" : _bottlenecks.WorstHostName;
            _kpiDelaySub = $"{hostTxt} · {_bottlenecks.ClockCappedVmCount} Clock-Cap";
            _kpiDelayCol = delay > 22f ? MsrImGuiStyle.StatusErr
                         : (delay > 12f || _bottlenecks.ClockCappedVmCount > 0) ? MsrImGuiStyle.StatusWarn
                         : MsrImGuiStyle.StatusOk;

            // KPI 3: VM Fleet Health
            _kpiVmVal = $"{_bottlenecks.HealthyCustomerVms}/{_bottlenecks.TotalCustomerVms} VMs";
            _kpiVmSub = $"{_bottlenecks.IssueVmCount} Issue · {_bottlenecks.PinnedVmCount} Pinned · {_bottlenecks.RdVmCount} R&D";
            _kpiVmCol = _bottlenecks.IssueVmCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;

            // KPI 4: SAN & Disk I/O
            _kpiSanVal = $"{_bottlenecks.WorstGroupSanDelayMs:F0} ms wait";
            string sanSt = _bottlenecks.AnySanFull ? "SAN FULL"
                         : _bottlenecks.AnySanHigh ? "SAN HIGH"
                         : "OK";
            _kpiSanSub = $"{_bottlenecks.LiveSanIoGBps:F1}/{_bottlenecks.CapSanIoGBps:F1} GB/s · {sanSt}";
            _kpiSanCol = _bottlenecks.AnySanFull || _bottlenecks.WorstGroupSanDelayMs > 25f ? MsrImGuiStyle.StatusErr
                       : (_bottlenecks.AnySanHigh || _bottlenecks.WorstGroupSanDelayMs >= 10f) ? MsrImGuiStyle.StatusWarn
                       : MsrImGuiStyle.StatusOk;

            // KPI 5: Fabric & Thermal (aggregated across active monitoring scope)
            float peakTemp = 0f;
            float sumWanCap = 0f;
            int sumManagedSrv = 0;
            int sumLanCap = 0;
            bool anyErrFab = false;
            bool anyWarnFab = false;

            for (int i = 0; i < _scopeSnaps.Count; i++)
            {
                MsrNetworkSnapshot s = _scopeSnaps[i];
                if (s == null) continue;
                if (s.MaxRackTempC > peakTemp) peakTemp = s.MaxRackTempC;
                sumWanCap += s.TotalWanBandwidthGbps;
                sumManagedSrv += s.ManagedServers;
                sumLanCap += s.TotalLanMaxServers;
                if (s.ThermalShutdownRacks > 0 || s.EnvFaultRacks > 0 || s.LanCapacityShortfall ||
                    s.IsBridgedAirGapBroken || (s.SdnDiagnostics != null && s.SdnDiagnostics.HasBridgedFault))
                    anyErrFab = true;
                if (s.ThrottlingRacks > 0 || s.WarmRacks > 0)
                    anyWarnFab = true;
            }

            _kpiFabVal = $"{peakTemp:F1}°C peak";
            _kpiFabSub = $"WAN {_bottlenecks.LiveWanGbps:F1}/{sumWanCap:F0}G · LAN {sumManagedSrv}/{sumLanCap} srv";
            _kpiFabCol = anyErrFab ? MsrImGuiStyle.StatusErr
                       : (anyWarnFab || (sumWanCap > 0.01f && _bottlenecks.LiveWanGbps >= sumWanCap * 0.92f)) ? MsrImGuiStyle.StatusWarn
                       : MsrImGuiStyle.StatusOk;
        }
    }
}
