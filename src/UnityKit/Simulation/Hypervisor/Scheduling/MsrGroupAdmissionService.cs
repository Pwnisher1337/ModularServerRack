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
                    alloc.LiveGpuTflops += c.TotalLiveGpuTflops;
                    alloc.LiveStorageIoGbps += c.TotalLiveStorageIoGbps;
                    alloc.LiveWanGbps += c.TotalLiveWanGbps;
                    alloc.LiveLanGbps += c.TotalLiveLanGbps;
                }
                alloc.CommittedRamGb += c.TotalRamGb;
                alloc.CommittedGpuTflops += c.TotalGpuTflops;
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
            alloc.EstimatedPeakCpuMhz = Math.Max(dayPeakMhz, Math.Max(nightPeakMhz, transitionMhz));

            float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, groupName);
            alloc.RdStorageTb = rdTb > 0.01f ? rdTb : 0f;
            alloc.CommittedStorageTb = alloc.CommittedCustomerStorageTb + alloc.RdStorageTb;

            // Check live physical MHz contention & SAN HIGH / SAN FULL thresholds against online hardware
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                if (string.Equals(snap.Groups[g].GroupName, groupName, StringComparison.OrdinalIgnoreCase))
                {
                    float poolMhz = snap.Groups[g].OnlineCpuMhz;
                    if (poolMhz > 1f && alloc.ContractDemandCpuMhz > poolMhz * 1.01f)
                        alloc.HasCpuContention = true;

                    float onlineSanTb = snap.Groups[g].OnlineStorageTb;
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
                        alloc.RdGpuTflops += vm.GpuTflops;
                        alloc.LiveGpuTflops += vm.LiveGpuTflops;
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
            float sum = 0f;
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].ContractId == excludeContractId) continue;
                sum += list[i].TotalWanGbps;
            }
            return sum;
        }

        public static MsrActiveContract FindDedicatedContractForGroup(
            MsrNetworkSnapshot snap, string groupName, int excludeContractId = 0)
        {
            if (snap == null || string.IsNullOrEmpty(groupName)) return null;
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (c.ContractId == excludeContractId) continue;
                if (!c.IsDedicatedGroup) continue;
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                bool inGrp = string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating && string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase);
                if (inGrp || migIn) return c;
            }
            return null;
        }

        private static bool HasAnyOtherActiveContractInGroup(
            MsrNetworkSnapshot snap, string groupName, int excludeContractId)
        {
            if (snap == null || string.IsNullOrEmpty(groupName)) return false;
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (c.ContractId == excludeContractId) continue;
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                bool inGrp = string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating && string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase);
                if (inGrp || migIn) return true;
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

        public static bool CanGroupFit(
            MsrNetworkSnapshot snap,
            string groupName,
            int addCpu,
            int addRam,
            float addGpuTf,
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
            float minGrpGpuTf = 0f,
            int minGrpGpuVram = 0,
            float minGrpStorTb = 0f,
            float minGrpStorIo = 0f,
            int maxGrpOvc = 0,
            MsrDiurnalProfile incomingDiurnalProfile = MsrDiurnalProfile.AlwaysOn)
        {
            reason = string.Empty;
            if (snap == null)
            {
                reason = "No network snapshot";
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

            if (grp.OnlineComputeCount <= 0 && (addCpu > 0 || addRam > 0 || addGpuTf > 0f))
            {
                reason = "No online Compute Server in group";
                return false;
            }

            if (grp.OnlineStorageCount <= 0 && addStorageTb > 0f)
            {
                reason = "No online Storage Server in group";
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

            if (reqBlackBoxL2 && snap.SecurityLevel != MsrSecurityLevel.HardenedBlackBox)
            {
                if (snap.IsBridgedAirGapBroken)
                    reason = "Air-gap broken (bridged wireless/unsecured firewall)";
                else if (!snap.HasFirewall || !snap.PrimaryFirewallRackOnline)
                    reason = "Install & power a Firewall Module, then set PIN ON + Wireless OFF (Security tab)";
                else if (!snap.HasPin && snap.WirelessEnabled)
                    reason = "Security tab: enable PIN + turn Wireless OFF on Firewall";
                else if (!snap.HasPin)
                    reason = "Security tab: enable PIN on Firewall";
                else
                    reason = "Security tab: turn Wireless OFF on Firewall";
                return false;
            }

            if (reqPinFirewall && !(snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline))
            {
                reason = (!snap.HasFirewall || !snap.PrimaryFirewallRackOnline)
                    ? "Install & power a Firewall Module, then enable PIN (Security tab)"
                    : "Security tab: enable PIN on Firewall";
                return false;
            }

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
                if (minGrpGpuTf > 0.01f && grp.OnlineGpuTflops < minGrpGpuTf - 0.05f)
                {
                    reason = $"Dedicated floor: need +{minGrpGpuTf - grp.OnlineGpuTflops:F0} TF GPU";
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
            if (used.CommittedGpuTflops + addGpuTf > grp.OnlineGpuTflops + 0.05f)
            {
                reason = $"Need +{(used.CommittedGpuTflops + addGpuTf) - grp.OnlineGpuTflops:F0} TF GPU";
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
                float netWanUsed = ComputeNetworkCommittedWanGbps(snap, excludeContractId);
                if (netWanUsed + addWanGbps > snap.TotalWanBandwidthGbps + 0.05f)
                {
                    reason = $"Need +{(netWanUsed + addWanGbps) - snap.TotalWanBandwidthGbps:F1} Gbps WAN";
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
                    offer.VmCpuCores, offer.VmRamGb, offer.VmGpuTflops, offer.VmGpuVramGb,
                    offer.VmStorageTb, offer.VmStorageIoGbps, offer.VmWanGbps));
            }
            return CanGroupFit(
                snap, groupName,
                offer.StartCpuCores, offer.StartRamGb, offer.StartGpuTflops, offer.StartGpuVramGb,
                offer.StartTotalStorageTb, offer.StartStorageIoGbps, offer.StartWanGbps,
                offer.MinWanTier, offer.RequiresPinFirewall, offer.RequiresBlackBoxL2,
                requireWanForDownload: true, excludeContractId: 0, out reason, specs, offer.Tier, offer.Path,
                offer.IsDedicatedGroup, offer.MinGroupComputeHosts, offer.MinGroupCpuCores, offer.MinGroupRamGb,
                offer.MinGroupGpuTflops, offer.MinGroupGpuVramGb, offer.MinGroupStorageTb, offer.MinGroupStorageIoGbps,
                offer.MaxGroupOvercommitRatio, offer.DiurnalProfile);
        }

        public static bool CanMigrateContractTo(MsrNetworkSnapshot snap, MsrActiveContract contract, string destGroup, out string reason)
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
            if (string.Equals(contract.GroupName, destGroup, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Already in this Group";
                return false;
            }
            var specs = new List<MsrVmSpec>(contract.Vms.Count);
            for (int i = 0; i < contract.Vms.Count; i++)
            {
                MsrVmInstance vm = contract.Vms[i];
                if (vm.Status == MsrVmStatus.ShuttingDown) continue;
                specs.Add(new MsrVmSpec(
                    MsrContractGenerator.ExtractRoleFromVmName(vm.Name),
                    MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops),
                    vm.CpuCores, vm.RamGb, vm.GpuTflops, vm.GpuVramGb,
                    vm.StorageTb, vm.StorageIoGbps, vm.WanGbps));
            }
            return CanGroupFit(
                snap, destGroup,
                contract.TotalCpuCores, contract.TotalRamGb, contract.TotalGpuTflops, contract.TotalGpuVramGb,
                contract.TotalStorageTb, contract.TotalStorageIoGbps, 0f, // WAN stays on same Data Cable network
                contract.MinWanTier, contract.RequiresPinFirewall, contract.RequiresBlackBoxL2,
                requireWanForDownload: false, excludeContractId: contract.ContractId, out reason, specs, contract.Tier, contract.Path,
                contract.IsDedicatedGroup, contract.MinGroupComputeHosts, contract.MinGroupCpuCores, contract.MinGroupRamGb,
                contract.MinGroupGpuTflops, contract.MinGroupGpuVramGb, contract.MinGroupStorageTb, contract.MinGroupStorageIoGbps,
                contract.MaxGroupOvercommitRatio, contract.DiurnalProfile);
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
                delta.GpuTflops,
                delta.GpuVramGb,
                addTb,
                delta.StorageIoGbps,
                delta.WanGbps,
                contract.MinWanTier, contract.RequiresPinFirewall, contract.RequiresBlackBoxL2,
                requireWanForDownload: addVms > 0 || ord.DeltaExtraStorageTb > 0.1f,
                excludeContractId: 0, out reason, specs, contract.Tier, contract.Path,
                incomingDiurnalProfile: contract.DiurnalProfile);
        }
    }
}
