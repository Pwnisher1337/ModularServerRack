using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Step C (strict single-host VM placement, MHz contention, Dedicated floor checks,
    /// SLA health progression, Autonomous Dedicated &amp; Hybrid Scaling orchestrators, and Batch progression)
    /// plus orphaned contract degradation.
    /// </summary>
    internal static class MsrWorkloadSlaEvaluator
    {
        private sealed class ContractPrepState
        {
            public MsrActiveContract Contract;
            public PlacedContractEval Eval;
            public bool PinOk;
            public bool BlackBoxOk;
            public bool StorageOk;
            public float CloneSpeedMult;
            public int MaxContractClones;
            public int ActiveContractClones;
            public List<MsrComputeHostSlot> Hosts;
            public List<MsrVmInstance> EligibleVms;
            public List<MsrVmInstance> FinishedShutdowns;
        }

        private sealed class PlacedVmEval
        {
            public MsrVmInstance Vm;
            public MsrComputeHostSlot Host;
            public float HostPerf;
            public bool HostThrottling;
        }

        private sealed class PlacedContractEval
        {
            public MsrActiveContract Contract;
            public bool NoLanSwitches;
            public bool PartialLanOversubscribed;
            public bool LanOk => !NoLanSwitches && !PartialLanOversubscribed;
            public bool WanTierOk;
            public bool WanBwOk;
            public bool BridgedAirGapBroken;
            public bool SanFull;
            public float DiurnalMult = 1f;
            public int OfflineVms;
            public int ProvisioningVms;
            public int StoppingVms;
            public float BestHostClockGhz;
            public float WorstThermalPerf;
            public bool AnyThrottling;
            public readonly List<PlacedVmEval> OperationalVms = new List<PlacedVmEval>();
        }

        public static void TickOrphanedContracts(
            List<MsrActiveContract> orphanedContracts, float dt, List<MsrActiveContract> toRemove)
        {
            for (int i = 0; i < orphanedContracts.Count; i++)
            {
                MsrActiveContract c = orphanedContracts[i];
                c.HealthNote = $"Group '{c.GroupName}' offline (no reachable racks)";
                c.SlaFaultSeverity = MsrSlaFaultSeverity.SevereFault;
                c.LiveUsageIndex = MsrMeteredBilling.MinUsageIndex;
                c.LiveRateCrHr = 0f;
                c.LiveExtraStorageIoGbps = 0f;
                if (c.IsDedicatedGroup && c.Phase != MsrContractPhase.Downloading)
                    c.IsDedicatedFloorBreached = true;
                for (int v = 0; v < c.Vms.Count; v++)
                {
                    c.Vms[v].Status = MsrVmStatus.Offline;
                    c.Vms[v].HostComputeRefId = 0L;
                    c.Vms[v].HostComputeName = string.Empty;
                    c.Vms[v].HostRackName = string.Empty;
                    c.Vms[v].StatusNote = "Group unreachable";
                    MsrLivingVmSim.ZeroVmLiveTelemetry(c.Vms[v]);
                }
                DegradeOrphanedContract(c, dt, toRemove);
            }
        }

        public static void EvaluateBucketGroupSanState(MsrNetworkBucket net, List<MsrActiveContract> contracts)
        {
            if (net == null) return;
            net.SanFullGroups.Clear();

            var liveCustByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            foreach (string g in net.AllGroupNames)
                liveCustByGroup[g] = 0f;

            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count; i++)
                {
                    MsrActiveContract c = contracts[i];
                    if (!string.IsNullOrEmpty(c.GroupName) && (c.Phase != MsrContractPhase.Terminating || c.IsInOffboardNotice))
                        liveCustByGroup[c.GroupName] = (liveCustByGroup.TryGetValue(c.GroupName, out float cur) ? cur : 0f) + c.TotalLiveStorageTb;
                    if (c.Phase == MsrContractPhase.Migrating && !string.IsNullOrEmpty(c.MigratingToGroup))
                        liveCustByGroup[c.MigratingToGroup] = (liveCustByGroup.TryGetValue(c.MigratingToGroup, out float migCur) ? migCur : 0f) + c.TotalLiveStorageTb * c.MigrationFraction;
                }
            }

            foreach (var kv in liveCustByGroup)
            {
                string g = kv.Key;
                float onlineTb = net.StorageTbByGroup.TryGetValue(g, out float cap) ? cap : 0f;
                float liveTotalTb = kv.Value + MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, g);
                string key = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, g);
                bool wasFull = !string.IsNullOrEmpty(key) && MsrHypervisorContext.GroupSanFullActive.Contains(key);
                bool isFull = onlineTb > 0.01f && (liveTotalTb >= onlineTb - 0.005f || (wasFull && liveTotalTb >= onlineTb * 0.995f));
                if (!string.IsNullOrEmpty(key))
                {
                    if (isFull) MsrHypervisorContext.GroupSanFullActive.Add(key);
                    else MsrHypervisorContext.GroupSanFullActive.Remove(key);
                }
                if (isFull) net.SanFullGroups.Add(g);
            }
        }

        public static void TickNetworkVmPlacementAndSla(
            MsrNetworkBucket net, List<MsrActiveContract> contracts, float dt, List<MsrActiveContract> toRemove)
        {
            var groupTotalCpuMhz = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            var groupDemandCpuMhz = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in net.ComputeByGroup)
            {
                float totalMhz = 0f;
                for (int i = 0; i < kv.Value.Count; i++)
                    totalMhz += kv.Value[i].TotalCpuMhz;
                groupTotalCpuMhz[kv.Key] = totalMhz;
                groupDemandCpuMhz[kv.Key] = 0f;
            }

            void RecordContractSanUsage(MsrActiveContract con)
            {
                if (!string.IsNullOrEmpty(con.GroupName))
                {
                    net.StorageUsedTbByGroup[con.GroupName] = (net.StorageUsedTbByGroup.TryGetValue(con.GroupName, out float u) ? u : 0f) + con.TotalStorageTb;
                    net.StorageLiveTbByGroup[con.GroupName] = (net.StorageLiveTbByGroup.TryGetValue(con.GroupName, out float lu) ? lu : 0f) + con.TotalLiveStorageTb;
                }
                if (con.Phase == MsrContractPhase.Migrating && !string.IsNullOrEmpty(con.MigratingToGroup))
                {
                    net.StorageUsedTbByGroup[con.MigratingToGroup] = (net.StorageUsedTbByGroup.TryGetValue(con.MigratingToGroup, out float mu) ? mu : 0f) + con.TotalStorageTb;
                    net.StorageLiveTbByGroup[con.MigratingToGroup] = (net.StorageLiveTbByGroup.TryGetValue(con.MigratingToGroup, out float mlu) ? mlu : 0f) + con.TotalLiveStorageTb * con.MigrationFraction;
                }
            }

            float remainingWanGbps = net.TotalWanBandwidthGbps;
            float totalCommittedRunningWanGbps = 0f;
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract tc = contracts[ci];
                if (tc.Phase != MsrContractPhase.Downloading && tc.Phase != MsrContractPhase.Uploading)
                    totalCommittedRunningWanGbps += tc.TotalWanGbps;
            }
            float wanAvailScale = net.TotalWanBandwidthGbps <= 0.001f
                ? 0f
                : (totalCommittedRunningWanGbps > net.TotalWanBandwidthGbps
                    ? Mathf.Clamp01(net.TotalWanBandwidthGbps / totalCommittedRunningWanGbps)
                    : 1f);

            // Pass 1A: Evaluate contract network/SAN gates, advance draining Shutdown VMs, and collect
            //          eligible operational VMs grouped by Server Group for strict physical bin-packing.
            float timeOfDay01 = MsrHypervisorContext.GetNormalizedTimeOfDay01();
            var prepStates = new List<ContractPrepState>(contracts.Count);
            var eligibleByGroup = new Dictionary<string, List<MsrVmInstance>>(StringComparer.OrdinalIgnoreCase);
            var vmEstMhzByVm = new Dictionary<MsrVmInstance, float>();

            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                c.AgeSeconds += dt;
                float diurnalMult = MsrLivingVmSim.EvaluateDiurnalMultiplier(c.DiurnalProfile, c.ContractId, timeOfDay01);
                bool groupSanFull = net.SanFullGroups.Contains(c.GroupName);
                MsrLivingVmSim.StepContractAndVmStorage(
                    c, dt, MsrHypervisorContext.SimClockSeconds,
                    diurnalMult: diurnalMult, blockDiskGrowth: groupSanFull, emergencyCompaction: groupSanFull,
                    out float extraCompactionIo);

                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading)
                {
                    c.IsDedicatedFloorBreached = false;
                    c.SlaFaultSeverity = MsrSlaFaultSeverity.Nominal;
                    c.LiveUsageIndex = 1f;
                    c.LiveRateCrHr = 0f;
                    c.LiveExtraStorageIoGbps = 0f;
                    for (int vi = 0; vi < c.Vms.Count; vi++)
                        MsrLivingVmSim.ZeroVmLiveTelemetry(c.Vms[vi]);

                    RecordContractSanUsage(c);

                    if (c.Mode == MsrWorkloadMode.BatchJob)
                    {
                        c.BatchDeadlineRemainingSec -= dt;
                        if (c.BatchDeadlineRemainingSec <= 0f)
                            MsrContractBillingService.FailContract(c, "Batch deadline missed during transfer", toRemove);
                    }
                    continue;
                }

                bool noLanSwitches = net.TotalLanMaxServers <= 0;
                bool partialLanOversub = !noLanSwitches && net.LanShortfall;
                bool wanTierOk = c.MinWanTier <= 0 || net.BestWanTier >= c.MinWanTier;
                bool pinOk = !c.RequiresPinFirewall || (net.PrimaryFirewall != null && net.PrimaryFirewall.HasPin && net.PrimaryFirewallOnline);
                bool blackBoxOk = !c.RequiresBlackBoxL2 || net.SecurityLevel == MsrSecurityLevel.HardenedBlackBox;
                bool wanBwOk = c.TotalWanGbps <= 0.01f || remainingWanGbps >= c.TotalWanGbps - 0.05f;
                if (c.TotalWanGbps > 0.01f)
                    remainingWanGbps = Math.Max(0f, remainingWanGbps - c.TotalWanGbps);

                float grpPhysTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float gpt) ? gpt : 0f;
                bool storageOk = c.TotalStorageTb <= 0.01f || grpPhysTb > 0.01f;
                RecordContractSanUsage(c);
                if (grpPhysTb <= 0.01f)
                {
                    c.LiveExtraStorageIoGbps = 0f;
                }
                else if (extraCompactionIo > 0f)
                {
                    net.StorageActiveIoByGroup[c.GroupName] = (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float usedIo) ? usedIo : 0f) + extraCompactionIo;
                    net.ActiveLanTrafficGBps += extraCompactionIo * (2.5f / 8f);
                }

                net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts);
                float grpSanIo = net.StorageIoByGroup.TryGetValue(c.GroupName, out float sIoCap) ? sIoCap : 0f;
                int grpStorCount = net.StorageByGroup.TryGetValue(c.GroupName, out var sList) ? sList.Count : 0;
                float lanGBps = net.TotalLanFabricGbps / 8f;
                float cloneSpeedMult = Mathf.Clamp(Math.Min(Math.Max(1.5f, grpSanIo), Math.Max(1.5f, lanGBps)) / 4.0f, 0.55f, 2.2f);
                int maxContractClones = Mathf.Clamp(2 + grpStorCount / 3, 2, 4);

                int activeContractClones = 0;
                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    if (c.Vms[vi].Status == MsrVmStatus.Provisioning && c.Vms[vi].LifecycleProgress > 0.001f)
                        activeContractClones++;
                }

                var eval = new PlacedContractEval
                {
                    Contract = c,
                    NoLanSwitches = noLanSwitches,
                    PartialLanOversubscribed = partialLanOversub,
                    WanTierOk = wanTierOk,
                    WanBwOk = wanBwOk,
                    BridgedAirGapBroken = !blackBoxOk && net.IsBridgedAirGapBroken,
                    SanFull = groupSanFull && c.TotalStorageTb > 0.01f,
                    DiurnalMult = diurnalMult,
                    BestHostClockGhz = 0f,
                    WorstThermalPerf = 1f
                };

                var prep = new ContractPrepState
                {
                    Contract = c,
                    Eval = eval,
                    PinOk = pinOk,
                    BlackBoxOk = blackBoxOk,
                    StorageOk = storageOk,
                    CloneSpeedMult = cloneSpeedMult,
                    MaxContractClones = maxContractClones,
                    ActiveContractClones = activeContractClones,
                    Hosts = hosts,
                    EligibleVms = new List<MsrVmInstance>(c.Vms.Count)
                };

                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.IsDownloadingExpansion)
                    {
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        continue;
                    }

                    // Graceful Scale-Down / Offboarding VM draining & shutdown (occupies host before new placements!)
                    if (vm.Status == MsrVmStatus.ShuttingDown)
                    {
                        float dur = vm.LifecycleDurationSec > 0.5f ? vm.LifecycleDurationSec : 3.5f;
                        vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + dt / dur);
                        if (vm.LifecycleProgress >= 0.999f)
                        {
                            if (prep.FinishedShutdowns == null) prep.FinishedShutdowns = new List<MsrVmInstance>();
                            prep.FinishedShutdowns.Add(vm);
                            continue;
                        }

                        eval.StoppingVms++;
                        string drainVerb = c.Phase == MsrContractPhase.Terminating ? "Offboarding off-world" : "Draining sessions";
                        vm.StatusNote = vm.LifecycleProgress < 0.65f
                            ? $"{drainVerb} {vm.LifecycleProgress / 0.65f * 100f:F0}%"
                            : $"Shutting down {(vm.LifecycleProgress - 0.65f) / 0.35f * 100f:F0}%";
                        vm.DemandCpuMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, MsrHypervisorContext.SimClockSeconds, out float dDuty, diurnalMult);
                        vm.LiveCpuDuty = dDuty;
                        vm.ContentionPct = 0f;

                        bool foundDrainHost = false;
                        if (hosts != null && vm.HostComputeRefId != 0L)
                        {
                            for (int hi = 0; hi < hosts.Count; hi++)
                            {
                                if (hosts[hi].Host.HostRefId == vm.HostComputeRefId)
                                {
                                    foundDrainHost = true;
                                    MsrVmClass vmCls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops);
                                    float hPerf = Mathf.Clamp01(hosts[hi].PerformanceScale);
                                    vm.LiveCpuMhz = vm.DemandCpuMhz * hPerf;
                                    vm.DemandGpuTflops = MsrLivingVmSim.EvaluateVmGpuDemand(
                                        c, vm, MsrHypervisorContext.SimClockSeconds, diurnalMult, out vm.LiveGpuDuty, out vm.GpuLoadProfile);
                                    vm.LiveGpuTflops = vm.DemandGpuTflops * hPerf;
                                    float drainAct = Mathf.Max(dDuty, vm.LiveGpuDuty);
                                    vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, vmCls, MsrHypervisorContext.SimClockSeconds, drainAct, diurnalMult);
                                    MsrLivingVmSim.EvaluateVmNetworkTraffic(c, vm, vmCls, MsrHypervisorContext.SimClockSeconds, drainAct, wanAvailScale, diurnalMult);

                                    if (vm.IsHoldingPoolResources)
                                    {
                                        hosts[hi].FreeCpu = Math.Max(0, hosts[hi].FreeCpu - vm.CpuCores);
                                        hosts[hi].FreeRam = Math.Max(0, hosts[hi].FreeRam - vm.RamGb);
                                        hosts[hi].FreeGpuTf = Math.Max(0f, hosts[hi].FreeGpuTf - vm.GpuTflops);
                                        hosts[hi].FreeGpuVram = Math.Max(0, hosts[hi].FreeGpuVram - vm.GpuVramGb);
                                        hosts[hi].AssignedVmCount++;
                                        hosts[hi].UsedCpuMhz += vm.DemandCpuMhz;
                                        hosts[hi].DeliveredCpuMhz += vm.LiveCpuMhz;
                                        hosts[hi].LiveRamGb += vm.LiveRamGb;
                                        hosts[hi].DeliveredGpuTflops += vm.LiveGpuTflops;
                                        if (groupDemandCpuMhz.ContainsKey(c.GroupName))
                                            groupDemandCpuMhz[c.GroupName] += vm.DemandCpuMhz;
                                    }
                                    net.StorageActiveIoByGroup[c.GroupName] =
                                        (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float sIo) ? sIo : 0f) + vm.LiveStorageIoGbps;
                                    net.ActiveWanTrafficGBps += vm.LiveWanGbps / 8f;
                                    net.ActiveLanTrafficGBps += vm.LiveLanGbps / 8f;

                                    if (!MsrHypervisorContext.VmsByHostRefId.TryGetValue(vm.HostComputeRefId, out var drainHostList))
                                    {
                                        drainHostList = new List<MsrVmInstance>();
                                        MsrHypervisorContext.VmsByHostRefId[vm.HostComputeRefId] = drainHostList;
                                    }
                                    drainHostList.Add(vm);
                                    break;
                                }
                            }
                        }
                        if (!foundDrainHost)
                            MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        continue;
                    }

                    if (!pinOk || !blackBoxOk || !storageOk || hosts == null || hosts.Count == 0)
                    {
                        vm.Status = MsrVmStatus.Offline;
                        vm.HostComputeRefId = 0L;
                        vm.HostComputeName = string.Empty;
                        vm.HostRackName = string.Empty;
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        vm.StatusNote = !blackBoxOk ? (net.IsBridgedAirGapBroken ? "Air-gap broken (bridged wireless/unsecured firewall)" : "Firewall: set PIN ON + Wireless OFF")
                                      : !pinOk ? "Firewall: enable PIN"
                                      : !storageOk ? "No online Group SAN"
                                      : "No online Compute host";
                        eval.OfflineVms++;
                        continue;
                    }

                    prep.EligibleVms.Add(vm);
                    vmEstMhzByVm[vm] = MsrContractGenerator.EstimateVmBaselineMhz(c.Tier, c.Path, vm.Name, vm.CpuCores, c.DiurnalProfile);
                    if (!eligibleByGroup.TryGetValue(c.GroupName, out var grpVmList))
                    {
                        grpVmList = new List<MsrVmInstance>();
                        eligibleByGroup[c.GroupName] = grpVmList;
                    }
                    grpVmList.Add(vm);
                }

                prepStates.Add(prep);
            }

            // Pass 1B: Strict Single-Host Per-Group Bin-Packing (Largest-First + MHz-Aware Policy + Auto-Defrag DRS)
            //          Guarantees ZERO VMs ever split RAM/GPU/VRAM across physical hosts or exceed host limits!
            var placedHostByVm = new Dictionary<MsrVmInstance, MsrComputeHostSlot>();
            foreach (var kv in eligibleByGroup)
            {
                if (!net.ComputeByGroup.TryGetValue(kv.Key, out var hosts) || hosts == null || hosts.Count == 0)
                    continue;
                MsrPlacementPolicy policy = MsrHypervisorContext.GetGroupPlacementPolicy(net.ScopeId, kv.Key);
                MsrVmPlacementScheduler.PlaceGroupVmsStrict(hosts, kv.Value, vmEstMhzByVm, policy, placedHostByVm);
            }

            // Pass 1C: Finalize per-contract VM host mappings, staggered cloning, and organic CPU MHz demand
            var placedContracts = new List<PlacedContractEval>(prepStates.Count);
            for (int pi = 0; pi < prepStates.Count; pi++)
            {
                ContractPrepState prep = prepStates[pi];
                MsrActiveContract c = prep.Contract;
                PlacedContractEval eval = prep.Eval;
                var hosts = prep.Hosts;

                for (int vi = 0; vi < prep.EligibleVms.Count; vi++)
                {
                    MsrVmInstance vm = prep.EligibleVms[vi];
                    bool wasProvisioning = vm.Status == MsrVmStatus.Provisioning;

                    if (!placedHostByVm.TryGetValue(vm, out MsrComputeHostSlot chosen) || chosen == null)
                    {
                        vm.Status = MsrVmStatus.Offline;
                        vm.HostComputeRefId = 0L;
                        vm.HostComputeName = string.Empty;
                        vm.HostRackName = string.Empty;
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        vm.StatusNote = MsrVmPlacementScheduler.DescribeHostPlacementShortfall(hosts, vm);
                        eval.OfflineVms++;
                        continue;
                    }

                    // Record strict 1:1 physical host mapping for Console UI & multiplayer sync
                    vm.HostComputeRefId = chosen.Host.HostRefId;
                    vm.HostComputeName = string.IsNullOrWhiteSpace(chosen.Host.HostDisplayName) ? "2U Compute Server" : chosen.Host.HostDisplayName;
                    vm.HostRackName = string.IsNullOrWhiteSpace(chosen.Rack.DisplayName) ? "12U Rack" : chosen.Rack.DisplayName;
                    if (!MsrHypervisorContext.VmsByHostRefId.TryGetValue(vm.HostComputeRefId, out var hostVmList))
                    {
                        hostVmList = new List<MsrVmInstance>();
                        MsrHypervisorContext.VmsByHostRefId[vm.HostComputeRefId] = hostVmList;
                    }
                    hostVmList.Add(vm);

                    // Staggered SAN template cloning & OS boot before entering active Running state!
                    if (wasProvisioning)
                    {
                        bool canAdvance = vm.LifecycleProgress > 0.001f;
                        if (!canAdvance && prep.ActiveContractClones < prep.MaxContractClones)
                        {
                            canAdvance = true;
                            prep.ActiveContractClones++;
                        }

                        if (canAdvance)
                        {
                            float dur = vm.LifecycleDurationSec > 0.5f ? vm.LifecycleDurationSec : MsrHypervisorContext.ComputeContractCloneSeconds(c);
                            vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + (dt * prep.CloneSpeedMult) / dur);

                            if (vm.LifecycleProgress < 0.999f)
                            {
                                vm.Status = MsrVmStatus.Provisioning;
                                vm.StatusNote = vm.LifecycleProgress < 0.75f
                                    ? $"Cloning template {vm.LifecycleProgress / 0.75f * 100f:F0}%"
                                    : $"Booting OS {(vm.LifecycleProgress - 0.75f) / 0.25f * 100f:F0}%";
                                vm.DemandCpuMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, MsrHypervisorContext.SimClockSeconds, out float pDuty, eval.DiurnalMult);
                                vm.LiveCpuDuty = pDuty;
                                float pPerf = Mathf.Clamp01(chosen.PerformanceScale);
                                vm.LiveCpuMhz = vm.DemandCpuMhz * pPerf;
                                vm.ContentionPct = 0f;
                                vm.DemandGpuTflops = MsrLivingVmSim.EvaluateVmGpuDemand(
                                    c, vm, MsrHypervisorContext.SimClockSeconds, eval.DiurnalMult, out vm.LiveGpuDuty, out vm.GpuLoadProfile);
                                vm.LiveGpuTflops = vm.DemandGpuTflops * pPerf;
                                MsrVmClass pCls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops);
                                vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, pCls, MsrHypervisorContext.SimClockSeconds, pDuty, eval.DiurnalMult);
                                vm.LiveStorageIoGbps = Mathf.Max(vm.LiveStorageIoGbps, 0.65f);
                                MsrLivingVmSim.EvaluateVmNetworkTraffic(c, vm, pCls, MsrHypervisorContext.SimClockSeconds, pDuty, wanAvailScale, eval.DiurnalMult);
                                vm.LiveLanGbps = Mathf.Max(vm.LiveLanGbps, 0.65f * 8f);
                                net.StorageActiveIoByGroup[c.GroupName] = (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float curCloneIo) ? curCloneIo : 0f) + vm.LiveStorageIoGbps;
                                net.ActiveLanTrafficGBps += vm.LiveLanGbps / 8f;
                                chosen.UsedCpuMhz += vm.DemandCpuMhz;
                                chosen.DeliveredCpuMhz += vm.LiveCpuMhz;
                                chosen.LiveRamGb += vm.LiveRamGb;
                                chosen.DeliveredGpuTflops += vm.LiveGpuTflops;
                                if (groupDemandCpuMhz.ContainsKey(c.GroupName))
                                    groupDemandCpuMhz[c.GroupName] += vm.DemandCpuMhz;
                                eval.ProvisioningVms++;
                                continue;
                            }
                            vm.LifecycleProgress = 1f;
                            vm.Status = MsrVmStatus.Running;
                        }
                        else
                        {
                            vm.Status = MsrVmStatus.Provisioning;
                            vm.StatusNote = "Queued (cloning template)";
                            MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                            eval.ProvisioningVms++;
                            continue;
                        }
                    }

                    if (vm.Status != MsrVmStatus.Running && vm.Status != MsrVmStatus.Migrating && vm.Status != MsrVmStatus.Degraded)
                        vm.Status = MsrVmStatus.Running;

                    float demandMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, MsrHypervisorContext.SimClockSeconds, out float opDuty, eval.DiurnalMult);
                    vm.DemandCpuMhz = demandMhz;
                    vm.LiveCpuDuty = opDuty;
                    vm.DemandGpuTflops = MsrLivingVmSim.EvaluateVmGpuDemand(
                        c, vm, MsrHypervisorContext.SimClockSeconds, eval.DiurnalMult, out vm.LiveGpuDuty, out vm.GpuLoadProfile);
                    chosen.UsedCpuMhz += demandMhz;
                    if (groupDemandCpuMhz.ContainsKey(c.GroupName))
                        groupDemandCpuMhz[c.GroupName] += demandMhz;

                    float hostClockGhz = chosen.Cap.AvgCpuClockGhz > 0.1f ? chosen.Cap.AvgCpuClockGhz : MsrHardwareSpecs.ReferenceCoreClockGhz;
                    if (hostClockGhz > eval.BestHostClockGhz) eval.BestHostClockGhz = hostClockGhz;

                    float hostPerf = chosen.PerformanceScale;
                    if (hostPerf < eval.WorstThermalPerf) eval.WorstThermalPerf = hostPerf;
                    if (chosen.Rack.Thermal.Status == MsrThermalStatus.Throttling) eval.AnyThrottling = true;

                    eval.OperationalVms.Add(new PlacedVmEval
                    {
                        Vm = vm,
                        Host = chosen,
                        HostPerf = hostPerf,
                        HostThrottling = chosen.Rack.Thermal.Status == MsrThermalStatus.Throttling
                    });
                }

                if (prep.FinishedShutdowns != null)
                {
                    for (int fi = 0; fi < prep.FinishedShutdowns.Count; fi++)
                        c.Vms.Remove(prep.FinishedShutdowns[fi]);
                }

                placedContracts.Add(eval);
            }

            // Pass 2: Apply real Physical Host & Cluster MHz Fair-Share Contention + finalize VM statuses, SLA & Batch speed!
            for (int pi = 0; pi < placedContracts.Count; pi++)
            {
                PlacedContractEval eval = placedContracts[pi];
                MsrActiveContract c = eval.Contract;

                float availMhz = groupTotalCpuMhz.TryGetValue(c.GroupName, out float am) ? am : 0f;
                float demandMhz = groupDemandCpuMhz.TryGetValue(c.GroupName, out float dm) ? dm : 0f;
                float groupContentionScale = (demandMhz > availMhz && demandMhz > 1f) ? (availMhz / demandMhz) : 1f;
                float cpuContentionScale = groupContentionScale;
                float demandPct = availMhz > 1f ? (demandMhz / availMhz) * 100f : 0f;
                float worstContentionPct = groupContentionScale < 1f ? (1f - groupContentionScale) * 100f : 0f;
                bool isHighStrict = c.StrictZeroThrottle || c.RequiresBlackBoxL2;
                bool anyHostContended = isHighStrict ? (worstContentionPct > 1.0f) : (worstContentionPct > 8.0f);

                int runningVms = 0;
                int degradedVms = 0;

                for (int vi = 0; vi < eval.OperationalVms.Count; vi++)
                {
                    PlacedVmEval ve = eval.OperationalVms[vi];
                    MsrVmInstance vm = ve.Vm;

                    float hostScale = 1f;
                    float hostDemandPct = 0f;
                    if (ve.Host != null && ve.Host.TotalCpuMhz > 1f && ve.Host.UsedCpuMhz > ve.Host.TotalCpuMhz)
                    {
                        hostScale = ve.Host.TotalCpuMhz / ve.Host.UsedCpuMhz;
                        hostDemandPct = (ve.Host.UsedCpuMhz / ve.Host.TotalCpuMhz) * 100f;
                    }
                    float vmScale = ve.Host != null ? hostScale : groupContentionScale;
                    if (vmScale < cpuContentionScale) cpuContentionScale = vmScale;

                    float vmContentionPct = (1f - vmScale) * 100f;
                    if (vmContentionPct > worstContentionPct) worstContentionPct = vmContentionPct;

                    float groupDemandPct = availMhz > 1f ? (demandMhz / availMhz) * 100f : 0f;
                    float effDemandPct = ve.Host != null ? hostDemandPct : groupDemandPct;
                    if (effDemandPct > demandPct) demandPct = effDemandPct;
                    // Strict Zero-Throttle / Black-Box contracts require <=1% contention; standard SLAs tolerate <=8% burst peaks
                    bool vmContended = isHighStrict ? (vmContentionPct > 1.0f) : (vmContentionPct > 8.0f);
                    if (vmContended) anyHostContended = true;

                    float hostPerfScale = Mathf.Clamp01(ve.Host != null ? ve.Host.PerformanceScale : ve.HostPerf);
                    vm.LiveCpuMhz = (vm.DemandCpuMhz * vmScale) * hostPerfScale;
                    vm.ContentionPct = vmContentionPct;
                    vm.LiveGpuTflops = vm.DemandGpuTflops * hostPerfScale;

                    MsrVmClass vmCls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops);
                    float activityDuty = Mathf.Max(vm.LiveCpuDuty, vm.LiveGpuDuty);
                    vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, vmCls, MsrHypervisorContext.SimClockSeconds, activityDuty, eval.DiurnalMult);
                    MsrLivingVmSim.EvaluateVmNetworkTraffic(c, vm, vmCls, MsrHypervisorContext.SimClockSeconds, activityDuty, wanAvailScale, eval.DiurnalMult);

                    if (ve.Host != null)
                    {
                        ve.Host.DeliveredCpuMhz += vm.LiveCpuMhz;
                        ve.Host.LiveRamGb += vm.LiveRamGb;
                        ve.Host.DeliveredGpuTflops += vm.LiveGpuTflops;
                    }
                    net.StorageActiveIoByGroup[c.GroupName] =
                        (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float curOpIo) ? curOpIo : 0f) + vm.LiveStorageIoGbps;
                    net.ActiveWanTrafficGBps += vm.LiveWanGbps / 8f;
                    net.ActiveLanTrafficGBps += vm.LiveLanGbps / 8f;

                    bool degraded = !eval.LanOk || !eval.WanTierOk || !eval.WanBwOk || eval.SanFull ||
                                    (isHighStrict && ve.HostThrottling) ||
                                    ve.HostPerf < 0.995f || vmContended;

                    if (c.Phase == MsrContractPhase.Migrating && !degraded)
                    {
                        vm.Status = MsrVmStatus.Migrating;
                        vm.StatusNote = $"Migrating -> {c.MigratingToGroup}";
                        runningVms++;
                    }
                    else if (degraded)
                    {
                        vm.Status = MsrVmStatus.Degraded;
                        bool severeVmCpu = vmContentionPct > 25.0f || (isHighStrict && vmContended);
                        bool severeVmTherm = ve.HostPerf < 0.65f || (isHighStrict && (ve.HostThrottling || ve.HostPerf < 0.995f));
                        vm.StatusNote = eval.SanFull ? (vm.CompactionBurstRemainingSec > 0f ? "SAN FULL — compacting vDisk" : "SAN FULL — writes stalled")
                                      : eval.NoLanSwitches ? "No LAN Switch installed"
                                      : !eval.WanTierOk ? $"Needs T{c.MinWanTier}+ WAN"
                                      : !eval.WanBwOk ? "WAN saturated"
                                      : severeVmTherm ? (isHighStrict ? "Strict SLA: host throttled!" : "Severe thermal throttle (<65%)")
                                      : (isHighStrict && eval.PartialLanOversubscribed) ? "Strict SLA: LAN over-subscribed!"
                                      : severeVmCpu ? (isHighStrict ? $"Strict CPU contention ({effDemandPct:F0}% demand)" : $"Severe CPU contention ({effDemandPct:F0}% demand)")
                                      : vmContended ? $"CPU contention ({effDemandPct:F0}% demand)"
                                      : eval.PartialLanOversubscribed ? "LAN over-subscribed"
                                      : "Host thermally throttled";
                        degradedVms++;
                    }
                    else
                    {
                        vm.Status = MsrVmStatus.Running;
                        vm.StatusNote = vm.GpuTflops > 0.01f
                            ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveCpuMhz)} ({vm.LiveCpuDuty * 100f:F0}% CPU · {vm.LiveGpuDuty * 100f:F0}% GPU)"
                            : $"{MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveCpuMhz)} ({vm.LiveCpuDuty * 100f:F0}% busy)";
                        runningVms++;
                    }
                }
                bool cpuContended = anyHostContended;

                if (toRemove.Contains(c)) continue;

                // Stage 2 Offboarding: once Notice Period is over AND WAN export is 100%, finish draining VMs!
                // (During Stage 1 Notice Period, VMs stay live and full SLA evaluation below still applies!)
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice)
                {
                    c.IsDedicatedFloorBreached = false;
                    c.SlaFaultSeverity = MsrSlaFaultSeverity.Nominal;
                    c.LiveRateCrHr = 0f;
                    if (c.TransferDoneGb >= c.TransferTotalGb - 0.001f)
                    {
                        for (int vi = 0; vi < c.Vms.Count; vi++)
                        {
                            if (c.Vms[vi].Status != MsrVmStatus.ShuttingDown)
                            {
                                c.Vms[vi].Status = MsrVmStatus.ShuttingDown;
                                c.Vms[vi].LifecycleProgress = 0f;
                                c.Vms[vi].LifecycleDurationSec = 3.0f;
                                c.Vms[vi].StatusNote = "Offboarding off-world 0%";
                            }
                        }
                        if (c.Vms.Count == 0)
                        {
                            if (c.SlaHealth >= MsrHypervisorEngine.SlaPayoutMinHealth)
                            {
                                c.Phase = MsrContractPhase.Completed;
                                MsrContractBillingService.RecordHistory(
                                    c, succeeded: true, repDelta: 0, "Gracefully offboarded after notice period (0 Cr fine)");
                            }
                            else
                            {
                                float prorate = MsrContractBillingService.ComputeUnhealthyOffboardScale(c.SlaHealth);
                                MsrContractBillingService.ApplyContractBreachPenalty(
                                    c, prorate, $"Offboarded while breaching SLA ({c.SlaHealth:F0}%)", out _, out _, out _, out _);
                            }
                            toRemove.Add(c);
                        }
                    }
                    continue;
                }

                // Live Dedicated Group Minimum Hardware Floor verification
                string dedicatedFloorShortfall = c.IsDedicatedGroup ? CheckLiveDedicatedFloor(net, c) : string.Empty;
                bool dedicatedFloorBreached = !string.IsNullOrEmpty(dedicatedFloorShortfall);
                c.IsDedicatedFloorBreached = dedicatedFloorBreached;

                // Classify Stage 4 SLA fault severity:
                // - SevereFault: drains toward 0%, 0 Cr/hr immediately (Offline VMs, Floor breach, SAN FULL,
                //                Zero LAN switches, WAN shortfall, <65% thermal perf, >25% CPU contention,
                //                or ANY throttle / partial LAN oversubscription / >1% contention on Strict/BlackBox)
                // - MildTrouble (Standard SLA only): converges SLA toward 85% from either side, partial metered pay >= 80%
                // - Nominal: recovers toward 100%, full metered pay >= 80% (80% is ONLY a payout gate, never a drain!)
                bool anyThrottling = eval.AnyThrottling || eval.WorstThermalPerf < 0.995f;
                bool wanBad = !eval.WanTierOk || !eval.WanBwOk;
                bool isSevere = eval.OfflineVms > 0 ||
                                dedicatedFloorBreached ||
                                eval.SanFull ||
                                eval.NoLanSwitches ||
                                wanBad ||
                                eval.WorstThermalPerf < 0.65f ||
                                worstContentionPct > 25.0f ||
                                (isHighStrict && (anyThrottling || eval.PartialLanOversubscribed || worstContentionPct > 1.0f));
                bool isMild = !isSevere && !isHighStrict &&
                              (anyThrottling || cpuContended || eval.PartialLanOversubscribed);

                c.SlaFaultSeverity = isSevere ? MsrSlaFaultSeverity.SevereFault
                                   : isMild ? MsrSlaFaultSeverity.MildTrouble
                                   : MsrSlaFaultSeverity.Nominal;

                // Evaluate Contract Health, Payouts, Batch Completion, and Scaling / Autonomous Orchestration
                int activeCount = runningVms + degradedVms;
                int totalOperational = Math.Max(1, activeCount + eval.OfflineVms + eval.ProvisioningVms);
                float healthyRatio = (runningVms + degradedVms * 0.55f) / Math.Max(1, activeCount + eval.OfflineVms);
                bool inNotice = c.IsInOffboardNotice;
                string statusSuffix = c.Mode != MsrWorkloadMode.SlaContinuous ? string.Empty
                                    : isSevere ? " — payout suspended"
                                    : isMild ? (c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth
                                        ? $" — recovering ({c.SlaHealth:F0}% < {MsrHypervisorEngine.SlaPayoutMinHealth:F0}% paused)"
                                        : " — partial SLA (85% floor)")
                                    : string.Empty;

                if (eval.OfflineVms > 0)
                {
                    c.HealthNote = eval.BridgedAirGapBroken
                        ? $"Air-gap broken (bridged wireless/unsecured firewall){statusSuffix}"
                        : dedicatedFloorBreached
                            ? $"DEDICATED FLOOR BREACH: {dedicatedFloorShortfall} ({eval.OfflineVms} VM offline){statusSuffix}"
                            : $"{eval.OfflineVms}/{totalOperational} VM(s) OFFLINE — check Group hardware/power!{statusSuffix}";
                }
                else if (dedicatedFloorBreached)
                {
                    c.HealthNote = $"DEDICATED FLOOR BREACH: {dedicatedFloorShortfall}{statusSuffix}";
                }
                else if (eval.SanFull)
                {
                    float physTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float pt) ? pt : 0f;
                    float liveCustTb = net.StorageLiveTbByGroup.TryGetValue(c.GroupName, out float lt) ? lt : 0f;
                    float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, c.GroupName);
                    c.HealthNote = $"SAN FULL: Group '{c.GroupName}' at {MsrHardwareSpecs.FormatStorageTb(liveCustTb + rdTb)} / {MsrHardwareSpecs.FormatStorageTb(physTb)} physical SSD — compacting / add SSDs or evacuate!{statusSuffix}";
                }
                else if (degradedVms > 0)
                {
                    string reason = eval.NoLanSwitches
                        ? "SEVERE FAULT: No LAN Switch installed on network!"
                        : !eval.WanTierOk
                            ? $"SEVERE FAULT: Requires T{c.MinWanTier}+ WAN Uplink!"
                            : !eval.WanBwOk
                                ? "SEVERE FAULT: Network WAN bandwidth saturated!"
                                : eval.WorstThermalPerf < 0.65f
                                    ? "SEVERE FAULT: Rack severely overheating (<65% clock)!"
                                    : (isHighStrict && anyThrottling)
                                        ? "STRICT SLA BREACH: Rack thermally throttling!"
                                        : (isHighStrict && eval.PartialLanOversubscribed)
                                            ? "STRICT SLA BREACH: LAN switch over-subscribed!"
                                            : (worstContentionPct > 25.0f || (isHighStrict && cpuContended))
                                                ? (isHighStrict
                                                    ? $"STRICT SLA BREACH: CPU contention ({demandPct:F0}% MHz demand)!"
                                                    : $"SEVERE CPU CONTENTION: Host at {demandPct:F0}% MHz demand (>25% starved)!")
                                                : cpuContended
                                                    ? $"Degraded: Mild CPU contention ({demandPct:F0}% MHz demand)"
                                                    : eval.PartialLanOversubscribed
                                                        ? "Degraded: LAN switch over-subscribed"
                                                        : "Degraded: Rack thermally throttling";
                    c.HealthNote = reason + statusSuffix;
                }
                else if (eval.ProvisioningVms > 0)
                {
                    c.HealthNote = c.IsDedicatedGroup
                        ? $"Dedicated orchestrator cloning ({runningVms}/{totalOperational} online, {eval.ProvisioningVms} cloning)..."
                        : $"Deploying cluster ({runningVms}/{totalOperational} online, {eval.ProvisioningVms} cloning)...";
                }
                else if (!isSevere && !isMild)
                {
                    float previewHealth = Math.Min(100f, c.SlaHealth + dt * 0.35f);
                    if (inNotice)
                        c.HealthNote = previewHealth < MsrHypervisorEngine.SlaPayoutMinHealth
                            ? $"Notice period — recovering SLA ({previewHealth:F0}% < {MsrHypervisorEngine.SlaPayoutMinHealth:F0}% for 0 Cr exit)"
                            : $"Notice period — healthy ({previewHealth:F0}% SLA · {MsrHardwareSpecs.FormatCpuFreqMhz(c.TotalLiveCpuMhz)} live)";
                    else if (c.Phase == MsrContractPhase.Migrating)
                        c.HealthNote = $"Live migrating -> '{c.MigratingToGroup}' ({c.MigrationFraction * 100f:F0}%)";
                    else if (c.Mode == MsrWorkloadMode.SlaContinuous && previewHealth < MsrHypervisorEngine.SlaPayoutMinHealth)
                        c.HealthNote = $"Recovering SLA ({previewHealth:F0}% — payout resumes at {MsrHypervisorEngine.SlaPayoutMinHealth:F0}%)";
                    else if (eval.StoppingVms > 0)
                        c.HealthNote = $"Healthy ({previewHealth:F0}% SLA · {eval.StoppingVms} draining)";
                    else if (c.IsDedicatedGroup)
                        c.HealthNote = $"Dedicated Lease Healthy ({previewHealth:F0}% SLA · {c.ActiveVmCount}/{c.MaxVms} VMs · {MsrHardwareSpecs.FormatCpuFreqMhz(c.TotalLiveCpuMhz)} live)";
                    else
                        c.HealthNote = $"Healthy ({previewHealth:F0}% SLA · {MsrHardwareSpecs.FormatCpuFreqMhz(c.TotalLiveCpuMhz)} live)";
                }

                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    if (isSevere)
                    {
                        float dropRate = isHighStrict ? 0.45f : 0.25f;
                        c.SlaHealth = Math.Max(0f, c.SlaHealth - dt * dropRate);
                        if (c.SlaHealth <= 0.01f)
                            MsrContractBillingService.FailContract(c, "SLA breached (0% health)", toRemove);
                    }
                    else if (isMild)
                    {
                        // Standard SLA mild trouble: bi-directionally converges toward 85% floor (never drains below 85%!)
                        if (c.SlaHealth > 85f)
                            c.SlaHealth = Math.Max(85f, c.SlaHealth - dt * 0.12f);
                        else if (c.SlaHealth < 85f)
                            c.SlaHealth = Math.Min(85f, c.SlaHealth + dt * 0.22f);
                    }
                    else
                    {
                        c.SlaHealth = Math.Min(100f, c.SlaHealth + dt * 0.35f);
                    }
                }

                // Publish live per-rack SLA health & fault flags for IC10 (Setting / Mode / Error pins!)
                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    bool slaFault = c.SlaFaultSeverity != MsrSlaFaultSeverity.Nominal || c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth;
                    bool recordedAnyRack = false;
                    for (int vi = 0; vi < eval.OperationalVms.Count; vi++)
                    {
                        MsrRack12U hostRack = eval.OperationalVms[vi].Host?.Rack;
                        if (hostRack != null)
                        {
                            MsrHypervisorContext.RecordRackSlaTelemetry(hostRack.ReferenceId, c.SlaHealth, slaFault);
                            recordedAnyRack = true;
                        }
                    }
                    if (!recordedAnyRack || eval.OfflineVms > 0 || dedicatedFloorBreached)
                    {
                        if (net.ComputeByGroup.TryGetValue(c.GroupName, out var grpHosts))
                        {
                            for (int hi = 0; hi < grpHosts.Count; hi++)
                                if (grpHosts[hi].Rack != null)
                                    MsrHypervisorContext.RecordRackSlaTelemetry(grpHosts[hi].Rack.ReferenceId, c.SlaHealth, slaFault);
                        }
                        if (c.AnchorRackRefId != 0L)
                            MsrHypervisorContext.RecordRackSlaTelemetry(c.AnchorRackRefId, c.SlaHealth, slaFault);
                    }
                }

                if (toRemove.Contains(c)) continue;

                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    if (c.IsDeployingInitialCluster)
                    {
                        c.LiveUsageIndex = MsrMeteredBilling.MinUsageIndex;
                        c.LiveRateCrHr = 0f;
                    }
                    else
                    {
                        MsrMeteredBillBreakdown bill = MsrMeteredBilling.EvaluateLiveBreakdown(
                            c, MsrConfig.ContractPayoutMultiplier, MsrHypervisorContext.MarketRateMultiplier);
                        c.LiveUsageIndex = bill.UsageIndex;
                        c.LiveRateCrHr = bill.LiveRateCrHr;
                        MsrContractBillingService.ProcessSlaCycleTick(
                            c, dt, bill.UsageIndex, slaPayoutOk: !c.IsSlaPayoutSuspended, inNotice);
                    }

                    // Dedicated Group tenants self-orchestrate VMs & SAN autonomously; shared contracts use manual Scale-Up Requests
                    if (!inNotice)
                    {
                        if (c.IsDedicatedGroup)
                        {
                            if (!dedicatedFloorBreached)
                                TickDedicatedDynamicWorkload(net, c, dt, timeOfDay01);
                        }
                        else
                        {
                            TickHybridScaling(net, c, dt);
                        }
                    }
                }
                else
                {
                    // Batch Job progress & deadline — speed driven directly by real physical CPU GHz & contention!
                    c.BatchDeadlineRemainingSec -= dt;
                    if (c.BatchDeadlineRemainingSec <= 0f)
                    {
                        MsrContractBillingService.FailContract(c, "Batch deadline expired", toRemove);
                        continue;
                    }

                    float clockScale = eval.BestHostClockGhz > 0.1f
                        ? (eval.BestHostClockGhz / MsrHardwareSpecs.ReferenceCoreClockGhz)
                        : 1f;
                    float speed = healthyRatio * clockScale * cpuContentionScale * Mathf.Clamp(eval.WorstThermalPerf, 0.35f, 1f);
                    c.BatchProgressUnits += dt * speed;
                    if (c.BatchProgressUnits >= c.BatchTotalUnits)
                    {
                        c.BatchProgressUnits = c.BatchTotalUnits;
                        if (c.UploadResultGb > 0.1f)
                        {
                            c.Phase = MsrContractPhase.Uploading;
                            c.TransferTotalGb = c.UploadResultGb;
                            c.TransferDoneGb = 0f;
                            c.HealthNote = "Compute done — uploading results over WAN...";
                        }
                        else
                        {
                            MsrContractBillingService.CompleteBatchContract(c, toRemove);
                        }
                    }
                }
            }
        }

        private static string CheckLiveDedicatedFloor(MsrNetworkBucket net, MsrActiveContract c)
        {
            if (net == null || c == null || !c.IsDedicatedGroup) return string.Empty;

            int onlineHosts = 0, onlineCpu = 0, onlineRam = 0, onlineGpuVram = 0;
            float onlineGpuTf = 0f;
            if (net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts) && hosts != null)
            {
                onlineHosts = hosts.Count;
                for (int i = 0; i < hosts.Count; i++)
                {
                    onlineCpu += hosts[i].Cap.CpuCores;
                    onlineRam += hosts[i].Cap.RamGb;
                    onlineGpuTf += hosts[i].Cap.GpuTflops;
                    onlineGpuVram += hosts[i].Cap.GpuVramGb;
                }
            }
            float onlineStorTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float stb) ? stb : 0f;
            float onlineStorIo = net.StorageIoByGroup.TryGetValue(c.GroupName, out float sio) ? sio : 0f;
            int ovcCap = MsrHypervisorContext.GetGroupOvercommitRatio(net.ScopeId, c.GroupName);

            if (c.MinGroupComputeHosts > 0 && onlineHosts < c.MinGroupComputeHosts)
                return $"{onlineHosts}/{c.MinGroupComputeHosts} Compute hosts online";
            if (c.MinGroupCpuCores > 0 && onlineCpu < c.MinGroupCpuCores)
                return $"{onlineCpu}/{c.MinGroupCpuCores} physical pCPU online";
            if (c.MinGroupRamGb > 0 && onlineRam < c.MinGroupRamGb)
                return $"{MsrHardwareSpecs.FormatCapacityGb(onlineRam)}/{MsrHardwareSpecs.FormatCapacityGb(c.MinGroupRamGb)} RAM online";
            if (c.MinGroupGpuTflops > 0.01f && onlineGpuTf < c.MinGroupGpuTflops - 0.05f)
                return $"{onlineGpuTf:F0}/{c.MinGroupGpuTflops:F0} TF GPU online";
            if (c.MinGroupGpuVramGb > 0 && onlineGpuVram < c.MinGroupGpuVramGb)
                return $"{onlineGpuVram}/{c.MinGroupGpuVramGb} GB VRAM online";
            if (c.MinGroupStorageTb > 0.01f && onlineStorTb < c.MinGroupStorageTb - 0.05f)
                return $"{MsrHardwareSpecs.FormatStorageTb(onlineStorTb)}/{MsrHardwareSpecs.FormatStorageTb(c.MinGroupStorageTb)} SAN online";
            if (c.MinGroupStorageIoGbps > 0.01f && onlineStorIo < c.MinGroupStorageIoGbps - 0.05f)
                return $"{onlineStorIo:F1}/{c.MinGroupStorageIoGbps:F0} GB/s SAN I/O online";
            if (c.MaxGroupOvercommitRatio > 0 && ovcCap > c.MaxGroupOvercommitRatio)
                return $"vCPU cap {ovcCap}:1 exceeds max {c.MaxGroupOvercommitRatio}:1";
            return string.Empty;
        }

        private static void TickDedicatedDynamicWorkload(MsrNetworkBucket net, MsrActiveContract c, float dt, float timeOfDay01)
        {
            if (net == null || c == null || !c.IsDedicatedGroup || c.Phase != MsrContractPhase.Running) return;

            c.DynamicOrchestratorTimerSec -= dt;
            if (c.DynamicOrchestratorTimerSec > 0f) return;

            c.DynamicOrchestratorTimerSec = 45f + MsrHypervisorContext.Rng.Next(45);

            // Diurnal orbital curve (DAY / NIGHT / 24-7) + gentle per-step randomness
            float jitter = (float)(MsrHypervisorContext.Rng.NextDouble() * 0.20 - 0.10);
            c.DynamicTargetLoadFrac = MsrLivingVmSim.EvaluateDedicatedTargetLoadFrac(
                c.DiurnalProfile, c.ContractId, timeOfDay01, jitter);

            int targetVms = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(c.MinVms, c.MaxVms, c.DynamicTargetLoadFrac)), c.MinVms, c.MaxVms);
            int curActive = c.ActiveVmCount;

            net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts);
            float capTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float ct) ? ct : 0f;
            float usedTb = net.StorageUsedTbByGroup.TryGetValue(c.GroupName, out float ut) ? ut : 0f;
            float sanThin = MsrHypervisorContext.GetGroupSanThinRatio(net.ScopeId, c.GroupName);
            float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, c.GroupName);
            float liveTb = (net.StorageLiveTbByGroup.TryGetValue(c.GroupName, out float ltb) ? ltb : 0f) + rdTb;
            float freeVirtualTb = Math.Max(0f, capTb * sanThin - (usedTb + rdTb));
            float freeLiveSafeTb = Math.Max(0f, capTb * 0.92f - liveTb);
            float freeTb = Math.Min(freeVirtualTb, freeLiveSafeTb);

            // 1. Dynamic VM Scale-Up (1-2 VMs per wave, strictly checking single-host room!)
            if (curActive < targetVms && hosts != null && hosts.Count > 0)
            {
                int wantAdd = Math.Min(2, targetVms - curActive);
                float cloneSec = MsrHypervisorContext.ComputeContractCloneSeconds(c);
                for (int k = 0; k < wantAdd; k++)
                {
                    int slotIdx = Math.Max(0, c.NextVmSequence - 1);
                    MsrVmSpec nextSpec = MsrContractGenerator.ComputeVmSpecForActiveSlot(c, slotIdx);
                    if (freeTb < nextSpec.StorageTb + 0.5f) break;

                    // Verify at least one physical host currently has contiguous free room for nextSpec
                    MsrComputeHostSlot fitHost = null;
                    for (int h = 0; h < hosts.Count; h++)
                    {
                        MsrComputeHostSlot cand = hosts[h];
                        if (cand.FreeCpu >= nextSpec.CpuCores && cand.FreeRam >= nextSpec.RamGb &&
                            cand.FreeGpuTf >= nextSpec.GpuTflops - 0.05f && cand.FreeGpuVram >= nextSpec.GpuVramGb)
                        {
                            fitHost = cand;
                            break;
                        }
                    }
                    if (fitHost == null) break;

                    MsrVmInstance spawned = MsrContractCommandService.CreateVmFromTemplate(c, MsrVmStatus.Provisioning, downloadGb: 0f);
                    spawned.LifecycleProgress = 0f;
                    spawned.LifecycleDurationSec = cloneSec;
                    spawned.StatusNote = "Autonomous clone from SAN";
                    c.Vms.Add(spawned);

                    // Reserve host capacity immediately for subsequent spawns in the same wave
                    fitHost.FreeCpu -= spawned.CpuCores;
                    fitHost.FreeRam -= spawned.RamGb;
                    fitHost.FreeGpuTf -= spawned.GpuTflops;
                    fitHost.FreeGpuVram -= spawned.GpuVramGb;
                    freeTb = Math.Max(0f, freeTb - spawned.StorageTb);
                }
            }
            // 2. Dynamic VM Scale-Down (gracefully drain 1-2 scale-role worker VMs)
            else if (curActive > targetVms)
            {
                int wantDrop = Math.Min(2, curActive - targetVms);
                int activeLeft = curActive;
                int marked = 0;
                MsrContractGenerator.GetTopologyRoles(c.Path, c.Title, out _, out string[] scaleRoles);
                var scaleSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (scaleRoles != null)
                    for (int r = 0; r < scaleRoles.Length; r++) scaleSet.Add(scaleRoles[r]);

                for (int pass = 0; pass < 3 && marked < wantDrop && activeLeft > c.MinVms; pass++)
                {
                    for (int i = c.Vms.Count - 1; i >= 0 && marked < wantDrop && activeLeft > c.MinVms; i--)
                    {
                        MsrVmInstance vm = c.Vms[i];
                        if (vm.Status == MsrVmStatus.ShuttingDown || vm.Status == MsrVmStatus.Provisioning) continue;
                        string role = MsrContractGenerator.ExtractRoleFromVmName(vm.Name);
                        MsrVmClass cls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops);
                        if (pass == 0 && !scaleSet.Contains(role)) continue;
                        if (pass == 1 && cls == MsrVmClass.Control) continue;

                        vm.Status = MsrVmStatus.ShuttingDown;
                        vm.LifecycleProgress = 0f;
                        vm.LifecycleDurationSec = 4.0f + marked * 1.2f;
                        vm.StatusNote = "Autonomous scale-down 0%";
                        marked++;
                        activeLeft--;
                    }
                }
            }

            // 3. Dynamic SAN Dataset Allocation (smoothly grows/rotates SAN volumes inside contracted floor)
            float spanTb = Math.Max(0f, c.MaxExtraStorageTb - c.MinExtraStorageTb);
            if (spanTb >= 1f)
            {
                float prevExtra = c.CurrentExtraStorageTb;
                float targetExtra = Mathf.Lerp(c.MinExtraStorageTb, c.MaxExtraStorageTb, c.DynamicTargetLoadFrac);
                float maxStep = Math.Max(2f, spanTb * 0.28f);
                float nextExtra = Mathf.MoveTowards(c.CurrentExtraStorageTb, targetExtra, maxStep);
                // Respect both physical safety ceiling (no growth at >= 92% / SAN FULL) and Thin quota ceiling
                float virtHeadroomForExtra = Math.Max(0f, (capTb * sanThin - rdTb) - (usedTb - c.CurrentExtraStorageTb) - 1f);
                bool growthBlocked = net.SanFullGroups.Contains(c.GroupName) || liveTb >= capTb * 0.92f;
                float maxAllowedExtra = growthBlocked
                    ? c.CurrentExtraStorageTb
                    : Math.Max(c.MinExtraStorageTb, virtHeadroomForExtra);
                nextExtra = Mathf.Clamp(nextExtra, c.MinExtraStorageTb, Math.Max(c.MinExtraStorageTb, Math.Min(c.MaxExtraStorageTb, maxAllowedExtra)));
                c.CurrentExtraStorageTb = Mathf.Round(nextExtra * 2f) * 0.5f;
                MsrLivingVmSim.OnExtraStorageChanged(c, prevExtra);
            }
        }

        private static void TickHybridScaling(MsrNetworkBucket net, MsrActiveContract c, float dt)
        {
            if (!c.CanScale || c.Phase != MsrContractPhase.Running) return;

            if (c.PendingOrder != null)
            {
                MsrChangeOrder ord = c.PendingOrder;

                // Optional per-Contract Auto-Approve toggle!
                if (c.AutoApproveScaling)
                {
                    if (ord.IsScaleDown)
                    {
                        MsrContractCommandService.ApplyScaleDown(c, ord);
                        return;
                    }
                    if (CanNetBucketFitOrder(net, c, ord))
                    {
                        MsrContractCommandService.ApplyScaleUp(c, ord);
                        return;
                    }
                }

                // Hybrid policy:
                // - Scale-Up orders have NO expiration timer (stay open as persistent client requests until Approved or Declined)
                // - Scale-Down notices count down their 10-minute notice window and auto-apply when elapsed
                if (ord.IsScaleDown)
                {
                    ord.ExpiresInSeconds -= dt;
                    if (ord.ExpiresInSeconds <= 0f)
                        MsrContractCommandService.ApplyScaleDown(c, ord);
                }
                return;
            }

            c.NextScalingTimerSec -= dt;
            if (c.NextScalingTimerSec <= 0f)
            {
                c.NextScalingTimerSec = MsrContractCommandService.NextScalingCooldownSec();
                MsrChangeOrder ord = MsrContractGenerator.TryGenerateChangeOrder(c, MsrHypervisorContext.NextOrderId++, MsrHypervisorContext.Rng);
                if (ord != null)
                {
                    c.PendingOrder = ord;
                    if (c.AutoApproveScaling)
                    {
                        if (ord.IsScaleDown)
                            MsrContractCommandService.ApplyScaleDown(c, ord);
                        else if (CanNetBucketFitOrder(net, c, ord))
                            MsrContractCommandService.ApplyScaleUp(c, ord);
                    }
                }
            }
        }

        private static bool CanNetBucketFitOrder(MsrNetworkBucket net, MsrActiveContract c, MsrChangeOrder ord)
        {
            if (net.LanShortfall || net.TotalLanMaxServers <= 0 || net.TotalWanBandwidthGbps <= 0.01f)
                return false;

            int addVms = Math.Max(0, ord.DeltaVms);
            MsrVmAggregateSpec delta = MsrContractGenerator.ComputeScaleUpAggregate(c, addVms);
            int needCpu = delta.CpuCores;
            int needRam = delta.RamGb;
            float needGpuTf = delta.GpuTflops;
            int needGpuVram = delta.GpuVramGb;
            float needTb = delta.StorageTb + Math.Max(0f, ord.DeltaExtraStorageTb);

            int freeCpu = 0, freeRam = 0, freeVram = 0;
            float freeTf = 0f;
            if (net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts))
            {
                for (int i = 0; i < hosts.Count; i++)
                {
                    freeCpu += Math.Max(0, hosts[i].FreeCpu);
                    freeRam += Math.Max(0, hosts[i].FreeRam);
                    freeTf += Math.Max(0f, hosts[i].FreeGpuTf);
                    freeVram += Math.Max(0, hosts[i].FreeGpuVram);
                }
            }

            if (net.SanFullGroups.Contains(c.GroupName))
                return false;

            float totalTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float t) ? t : 0f;
            float usedTb = net.StorageUsedTbByGroup.TryGetValue(c.GroupName, out float u) ? u : 0f;
            float liveCustTb = net.StorageLiveTbByGroup.TryGetValue(c.GroupName, out float lu) ? lu : 0f;
            float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, c.GroupName);
            float sanThin = MsrHypervisorContext.GetGroupSanThinRatio(net.ScopeId, c.GroupName);
            return freeCpu >= needCpu && freeRam >= needRam && freeTf >= needGpuTf - 0.05f &&
                   freeVram >= needGpuVram && (totalTb * sanThin - (usedTb + rdTb)) >= needTb - 0.05f &&
                   (totalTb - (liveCustTb + rdTb)) > 0.05f;
        }

        private static void DegradeOrphanedContract(
            MsrActiveContract c, float dt, List<MsrActiveContract> toRemove)
        {
            if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                c.BatchDeadlineRemainingSec -= dt;
                if (c.BatchDeadlineRemainingSec <= 0f)
                    MsrContractBillingService.FailContract(c, "Batch job deadline missed", toRemove);
                return;
            }

            float dropRate = (c.StrictZeroThrottle || c.RequiresBlackBoxL2) ? 0.45f : 0.25f;
            c.SlaHealth = Math.Max(0f, c.SlaHealth - dt * dropRate);
            if (c.SlaHealth <= 0.01f)
                MsrContractBillingService.FailContract(c, "SLA breached (0% health)", toRemove);
        }
    }
}
