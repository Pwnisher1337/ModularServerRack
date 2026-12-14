using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 5: Network-wide resource utilization pools, live Hypervisor VMs across all groups, and 8-path readiness matrix.
    /// </summary>
    internal sealed class MsrWorkloadsTab : IMsrConsoleTab
    {
        private readonly MsrVmViewState _vmViewState = new MsrVmViewState();

        public MsrConsoleTabId Id => MsrConsoleTabId.Workloads;

        public string GetTabLabel(MsrConsoleContext ctx) => "Workloads";

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _vmViewState.Reset();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx) { }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx) { }

        public bool TryHandleEscape(MsrConsoleContext ctx) => false;

        public void OnClose(MsrConsoleContext ctx) { }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            List<MsrActiveContract> netContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(snap);

            int usedContractVcpu = 0, usedRam = 0, usedGpuVram = 0, totalVms = 0, runningVms = 0, runningRdVms = 0;
            float liveContractMhz = 0f, demandContractMhz = 0f, liveRdMhz = 0f;
            float usedGpuTf = 0f, usedStorTb = 0f, usedStorIo = 0f, usedWanGbps = 0f;

            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                usedContractVcpu += c.TotalCpuCores;
                liveContractMhz += c.TotalLiveCpuMhz;
                demandContractMhz += c.TotalDemandCpuMhz;
                usedRam += c.TotalRamGb;
                usedGpuTf += c.TotalGpuTflops;
                usedGpuVram += c.TotalGpuVramGb;
                usedStorTb += c.TotalStorageTb;
                usedStorIo += c.TotalStorageIoGbps;
                usedWanGbps += c.TotalWanGbps;
                totalVms += c.Vms.Count;
                runningVms += c.RunningVmCount;
            }
            for (int i = 0; i < rdVms.Count; i++)
            {
                MsrVmInstance vm = rdVms[i].Vm;
                if (vm.IsHoldingPoolResources)
                {
                    liveRdMhz += vm.LiveCpuMhz;
                    usedRam += vm.RamGb;
                    usedGpuTf += vm.GpuTflops;
                    usedGpuVram += vm.GpuVramGb;
                }
                if (vm.Status == MsrVmStatus.Running || vm.Status == MsrVmStatus.Downloading || vm.Status == MsrVmStatus.Degraded)
                    runningRdVms++;
            }

            long wkScopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            for (int g = 0; g < snap.Groups.Count; g++)
                usedStorTb += MsrResearchEngine.GetGroupRdStorageUsedTb(wkScopeId, snap.Groups[g].GroupName);

            float totalLiveCpuMhz = liveContractMhz + liveRdMhz;
            bool netCpuContention = snap.TotalCpuMhz > 1f && demandContractMhz > snap.TotalCpuMhz * 1.01f;
            float netVcpuRatio = snap.TotalCpuCores > 0 ? (float)usedContractVcpu / snap.TotalCpuCores : 0f;

            int totalAllVms = totalVms + rdVms.Count;
            int runningAllVms = runningVms + runningRdVms;
            string vmSummary = rdVms.Count > 0
                ? $"{runningAllVms}/{totalAllVms} VMs ({rdVms.Count} R&D)"
                : $"{runningVms}/{totalVms} VMs";

            MsrImGuiWidgets.SectionHeader("LIVE NETWORK HARDWARE & UTILIZATION",
                $"{vmSummary} · Active {MsrHardwareSpecs.FormatPower(snap.TotalWatts)} / Peak {MsrHardwareSpecs.FormatPower(snap.TotalPeakWatts)}");
            ImGui.Spacing();

            MsrResourcePoolBars.DrawWholeNetworkPoolTable(
                "##PoolTable",
                snap,
                totalLiveCpuMhz,
                demandContractMhz,
                netCpuContention,
                usedContractVcpu,
                netVcpuRatio,
                usedRam,
                usedGpuTf,
                usedGpuVram,
                usedStorTb,
                usedStorIo,
                usedWanGbps);

            ImGui.Spacing();
            string liveVmsHint = rdVms.Count > 0 && netContracts.Count > 0
                ? $"{runningAllVms} running · {netContracts.Count} contract(s) + {rdVms.Count} R&D worker(s)"
                : rdVms.Count > 0
                    ? $"{runningRdVms} R&D worker VM(s) active across farm"
                    : $"{runningVms} running across {netContracts.Count} contract(s)";
            MsrImGuiWidgets.SectionHeader($"LIVE HYPERVISOR VMs ({totalAllVms})", liveVmsHint, MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            if (totalAllVms == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "NoActiveVmsInfo",
                    "No VMs currently deployed on this network",
                    "Accept a Contract from the Contracts tab or start a Research project on an R&D-enabled Server Group to spawn live VMs onto your farm.",
                    MsrImGuiStyle.TextSecondary,
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Open Contract Offers##WkToOffers", MsrImGuiStyle.ToneOrange))
                            ctx.OpenContracts(MsrContractsSubTab.Offers);
                    });
            }
            else
            {
                string grpFilter = ctx.WorkloadsGroupFilter;
                bool hasGroupPicker = snap.Groups.Count > 1 || !string.IsNullOrEmpty(grpFilter);
                MsrVmTableView.DrawGroupedOrFlatNetworkVms(
                    ctx,
                    "##LiveVmsTable",
                    netContracts,
                    rdVms,
                    grpFilter,
                    _vmViewState,
                    drawLeadingControl: hasGroupPicker
                        ? (System.Action)(() => MsrGroupPicker.DrawGroupFilterComboInline(snap, "##WorkloadsGrpFilter", ref grpFilter))
                        : null);
                ctx.WorkloadsGroupFilter = grpFilter;
            }

            ImGui.Spacing();
            MsrImGuiWidgets.SectionHeader("8 HOSTING PATHS — WHOLE-NETWORK READINESS", "Per-Group readiness in Groups tab", MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            List<MsrHostingPathReadiness> networkPaths = MsrServerGroups.EvaluateHostingPaths(
                snap.TotalCpuCores,
                snap.TotalRamGb,
                snap.TotalGpuTflops,
                snap.TotalGpuVramGb,
                snap.TotalStorageTb,
                snap.TotalStorageThroughputGbps,
                snap.TotalLanMaxServers,
                snap.LanCapacityShortfall,
                snap.TotalWanBandwidthGbps,
                snap.BestWanTier,
                snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline,
                snap.SecurityLevel);

            MsrHostingPathsTable.Draw("##HostingPathsTable", networkPaths);
        }
    }
}
