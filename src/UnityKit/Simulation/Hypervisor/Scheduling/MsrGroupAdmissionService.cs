using System;
using System.Collections.Generic;
using ModularServerRack.UI;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Evaluates Server Group resource headroom, Dedicated lease exclusivity &amp; hardware floors,
    /// Security/Firewall gates, and pre-acceptance admission checks.
    /// </summary>
    internal static class MsrGroupAdmissionService
    {
        public static MsrGroupAllocation ComputeGroupAllocation(
            MsrNetworkSnapshot snap, string groupName, int excludeContractId = 0)
        {
            var alloc = new MsrGroupAllocation();
            if (snap == null || string.IsNullOrEmpty(groupName)) return alloc;

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            alloc.OvercommitCapRatio = MsrHypervisorContext.GetGroupOvercommitRatio(scopeId, groupName);
            alloc.SanThinRatio = MsrHypervisorContext.GetGroupSanThinRatio(scopeId, groupName);

            float dayPeakMhz = 0f, nightPeakMhz = 0f, transitionMhz = 0f;
            List<MsrActiveContract> netContracts = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                if (c.ContractId == excludeContractId) continue;

                bool hostedHere = string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase);
                bool migratingIn = c.Phase == MsrContractPhase.Migrating &&
                                   (c.MigratingToScopeId == 0L || c.MigratingToScopeId == scopeId) &&
                                   string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase);

                if (!hostedHere && !migratingIn) continue;

                if (hostedHere) alloc.ActiveContractCount++;
                if (migratingIn) alloc.IncomingMigrationCount++;
                if (hostedHere && c.PendingOrder != null) alloc.PendingOrderCount++;

                alloc.TotalVmCount += c.Vms.Count;
                alloc.RunningVmCount += c.RunningVmCount;
                alloc.CommittedCpuCores += c.TotalCpuCores;
                if (hostedHere)
                {
                    alloc.ContractDemandCpuMhz += c.TotalDemandCpuMhz;
                    alloc.ContractLiveCpuMhz += c.TotalLiveCpuMhz;
                    alloc.LiveRamGb += c.TotalLiveRamGb;
                    alloc.ContractDemandGpuMhz += c.TotalDemandGpuMhz;
                    alloc.ContractLiveGpuMhz += c.TotalLiveGpuMhz;
                    alloc.LiveStorageIoGbps += c.TotalLiveStorageIoGbps;
                    alloc.LiveWanGbps += c.TotalLiveWanGbps;
                    alloc.LiveLanGbps += c.TotalLiveLanGbps;
                }
                alloc.CommittedRamGb += c.TotalRamGb;
                alloc.CommittedGpuCores += c.TotalGpuCores;
                alloc.CommittedGpuVramGb += c.TotalGpuVramGb;
                alloc.CommittedCustomerStorageTb += c.TotalStorageTb;
                alloc.LiveCustomerStorageTb += hostedHere ? c.TotalLiveStorageTb : (c.TotalLiveStorageTb * c.MigrationFraction);
                alloc.CommittedStorageIoGbps += c.TotalStorageIoGbps;
                alloc.CommittedWanGbps += c.TotalWanGbps;

                if (c.Phase != MsrContractPhase.Terminating || c.IsInOffboardNotice)
                {
                    for (int vi = 0; vi < c.Vms.Count; vi++)
                    {
                        MsrVmInstance vm = c.Vms[vi];
                        if (vm.Status == MsrVmStatus.ShuttingDown) continue;
                        float baseMhz = MsrContractGenerator.EstimateVmBaselineMhz(
                            c.Tier, c.Path, vm.Name, vm.CpuCores, MsrDiurnalProfile.AlwaysOn);
                        switch (c.DiurnalProfile)
                        {
                            case MsrDiurnalProfile.DayPeak:
                                dayPeakMhz += baseMhz * 1.15f;
                                nightPeakMhz += baseMhz * 0.55f;
                                transitionMhz += baseMhz * 1.00f;
                                break;
                            case MsrDiurnalProfile.OffPeak:
                                dayPeakMhz += baseMhz * 0.55f;
                                nightPeakMhz += baseMhz * 1.15f;
                                transitionMhz += baseMhz * 1.00f;
                                break;
                            default:
                                dayPeakMhz += baseMhz;
                                nightPeakMhz += baseMhz;
                                transitionMhz += baseMhz;
                                break;
                        }
                    }
                }
            }

            // Also include cross-site incoming migrations whose AnchorRackRefId is on a remote site but MigratingToScopeId == scopeId!
            if (scopeId > 0L)
            {
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    if (c == null || c.ContractId == excludeContractId) continue;
                    if (c.Phase != MsrContractPhase.Migrating || c.MigratingToScopeId != scopeId) continue;
                    if (!string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (netContracts.Contains(c)) continue;

                    alloc.IncomingMigrationCount++;
                    alloc.TotalVmCount += c.Vms.Count;
                    alloc.CommittedCpuCores += c.TotalCpuCores;
                    alloc.CommittedRamGb += c.TotalRamGb;
                    alloc.CommittedGpuCores += c.TotalGpuCores;
                    alloc.CommittedGpuVramGb += c.TotalGpuVramGb;
                    alloc.CommittedCustomerStorageTb += c.TotalStorageTb;
                    alloc.LiveCustomerStorageTb += c.TotalLiveStorageTb * c.MigrationFraction;
                    alloc.CommittedStorageIoGbps += c.TotalStorageIoGbps;
                    alloc.CommittedWanGbps += c.TotalWanGbps;
                }
            }
            alloc.EstimatedPeakCpuMhz = Math.Max(dayPeakMhz, Math.Max(nightPeakMhz, transitionMhz));

            float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, groupName);
            alloc.RdStorageTb = rdTb > 0.01f ? rdTb : 0f;
            alloc.CommittedStorageTb = alloc.CommittedCustomerStorageTb + alloc.RdStorageTb;

            // Check live physical MHz contention, host scheduling delays & SAN thresholds against online hardware
            alloc.GroupSanIoDelayMs = MsrHypervisorContext.GetGroupSanIoDelayMs(scopeId, groupName);
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                MsrGroupSnapshot grpSnap = snap.Groups[g];
                if (string.Equals(grpSnap.GroupName, groupName, StringComparison.OrdinalIgnoreCase))
                {
                    float poolMhz = grpSnap.OnlineCpuMhz;
                    if (poolMhz > 1f && alloc.ContractDemandCpuMhz > poolMhz * 1.01f)
                        alloc.HasCpuContention = true;
                    float poolGpuMhz = grpSnap.OnlineGpuMhz;
                    if (poolGpuMhz > 1f && alloc.ContractDemandGpuMhz > poolGpuMhz * 1.01f)
                        alloc.HasGpuContention = true;

                    for (int m = 0; m < grpSnap.Members.Count; m++)
                    {
                        MsrGroupMemberSnapshot mem = grpSnap.Members[m];
                        if (!mem.Unit.IsCompute) continue;
                        if (mem.Unit.HostCpuDelayMs > alloc.WorstHostCpuDelayMs)
                            alloc.WorstHostCpuDelayMs = mem.Unit.HostCpuDelayMs;
                        if (mem.Unit.HostGpuDelayMs > alloc.WorstHostGpuDelayMs)
                            alloc.WorstHostGpuDelayMs = mem.Unit.HostGpuDelayMs;
                    }

                    bool anyArrayTracked = false;
                    bool anyOnlineArray = false;
                    bool anyOnlineHealthyWithFreeSpace = false;
                    bool anyArrayFull = false;
                    bool anyArrayHigh = false;
                    for (int m = 0; m < grpSnap.Members.Count; m++)
                    {
                        MsrGroupMemberSnapshot mem = grpSnap.Members[m];
                        if (mem.Unit == null || mem.Unit.Kind != MsrUnitKind.Storage2U) continue;
                        if (mem.Unit.MaintenanceState != MsrHostMaintenanceState.Active) continue;
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(mem.Unit.ReferenceId);
                        if (arr != null)
                        {
                            anyArrayTracked = true;
                            bool rackOk = mem.Rack != null && mem.Rack.IsOnline && !mem.Rack.IsHalted;
                            float effUsable = arr.UsableTb > 0.01f ? arr.UsableTb : mem.Unit.Specs.StorageTb;
                            bool arrOnline = (arr.IsOnlineThisTick || (arr.HasTelemetryFromSync && rackOk)) &&
                                             arr.Health != MsrArrayHealth.Offline &&
                                             arr.Health != MsrArrayHealth.Empty &&
                                             effUsable > 0.01f;
                            if (arrOnline)
                            {
                                anyOnlineArray = true;
                                if (!arr.IsSanFull && effUsable > 0.05f && arr.LiveUsedTb < effUsable - 0.01f)
                                    anyOnlineHealthyWithFreeSpace = true;
                                if (arr.IsSanFull) anyArrayFull = true;
                                if (arr.IsSanHigh) anyArrayHigh = true;
                            }
                        }
                    }

                    if (anyArrayTracked)
                    {
                        bool clusterSanFull = anyOnlineArray
                            ? !anyOnlineHealthyWithFreeSpace
                            : (alloc.CommittedCustomerStorageTb > 0.01f);
                        alloc.IsSanFull = clusterSanFull;
                        alloc.IsSanHigh = !clusterSanFull && (anyArrayFull || anyArrayHigh);
                    }
                    else
                    {
                        float onlineSanTb = grpSnap.OnlineStorageTb;
                        string sanKey = MsrHypervisorContext.MakeScopedGroupKey(scopeId, groupName);
                        bool wasSanFull = !string.IsNullOrEmpty(sanKey) && MsrHypervisorContext.GroupSanFullActive.Contains(sanKey);
                        if (onlineSanTb > 0.01f)
                        {
                            bool liveFull = alloc.LiveTotalStorageTb >= onlineSanTb - 0.005f ||
                                            (wasSanFull && alloc.LiveTotalStorageTb >= onlineSanTb * 0.995f);
                            alloc.IsSanFull = liveFull;
                            alloc.IsSanHigh = !liveFull &&
                                              alloc.LiveTotalStorageTb >= onlineSanTb * 0.85f &&
                                              alloc.CommittedStorageTb > onlineSanTb + 0.05f;
                        }
                        else if (alloc.CommittedCustomerStorageTb > 0.01f)
                        {
                            alloc.IsSanFull = true;
                        }
                    }
                    break;
                }
            }

            List<MsrHypervisorEngine.MsrRdVmEntry> rdList = null;
            string rdScopeKey = MsrHypervisorContext.MakeScopedGroupKey(scopeId, groupName);
            if ((string.IsNullOrEmpty(rdScopeKey) || !MsrHypervisorContext.RdVmsByGroup.TryGetValue(rdScopeKey, out rdList)) &&
                scopeId > 0L)
            {
                MsrHypervisorContext.RdVmsByGroup.TryGetValue(MsrHypervisorContext.MakeScopedGroupKey(0L, groupName), out rdList);
            }
            if (rdList != null)
            {
                var rackIds = new HashSet<long>();
                for (int r = 0; r < snap.Racks.Count; r++)
                    rackIds.Add(snap.Racks[r].ReferenceId);

                for (int i = 0; i < rdList.Count; i++)
                {
                    if (!rackIds.Contains(rdList[i].HostRackRefId)) continue;
                    MsrVmInstance vm = rdList[i].Vm;
                    alloc.RdVmCount++;
                    if (vm.IsHoldingPoolResources)
                    {
                        alloc.RdCpuCores += vm.CpuCores;
                        alloc.RdLiveCpuMhz += vm.LiveCpuMhz;
                        alloc.RdRamGb += vm.RamGb;
                        alloc.LiveRamGb += vm.LiveRamGb;
                        alloc.RdGpuCores += vm.GpuCores;
                        alloc.RdLiveGpuMhz += vm.LiveGpuMhz;
                        alloc.RdGpuVramGb += vm.GpuVramGb;
                        alloc.LiveStorageIoGbps += vm.LiveStorageIoGbps;
                        alloc.LiveWanGbps += vm.LiveWanGbps;
                        alloc.LiveLanGbps += vm.LiveLanGbps;
                    }
                }
            }
            return alloc;
        }

        public static float ComputeNetworkCommittedWanGbps(MsrNetworkSnapshot snap, int excludeContractId = 0)
        {
            if (snap == null) return 0f;
            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            float sum = 0f;
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].ContractId == excludeContractId) continue;
                sum += list[i].TotalWanGbps;
            }
            if (scopeId > 0L)
            {
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    if (c == null || c.ContractId == excludeContractId) continue;
                    if (c.Phase != MsrContractPhase.Migrating || c.MigratingToScopeId != scopeId) continue;
                    if (!list.Contains(c))
                        sum += c.TotalWanGbps;
                }
            }
            return sum;
        }

        /// <summary>
        /// Computes expected live WAN draw across active contracts on this network (statistical
        /// multiplexing: uses actual offered live WAN demand with a 35% floor for booting/downloading
        /// contracts so bursty contracts don't falsely block admission when most of the WAN pipe is free).
        /// </summary>
        public static float ComputeNetworkExpectedWanGbps(MsrNetworkSnapshot snap, int excludeContractId = 0)
        {
            if (snap == null) return 0f;
            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            float sum = 0f;
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (c.ContractId == excludeContractId) continue;
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                sum += Math.Max(c.GetOfferedWanGbps(), c.TotalWanGbps * 0.35f);
            }
            if (scopeId > 0L)
            {
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    if (c == null || c.ContractId == excludeContractId) continue;
                    if (c.Phase != MsrContractPhase.Migrating || c.MigratingToScopeId != scopeId) continue;
                    if (!list.Contains(c))
                        sum += Math.Max(c.GetOfferedWanGbps(), c.TotalWanGbps * 0.35f);
                }
            }
            return sum;
        }

        public static MsrActiveContract FindDedicatedContractForGroup(
            MsrNetworkSnapshot snap, string groupName, int excludeContractId = 0)
        {
            if (snap == null || string.IsNullOrEmpty(groupName)) return null;
            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (c.ContractId == excludeContractId) continue;
                if (!c.IsDedicatedGroup) continue;
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                bool inGrp = string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating &&
                             (c.MigratingToScopeId == 0L || c.MigratingToScopeId == scopeId) &&
                             string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase);
                if (inGrp || migIn) return c;
            }
            if (scopeId > 0L)
            {
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    if (c == null || c.ContractId == excludeContractId || !c.IsDedicatedGroup) continue;
                    if (c.Phase == MsrContractPhase.Migrating && c.MigratingToScopeId == scopeId &&
                        string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase))
                    {
                        return c;
                    }
                }
            }
            return null;
        }

        private static bool HasAnyOtherActiveContractInGroup(
            MsrNetworkSnapshot snap, string groupName, int excludeContractId)
        {
            if (snap == null || string.IsNullOrEmpty(groupName)) return false;
            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (c.ContractId == excludeContractId) continue;
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                bool inGrp = string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating &&
                             (c.MigratingToScopeId == 0L || c.MigratingToScopeId == scopeId) &&
                             string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase);
                if (inGrp || migIn) return true;
            }
            if (scopeId > 0L)
            {
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    if (c == null || c.ContractId == excludeContractId) continue;
                    if (c.Phase == MsrContractPhase.Migrating && c.MigratingToScopeId == scopeId &&
                        string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public static bool IsGroupBlackBoxDedicatedLocked(MsrNetworkBucket net, string groupName)
        {
            if (net == null || string.IsNullOrEmpty(groupName)) return false;
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (!c.IsDedicatedGroup || !c.RequiresBlackBoxL2) continue;
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                if (c.AnchorRackRefId != 0L && net.RackIds.Count > 0 && !net.RackIds.Contains(c.AnchorRackRefId)) continue;
                if (string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsGroupBlackBoxDedicatedLocked(MsrNetworkSnapshot snap, string groupName)
        {
            MsrActiveContract ded = FindDedicatedContractForGroup(snap, groupName);
            return ded != null && ded.RequiresBlackBoxL2;
        }

        private static bool IsFirewallOnSnapshot(MsrNetworkSnapshot snap, long firewallRefId)
        {
            if (snap == null || firewallRefId == 0L) return false;
            for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
            {
                MsrFirewallAppliance app = snap.InstalledFirewallAppliances[i];
                if (app != null && !app.IsBeingDestroyed && app.ReferenceId == firewallRefId)
                    return true;
            }
            for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
            {
                MsrFirewallModuleItem fw = snap.InstalledFirewalls[i];
                if (fw != null && !fw.IsBeingDestroyed && fw.ReferenceId == firewallRefId)
                    return true;
            }
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                var units = snap.Racks[r].Units;
                for (int u = 0; u < units.Count; u++)
                {
                    if (units[u].ReferenceId == firewallRefId && units[u].Kind == MsrUnitKind.FirewallAppliance1U)
                        return true;
                }
            }
            return false;
        }

        private static long FindIdleDedicatedFirewallOnSnapshot(
            MsrNetworkSnapshot snap, bool preferHardenedL2, bool preferPin, int excludeContractId = 0)
        {
            if (snap == null) return 0L;
            long fallbackAny = 0L;
            long fallbackPin = 0L;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rk = snap.Racks[r];
                if (!rk.IsOnline || rk.IsHalted) continue;
                var units = rk.Units;
                for (int u = 0; u < units.Count; u++)
                {
                    if (!(units[u].UnitRef is MsrFirewallAppliance app) || app.IsBeingDestroyed) continue;
                    if (!app.IsDedicated || !app.IsFirewallOnline(out _)) continue;
                    if (app.BoundContractId > 0 && app.BoundContractId != excludeContractId)
                    {
                        MsrActiveContract bound = MsrHypervisorContext.FindActiveContract(app.BoundContractId);
                        if (bound != null && bound.Phase != MsrContractPhase.Completed && bound.Phase != MsrContractPhase.Failed)
                            continue;
                    }
                    bool l2 = app.HasPin && !app.WirelessEnabled;
                    if (preferHardenedL2 && l2)
                        return app.ReferenceId;
                    if (preferPin && app.HasPin && fallbackPin == 0L)
                        fallbackPin = app.ReferenceId;
                    if (!preferHardenedL2 && !preferPin)
                        return app.ReferenceId;
                    if (fallbackAny == 0L)
                        fallbackAny = app.ReferenceId;
                }
            }
            return fallbackPin != 0L ? fallbackPin : fallbackAny;
        }

        private static bool AreAllOnlineSharedFirewallsPinned(MsrNetworkSnapshot snap)
        {
            if (snap == null) return false;
            int onlineShared = 0;
            int pinnedShared = 0;
            for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
            {
                MsrFirewallAppliance app = snap.InstalledFirewallAppliances[i];
                if (app == null || app.IsBeingDestroyed || app.IsDedicated || !app.IsFirewallOnline(out _)) continue;
                onlineShared++;
                if (app.HasPin) pinnedShared++;
            }
            for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
            {
                MsrFirewallModuleItem fw = snap.InstalledFirewalls[i];
                if (fw == null || fw.IsBeingDestroyed || !fw.IsFirewallOnline(out _)) continue;
                onlineShared++;
                if (fw.HasPin) pinnedShared++;
            }
            if (onlineShared > 0)
                return pinnedShared == onlineShared;
            return snap.HasFirewall && snap.PrimaryFirewallRackOnline && snap.HasPin;
        }

        private static void ResolveEffectiveFirewallCompliance(
            MsrNetworkSnapshot snap,
            long dedicatedFirewallRefId,
            out bool hasFw,
            out bool fwOnline,
            out bool hasPin,
            out bool wirelessEnabled,
            out bool isHardenedL2,
            out bool isBridgedAirGapBroken,
            out string fwLabel)
        {
            if (dedicatedFirewallRefId != 0L &&
                IsFirewallOnSnapshot(snap, dedicatedFirewallRefId) &&
                MsrFirewallEndpoints.FindActive(dedicatedFirewallRefId) is MsrFirewallAppliance dedApp &&
                !dedApp.IsBeingDestroyed &&
                dedApp.IsDedicated)
            {
                hasFw = true;
                fwOnline = dedApp.IsFirewallOnline(out _);
                hasPin = fwOnline && dedApp.HasPin;
                wirelessEnabled = dedApp.WirelessEnabled;
                isHardenedL2 = fwOnline && dedApp.HasPin && !dedApp.WirelessEnabled;
                isBridgedAirGapBroken = false;
                fwLabel = $"Dedicated Firewall '{dedApp.FirewallDisplayName}'";
                return;
            }

            hasFw = snap != null && snap.HasFirewall;
            fwOnline = snap != null && snap.PrimaryFirewallRackOnline;
            hasPin = AreAllOnlineSharedFirewallsPinned(snap);
            wirelessEnabled = snap != null && snap.WirelessEnabled;
            isHardenedL2 = snap != null && snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox;
            isBridgedAirGapBroken = snap != null && snap.IsBridgedAirGapBroken;
            fwLabel = "Firewall";
        }

        public static bool CanContractUseVlan(
            MsrNetworkSnapshot snap,
            string clusterName,
            int vlanId,
            bool autoCreateIsolatedVlan,
            bool reqPinFirewall,
            bool reqBlackBoxL2,
            bool isDedicatedGroup,
            bool contractUsesWan,
            int excludeContractId,
            out string reason,
            long dedicatedFirewallRefId = 0L)
        {
            reason = string.Empty;
            if (snap == null || string.IsNullOrEmpty(clusterName))
            {
                reason = "Cluster not found";
                return false;
            }

            ResolveEffectiveFirewallCompliance(
                snap, dedicatedFirewallRefId,
                out bool hasFw, out bool fwOnline, out bool hasPin, out _, out bool isHardenedL2, out _, out string fwLabel);

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.FindSiteNetworkConfig(scopeId);

            if (autoCreateIsolatedVlan)
            {
                MsrSiteTunnelService.ComputeSiteFirewallLimits(snap, out int maxVlans, out _);
                if (siteCfg != null && siteCfg.Vlans.Count >= maxVlans)
                {
                    reason = $"Site Firewall reached max {maxVlans} VLANs (upgrade Firewall tier or add Shared HA Firewall)";
                    return false;
                }
                if (reqBlackBoxL2 && !isHardenedL2)
                {
                    reason = $"Isolated Air-Gap VLAN requires Hardened L2 Black-Box {fwLabel}";
                    return false;
                }
                if (reqPinFirewall && !(hasFw && fwOnline && hasPin))
                {
                    reason = $"Isolated PIN VLAN requires an online PIN-locked {fwLabel}";
                    return false;
                }
                return true;
            }

            MsrVlanConfig vlan = siteCfg != null ? siteCfg.GetVlan(vlanId) : MsrVlanConfig.CreateDefault();
            if (vlan.RoutingMode == MsrVlanRoutingMode.InternalSanOnly && contractUsesWan)
            {
                reason = $"VLAN {vlan.VlanId} ({vlan.Name}) is LAN-Only (no WAN route)";
                return false;
            }
            if (vlan.RoutingMode == MsrVlanRoutingMode.FirewallPin && !(hasFw && fwOnline && hasPin))
            {
                reason = $"VLAN {vlan.VlanId} PIN Protected zone requires an online PIN {fwLabel}";
                return false;
            }
            if (vlan.RoutingMode == MsrVlanRoutingMode.AirGapEnclave && !isHardenedL2)
            {
                reason = $"VLAN {vlan.VlanId} Air-Gap Enclave requires Hardened L2 {fwLabel} (PIN ON + Wireless OFF)";
                return false;
            }
            if ((isDedicatedGroup || reqBlackBoxL2) && vlan.TenancyMode != MsrVlanTenancyMode.SingleClientIsolated)
            {
                reason = isDedicatedGroup
                    ? "Dedicated lease requires a Single-Client Isolated VLAN"
                    : "Black-Box L2 requires a Single-Client Isolated VLAN";
                return false;
            }
            if (vlan.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated)
            {
                if (TryFindSiteVlanOccupant(snap, scopeId, vlan.VlanId, excludeContractId, out MsrActiveContract occ))
                {
                    reason = $"VLAN {vlan.VlanId} ({vlan.Name}) is Single-Client Isolated (occupied by '{occ.Title}')";
                    return false;
                }
            }
            return true;
        }

        public static bool TryFindSiteVlanOccupant(
            MsrNetworkSnapshot snap,
            long scopeId,
            int vlanId,
            int excludeContractId,
            out MsrActiveContract occupant)
        {
            occupant = null;
            int cleanVid = MsrVlanConfig.ClampVlanId(vlanId);
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (c.ContractId == excludeContractId) continue;
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;

                bool hostedOnSite = (c.AnchorRackRefId == 0L || (snap != null && snap.Racks.Exists(r => r.ReferenceId == c.AnchorRackRefId))) &&
                                    MsrVlanConfig.ClampVlanId(c.VlanId) == cleanVid;
                bool migratingToSite = c.Phase == MsrContractPhase.Migrating &&
                                       (c.MigratingToScopeId == 0L
                                           ? (c.AnchorRackRefId == 0L || (snap != null && snap.Racks.Exists(r => r.ReferenceId == c.AnchorRackRefId)))
                                           : c.MigratingToScopeId == scopeId) &&
                                       MsrVlanConfig.ClampVlanId(c.MigratingToVlanId) == cleanVid;
                if (hostedOnSite || migratingToSite)
                {
                    occupant = c;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Structural-only admission check for Stationeers-style "Sign at Your Own Risk" onboarding:
        /// blocks only truly impossible targets (missing cluster, R&amp;D Lab cluster, Exclusive lease lock,
        /// or an already-occupied Isolated VLAN) while allowing under-provisioned, misconfigured, or
        /// risky deployments to proceed and face live operational consequences.
        /// </summary>
        public static bool CanAcceptOfferStructural(
            MsrNetworkSnapshot snap,
            MsrContractOffer offer,
            string groupName,
            int vlanId,
            out string reason,
            long dedicatedFirewallRefId = 0L)
        {
            reason = string.Empty;
            if (offer == null)
            {
                reason = "Offer unavailable";
                return false;
            }
            if (snap == null)
            {
                reason = "No network snapshot";
                return false;
            }
            if (snap.SdnDiagnostics.HasPendingBridgeMerge)
            {
                reason = "Bridged networks detected — cut the accidental cable or merge networks in MSR-VE -> Network & SDN first";
                return false;
            }
            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(cleanGroup))
            {
                reason = "Select a target MSR-VE Cluster";
                return false;
            }

            MsrGroupSnapshot grp = null;
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                if (string.Equals(snap.Groups[i].GroupName, cleanGroup, StringComparison.OrdinalIgnoreCase))
                {
                    grp = snap.Groups[i];
                    break;
                }
            }
            if (grp == null)
            {
                reason = $"Cluster '{cleanGroup}' not found on site";
                return false;
            }
            if (grp.Role == MsrClusterRole.ResearchLab)
            {
                reason = $"Cluster '{cleanGroup}' is dedicated to R&D Labs (contracts excluded)";
                return false;
            }

            // Soft Starter Chassis Cap: T1 Shared contracts work forever on 1U Starter Network Chassis;
            // new T2–T4 or VIP Dedicated-Firewall contracts require enterprise networking appliances.
            if (offer.Tier >= 2 || offer.RequiresDedicatedFirewall)
            {
                bool hasStarter = false;
                bool hasEnterprise = false;
                for (int r = 0; r < snap.Racks.Count; r++)
                {
                    var units = snap.Racks[r].Units;
                    for (int u = 0; u < units.Count; u++)
                    {
                        MsrUnitKind k = units[u].Kind;
                        if (k == MsrUnitKind.Network1U) hasStarter = true;
                        else if (k == MsrUnitKind.AccessSwitch1U || k == MsrUnitKind.CoreSwitch2U ||
                                 k == MsrUnitKind.WanRouter1U || k == MsrUnitKind.FirewallAppliance1U)
                        {
                            hasEnterprise = true;
                        }
                    }
                }
                if (hasStarter && !hasEnterprise)
                {
                    reason = offer.RequiresDedicatedFirewall
                        ? "VIP / Dedicated contracts require enterprise networking (1U Access Switch, WAN Router & Dedicated 1U Firewall Appliance)"
                        : "1U Starter Network Chassis supports T1 Shared contracts only — deploy enterprise Access/WAN/Firewall appliances for T2–T4";
                    return false;
                }
            }

            // Dedicated Firewall exclusivity + site ownership check when a specific 1U Firewall Appliance is selected
            if (dedicatedFirewallRefId != 0L)
            {
                if (!IsFirewallOnSnapshot(snap, dedicatedFirewallRefId))
                {
                    reason = "Selected Dedicated 1U Firewall Appliance does not belong to the target site";
                    return false;
                }
                if (MsrFirewallEndpoints.FindActive(dedicatedFirewallRefId) is MsrFirewallAppliance app)
                {
                    if (!app.IsDedicated)
                    {
                        reason = $"'{app.FirewallDisplayName}' is in Shared mode — switch it to Dedicated Enclave mode first";
                        return false;
                    }
                    if (app.BoundContractId > 0)
                    {
                        MsrActiveContract bound = MsrHypervisorContext.FindActiveContract(app.BoundContractId);
                        if (bound != null && bound.Phase != MsrContractPhase.Completed && bound.Phase != MsrContractPhase.Failed)
                        {
                            reason = $"Dedicated Firewall '{app.FirewallDisplayName}' is already bound to '{bound.Title}'";
                            return false;
                        }
                    }
                }
            }

            MsrActiveContract existingDed = FindDedicatedContractForGroup(snap, cleanGroup);
            if (existingDed != null)
            {
                reason = $"Cluster '{cleanGroup}' is exclusively leased by '{existingDed.Title}'";
                return false;
            }
            if (offer.IsDedicatedGroup && HasAnyOtherActiveContractInGroup(snap, cleanGroup, excludeContractId: 0))
            {
                reason = $"Dedicated lease requires an empty Cluster ('{cleanGroup}' has active contracts)";
                return false;
            }

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            MsrVlanConfig vlan = MsrHypervisorContext.GetSiteVlan(scopeId, vlanId);
            if (vlan != null && vlan.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated &&
                TryFindSiteVlanOccupant(snap, scopeId, vlan.VlanId, excludeContractId: 0, out MsrActiveContract occ))
            {
                reason = $"VLAN {vlan.VlanId} ({vlan.Name}) is Isolated and occupied by '{occ.Title}'";
                return false;
            }

            return true;
        }

        public static bool CanGroupFit(
            MsrNetworkSnapshot snap,
            string groupName,
            int addCpu,
            int addRam,
            int addGpuCores,
            int addGpuVram,
            float addStorageTb,
            float addStorageIoGbps,
            float addWanGbps,
            int minWanTier,
            bool reqPinFirewall,
            bool reqBlackBoxL2,
            bool requireWanForDownload,
            int excludeContractId,
            out string reason,
            List<MsrVmSpec> incomingVmSpecs = null,
            int incomingTier = 1,
            MsrHostingPathKind incomingPath = MsrHostingPathKind.CloudVms,
            bool isDedicatedGroup = false,
            int minGrpHosts = 0,
            int minGrpCpu = 0,
            int minGrpRam = 0,
            int minGrpGpuCores = 0,
            int minGrpGpuVram = 0,
            float minGrpStorTb = 0f,
            float minGrpStorIo = 0f,
            int maxGrpOvc = 0,
            MsrDiurnalProfile incomingDiurnalProfile = MsrDiurnalProfile.AlwaysOn,
            int vlanId = 1,
            bool autoCreateIsolatedVlan = false,
            bool contractHasExternalWan = false,
            int vlanExcludeContractId = 0,
            long dedicatedFirewallRefId = 0L)
        {
            reason = string.Empty;
            if (snap == null)
            {
                reason = "No network snapshot";
                return false;
            }
            if (snap.SdnDiagnostics.HasPendingBridgeMerge)
            {
                reason = "Bridged networks detected — cut the accidental cable or merge networks in MSR-VE -> Network & SDN first";
                return false;
            }

            MsrGroupSnapshot grp = null;
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                if (string.Equals(snap.Groups[i].GroupName, groupName, StringComparison.OrdinalIgnoreCase))
                {
                    grp = snap.Groups[i];
                    break;
                }
            }

            if (grp == null)
            {
                reason = $"Group '{groupName}' not found";
                return false;
            }

            long clusterScopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            if (MsrHypervisorContext.GetClusterRole(clusterScopeId, grp.GroupName) == MsrClusterRole.ResearchLab)
            {
                reason = $"Cluster '{grp.GroupName}' is dedicated to R&D Lab (switch role to Production in MSR-VE)";
                return false;
            }

            // Dedicated Group Exclusivity Gate (single-tenant cluster isolation!)
            MsrActiveContract existingDedicated = FindDedicatedContractForGroup(snap, grp.GroupName, excludeContractId);
            if (existingDedicated != null)
            {
                reason = $"Group '{grp.GroupName}' is exclusively leased by '{existingDedicated.Title}'";
                return false;
            }
            if (isDedicatedGroup && HasAnyOtherActiveContractInGroup(snap, grp.GroupName, excludeContractId))
            {
                reason = "Dedicated Group lease requires an empty, exclusive Server Group";
                return false;
            }

            if (grp.OnlineComputeCount <= 0 && (addCpu > 0 || addRam > 0 || addGpuCores > 0))
            {
                reason = "No online Compute Server in cluster";
                return false;
            }

            if (grp.OnlineActiveStorageCount <= 0 && addStorageTb > 0f)
            {
                reason = grp.OnlineStorageCount > 0
                    ? "All online Storage Servers in cluster are in Maintenance Mode"
                    : "No online Storage Server in cluster";
                return false;
            }

            // Shared Network Fabric checks
            if (snap.TotalLanMaxServers <= 0 || snap.LanCapacityShortfall)
            {
                reason = snap.TotalLanMaxServers <= 0
                    ? "Install a LAN Switch Module on this network"
                    : $"LAN over-subscribed ({snap.ManagedServers}/{snap.TotalLanMaxServers} servers)";
                return false;
            }

            if (requireWanForDownload && snap.TotalWanBandwidthGbps <= 0.01f)
            {
                reason = "Install a WAN Uplink Module to download contracts";
                return false;
            }

            if (minWanTier > 0 && snap.BestWanTier < minWanTier)
            {
                reason = $"Requires T{minWanTier}+ WAN Uplink (<= {MsrHardwareSpecs.GetWan(minWanTier).LatencyMs}ms)";
                return false;
            }

            ResolveEffectiveFirewallCompliance(
                snap, dedicatedFirewallRefId,
                out bool effHasFw, out bool effFwOnline, out bool effHasPin, out bool effWireless,
                out bool effHardenedL2, out bool effBridgedBroken, out string effFwLabel);

            if (reqBlackBoxL2 && !effHardenedL2)
            {
                if (effBridgedBroken)
                    reason = "Air-gap broken (bridged wireless/unsecured firewall)";
                else if (!effHasFw || !effFwOnline)
                    reason = $"Install & power a {effFwLabel}, then set PIN ON + Wireless OFF (MSR-VE -> Network & SDN)";
                else if (!effHasPin && effWireless)
                    reason = $"MSR-VE -> Network & SDN: enable PIN + turn Wireless OFF on {effFwLabel}";
                else if (!effHasPin)
                    reason = $"MSR-VE -> Network & SDN: enable PIN on {effFwLabel}";
                else
                    reason = $"MSR-VE -> Network & SDN: turn Wireless OFF on {effFwLabel}";
                return false;
            }

            if (reqPinFirewall && !(effHasFw && effHasPin && effFwOnline))
            {
                reason = (!effHasFw || !effFwOnline)
                    ? $"Install & power a {effFwLabel}, then enable PIN (MSR-VE -> Network & SDN)"
                    : $"MSR-VE -> Network & SDN: enable PIN on all online {effFwLabel}s";
                return false;
            }

            bool usesWan = addWanGbps > 0.01f || requireWanForDownload || contractHasExternalWan;
            int effVlanExclude = vlanExcludeContractId > 0 ? vlanExcludeContractId : excludeContractId;
            if (!CanContractUseVlan(snap, grp.GroupName, vlanId, autoCreateIsolatedVlan, reqPinFirewall, reqBlackBoxL2, isDedicatedGroup, usesWan, effVlanExclude, out reason, dedicatedFirewallRefId))
                return false;

            MsrGroupAllocation used = ComputeGroupAllocation(snap, grp.GroupName, excludeContractId);

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            int overcommitCap = MsrHypervisorContext.GetGroupOvercommitRatio(scopeId, grp.GroupName);

            // Dedicated Group Minimum Hardware Lease Floor Enforcement
            if (isDedicatedGroup)
            {
                if (minGrpHosts > 0 && grp.OnlineComputeCount < minGrpHosts)
                {
                    reason = $"Dedicated floor: need +{minGrpHosts - grp.OnlineComputeCount} Compute host(s) ({grp.OnlineComputeCount}/{minGrpHosts})";
                    return false;
                }
                if (minGrpCpu > 0 && grp.OnlineCpuCores < minGrpCpu)
                {
                    reason = $"Dedicated floor: need +{minGrpCpu - grp.OnlineCpuCores} physical pCPU ({grp.OnlineCpuCores}/{minGrpCpu})";
                    return false;
                }
                if (minGrpRam > 0 && grp.OnlineRamGb < minGrpRam)
                {
                    reason = $"Dedicated floor: need +{MsrHardwareSpecs.FormatCapacityGb(minGrpRam - grp.OnlineRamGb)} RAM";
                    return false;
                }
                if (minGrpGpuCores > 0 && grp.OnlineGpuCores < minGrpGpuCores)
                {
                    reason = $"Dedicated floor: need +{minGrpGpuCores - grp.OnlineGpuCores} pGPU ({grp.OnlineGpuCores}/{minGrpGpuCores})";
                    return false;
                }
                if (minGrpGpuVram > 0 && grp.OnlineGpuVramGb < minGrpGpuVram)
                {
                    reason = $"Dedicated floor: need +{minGrpGpuVram - grp.OnlineGpuVramGb} GB VRAM";
                    return false;
                }
                if (minGrpStorTb > 0.01f && grp.OnlineStorageTb < minGrpStorTb - 0.05f)
                {
                    reason = $"Dedicated floor: need +{minGrpStorTb - grp.OnlineStorageTb:F0} TB SAN";
                    return false;
                }
                if (minGrpStorIo > 0.01f && grp.OnlineStorageThroughputGbps < minGrpStorIo - 0.05f)
                {
                    reason = $"Dedicated floor: need +{minGrpStorIo - grp.OnlineStorageThroughputGbps:F1} GB/s SAN I/O";
                    return false;
                }
                if (maxGrpOvc > 0 && overcommitCap > maxGrpOvc)
                {
                    reason = $"Dedicated floor: lower Group vCPU cap to <= {maxGrpOvc}:1 (currently {overcommitCap}:1)";
                    return false;
                }
            }

            int maxVcpuPool = grp.OnlineCpuCores * overcommitCap;
            if (used.CommittedCpuCores + addCpu > maxVcpuPool)
            {
                int needVcpu = (used.CommittedCpuCores + addCpu) - maxVcpuPool;
                reason = overcommitCap < 6
                    ? $"Need +{needVcpu} vCPU (or raise {overcommitCap}:1 cap)"
                    : $"Need +{needVcpu} vCPU (at max {overcommitCap}:1 cap)";
                return false;
            }
            if (used.CommittedRamGb + addRam > grp.OnlineRamGb)
            {
                reason = $"Need +{MsrHardwareSpecs.FormatCapacityGb((used.CommittedRamGb + addRam) - grp.OnlineRamGb)} RAM";
                return false;
            }
            int maxVgpuPool = grp.OnlineGpuCores * overcommitCap;
            if (used.CommittedGpuCores + addGpuCores > maxVgpuPool)
            {
                int needGpu = (used.CommittedGpuCores + addGpuCores) - maxVgpuPool;
                reason = overcommitCap < 6
                    ? $"Need +{needGpu} vGPU (or raise {overcommitCap}:1 cap)"
                    : $"Need +{needGpu} vGPU (at max {overcommitCap}:1 cap)";
                return false;
            }
            if (used.CommittedGpuVramGb + addGpuVram > grp.OnlineGpuVramGb)
            {
                reason = $"Need +{(used.CommittedGpuVramGb + addGpuVram) - grp.OnlineGpuVramGb} GB VRAM";
                return false;
            }
            float sanThinRatio = MsrHypervisorContext.GetGroupSanThinRatio(scopeId, grp.GroupName);
            float maxVirtualSanTb = grp.OnlineStorageTb * sanThinRatio;
            if (addStorageTb > 0.01f && (used.IsSanFull || used.LiveTotalStorageTb >= grp.OnlineStorageTb - 0.01f))
            {
                reason = $"Group '{grp.GroupName}' physical SAN is 100% FULL — add SSDs or free space";
                return false;
            }
            if (used.CommittedStorageTb + addStorageTb > maxVirtualSanTb + 0.05f)
            {
                float needTb = (used.CommittedStorageTb + addStorageTb) - maxVirtualSanTb;
                reason = sanThinRatio < 2.9f
                    ? $"Need +{needTb:F1} TB SAN quota (or enable SAN Thin Provisioning)"
                    : $"Need +{needTb:F1} TB SSD (at max {MsrHypervisorContext.FormatSanThinRatioShort(sanThinRatio)} quota)";
                return false;
            }
            if (used.CommittedStorageIoGbps + addStorageIoGbps > grp.OnlineStorageThroughputGbps + 0.05f)
            {
                reason = $"Need +{(used.CommittedStorageIoGbps + addStorageIoGbps) - grp.OnlineStorageThroughputGbps:F1} GB/s SAN I/O";
                return false;
            }

            if (addWanGbps > 0.01f)
            {
                float netWanUsed = ComputeNetworkExpectedWanGbps(snap, excludeContractId);
                float incomingEstWan = addWanGbps * 0.50f;
                if (snap.TotalWanBandwidthGbps + 0.05f < addWanGbps)
                {
                    reason = $"Need +{addWanGbps - snap.TotalWanBandwidthGbps:F1} Gbps WAN (peak burst)";
                    return false;
                }
                if (netWanUsed + incomingEstWan > snap.TotalWanBandwidthGbps + 0.05f)
                {
                    reason = $"Need +{(netWanUsed + incomingEstWan) - snap.TotalWanBandwidthGbps:F1} Gbps WAN";
                    return false;
                }
            }

            if (incomingVmSpecs != null && incomingVmSpecs.Count > 0)
            {
                if (!MsrVmPlacementScheduler.CanGroupStrictBinPack(snap, grp, incomingVmSpecs, incomingTier, incomingPath, overcommitCap, excludeContractId, out reason, incomingDiurnalProfile))
                    return false;
            }

            return true;
        }

        public static bool CanAcceptOffer(MsrNetworkSnapshot snap, MsrContractOffer offer, string groupName, out string reason)
        {
            return CanAcceptOffer(snap, offer, groupName, vlanId: 1, autoCreateIsolatedVlan: false, out reason);
        }

        public static bool CanAcceptOffer(
            MsrNetworkSnapshot snap,
            MsrContractOffer offer,
            string groupName,
            int vlanId,
            bool autoCreateIsolatedVlan,
            out string reason)
        {
            if (offer == null)
            {
                reason = "Offer unavailable";
                return false;
            }
            var specs = new List<MsrVmSpec>(offer.StartVms);
            for (int s = 0; s < offer.StartVms; s++)
            {
                specs.Add(MsrContractGenerator.ComputeVmSpecForSlot(
                    offer.Path, offer.Title, s, offer.StartVms,
                    offer.VmCpuCores, offer.VmRamGb, offer.VmGpuCores, offer.VmGpuVramGb,
                    offer.VmStorageTb, offer.VmStorageIoGbps, offer.VmWanGbps));
            }
            return CanGroupFit(
                snap, groupName,
                offer.StartCpuCores, offer.StartRamGb, offer.StartGpuCores, offer.StartGpuVramGb,
                offer.StartTotalStorageTb, offer.StartStorageIoGbps, offer.StartWanGbps,
                offer.MinWanTier, offer.RequiresPinFirewall, offer.RequiresBlackBoxL2,
                requireWanForDownload: true, excludeContractId: 0, out reason, specs, offer.Tier, offer.Path,
                offer.IsDedicatedGroup, offer.MinGroupComputeHosts, offer.MinGroupCpuCores, offer.MinGroupRamGb,
                offer.MinGroupGpuCores, offer.MinGroupGpuVramGb, offer.MinGroupStorageTb, offer.MinGroupStorageIoGbps,
                offer.MaxGroupOvercommitRatio, offer.DiurnalProfile, vlanId, autoCreateIsolatedVlan,
                contractHasExternalWan: offer.StartWanGbps > 0.01f || offer.InitialDownloadGb > 0.01f || offer.UploadResultGb > 0.01f);
        }

        public static bool CanMigrateContractTo(MsrNetworkSnapshot snap, MsrActiveContract contract, string destGroup, out string reason)
        {
            return CanMigrateContractTo(snap, snap, contract, destGroup, destVlanId: 1, autoCreateIsolatedVlan: false, out reason);
        }

        public static bool CanMigrateContractTo(
            MsrNetworkSnapshot srcSnap,
            MsrNetworkSnapshot dstSnap,
            MsrActiveContract contract,
            string destGroup,
            int destVlanId,
            bool autoCreateIsolatedVlan,
            out string reason,
            string destPoolName = null)
        {
            if (contract == null)
            {
                reason = "Contract not found";
                return false;
            }
            if (contract.Phase != MsrContractPhase.Running)
            {
                reason = $"Cannot migrate while {contract.Phase}";
                return false;
            }

            long srcScope = MsrHypervisorContext.GetNetworkScopeId(srcSnap);
            long dstScope = MsrHypervisorContext.GetNetworkScopeId(dstSnap);
            bool crossSite = srcScope != 0L && dstScope != 0L && srcScope != dstScope;
            bool sameCluster = !crossSite && string.Equals(contract.GroupName, destGroup, StringComparison.OrdinalIgnoreCase);

            if (sameCluster)
            {
                bool vlanChanged = autoCreateIsolatedVlan ||
                                   MsrVlanConfig.ClampVlanId(destVlanId) != MsrVlanConfig.ClampVlanId(contract.VlanId);
                bool poolChanged = destPoolName != null &&
                                   !string.Equals(
                                       MsrStorageArrayMath.NormalizePreferredPoolStored(contract.PreferredStoragePool),
                                       MsrStorageArrayMath.NormalizePreferredPoolStored(destPoolName),
                                       StringComparison.OrdinalIgnoreCase);
                if (!vlanChanged && !poolChanged)
                {
                    reason = "Already on this Cluster, VLAN, and zpool";
                    return false;
                }
                // Pure same-cluster VLAN re-tag / zpool move: check VLAN occupancy/isolation when VLAN changes
                if (vlanChanged)
                {
                    long scId = dstScope != 0L ? dstScope : srcScope;
                    MsrVlanConfig targetV = MsrHypervisorContext.GetSiteVlan(scId, destVlanId);
                    if (!autoCreateIsolatedVlan && targetV != null && targetV.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated &&
                        TryFindSiteVlanOccupant(dstSnap, scId, targetV.VlanId, contract.ContractId, out MsrActiveContract occ))
                    {
                        reason = $"VLAN {targetV.VlanId} ({targetV.Name}) is Isolated and occupied by '{occ.Title}'";
                        return false;
                    }
                }
                reason = string.Empty;
                return true;
            }

            long effectiveDstDedFwId = crossSite ? 0L : contract.DedicatedFirewallRefId;
            if (crossSite)
            {
                if (!MsrSiteTunnelService.FindTunnelBetweenSnapshots(srcSnap, dstSnap, out _, out MsrTunnelStatus tStatus, out string tNote))
                {
                    reason = string.IsNullOrEmpty(tNote) ? "No Firewall tunnel paired between sites" : tNote;
                    return false;
                }
                if (!MsrSiteTunnelService.IsTunnelUp(tStatus))
                {
                    reason = tNote;
                    return false;
                }
                if (contract.RequiresBlackBoxL2 && tStatus != MsrTunnelStatus.UpHardenedL2)
                {
                    reason = "Black-Box L2 migration requires Hardened L2 <-> L2 tunnel (PIN ON + Wireless OFF on both sites)";
                    return false;
                }
                if (contract.RequiresDedicatedFirewall || contract.DedicatedFirewallRefId != 0L)
                {
                    effectiveDstDedFwId = FindIdleDedicatedFirewallOnSnapshot(
                        dstSnap, contract.RequiresBlackBoxL2, contract.RequiresPinFirewall, contract.ContractId);
                    if (contract.RequiresDedicatedFirewall && effectiveDstDedFwId == 0L)
                    {
                        reason = "Destination site requires an online idle Dedicated 1U Firewall Appliance";
                        return false;
                    }
                }
            }

            var specs = new List<MsrVmSpec>(contract.Vms.Count);
            for (int i = 0; i < contract.Vms.Count; i++)
            {
                MsrVmInstance vm = contract.Vms[i];
                if (vm.Status == MsrVmStatus.ShuttingDown) continue;
                specs.Add(new MsrVmSpec(
                    MsrContractGenerator.ExtractRoleFromVmName(vm.Name),
                    MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores),
                    vm.CpuCores, vm.RamGb, vm.GpuCores, vm.GpuVramGb,
                    vm.StorageTb, vm.StorageIoGbps, vm.WanGbps));
            }
            return CanGroupFit(
                dstSnap, destGroup,
                contract.TotalCpuCores, contract.TotalRamGb, contract.TotalGpuCores, contract.TotalGpuVramGb,
                contract.TotalStorageTb, contract.TotalStorageIoGbps,
                crossSite ? contract.TotalWanGbps : 0f,
                contract.MinWanTier, contract.RequiresPinFirewall, contract.RequiresBlackBoxL2,
                requireWanForDownload: crossSite, excludeContractId: contract.ContractId, out reason, specs, contract.Tier, contract.Path,
                contract.IsDedicatedGroup, contract.MinGroupComputeHosts, contract.MinGroupCpuCores, contract.MinGroupRamGb,
                contract.MinGroupGpuCores, contract.MinGroupGpuVramGb, contract.MinGroupStorageTb, contract.MinGroupStorageIoGbps,
                contract.MaxGroupOvercommitRatio, contract.DiurnalProfile, destVlanId, autoCreateIsolatedVlan,
                contractHasExternalWan: contract.TotalWanGbps > 0.01f || contract.UploadResultGb > 0.01f,
                dedicatedFirewallRefId: effectiveDstDedFwId);
        }

        public static bool CanApproveChangeOrder(MsrNetworkSnapshot snap, MsrActiveContract contract, out string reason)
        {
            if (contract == null || contract.PendingOrder == null)
            {
                reason = "No pending Change Order";
                return false;
            }
            MsrChangeOrder ord = contract.PendingOrder;
            if (ord.IsScaleDown)
            {
                reason = string.Empty;
                return true;
            }

            int addVms = Math.Max(0, ord.DeltaVms);
            MsrVmAggregateSpec delta = MsrContractGenerator.ComputeScaleUpAggregate(contract, addVms);
            var specs = new List<MsrVmSpec>(addVms);
            int curCount = contract.Vms.Count;
            for (int k = 0; k < addVms; k++)
                specs.Add(MsrContractGenerator.ComputeVmSpecForActiveSlot(contract, curCount + k));
            float addTb = delta.StorageTb + Math.Max(0f, ord.DeltaExtraStorageTb);
            return CanGroupFit(
                snap, contract.GroupName,
                delta.CpuCores,
                delta.RamGb,
                delta.GpuCores,
                delta.GpuVramGb,
                addTb,
                delta.StorageIoGbps,
                delta.WanGbps,
                contract.MinWanTier, contract.RequiresPinFirewall, contract.RequiresBlackBoxL2,
                requireWanForDownload: addVms > 0 || ord.DeltaExtraStorageTb > 0.1f,
                excludeContractId: 0, out reason, specs, contract.Tier, contract.Path,
                incomingDiurnalProfile: contract.DiurnalProfile,
                vlanId: contract.VlanId,
                contractHasExternalWan: contract.TotalWanGbps > 0.01f || addVms > 0,
                vlanExcludeContractId: contract.ContractId,
                dedicatedFirewallRefId: contract.DedicatedFirewallRefId);
        }
    }
}
