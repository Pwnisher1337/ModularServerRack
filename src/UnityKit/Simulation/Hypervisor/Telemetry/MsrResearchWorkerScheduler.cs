using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Step C2 of the 0.5 s tick: spawns and schedules stateful R&amp;D worker &amp; transfer VMs
    /// across free physical Compute/GPU/SAN headroom and gracefully drains preempted workers.
    /// </summary>
    internal static class MsrResearchWorkerScheduler
    {
        private static float ComputeRdCloneSeconds(MsrResearchNode node)
        {
            return 3.0f + Mathf.Clamp(node != null ? node.TargetTier : 2, 1, 4) * 0.6f;
        }

        private static readonly List<MsrVmInstance> _runningGroupWorkersScratch = new List<MsrVmInstance>(32);
        private static readonly Dictionary<string, MsrVmInstance> _rdTransferVmByGroupScratch = new Dictionary<string, MsrVmInstance>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<MsrHypervisorEngine.MsrRdVmEntry> _groupEntriesScratch = new List<MsrHypervisorEngine.MsrRdVmEntry>(32);
        private static readonly Dictionary<long, MsrComputeHostSlot> _hostByIdScratch = new Dictionary<long, MsrComputeHostSlot>(256);
        private static readonly Dictionary<long, MsrNetworkBucket> _bucketByHostIdScratch = new Dictionary<long, MsrNetworkBucket>(256);
        private static readonly List<long> _toRemoveHostsScratch = new List<long>(32);
        private static readonly Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>> _shutdownQueueByGroupScratch =
            new Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Stack<List<MsrHypervisorEngine.MsrRdVmEntry>> _rdListPool = new Stack<List<MsrHypervisorEngine.MsrRdVmEntry>>(16);
        private static readonly List<MsrHypervisorEngine.MsrRdVmEntry> _allLiveScratch = new List<MsrHypervisorEngine.MsrRdVmEntry>(128);
        private static readonly Comparison<MsrHypervisorEngine.MsrRdVmEntry> _rdNameSortComparison =
            (a, b) => string.Compare(a.Vm.Name, b.Vm.Name, StringComparison.OrdinalIgnoreCase);

        public static void TickNetworkResearchContribution(MsrNetworkBucket net, float dt)
        {
            MsrResearchNode activeNode = MsrResearchEngine.GetActiveNode();
            bool hasActiveResearch = activeNode != null && !activeNode.Unlocked;

            // Count RD-enabled groups on this network (excluding Black-Box Dedicated groups where R&D is air-gap locked!)
            int rdGroupCountOnNet = 0;
            float netRdFreeSanIoGBps = 0f;
            foreach (string g in net.AllGroupNames)
            {
                if (MsrResearchEngine.IsGroupRdEnabled(net.ScopeId, g) && !MsrGroupAdmissionService.IsGroupBlackBoxDedicatedLocked(net, g))
                {
                    rdGroupCountOnNet++;
                    float capIoG = net.StorageIoByGroup.TryGetValue(g, out float cIoG) ? cIoG : 0f;
                    float usedIoG = net.StorageActiveIoByGroup.TryGetValue(g, out float uIoG) ? uIoG : 0f;
                    netRdFreeSanIoGBps += Math.Max(0f, capIoG - usedIoG);
                }
            }

            float netWanAvailGBps = 0f;
            if (rdGroupCountOnNet > 0 && net.TotalWanBandwidthGbps > 0.01f)
            {
                float netWanTotalGBps = net.TotalWanBandwidthGbps / 8f;
                netWanAvailGBps = Math.Max(netWanTotalGBps * 0.40f, netWanTotalGBps - net.ActiveWanTrafficGBps);
                MsrResearchEngine.AddWorldRdWanGBps(netWanAvailGBps);
            }

            float lanGBps = net.TotalLanFabricGbps / 8f;
            var runningGroupWorkers = _runningGroupWorkersScratch;
            var rdTransferVmByGroup = _rdTransferVmByGroupScratch;
            rdTransferVmByGroup.Clear();

            foreach (string g in net.AllGroupNames)
            {
                runningGroupWorkers.Clear();
                bool blackBoxRdLocked = MsrGroupAdmissionService.IsGroupBlackBoxDedicatedLocked(net, g);
                bool rdOn = !blackBoxRdLocked && MsrResearchEngine.IsGroupRdEnabled(net.ScopeId, g);

                int freeCpu = 0;
                int freeRam = 0;
                int freeGpuCores = 0;
                float freeCpuMhzTotal = 0f;
                float freeGpuMhzTotal = 0f;

                if (net.ComputeByGroup.TryGetValue(g, out var hosts))
                {
                    for (int i = 0; i < hosts.Count; i++)
                    {
                        MsrComputeHostSlot h = hosts[i];
                        if (h.IsDraining) continue;
                        float fMhz = h.FreeCpuMhz; // Real unused physical CPU MHz after live customer demand!
                        int fc = Mathf.Clamp(Mathf.RoundToInt(fMhz / MsrHardwareSpecs.ReferenceCoreClockMhz), 0, h.Cap.CpuCores);
                        int fr = Math.Max(0, h.FreeRam);
                        float fgMhz = h.FreeGpuMhz; // Real unused physical GPU MHz after live customer demand!
                        int fgCores = (h.Cap.GpuCores > 0 && h.TotalGpuMhz > 1f)
                            ? Mathf.Clamp(Mathf.RoundToInt((fgMhz / h.TotalGpuMhz) * h.Cap.GpuCores), 0, Math.Max(0, h.FreeGpuCores))
                            : 0;
                        float perf = Mathf.Clamp(h.Rack.Thermal.PerformanceScale, 0f, 1f);

                        freeCpu += fc;
                        freeCpuMhzTotal += fMhz * perf;
                        freeRam += fr;
                        freeGpuCores += fgCores;
                        freeGpuMhzTotal += fgMhz * perf;
                    }
                }

                float capTb = net.StorageTbByGroup.TryGetValue(g, out float ct) ? ct : 0f;
                float usedTb = net.StorageUsedTbByGroup.TryGetValue(g, out float ut) ? ut : 0f;
                float liveCustTb = net.StorageLiveTbByGroup.TryGetValue(g, out float lct) ? lct : 0f;
                float capIo = net.StorageIoByGroup.TryGetValue(g, out float ci) ? ci : 0f;
                float usedIo = net.StorageActiveIoByGroup.TryGetValue(g, out float ui) ? ui : 0f;
                // Keep unreserved-only customer space rule + enforce 85% physical SAN cap against live customer usage
                float freeTb = Math.Min(Math.Max(0f, capTb - usedTb), Math.Max(0f, capTb * 0.85f - liveCustTb));
                float freeIo = Math.Max(0f, capIo - usedIo);
                int storSrvCount = net.StorageByGroup.TryGetValue(g, out var stList) ? stList.Count : 0;

                // Efficiency checks (RAM balance, SAN scratch space, and LAN fabric)
                float ramRatio = freeCpu > 0 ? Mathf.Clamp01(freeRam / (freeCpu * 2.0f)) : 0f;
                float ramEff = freeCpu > 0 ? Mathf.Lerp(0.35f, 1.00f, ramRatio) : 1.0f;
                bool hasSan = capTb >= 2f && capIo >= 1f;
                float sanEff = hasSan ? 1.0f : 0.25f;
                bool lanOk = net.TotalLanMaxServers > 0 && !net.LanShortfall;
                float lanEff = lanOk ? 1.0f : 0.50f;
                float overallEff = ramEff * sanEff * lanEff;

                // R&D compute rate derived naturally from real unused physical CPU GHz + GPU GHz!
                float potentialRp = (freeCpuMhzTotal / MsrHardwareSpecs.ReferenceCoreClockMhz + freeGpuMhzTotal / 2000f) * overallEff;
                float branchBonusRp = 0f;

                // Branch-specific hardware helper bonuses (~10-20% reward for strong SAN/Fabric without bypassing Compute)
                if (hasActiveResearch && rdOn)
                {
                    if (activeNode.Branch == MsrResearchBranch.Storage && freeIo > 0.01f)
                        branchBonusRp = freeIo * 0.50f * sanEff * lanEff;
                    else if (activeNode.Branch == MsrResearchBranch.Networking && rdGroupCountOnNet > 0 && (net.TotalLanFabricGbps > 0f || net.TotalWanBandwidthGbps > 0f))
                        branchBonusRp = ((net.TotalLanFabricGbps + net.TotalWanBandwidthGbps * 2f) * 0.08f * lanEff) / rdGroupCountOnNet;
                }

                float reportedRp = potentialRp + branchBonusRp;
                int cloningCount = 0;
                int runningCount = 0;
                int desiredCount = 0;

                // Phase-aware Stateful R&D Worker VMs (staggered SAN template cloning & smooth ramp!)
                if (hasActiveResearch && rdOn)
                {
                    if (activeNode.Phase == MsrResearchPhase.Computing && !activeNode.IsStorageStalled && (potentialRp + branchBonusRp) > 0.01f)
                    {
                        float liveComputeRp = UpdateRdComputeWorkersForGroup(
                            net, g, activeNode, hosts, overallEff, capIo, lanGBps, storSrvCount, dt,
                            runningGroupWorkers, out runningCount, out cloningCount, out desiredCount);

                        if (runningCount > 0 || cloningCount > 0)
                            net.RdActiveGroups.Add(g);

                        float curUsedIo = net.StorageActiveIoByGroup.TryGetValue(g, out float uiNow) ? uiNow : 0f;
                        float remFreeIo = Math.Max(0f, capIo - curUsedIo);
                        float rdComputeIo = 0f;
                        if (runningCount > 0 && remFreeIo > 0.01f)
                        {
                            float ioTargetFrac = activeNode.Branch == MsrResearchBranch.Storage ? 0.65f : 0.30f;
                            rdComputeIo = Mathf.Min(remFreeIo, Mathf.Max(0.35f, capIo * ioTargetFrac * ((float)runningCount / Math.Max(1, desiredCount))));
                            net.StorageActiveIoByGroup[g] = curUsedIo + rdComputeIo;
                        }
                        if (runningCount > 0 && runningGroupWorkers.Count > 0)
                        {
                            float syncLanGBps = net.TotalLanFabricGbps > 0.01f ? 0.04f * runningCount : 0f;
                            float totalRdLanGBps = rdComputeIo * 0.5f + syncLanGBps;
                            net.ActiveLanTrafficGBps += totalRdLanGBps;
                            float perWorkerIo = rdComputeIo / runningGroupWorkers.Count;
                            float perWorkerLanGbps = (totalRdLanGBps * 8f) / runningGroupWorkers.Count;
                            for (int wi = 0; wi < runningGroupWorkers.Count; wi++)
                            {
                                runningGroupWorkers[wi].LiveStorageIoGbps = perWorkerIo;
                                runningGroupWorkers[wi].LiveLanGbps = perWorkerLanGbps;
                            }
                        }

                        // Live RP/s smoothly ramps up as workers finish cloning & booting!
                        float bonusScale = desiredCount > 0 ? ((float)runningCount / desiredCount) : 1f;
                        reportedRp = liveComputeRp + branchBonusRp * bonusScale;
                    }
                    else if ((activeNode.Phase == MsrResearchPhase.Downloading || activeNode.Phase == MsrResearchPhase.Uploading) &&
                             freeIo > 0.01f && net.TotalWanBandwidthGbps > 0.01f)
                    {
                        net.RdTransferGroups.Add(g);
                        MsrVmInstance xferVm = UpdateRdTransferWorkerForGroup(net.ScopeId, g, activeNode, hosts, dt);
                        if (xferVm != null)
                            rdTransferVmByGroup[g] = xferVm;
                    }
                }

                string note;
                if (blackBoxRdLocked)
                {
                    reportedRp = 0f;
                    note = "Locked: Black-Box Dedicated Lease (air-gapped tenant)";
                }
                else if (freeCpu <= 0 && freeGpuMhzTotal <= 100f)
                    note = "No free Compute headroom";
                else if (cloningCount > 0)
                    note = $"Spinning up ({runningCount}/{desiredCount} online, {cloningCount} cloning)";
                else if (!hasSan)
                    note = $"25% eff — add Storage Server to '{g}'";
                else if (hasActiveResearch && rdOn && activeNode.IsStorageStalled && freeTb <= 0.05f)
                    note = "SAN FULL (R&D) — 85% physical or unreserved SAN cap reached";
                else if (!lanOk)
                    note = "50% eff — LAN Switch shortfall";
                else if (ramRatio < 0.99f)
                    note = $"{overallEff * 100f:F0}% eff — add ECC RAM (need 2 GB/vCPU)";
                else
                    note = "100% Optimal R&D efficiency";

                MsrResearchEngine.RecordGroupContribution(net.ScopeId, new MsrGroupRdTelemetry
                {
                    GroupName = g,
                    RdEnabled = rdOn,
                    RpPerSec = reportedRp,
                    Efficiency = overallEff,
                    FreeCpuCores = freeCpu,
                    FreeRamGb = freeRam,
                    FreeGpuCores = freeGpuCores,
                    FreeGpuMhz = freeGpuMhzTotal,
                    FreeStorageTb = freeTb,
                    PhysicalStorageTb = capTb,
                    FreeStorageIoGbps = freeIo,
                    StatusNote = note
                });
            }

            if (hasActiveResearch && !activeNode.IsStorageStalled &&
                (activeNode.Phase == MsrResearchPhase.Downloading || activeNode.Phase == MsrResearchPhase.Uploading) &&
                netRdFreeSanIoGBps > 0.01f && net.RdTransferGroups.Count > 0 && netWanAvailGBps > 0.001f)
            {
                float actualNetRdXferGBps = Mathf.Min(netWanAvailGBps, netRdFreeSanIoGBps);
                net.ActiveWanTrafficGBps += actualNetRdXferGBps;
                net.ActiveLanTrafficGBps += actualNetRdXferGBps;
                foreach (string rg in net.RdTransferGroups)
                {
                    float capG = net.StorageIoByGroup.TryGetValue(rg, out float cG) ? cG : 0f;
                    float usedG = net.StorageActiveIoByGroup.TryGetValue(rg, out float uG) ? uG : 0f;
                    float freeG = Math.Max(0f, capG - usedG);
                    float share = actualNetRdXferGBps * (freeG / netRdFreeSanIoGBps);
                    net.StorageActiveIoByGroup[rg] = usedG + share;
                    if (rdTransferVmByGroup.TryGetValue(rg, out MsrVmInstance xferVm) &&
                        xferVm != null &&
                        xferVm.Status != MsrVmStatus.Provisioning)
                    {
                        xferVm.LiveStorageIoGbps = share;
                        xferVm.LiveWanGbps = share * 8f;
                        xferVm.LiveLanGbps = share * 8f;
                    }
                }
            }
        }

        private static string GetRdVmPrefix(MsrResearchNode node)
        {
            string b = node.Branch == MsrResearchBranch.Compute ? "comp"
                     : node.Branch == MsrResearchBranch.Storage ? "san"
                     : "net";
            return $"rd-t{node.TargetTier}{b}";
        }

        private static string AllocateRdWorkerName(string prefix)
        {
            for (int seq = 1; seq <= 999; seq++)
            {
                string cand = $"{prefix}-{seq:00}";
                bool used = false;
                foreach (var kv in MsrHypervisorContext.RdWorkerByHostRefId)
                {
                    if (string.Equals(kv.Value.Vm.Name, cand, StringComparison.OrdinalIgnoreCase))
                    {
                        used = true;
                        break;
                    }
                }
                if (!used)
                {
                    for (int i = 0; i < MsrHypervisorContext.RdDrainingEntries.Count; i++)
                    {
                        if (string.Equals(MsrHypervisorContext.RdDrainingEntries[i].Vm.Name, cand, StringComparison.OrdinalIgnoreCase))
                        {
                            used = true;
                            break;
                        }
                    }
                }
                if (!used) return cand;
            }
            return $"{prefix}-{MsrHypervisorContext.NextVmId++}";
        }

        private static float UpdateRdComputeWorkersForGroup(
            MsrNetworkBucket net, string groupName, MsrResearchNode node, List<MsrComputeHostSlot> hosts,
            float overallEff, float groupSanIo, float lanGBps, int storSrvCount, float dt,
            List<MsrVmInstance> runningWorkers, out int runningCount, out int cloningCount, out int desiredCount)
        {
            runningWorkers.Clear();
            runningCount = 0;
            cloningCount = 0;
            desiredCount = 0;
            if (hosts == null || hosts.Count == 0) return 0f;

            string prefix = GetRdVmPrefix(node);
            float speedMult = MsrConfig.ResearchSpeedMultiplier;
            float cloneDuration = ComputeRdCloneSeconds(node);
            float ioSpeed = Mathf.Clamp(Math.Min(Math.Max(1.5f, groupSanIo), Math.Max(1.5f, lanGBps)) / 4.0f, 0.55f, 2.2f);
            int maxConcurrentClones = Mathf.Clamp(2 + storSrvCount / 2, 2, 6);

            _groupEntriesScratch.Clear();
            var groupEntries = _groupEntriesScratch;
            int activeClones = 0;

            for (int i = 0; i < hosts.Count; i++)
            {
                MsrComputeHostSlot h = hosts[i];
                if (h.IsDraining) continue;
                float fMhz = h.FreeCpuMhz; // Unused physical CPU MHz on this host!
                int fc = Mathf.Clamp(Mathf.RoundToInt(fMhz / MsrHardwareSpecs.ReferenceCoreClockMhz), 0, h.Cap.CpuCores);
                int fr = Math.Max(0, h.FreeRam);
                float fgMhz = h.FreeGpuMhz; // Unused physical GPU MHz on this host!
                int fgCores = (h.Cap.GpuCores > 0 && h.TotalGpuMhz > 1f)
                    ? Mathf.Clamp(Mathf.RoundToInt((fgMhz / h.TotalGpuMhz) * h.Cap.GpuCores), 0, Math.Max(0, h.FreeGpuCores))
                    : 0;
                int fv = Math.Max(0, h.FreeGpuVram);
                if (fMhz < 200f && fgMhz < 200f) continue;

                desiredCount++;
                long hostId = h.Host.HostRefId;
                string hostName = string.IsNullOrWhiteSpace(h.Host.HostDisplayName) ? "2U Compute Server" : h.Host.HostDisplayName;
                string rackName = string.IsNullOrWhiteSpace(h.Rack.DisplayName) ? "12U Rack" : h.Rack.DisplayName;

                if (MsrHypervisorContext.RdWorkerByHostRefId.TryGetValue(hostId, out MsrHypervisorEngine.MsrRdVmEntry existing))
                {
                    if (existing.NodeId != node.Id || existing.IsTransferWorker)
                    {
                        // Different project or transfer daemon was on this host -> spin it down cleanly in background!
                        if (!(existing.Vm.Status == MsrVmStatus.Provisioning && existing.Vm.LifecycleProgress <= 0.001f))
                        {
                            existing.Vm.Status = MsrVmStatus.ShuttingDown;
                            existing.Vm.LifecycleProgress = 0f;
                            existing.Vm.LifecycleDurationSec = 2.4f;
                            existing.Vm.CpuCores = 0;
                            existing.Vm.RamGb = 0;
                            existing.Vm.GpuCores = 0;
                            existing.Vm.GpuVramGb = 0;
                            existing.Vm.StatusNote = "Switching workload — stopping 0%";
                            existing.EffectiveLoad = 0.2f;
                            existing.HostRpPerSec = 0f;
                            MsrHypervisorContext.RdDrainingEntries.Add(existing);
                        }
                        MsrHypervisorContext.RdWorkerByHostRefId.Remove(hostId);
                        existing = null;
                    }
                }

                if (existing == null)
                {
                    string vmName = AllocateRdWorkerName(prefix);
                    var vm = new MsrVmInstance
                    {
                        VmId = -(100000 + (int)node.Id * 10000 + (Math.Abs((int)(hostId & 0xFFFF)) % 9999)),
                        Name = vmName,
                        CpuCores = fc,
                        RamGb = fr,
                        GpuCores = fgCores,
                        GpuVramGb = fv,
                        StorageTb = 0f,
                        Status = MsrVmStatus.Provisioning,
                        LifecycleProgress = 0f,
                        LifecycleDurationSec = cloneDuration,
                        StatusNote = "Queued (cloning template)",
                        HostComputeRefId = hostId,
                        HostComputeName = hostName,
                        HostRackName = rackName
                    };
                    existing = new MsrHypervisorEngine.MsrRdVmEntry
                    {
                        Vm = vm,
                        ScopeId = net.ScopeId,
                        GroupName = groupName,
                        ProjectTitle = node.Title,
                        NodeId = node.Id,
                        IsTransferWorker = false,
                        HostRackRefId = h.Rack.ReferenceId,
                        EffectiveLoad = 0f,
                        HostRpPerSec = 0f,
                        DesiredThisTick = true
                    };
                    MsrHypervisorContext.RdWorkerByHostRefId[hostId] = existing;
                }
                else
                {
                    // If user resumed R&D while this worker was mid-shutdown, boot it cleanly back up!
                    if (existing.Vm.Status == MsrVmStatus.ShuttingDown)
                    {
                        existing.Vm.Status = MsrVmStatus.Provisioning;
                        existing.Vm.LifecycleProgress = Mathf.Clamp(1f - existing.Vm.LifecycleProgress, 0.35f, 0.80f);
                        existing.Vm.LifecycleDurationSec = cloneDuration;
                    }
                    existing.ScopeId = net.ScopeId;
                    existing.GroupName = groupName;
                    existing.ProjectTitle = node.Title;
                    existing.HostRackRefId = h.Rack.ReferenceId;
                    existing.DesiredThisTick = true;
                    existing.Vm.CpuCores = fc;
                    existing.Vm.RamGb = fr;
                    existing.Vm.GpuCores = fgCores;
                    existing.Vm.GpuVramGb = fv;
                    existing.Vm.HostComputeName = hostName;
                    existing.Vm.HostRackName = rackName;
                }

                if (existing.Vm.Status == MsrVmStatus.Provisioning && existing.Vm.LifecycleProgress > 0.001f)
                    activeClones++;

                groupEntries.Add(existing);
            }

            float liveGroupRp = 0f;
            for (int i = 0; i < groupEntries.Count; i++)
            {
                MsrHypervisorEngine.MsrRdVmEntry ent = groupEntries[i];
                MsrVmInstance vm = ent.Vm;
                MsrComputeHostSlot h = FindHostSlot(hosts, vm.HostComputeRefId);
                if (h == null) continue;

                float perf = Mathf.Clamp01(h.Rack.Thermal.PerformanceScale);
                float hostFreeMhz = h.FreeCpuMhz;
                float deliveredFreeMhz = hostFreeMhz * perf;
                float hostFreeGpuMhz = h.FreeGpuMhz;
                float deliveredFreeGpuMhz = hostFreeGpuMhz * perf;
                float rawHostRp = (deliveredFreeMhz / MsrHardwareSpecs.ReferenceCoreClockMhz + deliveredFreeGpuMhz / 2000f) * overallEff;
                float displayHostRp = rawHostRp * speedMult;
                bool throttled = h.Rack.Thermal.Status == MsrThermalStatus.Throttling;

                if (vm.Status == MsrVmStatus.Provisioning)
                {
                    bool canAdvance = vm.LifecycleProgress > 0.001f;
                    if (!canAdvance && activeClones < maxConcurrentClones)
                    {
                        canAdvance = true;
                        activeClones++;
                    }

                    if (canAdvance)
                    {
                        float dur = vm.LifecycleDurationSec > 0.5f ? vm.LifecycleDurationSec : cloneDuration;
                        vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + (dt * ioSpeed) / dur);
                        net.ActiveLanTrafficGBps += 0.55f;
                        net.StorageActiveIoByGroup[groupName] = (net.StorageActiveIoByGroup.TryGetValue(groupName, out float curIo) ? curIo : 0f) + 0.55f;

                        if (vm.LifecycleProgress < 0.999f)
                        {
                            float bootFrac = vm.LifecycleProgress < 0.75f ? 0.25f : 0.55f;
                            vm.StatusNote = vm.LifecycleProgress < 0.75f
                                ? $"Cloning template {vm.LifecycleProgress / 0.75f * 100f:F0}%"
                                : $"Booting worker OS {(vm.LifecycleProgress - 0.75f) / 0.25f * 100f:F0}%";
                            ent.EffectiveLoad = bootFrac;
                            vm.DemandCpuMhz = hostFreeMhz * bootFrac;
                            vm.LiveCpuMhz = deliveredFreeMhz * bootFrac;
                            vm.LiveCpuDuty = bootFrac;
                            vm.DemandGpuMhz = hostFreeGpuMhz * bootFrac;
                            vm.LiveGpuMhz = deliveredFreeGpuMhz * bootFrac;
                            vm.LiveGpuDuty = hostFreeGpuMhz > 1f ? bootFrac : 0f;
                            vm.LiveRamGb = Mathf.Min(vm.RamGb, Mathf.Max(4f, vm.CpuCores * 3.0f + vm.GpuCores * 1.5f)) * bootFrac;
                            vm.LiveStorageIoGbps = 0.55f;
                            vm.LiveWanGbps = 0f;
                            vm.LiveLanGbps = 0.55f * 8f;
                            h.DeliveredCpuMhz += vm.LiveCpuMhz;
                            h.LiveRamGb += vm.LiveRamGb;
                            h.DeliveredGpuMhz += vm.LiveGpuMhz;
                            ent.HostRpPerSec = 0f;
                            cloningCount++;
                            continue;
                        }

                        // Boot complete -> promote to Running!
                        vm.LifecycleProgress = 1f;
                        vm.Status = throttled ? MsrVmStatus.Degraded : MsrVmStatus.Running;
                    }
                    else
                    {
                        vm.StatusNote = "Queued (cloning template)";
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        ent.EffectiveLoad = 0f;
                        ent.HostRpPerSec = 0f;
                        cloningCount++;
                        continue;
                    }
                }

                vm.Status = throttled ? MsrVmStatus.Degraded : MsrVmStatus.Running;
                vm.DemandCpuMhz = hostFreeMhz;
                vm.LiveCpuMhz = deliveredFreeMhz;
                vm.LiveCpuDuty = hostFreeMhz > 1f ? 1.0f : 0f;
                vm.DemandGpuMhz = hostFreeGpuMhz;
                vm.LiveGpuMhz = deliveredFreeGpuMhz;
                vm.LiveGpuDuty = hostFreeGpuMhz > 1f ? 1.0f : 0f;
                vm.LiveRamGb = Mathf.Min(vm.RamGb, Mathf.Max(4f, vm.CpuCores * 3.0f + vm.GpuCores * 1.5f));
                vm.LiveStorageIoGbps = 0f;
                vm.LiveWanGbps = 0f;
                vm.LiveLanGbps = 0f;
                vm.ContentionPct = 0f;
                h.DeliveredCpuMhz += vm.LiveCpuMhz;
                h.LiveRamGb += vm.LiveRamGb;
                h.DeliveredGpuMhz += vm.LiveGpuMhz;
                vm.StatusNote = throttled
                    ? $"R&D Throttled ({displayHostRp:F1} RP/s)"
                    : $"R&D: {node.Title} ({displayHostRp:F1} RP/s)";
                ent.EffectiveLoad = 1.0f;
                ent.HostRpPerSec = rawHostRp;
                liveGroupRp += rawHostRp;
                runningWorkers.Add(vm);
                runningCount++;
            }

            return liveGroupRp;
        }

        private static MsrVmInstance UpdateRdTransferWorkerForGroup(
            long scopeId, string groupName, MsrResearchNode node, List<MsrComputeHostSlot> hosts, float dt)
        {
            if (hosts == null || hosts.Count == 0) return null;

            bool isDl = node.Phase == MsrResearchPhase.Downloading;
            string expectedName = isDl ? $"rd-t{node.TargetTier}-ingest" : $"rd-t{node.TargetTier}-upload";

            // Reuse existing transfer worker host in this group if still online
            MsrComputeHostSlot chosen = null;
            MsrHypervisorEngine.MsrRdVmEntry existing = null;
            for (int i = 0; i < hosts.Count; i++)
            {
                if (hosts[i].IsDraining) continue;
                if (MsrHypervisorContext.RdWorkerByHostRefId.TryGetValue(hosts[i].Host.HostRefId, out var ent) &&
                    ent.IsTransferWorker && ent.NodeId == node.Id)
                {
                    chosen = hosts[i];
                    existing = ent;
                    break;
                }
            }
            if (chosen == null) chosen = MsrVmPlacementScheduler.PickMostAvailableHost(hosts);

            long hostId = chosen.Host.HostRefId;
            string hostName = string.IsNullOrWhiteSpace(chosen.Host.HostDisplayName) ? "2U Compute Server" : chosen.Host.HostDisplayName;
            string rackName = string.IsNullOrWhiteSpace(chosen.Rack.DisplayName) ? "12U Rack" : chosen.Rack.DisplayName;

            if (existing == null && MsrHypervisorContext.RdWorkerByHostRefId.TryGetValue(hostId, out var prev))
            {
                if (!(prev.Vm.Status == MsrVmStatus.Provisioning && prev.Vm.LifecycleProgress <= 0.001f))
                {
                    prev.Vm.Status = MsrVmStatus.ShuttingDown;
                    prev.Vm.LifecycleProgress = 0f;
                    prev.Vm.LifecycleDurationSec = 2.4f;
                    prev.Vm.CpuCores = 0;
                    prev.Vm.RamGb = 0;
                    prev.Vm.GpuCores = 0;
                    prev.Vm.GpuVramGb = 0;
                    prev.Vm.StatusNote = "Switching phase — stopping 0%";
                    prev.EffectiveLoad = 0.2f;
                    prev.HostRpPerSec = 0f;
                    MsrHypervisorContext.RdDrainingEntries.Add(prev);
                }
                MsrHypervisorContext.RdWorkerByHostRefId.Remove(hostId);
            }

            if (existing == null)
            {
                var vm = new MsrVmInstance
                {
                    VmId = -(200000 + (int)node.Id * 100 + (isDl ? 1 : 2)),
                    Name = expectedName,
                    CpuCores = Math.Min(2, Math.Max(0, chosen.FreeCpu)),
                    RamGb = Math.Min(4, Math.Max(0, chosen.FreeRam)),
                    Status = MsrVmStatus.Provisioning,
                    LifecycleProgress = 0f,
                    LifecycleDurationSec = 1.8f,
                    StatusNote = "Cloning transfer VM 0%",
                    HostComputeRefId = hostId,
                    HostComputeName = hostName,
                    HostRackName = rackName
                };
                existing = new MsrHypervisorEngine.MsrRdVmEntry
                {
                    Vm = vm,
                    ScopeId = scopeId,
                    GroupName = groupName,
                    ProjectTitle = node.Title,
                    NodeId = node.Id,
                    IsTransferWorker = true,
                    HostRackRefId = chosen.Rack.ReferenceId,
                    EffectiveLoad = 0.15f,
                    HostRpPerSec = 0f,
                    DesiredThisTick = true
                };
                MsrHypervisorContext.RdWorkerByHostRefId[hostId] = existing;
            }
            else
            {
                existing.ScopeId = scopeId;
                existing.GroupName = groupName;
                existing.ProjectTitle = node.Title;
                existing.HostRackRefId = chosen.Rack.ReferenceId;
                existing.DesiredThisTick = true;
                existing.Vm.Name = expectedName;
                existing.Vm.CpuCores = Math.Min(2, Math.Max(0, chosen.FreeCpu));
                existing.Vm.RamGb = Math.Min(4, Math.Max(0, chosen.FreeRam));
                existing.Vm.HostComputeName = hostName;
                existing.Vm.HostRackName = rackName;
            }

            MsrVmInstance tvm = existing.Vm;
            float tPerf = Mathf.Clamp01(chosen.Rack.Thermal.PerformanceScale);
            if (tvm.Status == MsrVmStatus.Provisioning)
            {
                tvm.LifecycleProgress = Mathf.Clamp01(tvm.LifecycleProgress + dt / 1.8f);
                if (tvm.LifecycleProgress < 0.999f)
                {
                    tvm.StatusNote = $"Booting transfer VM {tvm.LifecycleProgress * 100f:F0}%";
                    existing.EffectiveLoad = 0.2f;
                    tvm.DemandCpuMhz = Math.Min(chosen.FreeCpuMhz, 450f);
                    tvm.LiveCpuMhz = tvm.DemandCpuMhz * tPerf;
                    tvm.LiveCpuDuty = 0.15f;
                    tvm.LiveGpuMhz = 0f;
                    tvm.LiveGpuDuty = 0f;
                    tvm.LiveRamGb = Mathf.Min(tvm.RamGb, 1.5f);
                    tvm.LiveStorageIoGbps = 0f;
                    tvm.LiveWanGbps = 0f;
                    tvm.LiveLanGbps = 0f;
                    chosen.DeliveredCpuMhz += tvm.LiveCpuMhz;
                    chosen.LiveRamGb += tvm.LiveRamGb;
                    return tvm;
                }
            }

            tvm.Status = isDl ? MsrVmStatus.Downloading : MsrVmStatus.Running;
            tvm.DemandCpuMhz = Math.Min(chosen.FreeCpuMhz, 900f);
            tvm.LiveCpuMhz = tvm.DemandCpuMhz * tPerf;
            tvm.LiveCpuDuty = 0.20f;
            tvm.DemandGpuMhz = 0f;
            tvm.LiveGpuMhz = 0f;
            tvm.LiveGpuDuty = 0f;
            tvm.LiveRamGb = Mathf.Min(tvm.RamGb, 2.5f);
            tvm.LiveStorageIoGbps = 0f;
            tvm.LiveWanGbps = 0f;
            tvm.LiveLanGbps = 0f;
            chosen.DeliveredCpuMhz += tvm.LiveCpuMhz;
            chosen.LiveRamGb += tvm.LiveRamGb;
            tvm.StatusNote = isDl
                ? $"R&D Download ({node.DownloadFraction * 100f:F0}%)"
                : $"R&D Lab Upload ({node.UploadFraction * 100f:F0}%)";
            existing.EffectiveLoad = 0.25f;
            return tvm;
        }

        private static MsrComputeHostSlot FindHostSlot(List<MsrComputeHostSlot> hosts, long hostRefId)
        {
            for (int i = 0; i < hosts.Count; i++)
                if (hosts[i].Host.HostRefId == hostRefId) return hosts[i];
            return null;
        }

        public static void FinalizeRdWorkerShutdownsAndIndices(List<MsrNetworkBucket> buckets, float dt)
        {
            // Map all currently online hosts so preempted / offline hosts never double-count resources
            var hostById = _hostByIdScratch;
            var bucketByHostId = _bucketByHostIdScratch;
            hostById.Clear();
            bucketByHostId.Clear();
            for (int b = 0; b < buckets.Count; b++)
            {
                foreach (var kv in buckets[b].ComputeByGroup)
                {
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        long hId = kv.Value[i].Host.HostRefId;
                        hostById[hId] = kv.Value[i];
                        bucketByHostId[hId] = buckets[b];
                    }
                }
            }

            var toRemoveHosts = _toRemoveHostsScratch;
            var shutdownQueueByGroup = _shutdownQueueByGroupScratch;
            toRemoveHosts.Clear();
            shutdownQueueByGroup.Clear();

            foreach (var kv in MsrHypervisorContext.RdWorkerByHostRefId)
            {
                MsrHypervisorEngine.MsrRdVmEntry ent = kv.Value;
                if (ent.DesiredThisTick) continue;

                // Never even started cloning -> cancel immediately from queue
                if (ent.Vm.Status == MsrVmStatus.Provisioning && ent.Vm.LifecycleProgress <= 0.001f)
                {
                    toRemoveHosts.Add(kv.Key);
                    continue;
                }

                // Transition into graceful ShuttingDown
                if (ent.Vm.Status != MsrVmStatus.ShuttingDown)
                {
                    ent.Vm.Status = MsrVmStatus.ShuttingDown;
                    ent.Vm.LifecycleProgress = 0f;
                    ent.Vm.LifecycleDurationSec = ent.IsTransferWorker ? 2.0f : 3.2f;
                    ent.Vm.StatusNote = "Queued (shutting down)";
                    ent.HostRpPerSec = 0f;
                }

                // Clamp footprint to remaining free headroom so preempted hosts NEVER exceed 100%
                if (hostById.TryGetValue(kv.Key, out MsrComputeHostSlot h))
                {
                    int fgCores = (h.Cap.GpuCores > 0 && h.TotalGpuMhz > 1f)
                        ? Mathf.Clamp(Mathf.RoundToInt((h.FreeGpuMhz / h.TotalGpuMhz) * h.Cap.GpuCores), 0, Math.Max(0, h.FreeGpuCores))
                        : 0;
                    ent.Vm.CpuCores = Math.Min(ent.Vm.CpuCores, Math.Max(0, h.Cap.CpuCores));
                    ent.Vm.DemandCpuMhz = Math.Min(ent.Vm.DemandCpuMhz, h.FreeCpuMhz);
                    ent.Vm.RamGb = Math.Min(ent.Vm.RamGb, Math.Max(0, h.FreeRam));
                    ent.Vm.GpuCores = Math.Min(ent.Vm.GpuCores, fgCores);
                    ent.Vm.DemandGpuMhz = Math.Min(ent.Vm.DemandGpuMhz, h.FreeGpuMhz);
                    ent.Vm.GpuVramGb = Math.Min(ent.Vm.GpuVramGb, Math.Max(0, h.FreeGpuVram));
                }
                else
                {
                    ent.Vm.CpuCores = 0;
                    ent.Vm.LiveCpuMhz = 0f;
                    ent.Vm.DemandCpuMhz = 0f;
                    ent.Vm.RamGb = 0;
                    ent.Vm.GpuCores = 0;
                    ent.Vm.GpuVramGb = 0;
                    ent.Vm.LiveRamGb = 0f;
                    ent.Vm.DemandGpuMhz = 0f;
                    ent.Vm.LiveGpuMhz = 0f;
                    ent.Vm.LiveStorageIoGbps = 0f;
                    ent.Vm.LiveWanGbps = 0f;
                    ent.Vm.LiveLanGbps = 0f;
                }

                string gKey = ent.GroupName ?? string.Empty;
                if (!shutdownQueueByGroup.TryGetValue(gKey, out var gList))
                {
                    gList = _rdListPool.Count > 0 ? _rdListPool.Pop() : new List<MsrHypervisorEngine.MsrRdVmEntry>(8);
                    shutdownQueueByGroup[gKey] = gList;
                }
                gList.Add(ent);
            }

            // Advance staggered shutdown waves per Group (up to 6 shutting down concurrently per Group!)
            const int maxConcurrentStops = 6;
            foreach (var kv in shutdownQueueByGroup)
            {
                var list = kv.Value;
                int activeStops = 0;
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Vm.LifecycleProgress > 0.001f) activeStops++;

                for (int i = 0; i < list.Count; i++)
                {
                    MsrHypervisorEngine.MsrRdVmEntry ent = list[i];
                    bool canAdvance = ent.Vm.LifecycleProgress > 0.001f;
                    if (!canAdvance && activeStops < maxConcurrentStops)
                    {
                        canAdvance = true;
                        activeStops++;
                    }

                    if (canAdvance)
                    {
                        float dur = ent.Vm.LifecycleDurationSec > 0.5f ? ent.Vm.LifecycleDurationSec : 3.2f;
                        ent.Vm.LifecycleProgress = Mathf.Clamp01(ent.Vm.LifecycleProgress + dt / dur);
                        if (ent.Vm.LifecycleProgress >= 0.999f)
                        {
                            MsrLivingVmSim.ZeroVmLiveTelemetry(ent.Vm);
                            toRemoveHosts.Add(ent.Vm.HostComputeRefId);
                            continue;
                        }
                        bool preempted = ent.Vm.CpuCores == 0 && ent.Vm.GpuCores == 0;
                        ent.EffectiveLoad = Mathf.Lerp(0.35f, 0f, ent.Vm.LifecycleProgress);
                        ent.Vm.StatusNote = preempted
                            ? $"Preempted — draining {ent.Vm.LifecycleProgress * 100f:F0}%"
                            : ent.Vm.LifecycleProgress < 0.65f
                                ? $"Checkpointing to SAN {ent.Vm.LifecycleProgress / 0.65f * 100f:F0}%"
                                : $"Shutting down {(ent.Vm.LifecycleProgress - 0.65f) / 0.35f * 100f:F0}%";
                    }
                    else
                    {
                        ent.EffectiveLoad = 0.2f;
                        ent.Vm.StatusNote = "Queued (shutting down)";
                    }

                    ent.Vm.LiveWanGbps = 0f;
                    if (hostById.TryGetValue(ent.Vm.HostComputeRefId, out MsrComputeHostSlot drainHost))
                    {
                        float dPerf = Mathf.Clamp01(drainHost.PerformanceScale);
                        float decay = Mathf.Lerp(0.35f, 0f, ent.Vm.LifecycleProgress);
                        ent.Vm.LiveCpuMhz = Math.Min(ent.Vm.DemandCpuMhz, drainHost.FreeCpuMhz) * dPerf * decay;
                        ent.Vm.LiveRamGb = Math.Min(ent.Vm.RamGb, Math.Max(2f, ent.Vm.CpuCores * 1.5f)) * decay;
                        ent.Vm.LiveGpuMhz = Math.Min(ent.Vm.DemandGpuMhz, drainHost.FreeGpuMhz) * dPerf * decay;
                        ent.Vm.DemandGpuMhz = ent.Vm.LiveGpuMhz;
                        drainHost.DeliveredCpuMhz += ent.Vm.LiveCpuMhz;
                        drainHost.LiveRamGb += ent.Vm.LiveRamGb;
                        drainHost.DeliveredGpuMhz += ent.Vm.LiveGpuMhz;

                        bool isCheckpointing = canAdvance &&
                                               !ent.IsTransferWorker &&
                                               ent.Vm.LifecycleProgress < 0.65f &&
                                               !(ent.Vm.CpuCores == 0 && ent.Vm.GpuCores == 0);
                        if (isCheckpointing && bucketByHostId.TryGetValue(ent.Vm.HostComputeRefId, out MsrNetworkBucket drainBucket))
                        {
                            float gCapIo = drainBucket.StorageIoByGroup.TryGetValue(kv.Key, out float dCap) ? dCap : 0f;
                            float ckptIo = gCapIo > 0.01f ? 0.20f * (1f - ent.Vm.LifecycleProgress / 0.65f) : 0f;
                            ent.Vm.LiveStorageIoGbps = ckptIo;
                            ent.Vm.LiveLanGbps = ckptIo * 8f;
                            if (ckptIo > 0f)
                            {
                                drainBucket.StorageActiveIoByGroup[kv.Key] =
                                    (drainBucket.StorageActiveIoByGroup.TryGetValue(kv.Key, out float dUsed) ? dUsed : 0f) + ckptIo;
                                drainBucket.ActiveLanTrafficGBps += ckptIo;
                            }
                        }
                        else
                        {
                            ent.Vm.LiveStorageIoGbps = 0f;
                            ent.Vm.LiveLanGbps = 0f;
                        }
                    }
                }
            }

            foreach (var kv in shutdownQueueByGroup)
            {
                if (kv.Value != null)
                {
                    kv.Value.Clear();
                    _rdListPool.Push(kv.Value);
                }
            }
            shutdownQueueByGroup.Clear();

            for (int i = 0; i < toRemoveHosts.Count; i++)
                MsrHypervisorContext.RdWorkerByHostRefId.Remove(toRemoveHosts[i]);

            // Advance background draining entries (from project/phase switches on the same host)
            for (int i = MsrHypervisorContext.RdDrainingEntries.Count - 1; i >= 0; i--)
            {
                MsrHypervisorEngine.MsrRdVmEntry ent = MsrHypervisorContext.RdDrainingEntries[i];
                float dur = ent.Vm.LifecycleDurationSec > 0.5f ? ent.Vm.LifecycleDurationSec : 2.4f;
                ent.Vm.LifecycleProgress = Mathf.Clamp01(ent.Vm.LifecycleProgress + dt / dur);
                if (ent.Vm.LifecycleProgress >= 0.999f)
                {
                    MsrHypervisorContext.RdDrainingEntries.RemoveAt(i);
                    continue;
                }
                ent.EffectiveLoad = Mathf.Lerp(0.25f, 0f, ent.Vm.LifecycleProgress);
                ent.Vm.StatusNote = $"Draining & stopping {ent.Vm.LifecycleProgress * 100f:F0}%";
                ent.Vm.LiveStorageIoGbps = 0f;
                ent.Vm.LiveWanGbps = 0f;
                ent.Vm.LiveLanGbps = 0f;
            }

            // Rebuild live UI indices in stable alphabetical VM-name order (0 B alloc via cached scratch + comparison)
            var allLive = _allLiveScratch;
            allLive.Clear();
            foreach (var kv in MsrHypervisorContext.RdWorkerByHostRefId) allLive.Add(kv.Value);
            for (int i = 0; i < MsrHypervisorContext.RdDrainingEntries.Count; i++) allLive.Add(MsrHypervisorContext.RdDrainingEntries[i]);
            allLive.Sort(_rdNameSortComparison);

            for (int i = 0; i < allLive.Count; i++)
                MsrHypervisorContext.RegisterRdVm(allLive[i]);
        }
    }
}
