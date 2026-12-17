using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Step C of the 0.5 s tick: orchestrates Living Lab VM fleets across dedicated R&amp;D Lab clusters
    /// (zero-rob strictly AFTER Production contracts &amp; cross-site WAN tunnels), running real
    /// MsrComputePhysics clock scaling, host scheduling delay, Stage A/B/C fleet evolution,
    /// queued-VM diagnostics, elastic Megabase sweep workers, and Clean Scale-Out certification.
    /// </summary>
    internal static class MsrResearchWorkerScheduler
    {
        private sealed class LabClusterState
        {
            public long ScopeId;
            public string SiteName;
            public string GroupName;
            public MsrNetworkBucket Bucket;
            public float CapStorageTb;
            public float UsedStorageTb;
            public float LiveCustStorageTb;
            public float FreeStorageTb;
            public float CapIoGBps;
            public float UsedIoGBps;
            public float FreeIoGBps;
            public int StorageServerCount;
            public int OvercommitRatio;
            public MsrPlacementPolicy PlacementPolicy;
            public MsrClusterDrsMode DrsMode;
            public float SanEff;
            public float LanEff;
            public float BaseEfficiency;
            public float NetWanAvailGBps;
            public float NetWanCapFreeRemainingGBps;
            public float RpPerSec;
            public int RunningVmCount;
            public int QueuedVmCount;
            public float DelaySumMs;
            public int DelaySamples;
            public bool AnyThrottledOrStalled;
            public readonly List<LabHostSlot> Hosts = new List<LabHostSlot>(8);
        }

        private sealed class LabHostSlot
        {
            public LabClusterState Cluster;
            public MsrComputeHostSlot HostSlot;
            public float AvgCpuClockGhz;
            public float AvgGpuClockGhz;
            public bool IsOnlineGpu;
        }

        private sealed class ScheduledLabVm
        {
            public MsrHypervisorEngine.MsrRdVmEntry Entry;
            public MsrResearchNode Node;
            public LabClusterState Cluster;
            public LabHostSlot Host;
            public MsrLabVmBlueprint Blueprint;
            public MsrSlaClockEval ClockEval;
            public float TargetRamGb;
            public float SanIoShareGBps;
        }

        private static readonly Stack<LabClusterState> _clusterPool = new Stack<LabClusterState>(16);
        private static readonly Stack<LabHostSlot> _hostPool = new Stack<LabHostSlot>(64);
        private static readonly Stack<ScheduledLabVm> _schedPool = new Stack<ScheduledLabVm>(64);

        private static readonly List<LabClusterState> _labClusters = new List<LabClusterState>(16);
        private static readonly Dictionary<string, LabClusterState> _clusterByScopedKey =
            new Dictionary<string, LabClusterState>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<LabHostSlot> _allLabHosts = new List<LabHostSlot>(64);
        private static readonly Dictionary<long, LabHostSlot> _labHostByRefId = new Dictionary<long, LabHostSlot>(64);
        private static readonly List<ScheduledLabVm> _activeLabVms = new List<ScheduledLabVm>(64);

        private static readonly List<MsrResearchNode> _activeNodesBuf = new List<MsrResearchNode>(2);
        private static readonly Dictionary<string, MsrHypervisorEngine.MsrRdVmEntry> _existingBySlotScratch =
            new Dictionary<string, MsrHypervisorEngine.MsrRdVmEntry>(32, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<long, MsrComputeHostSlot> _hostByIdScratch = new Dictionary<long, MsrComputeHostSlot>(256);
        private static readonly Dictionary<long, MsrNetworkBucket> _bucketByHostIdScratch = new Dictionary<long, MsrNetworkBucket>(256);
        private static readonly Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>> _shutdownQueueByGroupScratch =
            new Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Stack<List<MsrHypervisorEngine.MsrRdVmEntry>> _rdListPool = new Stack<List<MsrHypervisorEngine.MsrRdVmEntry>>(16);
        private static readonly List<MsrHypervisorEngine.MsrRdVmEntry> _allLiveScratch = new List<MsrHypervisorEngine.MsrRdVmEntry>(128);
        private static readonly Comparison<MsrHypervisorEngine.MsrRdVmEntry> _rdNameSortComparison =
            (a, b) => string.Compare(a.Vm.Name, b.Vm.Name, StringComparison.OrdinalIgnoreCase);

        private static float ComputeRdCloneSeconds(MsrResearchNode node)
        {
            return 2.6f + Mathf.Clamp(node != null ? node.TargetTier : 2, 1, 4) * 0.5f;
        }

        internal static int ResolveExpectedLabSiliconTierForRdVm(int vmId)
        {
            for (int i = 0; i < MsrHypervisorContext.RdActiveWorkers.Count; i++)
            {
                MsrHypervisorEngine.MsrRdVmEntry w = MsrHypervisorContext.RdActiveWorkers[i];
                if (w?.Vm != null && w.Vm.VmId == vmId)
                {
                    MsrResearchNode n = MsrResearchEngine.GetNode(w.NodeId);
                    if (n != null) return n.ExpectedLabSiliconTier;
                }
            }
            for (int i = 0; i < MsrHypervisorContext.RdDrainingEntries.Count; i++)
            {
                MsrHypervisorEngine.MsrRdVmEntry w = MsrHypervisorContext.RdDrainingEntries[i];
                if (w?.Vm != null && w.Vm.VmId == vmId)
                {
                    MsrResearchNode n = MsrResearchEngine.GetNode(w.NodeId);
                    if (n != null) return n.ExpectedLabSiliconTier;
                }
            }
            MsrResearchNode active = MsrResearchEngine.GetActiveNode();
            return active != null ? active.ExpectedLabSiliconTier : 1;
        }

        private static string ResolveSiteDisplayName(MsrNetworkBucket net)
        {
            if (net == null) return "Local Site";
            if (net.PrimaryFirewall != null && !string.IsNullOrWhiteSpace(net.PrimaryFirewall.MgmtNetworkId))
                return net.PrimaryFirewall.MgmtNetworkId.Trim();
            if (net.Racks.Count > 0 && !string.IsNullOrWhiteSpace(net.Racks[0].DisplayName))
                return net.Racks[0].DisplayName.Trim();
            return net.ScopeId > 0L ? $"Site #{net.ScopeId}" : "Local Site";
        }

        public static void TickAllResearchLabs(List<MsrNetworkBucket> buckets, float dt)
        {
            RecycleScratchPools();
            double simTime = MsrHypervisorContext.SimClockSeconds;
            bool anyLabGpuHostOnline = false;

            // 1. Collect all dedicated R&D Lab clusters across all federated datacenter sites
            //    Strictly AFTER Production Contracts & Cross-Site Tunnels have claimed WAN!
            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null) continue;

                string siteName = ResolveSiteDisplayName(net);
                float netWanTotalGBps = net.TotalWanBandwidthGbps / 8f;
                float trulyFreeWanGBps = Math.Max(0f, netWanTotalGBps - net.ActiveWanTrafficGBps);
                float netWanCapAvailGBps = trulyFreeWanGBps * MsrResearchEngine.LabWanCapFraction;
                float bucketFreeWanRemaining = netWanCapAvailGBps;
                bool addedWanForBucket = false;

                foreach (string g in net.AllGroupNames)
                {
                    bool blackBoxLocked = MsrGroupAdmissionService.IsGroupBlackBoxDedicatedLocked(net, g);
                    bool isLab = !blackBoxLocked &&
                                 MsrHypervisorContext.GetClusterRole(net.ScopeId, g) == MsrClusterRole.ResearchLab;

                    net.ComputeByGroup.TryGetValue(g, out var hosts);
                    float capTb = net.StorageTbByGroup.TryGetValue(g, out float ct) ? ct : 0f;
                    float usedTb = net.StorageUsedTbByGroup.TryGetValue(g, out float ut) ? ut : 0f;
                    float liveCustTb = net.StorageLiveTbByGroup.TryGetValue(g, out float lct) ? lct : 0f;
                    float capIo = net.StorageIoByGroup.TryGetValue(g, out float ci) ? ci : 0f;
                    float usedIo = net.StorageActiveIoByGroup.TryGetValue(g, out float ui) ? ui : 0f;
                    float freeTb = Math.Min(Math.Max(0f, capTb - usedTb), Math.Max(0f, capTb * 0.85f - liveCustTb));
                    float freeIo = Math.Max(0f, capIo - usedIo);
                    int storSrvCount = net.StorageByGroup.TryGetValue(g, out var stList) ? stList.Count : 0;

                    if (!isLab)
                    {
                        MsrResearchEngine.RecordGroupContribution(net.ScopeId, new MsrGroupRdTelemetry
                        {
                            ScopeId = net.ScopeId,
                            SiteName = siteName,
                            GroupName = g,
                            RdEnabled = false,
                            PhysicalStorageTb = capTb,
                            FreeStorageTb = freeTb,
                            FreeStorageIoGbps = freeIo,
                            StatusNote = blackBoxLocked ? "Locked: Black-Box Dedicated" : "Production Role (Contracts)"
                        });
                        continue;
                    }

                    bool hasSan = capTb >= 2f && capIo >= 0.5f;
                    float sanEff = hasSan ? 1.0f : 0.25f;
                    bool lanOk = net.TotalLanMaxServers > 0 && !net.LanShortfall;
                    float lanEff = lanOk ? 1.0f : 0.50f;

                    MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(net.ScopeId, g);
                    MsrVlanConfig defVlan = MsrHypervisorContext.GetSiteVlan(net.ScopeId, 1);
                    float vlanQosFrac = (defVlan != null && defVlan.RoutingMode != MsrVlanRoutingMode.InternalSanOnly)
                        ? defVlan.WanQosCapPct * 0.01f
                        : (defVlan != null && defVlan.RoutingMode == MsrVlanRoutingMode.InternalSanOnly ? 0f : 1.0f);
                    float clusterWanAvail = bucketFreeWanRemaining * vlanQosFrac;

                    if (!addedWanForBucket && clusterWanAvail > 0.001f && hasSan && hosts != null && hosts.Count > 0)
                    {
                        MsrResearchEngine.AddWorldRdWanGBps(clusterWanAvail);
                        addedWanForBucket = true;
                    }

                    LabClusterState cs = _clusterPool.Count > 0 ? _clusterPool.Pop() : new LabClusterState();
                    cs.ScopeId = net.ScopeId;
                    cs.SiteName = siteName;
                    cs.GroupName = g;
                    cs.Bucket = net;
                    cs.CapStorageTb = capTb;
                    cs.UsedStorageTb = usedTb;
                    cs.LiveCustStorageTb = liveCustTb;
                    cs.FreeStorageTb = freeTb;
                    cs.CapIoGBps = capIo;
                    cs.UsedIoGBps = usedIo;
                    cs.FreeIoGBps = freeIo;
                    cs.StorageServerCount = storSrvCount;
                    cs.OvercommitRatio = cfg != null ? MsrHypervisorContext.NormalizeOvercommitRatio(cfg.OvercommitRatio) : MsrHypervisorEngine.DefaultOvercommitRatio;
                    cs.PlacementPolicy = cfg != null ? cfg.PlacementPolicy : MsrHypervisorEngine.DefaultPlacementPolicy;
                    cs.DrsMode = cfg != null ? cfg.DrsMode : MsrClusterDrsMode.Manual;
                    cs.SanEff = sanEff;
                    cs.LanEff = lanEff;
                    cs.BaseEfficiency = sanEff * lanEff;
                    cs.NetWanAvailGBps = clusterWanAvail;
                    cs.NetWanCapFreeRemainingGBps = clusterWanAvail;
                    cs.RpPerSec = 0f;
                    cs.RunningVmCount = 0;
                    cs.QueuedVmCount = 0;
                    cs.DelaySumMs = 0f;
                    cs.DelaySamples = 0;
                    cs.AnyThrottledOrStalled = false;
                    cs.Hosts.Clear();

                    if (hosts != null)
                    {
                        for (int hi = 0; hi < hosts.Count; hi++)
                        {
                            MsrComputeHostSlot h = hosts[hi];
                            if (h.IsDraining || h.Cap.CpuCores <= 0 || h.Cap.RamGb <= 0) continue;

                            // Ensure completely fresh Lab host pool counters (Production contracts never coexist on R&D Lab)
                            h.UsedCpuMhz = 0f;
                            h.UsedGpuMhz = 0f;
                            h.DeliveredCpuMhz = 0f;
                            h.DeliveredGpuMhz = 0f;
                            h.LiveRamGb = 0f;
                            h.MaxVcpu = Math.Max(1, h.Cap.CpuCores * cs.OvercommitRatio);
                            h.FreeCpu = h.MaxVcpu;
                            h.MaxVgpu = h.Cap.GpuCores > 0 ? Math.Max(1, h.Cap.GpuCores * cs.OvercommitRatio) : 0;
                            h.FreeGpuCores = h.MaxVgpu;
                            h.FreeRam = h.Cap.RamGb;
                            h.FreeGpuVram = h.Cap.GpuVramGb;
                            h.AssignedVmCount = 0;
                            h.HostCpuDelayMs = 0f;
                            h.HostGpuDelayMs = 0f;
                            h.CpuFairShare = 1f;
                            h.GpuFairShare = 1f;

                            LabHostSlot lhs = _hostPool.Count > 0 ? _hostPool.Pop() : new LabHostSlot();
                            lhs.Cluster = cs;
                            lhs.HostSlot = h;
                            lhs.AvgCpuClockGhz = h.Cap.CpuCores > 0 ? Math.Max(0.5f, h.Cap.CpuMhz / (h.Cap.CpuCores * 1000f)) : 2.4f;
                            lhs.AvgGpuClockGhz = h.Cap.GpuCores > 0 ? Math.Max(0.5f, h.Cap.GpuMhz / (h.Cap.GpuCores * 1000f)) : 1.5f;
                            lhs.IsOnlineGpu = h.Cap.GpuCores > 0 && h.Cap.GpuVramGb > 0;
                            if (lhs.IsOnlineGpu) anyLabGpuHostOnline = true;

                            cs.Hosts.Add(lhs);
                            _allLabHosts.Add(lhs);
                            _labHostByRefId[h.Host.HostRefId] = lhs;
                        }
                    }

                    _labClusters.Add(cs);
                    string skey = MsrHypervisorEngine.MakeScopedGroupKey(net.ScopeId, g);
                    if (!string.IsNullOrEmpty(skey))
                        _clusterByScopedKey[skey] = cs;
                }
            }

            // 2. Schedule Active Research Project(s) — up to 2 concurrently (1 HW + 1 SW when Low-Jitter Kernel unlocked)
            var activeNodes = MsrResearchEngine.FillActiveNodes(_activeNodesBuf);
            float speedMult = MsrConfig.ResearchSpeedMultiplier;

            for (int ni = 0; ni < activeNodes.Count; ni++)
            {
                MsrResearchNode node = activeNodes[ni];
                node.QueuedVms.Clear();
                node.LiveRpPerSec = 0f;
                node.CoreFleetTotal = 0;
                node.CoreFleetRunning = 0;
                node.SweepWorkerCount = 0;
                node.AvgLabHostDelayMs = 0f;
                node.CtrlDbAvgDelayMs = 0f;
                node.ClockCappedVmCount = 0;
                node.ContendedVmCount = 0;
                node.ScaleOutAdvice = string.Empty;

                if (_labClusters.Count == 0 || _allLabHosts.Count == 0)
                {
                    node.ScaleOutAdvice = _labClusters.Count == 0
                        ? "Designate at least 1 empty MSR-VE cluster as R&D Lab."
                        : "Add at least 1 online Compute Host to an R&D Lab cluster.";
                    continue;
                }

                if (node.Phase == MsrResearchPhase.Downloading || node.Phase == MsrResearchPhase.Uploading)
                {
                    ScheduleTransferWorkerForNode(node, dt);
                    continue;
                }

                if (node.Phase == MsrResearchPhase.Computing && !node.IsStorageStalled)
                {
                    ScheduleComputeFleetForNode(node, dt, simTime);
                }
            }

            // 3. Evaluate Closed-Form O(H) Lab Host Scheduling Delays + Live VM Telemetry & Exact RP/s!
            if (_activeLabVms.Count > 0)
            {
                float schedDelayMult = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.SchedTuningT3) ? 0.80f : 1.0f;

                // Pass A: Host CPU/GPU Scheduling Delays across all active Lab hosts
                for (int hi = 0; hi < _allLabHosts.Count; hi++)
                {
                    LabHostSlot lhs = _allLabHosts[hi];
                    MsrComputeHostSlot h = lhs.HostSlot;
                    if (h.AssignedVmCount <= 0) continue;

                    float perf = Mathf.Clamp01(h.Rack.Thermal.PerformanceScale);
                    int allocVcpu = Math.Max(0, h.MaxVcpu - h.FreeCpu);
                    float effCpuCap = h.TotalCpuMhz * perf;
                    h.HostCpuDelayMs = MsrComputePhysics.EvaluateHostSchedulingDelayMs(
                        allocVcpu, h.Cap.CpuCores, h.UsedCpuMhz, effCpuCap) * schedDelayMult;
                    h.CpuFairShare = (h.UsedCpuMhz > effCpuCap && h.UsedCpuMhz > 1f)
                        ? Mathf.Clamp01(effCpuCap / h.UsedCpuMhz)
                        : 1.0f;

                    int allocVgpu = Math.Max(0, h.MaxVgpu - h.FreeGpuCores);
                    float effGpuCap = h.TotalGpuMhz * perf;
                    h.HostGpuDelayMs = h.Cap.GpuCores > 0
                        ? MsrComputePhysics.EvaluateHostSchedulingDelayMs(
                            allocVgpu, h.Cap.GpuCores, h.UsedGpuMhz, effGpuCap) * schedDelayMult
                        : 0f;
                    h.GpuFairShare = (h.UsedGpuMhz > effGpuCap && h.UsedGpuMhz > 1f)
                        ? Mathf.Clamp01(effGpuCap / h.UsedGpuMhz)
                        : 1.0f;
                }

                // Compute SAN I/O Delay per R&D Lab Cluster
                for (int ci = 0; ci < _labClusters.Count; ci++)
                {
                    LabClusterState cs = _labClusters[ci];
                    float actIo = cs.Bucket.StorageActiveIoByGroup.TryGetValue(cs.GroupName, out float sAct) ? sAct : 0f;
                    float sanDelayMs = MsrComputePhysics.EvaluateGroupSanIoDelayMs(actIo, cs.CapIoGBps, isSanFull: false);
                    string skey = MsrHypervisorEngine.MakeScopedGroupKey(cs.ScopeId, cs.GroupName);
                    if (!string.IsNullOrEmpty(skey))
                        MsrHypervisorContext.GroupSanIoDelayMsByKey[skey] = sanDelayMs;
                }

                // Pass B: Apply Fair-Share MHz, Delay (ms), Clock Cap diagnostics & RP/s output per Lab VM
                for (int vi = 0; vi < _activeLabVms.Count; vi++)
                {
                    ScheduledLabVm sv = _activeLabVms[vi];
                    MsrHypervisorEngine.MsrRdVmEntry ent = sv.Entry;
                    MsrVmInstance vm = ent.Vm;
                    MsrResearchNode node = sv.Node;
                    LabClusterState cs = sv.Cluster;
                    LabHostSlot lhs = sv.Host;
                    MsrComputeHostSlot h = lhs.HostSlot;

                    float sanDelayMs = 0f;
                    string skey = MsrHypervisorEngine.MakeScopedGroupKey(cs.ScopeId, cs.GroupName);
                    if (!string.IsNullOrEmpty(skey))
                        MsrHypervisorContext.GroupSanIoDelayMsByKey.TryGetValue(skey, out sanDelayMs);

                    if (vm.Status == MsrVmStatus.Provisioning)
                    {
                        h.DeliveredCpuMhz += vm.LiveCpuMhz;
                        h.LiveRamGb += vm.LiveRamGb;
                        h.DeliveredGpuMhz += vm.LiveGpuMhz;
                        ent.HostRpPerSec = 0f;
                        continue;
                    }

                    bool throttled = h.Rack.Thermal.Status == MsrThermalStatus.Throttling;
                    vm.HostRunnableCpuMhz = sv.ClockEval.HostRunnableCpuMhz;
                    vm.HostRunnableGpuMhz = sv.ClockEval.HostRunnableGpuMhz;
                    vm.CpuClockOverrunMs = sv.ClockEval.CpuClockOverrunMs;
                    vm.GpuClockOverrunMs = sv.ClockEval.GpuClockOverrunMs;
                    vm.IsCpuClockCapped = sv.ClockEval.IsCpuClockCapped;
                    vm.IsGpuClockCapped = sv.ClockEval.IsGpuClockCapped;

                    float liveCpuMhz = sv.ClockEval.HostRunnableCpuMhz * h.CpuFairShare;
                    float liveGpuMhz = sv.ClockEval.HostRunnableGpuMhz * h.GpuFairShare;
                    vm.LiveCpuMhz = liveCpuMhz;
                    vm.LiveGpuMhz = liveGpuMhz;
                    vm.LiveRamGb = sv.TargetRamGb;

                    float hostSchedDelayMs = vm.GpuCores > 0
                        ? Math.Max(h.HostCpuDelayMs, h.HostGpuDelayMs)
                        : h.HostCpuDelayMs;
                    float vmDelayMs = sv.Blueprint.Archetype == MsrWorkloadArchetype.ThroughputBatch
                        ? hostSchedDelayMs
                        : MsrComputePhysics.EvaluateVmEffectiveDelayMs(
                            sv.Blueprint.Archetype, h.HostCpuDelayMs, h.HostGpuDelayMs,
                            sv.ClockEval.CpuClockOverrunMs, sv.ClockEval.GpuClockOverrunMs, vm.GpuCores, sanDelayMs);
                    vm.EffectiveDelayMs = vmDelayMs;
                    ent.EffectiveDelayMs = vmDelayMs;
                    ent.IsClockBottlenecked = vm.IsCpuClockCapped || vm.IsGpuClockCapped;

                    float starvFrac = 1.0f - h.CpuFairShare;
                    if (vm.GpuCores > 0)
                        starvFrac = Math.Max(starvFrac, 1.0f - h.GpuFairShare);
                    vm.ContentionPct = Mathf.Clamp(starvFrac * 100f, 0f, 100f);

                    h.DeliveredCpuMhz += liveCpuMhz;
                    h.DeliveredGpuMhz += liveGpuMhz;
                    h.LiveRamGb += vm.LiveRamGb;

                    // Section 3D Exact Physics-Weighted RP/s Calculation
                    float baseRp;
                    switch (sv.Blueprint.RpFormula)
                    {
                        case MsrLabRpFormula.Gpu:
                            baseRp = (liveCpuMhz / 2400f) * 0.35f + (liveGpuMhz / 1200f) * 1.45f;
                            break;
                        case MsrLabRpFormula.Storage:
                            baseRp = (liveCpuMhz / 2400f) * 0.55f + sv.SanIoShareGBps * 1.20f;
                            break;
                        default:
                            baseRp = liveCpuMhz / 2400f;
                            break;
                    }

                    float delayEff = Mathf.Clamp(1.0f - Math.Max(0f, vmDelayMs - 10f) / 80f, 0.45f, 1.0f);
                    if (ent.RoleKind == MsrResearchRoleKind.LatencyProbe && vmDelayMs > 15f)
                        delayEff *= 0.65f;

                    float fundingMult = MsrResearchEngine.GetRpMultiplier(node.FundingTier);
                    float rawVmRp = baseRp * delayEff * cs.BaseEfficiency * fundingMult;
                    float displayVmRp = rawVmRp * speedMult;

                    ent.HostRpPerSec = rawVmRp;
                    ent.EffectiveLoad = Mathf.Clamp01(Math.Max(vm.LiveCpuDuty, vm.LiveGpuDuty));

                    node.LiveRpPerSec += rawVmRp;
                    cs.RpPerSec += rawVmRp;
                    cs.RunningVmCount++;
                    cs.DelaySumMs += vmDelayMs;
                    cs.DelaySamples++;
                    if (throttled) cs.AnyThrottledOrStalled = true;

                    bool vmContended = vmDelayMs >= 18f || vm.ContentionPct >= 15f;
                    if (ent.IsCoreFleet) node.CoreFleetRunning++;
                    else if (ent.IsSweepWorker) node.SweepWorkerCount++;
                    if (vmContended) node.ContendedVmCount++;
                    if (ent.IsClockBottlenecked) node.ClockCappedVmCount++;

                    vm.Status = (throttled || (ent.RoleKind == MsrResearchRoleKind.LatencyProbe && vmDelayMs > 22f))
                        ? MsrVmStatus.Degraded
                        : MsrVmStatus.Running;

                    if (throttled)
                        vm.StatusNote = $"Thermal throttle ({displayVmRp:F1} RP/s)";
                    else if (ent.RoleKind == MsrResearchRoleKind.LatencyProbe && vmDelayMs > 18f)
                        vm.StatusNote = $"[LAT] Delay {vmDelayMs:F0} ms! ({displayVmRp:F1} RP/s)";
                    else if (ent.IsClockBottlenecked)
                        vm.StatusNote = $"Clock Cap <T{node.ExpectedLabSiliconTier} ({displayVmRp:F1} RP/s)";
                    else
                        vm.StatusNote = $"R&D ({displayVmRp:F1} RP/s · {vmDelayMs:F0} ms)";
                }

                // Pass C: Finalize Node Scale-Out Coaching & Clean Certification Score Sample
                for (int ni = 0; ni < activeNodes.Count; ni++)
                {
                    MsrResearchNode node = activeNodes[ni];
                    if (node.Phase != MsrResearchPhase.Computing || node.IsStorageStalled) continue;

                    float delaySum = 0f;
                    int samples = 0;
                    float ctrlDbDelaySum = 0f;
                    int ctrlDbSamples = 0;
                    bool anyRackThrottled = false;
                    for (int vi = 0; vi < _activeLabVms.Count; vi++)
                    {
                        ScheduledLabVm sv = _activeLabVms[vi];
                        if (sv.Node != node || sv.Entry.Vm.Status == MsrVmStatus.Provisioning) continue;
                        delaySum += sv.Entry.EffectiveDelayMs;
                        samples++;
                        if (sv.Entry.RoleKind == MsrResearchRoleKind.Control ||
                            sv.Entry.RoleKind == MsrResearchRoleKind.LatencyProbe ||
                            sv.Entry.RoleKind == MsrResearchRoleKind.Database ||
                            sv.Entry.RoleKind == MsrResearchRoleKind.SanMeta)
                        {
                            ctrlDbDelaySum += sv.Entry.EffectiveDelayMs;
                            ctrlDbSamples++;
                        }
                        if (sv.Host.HostSlot.Rack.Thermal.Status == MsrThermalStatus.Throttling)
                            anyRackThrottled = true;
                    }
                    node.AvgLabHostDelayMs = samples > 0 ? (delaySum / samples) : 0f;
                    node.CtrlDbAvgDelayMs = ctrlDbSamples > 0 ? (ctrlDbDelaySum / ctrlDbSamples) : 0f;

                    // Coordination / Data-plane coupling: if Ctrl/DB nodes bottleneck (>18 ms), gently throttle Lab RP/s
                    if (node.CtrlDbAvgDelayMs > 18f && node.LiveRpPerSec > 0.001f)
                    {
                        float coordMult = Mathf.Clamp(1.0f - (node.CtrlDbAvgDelayMs - 18f) / 100f, 0.75f, 1.0f);
                        if (coordMult < 0.999f)
                        {
                            float newTotalRp = 0f;
                            for (int vi = 0; vi < _activeLabVms.Count; vi++)
                            {
                                ScheduledLabVm sv = _activeLabVms[vi];
                                if (sv.Node != node || sv.Entry.Vm.Status == MsrVmStatus.Provisioning) continue;
                                float oldRp = sv.Entry.HostRpPerSec;
                                float scaledRp = oldRp * coordMult;
                                sv.Entry.HostRpPerSec = scaledRp;
                                sv.Cluster.RpPerSec = Math.Max(0f, sv.Cluster.RpPerSec - (oldRp - scaledRp));
                                newTotalRp += scaledRp;
                            }
                            node.LiveRpPerSec = newTotalRp;
                        }
                    }

                    // Update CleanScaleScore sample (rewards >=85% core fleet running & <18 ms avg delay & 0 throttling)
                    float coreFrac = node.CoreFleetTotal > 0 ? Mathf.Clamp01((float)node.CoreFleetRunning / node.CoreFleetTotal) : 1f;
                    float delayHealth = node.AvgLabHostDelayMs <= 18f ? 1f : Mathf.Clamp01(1f - (node.AvgLabHostDelayMs - 18f) / 40f);
                    float thermHealth = anyRackThrottled ? 0.65f : 1f;
                    float tickCleanScore = Mathf.Clamp01(coreFrac * delayHealth * thermHealth);
                    if (coreFrac >= 0.85f && node.AvgLabHostDelayMs < 18f && !anyRackThrottled)
                        tickCleanScore = 1f;
                    node.CleanScaleWeightedSum += tickCleanScore * dt;
                    node.CleanScaleSampleSec += dt;

                    node.ScaleOutAdvice = MsrResearchLabFleet.BuildScaleOutAdvice(node, anyLabGpuHostOnline);
                }
            }

            // 4. Record Telemetry per R&D Lab Cluster
            for (int ci = 0; ci < _labClusters.Count; ci++)
            {
                LabClusterState cs = _labClusters[ci];
                int freeCpu = 0, freeRam = 0, freeGpuCores = 0;
                float freeGpuMhz = 0f;
                for (int hi = 0; hi < cs.Hosts.Count; hi++)
                {
                    MsrComputeHostSlot h = cs.Hosts[hi].HostSlot;
                    freeCpu += Math.Max(0, h.Cap.CpuCores);
                    freeRam += Math.Max(0, h.FreeRam);
                    freeGpuCores += Math.Max(0, h.Cap.GpuCores);
                    freeGpuMhz += h.FreeGpuMhz * Mathf.Clamp01(h.Rack.Thermal.PerformanceScale);
                }

                float avgDelay = cs.DelaySamples > 0 ? (cs.DelaySumMs / cs.DelaySamples) : 0f;
                float delayPenalty = avgDelay > 18f ? Mathf.Clamp01(1f - (avgDelay - 18f) / 80f) : 1.0f;
                float eff = cs.BaseEfficiency * delayPenalty;

                // Queued count attributed to clusters for display
                int totalQueuedWorld = 0;
                for (int ni = 0; ni < activeNodes.Count; ni++)
                    totalQueuedWorld += activeNodes[ni].QueuedVms.Count;
                cs.QueuedVmCount = cs.Hosts.Count > 0 ? totalQueuedWorld : 0;

                string note;
                if (cs.Hosts.Count == 0)
                    note = "Add >= 1 online Compute Host";
                else if (cs.FreeStorageTb <= 0.05f && cs.CapStorageTb <= 0.01f)
                    note = "Add 2U Storage Server for Lab SAN";
                else if (MsrResearchEngine.AnyActiveStorageStalled() && cs.FreeStorageTb <= 0.05f)
                    note = "SAN FULL (R&D) — add Storage Server";
                else if (cs.Bucket.LanShortfall || cs.Bucket.TotalLanMaxServers <= 0)
                    note = "50% eff — LAN Switch shortfall";
                else if (avgDelay >= 18f)
                    note = $"Contended ({avgDelay:F0} ms delay) — scale out hosts";
                else if (cs.RunningVmCount > 0)
                    note = $"{cs.RunningVmCount} Lab VM(s) · {avgDelay:F0} ms avg";
                else
                    note = "Ready for R&D Lab workloads";

                MsrResearchEngine.RecordGroupContribution(cs.ScopeId, new MsrGroupRdTelemetry
                {
                    ScopeId = cs.ScopeId,
                    SiteName = cs.SiteName,
                    GroupName = cs.GroupName,
                    RdEnabled = true,
                    RpPerSec = cs.RpPerSec,
                    Efficiency = eff,
                    FreeCpuCores = freeCpu,
                    FreeRamGb = freeRam,
                    FreeGpuCores = freeGpuCores,
                    FreeGpuMhz = freeGpuMhz,
                    FreeStorageTb = cs.FreeStorageTb,
                    PhysicalStorageTb = cs.CapStorageTb,
                    FreeStorageIoGbps = cs.FreeIoGBps,
                    RunningVmCount = cs.RunningVmCount,
                    QueuedVmCount = cs.QueuedVmCount,
                    AvgDelayMs = avgDelay,
                    StatusNote = note
                });
            }
        }

        private static void ScheduleTransferWorkerForNode(MsrResearchNode node, float dt)
        {
            LabHostSlot bestHost = null;
            for (int i = 0; i < _allLabHosts.Count; i++)
            {
                LabHostSlot lhs = _allLabHosts[i];
                if (lhs.Cluster.NetWanCapFreeRemainingGBps <= 0.001f || lhs.Cluster.FreeIoGBps <= 0.01f)
                    continue;
                if (bestHost == null || lhs.HostSlot.FreeCpuMhz > bestHost.HostSlot.FreeCpuMhz)
                    bestHost = lhs;
            }
            if (bestHost == null && _allLabHosts.Count > 0)
                bestHost = _allLabHosts[0];
            if (bestHost == null) return;

            bool isDl = node.Phase == MsrResearchPhase.Downloading;
            string slotKey = isDl ? "xfer_dl" : "xfer_ul";
            string vmName = $"rd-{MsrResearchLabFleet.GetShortNodePrefix(node)}-{(isDl ? "dl" : "ul")}";
            LabClusterState cs = bestHost.Cluster;
            MsrComputeHostSlot h = bestHost.HostSlot;

            MsrHypervisorEngine.MsrRdVmEntry ent = FindOrSpawnWorker(
                node, cs, bestHost, slotKey, vmName,
                new MsrLabVmBlueprint(slotKey, "rd-xfer", MsrResearchRoleKind.Control, MsrVmClass.Control, MsrWorkloadArchetype.InteractiveBurst, 2, 4, 0, 0, 0.2f, 0.2f, 0, MsrLabRpFormula.Cpu),
                isCoreFleet: false, isSweepWorker: false, isTransferWorker: true);

            if (ent == null) return;
            ent.DesiredThisTick = true;
            h.FreeCpu = Math.Max(0, h.FreeCpu - Math.Min(2, h.FreeCpu));
            h.FreeRam = Math.Max(0, h.FreeRam - Math.Min(4, h.FreeRam));
            h.AssignedVmCount++;

            MsrVmInstance vm = ent.Vm;
            float perf = Mathf.Clamp01(h.Rack.Thermal.PerformanceScale);
            if (vm.Status == MsrVmStatus.Provisioning)
            {
                vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + dt / 1.6f);
                if (vm.LifecycleProgress < 0.999f)
                {
                    vm.StatusNote = $"Booting transfer VM {vm.LifecycleProgress * 100f:F0}%";
                    ent.EffectiveLoad = 0.2f;
                    vm.DemandCpuMhz = Math.Min(h.TotalCpuMhz, 450f);
                    vm.LiveCpuMhz = vm.DemandCpuMhz * perf;
                    vm.LiveCpuDuty = 0.15f;
                    vm.LiveRamGb = 1.5f;
                    h.DeliveredCpuMhz += vm.LiveCpuMhz;
                    h.LiveRamGb += vm.LiveRamGb;
                    return;
                }
            }

            float availWan = cs.NetWanCapFreeRemainingGBps;
            float availIo = Math.Max(0f, cs.CapIoGBps - (cs.Bucket.StorageActiveIoByGroup.TryGetValue(cs.GroupName, out float curIo) ? curIo : 0f));
            float actualXferGBps = (!node.IsStorageStalled && availWan > 0.001f && availIo > 0.001f)
                ? Mathf.Min(availWan, availIo)
                : 0f;

            vm.Status = isDl ? MsrVmStatus.Downloading : MsrVmStatus.Running;
            vm.DemandCpuMhz = Math.Min(h.TotalCpuMhz, 900f);
            vm.LiveCpuMhz = vm.DemandCpuMhz * perf;
            vm.LiveCpuDuty = 0.20f;
            vm.DemandGpuMhz = 0f;
            vm.LiveGpuMhz = 0f;
            vm.LiveGpuDuty = 0f;
            vm.LiveRamGb = 2.5f;
            vm.LiveStorageIoGbps = actualXferGBps;
            vm.LiveWanGbps = actualXferGBps * 8f;
            vm.LiveLanGbps = actualXferGBps * 8f;
            h.DeliveredCpuMhz += vm.LiveCpuMhz;
            h.LiveRamGb += vm.LiveRamGb;

            if (actualXferGBps > 0.0005f)
            {
                cs.Bucket.RdTransferGroups.Add(cs.GroupName);
                cs.Bucket.ActiveWanTrafficGBps += actualXferGBps;
                cs.Bucket.ActiveLanTrafficGBps += actualXferGBps;
                cs.Bucket.StorageActiveIoByGroup[cs.GroupName] = curIo + actualXferGBps;
                cs.NetWanCapFreeRemainingGBps = Math.Max(0f, cs.NetWanCapFreeRemainingGBps - actualXferGBps);
                cs.RunningVmCount++;
                vm.StatusNote = isDl
                    ? $"R&D Download ({actualXferGBps:F2} GB/s)"
                    : $"R&D Lab Upload ({actualXferGBps:F2} GB/s)";
            }
            else
            {
                vm.StatusNote = "Yielding WAN to Production Contracts";
            }
        }

        private static void ScheduleComputeFleetForNode(MsrResearchNode node, float dt, double simTime)
        {
            MsrLabVmBlueprint[] core = MsrResearchLabFleet.GetCoreBlueprint(node.Id);
            int stageIdx = node.ComputeStageIndex;
            int maxSpawnStage = stageIdx == 0 ? 0 : 1;

            _existingBySlotScratch.Clear();
            for (int i = 0; i < MsrHypervisorContext.RdActiveWorkers.Count; i++)
            {
                MsrHypervisorEngine.MsrRdVmEntry e = MsrHypervisorContext.RdActiveWorkers[i];
                if (e.NodeId == node.Id && !e.IsTransferWorker && !string.IsNullOrEmpty(e.SlotKey))
                    _existingBySlotScratch[e.SlotKey] = e;
            }

            int placedCount = 0;
            int activeCtrls = 0;
            int activeDbs = 0;
            int activeWorkers = 0;
            bool needGpuOverall = false;
            for (int i = 0; i < core.Length; i++)
                if (core[i].GpuCores > 0) needGpuOverall = true;

            float speedMult = MsrConfig.ResearchSpeedMultiplier;

            // 2A. Place Core Lab Fleet VMs matching active stage (Stage A or Stage B/C)
            for (int i = 0; i < core.Length; i++)
            {
                MsrLabVmBlueprint bp = core[i];
                if (bp.SpawnStage > maxSpawnStage) continue;

                node.CoreFleetTotal++;
                LabHostSlot chosen = null;

                // Sticky reuse if previous host still fits and stays in R&D Lab
                if (_existingBySlotScratch.TryGetValue(bp.SlotKey, out var prevEnt) &&
                    prevEnt.Vm.HostComputeRefId != 0L &&
                    _labHostByRefId.TryGetValue(prevEnt.Vm.HostComputeRefId, out LabHostSlot prevLhs) &&
                    CanFitLabBpOnHost(prevLhs, bp))
                {
                    chosen = prevLhs;
                }
                else
                {
                    chosen = PickBestLabHostForBlueprint(bp, needGpuOverall);
                }

                if (chosen == null)
                {
                    string miss = bp.GpuCores > 0
                        ? $"Need GPU host ({bp.GpuCores} pGPU / {bp.GpuVramGb} GB VRAM)"
                        : $"Need Compute host ({bp.CpuCores} vCPU / {bp.RamGb} GB RAM)";
                    node.QueuedVms.Add(new MsrResearchQueuedVm
                    {
                        Name = $"{bp.RolePrefix}-{MsrResearchLabFleet.GetShortNodePrefix(node)}-{bp.SlotKey}",
                        RoleKind = bp.RoleKind,
                        CpuCores = bp.CpuCores,
                        RamGb = bp.RamGb,
                        GpuCores = bp.GpuCores,
                        GpuVramGb = bp.GpuVramGb,
                        MissingReason = miss
                    });
                    continue;
                }

                string vmName = $"{bp.RolePrefix}-{MsrResearchLabFleet.GetShortNodePrefix(node)}-{bp.SlotKey}";
                MsrHypervisorEngine.MsrRdVmEntry ent = FindOrSpawnWorker(
                    node, chosen.Cluster, chosen, bp.SlotKey, vmName, bp,
                    isCoreFleet: true, isSweepWorker: false, isTransferWorker: false);
                RegisterPlacedLabVm(node, chosen, bp, ent, stageIdx, dt, simTime, speedMult);
                placedCount++;
                if (bp.RoleKind == MsrResearchRoleKind.Control ||
                    bp.RoleKind == MsrResearchRoleKind.LatencyProbe ||
                    bp.RoleKind == MsrResearchRoleKind.NetPacket)
                    activeCtrls++;
                else if (bp.RoleKind == MsrResearchRoleKind.Database ||
                         bp.RoleKind == MsrResearchRoleKind.SanBench ||
                         bp.RoleKind == MsrResearchRoleKind.SanMeta ||
                         bp.RoleKind == MsrResearchRoleKind.HeavyMem)
                    activeDbs++;
                else
                    activeWorkers++;
            }

            // 2B. Coupled Multi-Tier Pod Scale-Out (round-robin 1:1 physical headroom without per-host cap + coupled Ctrl every 6 & DB every 8 workers)
            if (node.QueuedVms.Count == 0 && placedCount < MsrResearchLabFleet.MaxLabVmsPerProject)
            {
                MsrLabVmBlueprint sweepBp = MsrResearchLabFleet.GetSweepWorkerBlueprint(node);
                MsrHostAffinityRole sweepAff = MsrHostAffinityHelper.ClassifyLabRoleAffinity(sweepBp.RoleKind);
                string shortPrefix = MsrResearchLabFleet.GetShortNodePrefix(node);
                int extWorkIdx = 1;
                int extCtrlIdx = 1;
                int extDbIdx = 1;
                bool stopScaling = false;

                bool anyPlacedInPass = true;
                while (anyPlacedInPass && !stopScaling && placedCount < MsrResearchLabFleet.MaxLabVmsPerProject)
                {
                    anyPlacedInPass = false;
                    for (int hi = 0; hi < _allLabHosts.Count && !stopScaling && placedCount < MsrResearchLabFleet.MaxLabVmsPerProject; hi++)
                    {
                        LabHostSlot lhs = _allLabHosts[hi];
                        MsrComputeHostSlot h = lhs.HostSlot;
                        if (h.Rack.Thermal.Status == MsrThermalStatus.Throttling)
                            continue;
                        if (h.AffinityRole != MsrHostAffinityRole.Any && h.AffinityRole != sweepAff)
                            continue;
                        if (!CanFitLabBpOnHost(lhs, sweepBp))
                            continue;

                        int allocVcpuPre = Math.Max(0, h.MaxVcpu - h.FreeCpu);
                        if (allocVcpuPre + sweepBp.CpuCores > h.Cap.CpuCores) continue;
                        if (sweepBp.GpuCores > 0)
                        {
                            int allocVgpuPre = Math.Max(0, h.MaxVgpu - h.FreeGpuCores);
                            if (allocVgpuPre + sweepBp.GpuCores > h.Cap.GpuCores) continue;
                        }

                        // Spawn coupled Control Coordinator (+1 per 6 workers) & DB Shard (+1 per 8 workers) before extra worker
                        int nextWorkers = activeWorkers + 1;
                        int neededCtrls = 1 + (nextWorkers - 1) / 6;
                        while (activeCtrls < neededCtrls)
                        {
                            if (placedCount >= MsrResearchLabFleet.MaxLabVmsPerProject) { stopScaling = true; break; }
                            string ctrlSlot = $"extc{extCtrlIdx}";
                            MsrLabVmBlueprint ctrlBp = MsrResearchLabFleet.GetScaleCoordinatorBlueprint(node, ctrlSlot);
                            LabHostSlot ctrlHost = PickBestLabHostForBlueprint(ctrlBp, needGpuOverall, strictPhysical1To1: true);
                            if (ctrlHost == null) { stopScaling = true; break; }

                            string ctrlName = $"{ctrlBp.RolePrefix}-{shortPrefix}-{extCtrlIdx:00}";
                            MsrHypervisorEngine.MsrRdVmEntry ctrlEnt = FindOrSpawnWorker(
                                node, ctrlHost.Cluster, ctrlHost, ctrlSlot, ctrlName, ctrlBp,
                                isCoreFleet: false, isSweepWorker: true, isTransferWorker: false);
                            RegisterPlacedLabVm(node, ctrlHost, ctrlBp, ctrlEnt, stageIdx, dt, simTime, speedMult);
                            placedCount++;
                            extCtrlIdx++;
                            activeCtrls++;
                        }
                        if (stopScaling || placedCount >= MsrResearchLabFleet.MaxLabVmsPerProject) break;

                        int neededDbs = 1 + (nextWorkers - 1) / 8;
                        while (activeDbs < neededDbs)
                        {
                            if (placedCount >= MsrResearchLabFleet.MaxLabVmsPerProject) { stopScaling = true; break; }
                            string dbSlot = $"extd{extDbIdx}";
                            MsrLabVmBlueprint dbBp = MsrResearchLabFleet.GetScaleDataShardBlueprint(node, dbSlot);
                            LabHostSlot dbHost = PickBestLabHostForBlueprint(dbBp, needGpuOverall, strictPhysical1To1: true);
                            if (dbHost == null) { stopScaling = true; break; }

                            string dbName = $"{dbBp.RolePrefix}-{shortPrefix}-{extDbIdx:00}";
                            MsrHypervisorEngine.MsrRdVmEntry dbEnt = FindOrSpawnWorker(
                                node, dbHost.Cluster, dbHost, dbSlot, dbName, dbBp,
                                isCoreFleet: false, isSweepWorker: true, isTransferWorker: false);
                            RegisterPlacedLabVm(node, dbHost, dbBp, dbEnt, stageIdx, dt, simTime, speedMult);
                            placedCount++;
                            extDbIdx++;
                            activeDbs++;
                        }
                        if (stopScaling || placedCount >= MsrResearchLabFleet.MaxLabVmsPerProject) break;

                        // Re-verify physical 1:1 headroom on lhs (a coupled Ctrl/DB VM may have landed here)
                        if (!CanFitLabBpOnHost(lhs, sweepBp)) continue;
                        int allocVcpuPost = Math.Max(0, h.MaxVcpu - h.FreeCpu);
                        if (allocVcpuPost + sweepBp.CpuCores > h.Cap.CpuCores) continue;
                        if (sweepBp.GpuCores > 0)
                        {
                            int allocVgpuPost = Math.Max(0, h.MaxVgpu - h.FreeGpuCores);
                            if (allocVgpuPost + sweepBp.GpuCores > h.Cap.GpuCores) continue;
                        }

                        string slotKey = $"ext{extWorkIdx}";
                        string vmName = $"{sweepBp.RolePrefix}-{shortPrefix}-{extWorkIdx:00}";
                        var bpCopy = new MsrLabVmBlueprint(
                            slotKey, sweepBp.RolePrefix, sweepBp.RoleKind, sweepBp.VmClass, sweepBp.Archetype,
                            sweepBp.CpuCores, sweepBp.RamGb, sweepBp.GpuCores, sweepBp.GpuVramGb,
                            sweepBp.StorageTb, sweepBp.StorageIoGbps, 1, sweepBp.RpFormula);

                        MsrHypervisorEngine.MsrRdVmEntry ent = FindOrSpawnWorker(
                            node, lhs.Cluster, lhs, slotKey, vmName, bpCopy,
                            isCoreFleet: false, isSweepWorker: true, isTransferWorker: false);
                        RegisterPlacedLabVm(node, lhs, bpCopy, ent, stageIdx, dt, simTime, speedMult);
                        placedCount++;
                        extWorkIdx++;
                        activeWorkers++;
                        anyPlacedInPass = true;
                    }
                }
            }
        }

        private static bool CanFitLabBpOnHost(LabHostSlot lhs, MsrLabVmBlueprint bp)
        {
            MsrComputeHostSlot h = lhs.HostSlot;
            if (h.FreeRam < bp.RamGb) return false;
            if (h.FreeCpu < bp.CpuCores) return false;
            if (bp.GpuCores > 0 && h.FreeGpuCores < bp.GpuCores) return false;
            if (bp.GpuVramGb > 0 && h.FreeGpuVram < bp.GpuVramGb) return false;
            return true;
        }

        private static LabHostSlot PickBestLabHostForBlueprint(
            MsrLabVmBlueprint bp, bool preserveGpuHostsForGpuVms, bool strictPhysical1To1 = false)
        {
            LabHostSlot best = null;
            float bestScore = float.MinValue;
            MsrHostAffinityRole bpAff = MsrHostAffinityHelper.ClassifyLabRoleAffinity(bp.RoleKind);

            for (int i = 0; i < _allLabHosts.Count; i++)
            {
                LabHostSlot lhs = _allLabHosts[i];
                if (!CanFitLabBpOnHost(lhs, bp)) continue;

                MsrComputeHostSlot h = lhs.HostSlot;
                if (strictPhysical1To1)
                {
                    if (h.Rack.Thermal.Status == MsrThermalStatus.Throttling) continue;
                    int allocVcpu = Math.Max(0, h.MaxVcpu - h.FreeCpu);
                    if (allocVcpu + bp.CpuCores > h.Cap.CpuCores) continue;
                    if (bp.GpuCores > 0)
                    {
                        int allocVgpu = Math.Max(0, h.MaxVgpu - h.FreeGpuCores);
                        if (allocVgpu + bp.GpuCores > h.Cap.GpuCores) continue;
                    }
                }

                float freeCpuFrac = h.MaxVcpu > 0 ? ((float)h.FreeCpu / h.MaxVcpu) : 0f;
                float freeRamFrac = h.Cap.RamGb > 0 ? ((float)h.FreeRam / h.Cap.RamGb) : 0f;
                float utilFrac = 1f - freeCpuFrac;

                float score;
                if (lhs.Cluster.PlacementPolicy == MsrPlacementPolicy.Consolidated)
                {
                    score = utilFrac <= 0.80f ? (100f + utilFrac * 50f) : (20f - utilFrac * 20f);
                }
                else
                {
                    score = (freeCpuFrac + freeRamFrac) * 60f - h.AssignedVmCount * 6f;
                }

                score += MsrHostAffinityHelper.ComputeAffinityScoreDelta(h.AffinityRole, bpAff);

                // Prefer GPU-bearing hosts for GPU VMs, and spare GPU hosts for CPU-only VMs if non-GPU hosts exist
                if (bp.GpuCores > 0 && lhs.IsOnlineGpu)
                    score += 80f;
                else if (bp.GpuCores == 0 && preserveGpuHostsForGpuVms && lhs.IsOnlineGpu)
                    score -= 35f;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = lhs;
                }
            }
            return best;
        }

        private static MsrHypervisorEngine.MsrRdVmEntry FindOrSpawnWorker(
            MsrResearchNode node,
            LabClusterState cs,
            LabHostSlot lhs,
            string slotKey,
            string vmName,
            MsrLabVmBlueprint bp,
            bool isCoreFleet,
            bool isSweepWorker,
            bool isTransferWorker)
        {
            MsrHypervisorEngine.MsrRdVmEntry existing = null;
            for (int i = 0; i < MsrHypervisorContext.RdActiveWorkers.Count; i++)
            {
                MsrHypervisorEngine.MsrRdVmEntry candidate = MsrHypervisorContext.RdActiveWorkers[i];
                if (candidate.NodeId == node.Id &&
                    string.Equals(candidate.SlotKey, slotKey, StringComparison.OrdinalIgnoreCase))
                {
                    existing = candidate;
                    break;
                }
            }

            // Revive matching slot from draining buffer so rapid sweep resize never leaves duplicate active + draining VMs
            if (existing == null)
            {
                for (int i = MsrHypervisorContext.RdDrainingEntries.Count - 1; i >= 0; i--)
                {
                    MsrHypervisorEngine.MsrRdVmEntry candidate = MsrHypervisorContext.RdDrainingEntries[i];
                    if (candidate.NodeId == node.Id &&
                        string.Equals(candidate.SlotKey, slotKey, StringComparison.OrdinalIgnoreCase))
                    {
                        MsrHypervisorContext.RdDrainingEntries.RemoveAt(i);
                        MsrHypervisorContext.RdActiveWorkers.Add(candidate);
                        existing = candidate;
                        break;
                    }
                }
            }

            long hostId = lhs.HostSlot.Host.HostRefId;
            string hostName = string.IsNullOrWhiteSpace(lhs.HostSlot.Host.HostDisplayName)
                ? "Compute Host" : lhs.HostSlot.Host.HostDisplayName;
            string rackName = string.IsNullOrWhiteSpace(lhs.HostSlot.Rack.DisplayName)
                ? "12U Rack" : lhs.HostSlot.Rack.DisplayName;

            if (existing == null)
            {
                int vmId = AllocateUniqueRdVmId(node.Id, slotKey);
                var vm = new MsrVmInstance
                {
                    VmId = vmId,
                    Name = vmName,
                    CpuCores = bp.CpuCores,
                    RamGb = bp.RamGb,
                    GpuCores = bp.GpuCores,
                    GpuVramGb = bp.GpuVramGb,
                    StorageTb = bp.StorageTb,
                    StorageIoGbps = bp.StorageIoGbps,
                    Status = MsrVmStatus.Provisioning,
                    LifecycleProgress = 0f,
                    LifecycleDurationSec = ComputeRdCloneSeconds(node),
                    StatusNote = "Cloning Lab template...",
                    HostComputeRefId = hostId,
                    HostComputeName = hostName,
                    HostRackName = rackName
                };
                existing = new MsrHypervisorEngine.MsrRdVmEntry
                {
                    Vm = vm,
                    ScopeId = cs.ScopeId,
                    GroupName = cs.GroupName,
                    ProjectTitle = node.Title,
                    NodeId = node.Id,
                    SlotKey = slotKey,
                    RoleKind = bp.RoleKind,
                    IsTransferWorker = isTransferWorker,
                    IsCoreFleet = isCoreFleet,
                    IsSweepWorker = isSweepWorker,
                    HostRackRefId = lhs.HostSlot.Rack.ReferenceId,
                    DesiredThisTick = true
                };
                MsrHypervisorContext.RdActiveWorkers.Add(existing);
            }
            else
            {
                if (existing.Vm.Status == MsrVmStatus.ShuttingDown)
                {
                    existing.Vm.Status = MsrVmStatus.Provisioning;
                    existing.Vm.LifecycleProgress = Mathf.Clamp(1f - existing.Vm.LifecycleProgress, 0.35f, 0.80f);
                    existing.Vm.LifecycleDurationSec = ComputeRdCloneSeconds(node);
                }
                existing.ScopeId = cs.ScopeId;
                existing.GroupName = cs.GroupName;
                existing.ProjectTitle = node.Title;
                existing.HostRackRefId = lhs.HostSlot.Rack.ReferenceId;
                existing.IsCoreFleet = isCoreFleet;
                existing.IsSweepWorker = isSweepWorker;
                existing.IsTransferWorker = isTransferWorker;
                existing.DesiredThisTick = true;

                existing.Vm.Name = vmName;
                existing.Vm.CpuCores = bp.CpuCores;
                existing.Vm.RamGb = bp.RamGb;
                existing.Vm.GpuCores = bp.GpuCores;
                existing.Vm.GpuVramGb = bp.GpuVramGb;
                existing.Vm.StorageTb = bp.StorageTb;
                existing.Vm.StorageIoGbps = bp.StorageIoGbps;
                existing.Vm.HostComputeRefId = hostId;
                existing.Vm.HostComputeName = hostName;
                existing.Vm.HostRackName = rackName;
            }

            return existing;
        }

        private static int AllocateUniqueRdVmId(MsrResearchNodeId nodeId, string slotKey)
        {
            uint hash = 2166136261u;
            if (!string.IsNullOrEmpty(slotKey))
            {
                for (int i = 0; i < slotKey.Length; i++)
                {
                    hash ^= char.ToLowerInvariant(slotKey[i]);
                    hash *= 16777619u;
                }
            }
            int blockBase = -(300000 + Math.Max(0, (int)nodeId) * 1000);
            int offset = (int)(hash % 990u);
            for (int probe = 0; probe < 999; probe++)
            {
                int cand = blockBase - ((offset + probe) % 999);
                bool used = false;
                for (int i = 0; i < MsrHypervisorContext.RdActiveWorkers.Count; i++)
                {
                    var w = MsrHypervisorContext.RdActiveWorkers[i];
                    if (w?.Vm != null && w.Vm.VmId == cand) { used = true; break; }
                }
                if (!used)
                {
                    for (int i = 0; i < MsrHypervisorContext.RdDrainingEntries.Count; i++)
                    {
                        var w = MsrHypervisorContext.RdDrainingEntries[i];
                        if (w?.Vm != null && w.Vm.VmId == cand) { used = true; break; }
                    }
                }
                if (!used) return cand;
            }
            return blockBase - 999 - MsrHypervisorContext.RdActiveWorkers.Count;
        }

        private static void RegisterPlacedLabVm(
            MsrResearchNode node,
            LabHostSlot lhs,
            MsrLabVmBlueprint bp,
            MsrHypervisorEngine.MsrRdVmEntry ent,
            int stageIdx,
            float dt,
            double simTime,
            float speedMult)
        {
            MsrComputeHostSlot h = lhs.HostSlot;
            LabClusterState cs = lhs.Cluster;
            MsrVmInstance vm = ent.Vm;
            float perf = Mathf.Clamp01(h.Rack.Thermal.PerformanceScale);
            int labRefTier = node.ExpectedLabSiliconTier;

            // Claim VM footprint from host slot
            h.FreeCpu -= bp.CpuCores;
            h.FreeRam -= bp.RamGb;
            h.FreeGpuCores -= bp.GpuCores;
            h.FreeGpuVram -= bp.GpuVramGb;
            h.AssignedVmCount++;
            cs.Bucket.RdActiveGroups.Add(cs.GroupName);

            float ioSpeed = Mathf.Clamp(Math.Min(Math.Max(1.5f, cs.CapIoGBps), Math.Max(1.5f, cs.Bucket.TotalLanFabricGbps / 8f)) / 4.0f, 0.55f, 2.2f);
            if (vm.Status == MsrVmStatus.Provisioning)
            {
                float dur = vm.LifecycleDurationSec > 0.5f ? vm.LifecycleDurationSec : ComputeRdCloneSeconds(node);
                vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + (dt * ioSpeed * Math.Max(1f, speedMult * 0.25f)) / dur);

                if (vm.LifecycleProgress < 0.999f)
                {
                    float bootFrac = vm.LifecycleProgress < 0.75f ? 0.25f : 0.55f;
                    vm.StatusNote = vm.LifecycleProgress < 0.75f
                        ? $"Cloning Lab image {vm.LifecycleProgress / 0.75f * 100f:F0}%"
                        : $"Booting Lab node {(vm.LifecycleProgress - 0.75f) / 0.25f * 100f:F0}%";

                    MsrSlaClockEval bootEval = MsrComputePhysics.EvaluateSlaVmClockScaling(
                        labRefTier, bp.CpuCores, bp.GpuCores,
                        bootFrac, bp.GpuCores > 0 ? bootFrac : 0f,
                        lhs.AvgCpuClockGhz, lhs.AvgGpuClockGhz, perf);
                    vm.DemandCpuMhz = bootEval.DemandCpuMhz;
                    vm.LiveCpuMhz = bootEval.HostRunnableCpuMhz;
                    vm.LiveCpuDuty = bootFrac;
                    vm.DemandGpuMhz = bootEval.DemandGpuMhz;
                    vm.LiveGpuMhz = bootEval.HostRunnableGpuMhz;
                    vm.LiveGpuDuty = bp.GpuCores > 0 ? bootFrac : 0f;
                    vm.LiveRamGb = bp.RamGb * 0.45f;
                    vm.LiveStorageIoGbps = 0.45f;
                    vm.LiveWanGbps = 0f;
                    vm.LiveLanGbps = 0.45f * 8f;

                    h.UsedCpuMhz += bootEval.HostRunnableCpuMhz;
                    h.UsedGpuMhz += bootEval.HostRunnableGpuMhz;
                    cs.Bucket.StorageActiveIoByGroup[cs.GroupName] =
                        (cs.Bucket.StorageActiveIoByGroup.TryGetValue(cs.GroupName, out float curCloneIo) ? curCloneIo : 0f) + 0.45f;
                    cs.Bucket.ActiveLanTrafficGBps += 0.45f;

                    ScheduledLabVm cloneSv = _schedPool.Count > 0 ? _schedPool.Pop() : new ScheduledLabVm();
                    cloneSv.Entry = ent;
                    cloneSv.Node = node;
                    cloneSv.Cluster = cs;
                    cloneSv.Host = lhs;
                    cloneSv.Blueprint = bp;
                    cloneSv.ClockEval = bootEval;
                    cloneSv.TargetRamGb = vm.LiveRamGb;
                    cloneSv.SanIoShareGBps = 0.45f;
                    _activeLabVms.Add(cloneSv);
                    return;
                }

                vm.LifecycleProgress = 1f;
                vm.Status = MsrVmStatus.Running;
            }

            // Running Lab VM: Stage A (45-70%), Stage B (65-85%), Stage C (80-95%) organic waves
            float minDuty = stageIdx == 0 ? 0.45f : (stageIdx == 1 ? 0.65f : 0.80f);
            float maxDuty = stageIdx == 0 ? 0.70f : (stageIdx == 1 ? 0.85f : 0.95f);
            float wave = 0.5f + 0.5f * Mathf.Sin((float)simTime * 0.21f + vm.VmId * 1.43f);
            float rawCpuDuty = Mathf.Lerp(minDuty, maxDuty, wave);
            float rawGpuDuty = bp.GpuCores > 0 ? Mathf.Clamp01(rawCpuDuty * (bp.RoleKind == MsrResearchRoleKind.GpuAccel ? 1.05f : 0.85f)) : 0f;

            MsrSlaClockEval clk;
            if (bp.Archetype == MsrWorkloadArchetype.ThroughputBatch)
            {
                MsrBatchClockEval batchClk = MsrComputePhysics.EvaluateBatchVmRunnable(
                    labRefTier, bp.CpuCores, bp.GpuCores, isWorker: true,
                    rawCpuDuty, rawGpuDuty,
                    lhs.AvgCpuClockGhz, lhs.AvgGpuClockGhz, perf);
                clk = new MsrSlaClockEval(
                    batchClk.DemandCpuMhz,
                    batchClk.DemandGpuMhz,
                    batchClk.HostRunnableCpuMhz,
                    batchClk.HostRunnableGpuMhz,
                    0f,
                    0f,
                    batchClk.IsCpuClockCapped,
                    batchClk.IsGpuClockCapped,
                    0f,
                    0f);
            }
            else
            {
                clk = MsrComputePhysics.EvaluateSlaVmClockScaling(
                    labRefTier, bp.CpuCores, bp.GpuCores,
                    rawCpuDuty, rawGpuDuty,
                    lhs.AvgCpuClockGhz, lhs.AvgGpuClockGhz, perf);
            }

            vm.DemandCpuMhz = clk.DemandCpuMhz;
            vm.LiveCpuDuty = rawCpuDuty;
            vm.DemandGpuMhz = clk.DemandGpuMhz;
            vm.LiveGpuDuty = rawGpuDuty;

            h.UsedCpuMhz += clk.HostRunnableCpuMhz;
            h.UsedGpuMhz += clk.HostRunnableGpuMhz;

            float ramOcc = Mathf.Clamp(bp.RamGb * Mathf.Lerp(0.62f, 0.92f, wave), 2f, bp.RamGb);
            float actUsedIo = cs.Bucket.StorageActiveIoByGroup.TryGetValue(cs.GroupName, out float uIo) ? uIo : 0f;
            float freeIo = Math.Max(0f, cs.CapIoGBps - actUsedIo);
            float desiredIo = Math.Max(0.15f, bp.StorageIoGbps * (0.75f + 0.25f * wave));
            float sanShare = Math.Min(freeIo, desiredIo);
            if (sanShare > 0.005f)
            {
                cs.Bucket.StorageActiveIoByGroup[cs.GroupName] = actUsedIo + sanShare;
                cs.Bucket.ActiveLanTrafficGBps += sanShare * 0.45f;
            }
            vm.LiveStorageIoGbps = sanShare;
            vm.LiveWanGbps = 0f;
            vm.LiveLanGbps = sanShare * 3.6f;

            ScheduledLabVm sv = _schedPool.Count > 0 ? _schedPool.Pop() : new ScheduledLabVm();
            sv.Entry = ent;
            sv.Node = node;
            sv.Cluster = cs;
            sv.Host = lhs;
            sv.Blueprint = bp;
            sv.ClockEval = clk;
            sv.TargetRamGb = ramOcc;
            sv.SanIoShareGBps = sanShare;
            _activeLabVms.Add(sv);
        }

        public static void FinalizeRdWorkerShutdownsAndIndices(List<MsrNetworkBucket> buckets, float dt)
        {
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

            var shutdownQueueByGroup = _shutdownQueueByGroupScratch;
            shutdownQueueByGroup.Clear();

            for (int i = MsrHypervisorContext.RdActiveWorkers.Count - 1; i >= 0; i--)
            {
                MsrHypervisorEngine.MsrRdVmEntry ent = MsrHypervisorContext.RdActiveWorkers[i];
                if (ent.DesiredThisTick) continue;

                MsrHypervisorContext.RdActiveWorkers.RemoveAt(i);
                if (ent.Vm.Status == MsrVmStatus.Provisioning && ent.Vm.LifecycleProgress <= 0.001f)
                    continue;

                if (ent.Vm.Status != MsrVmStatus.ShuttingDown)
                {
                    ent.Vm.Status = MsrVmStatus.ShuttingDown;
                    ent.Vm.LifecycleProgress = 0f;
                    ent.Vm.LifecycleDurationSec = ent.IsTransferWorker ? 2.0f : 2.8f;
                    ent.Vm.StatusNote = "Draining Lab node...";
                    ent.HostRpPerSec = 0f;
                }

                // Clamp footprint to free headroom so switching a cluster to Production never pushes new contracts over 100%
                if (hostById.TryGetValue(ent.Vm.HostComputeRefId, out MsrComputeHostSlot h))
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
                    MsrLivingVmSim.ZeroVmLiveTelemetry(ent.Vm);
                    ent.Vm.CpuCores = 0;
                    ent.Vm.RamGb = 0;
                    ent.Vm.GpuCores = 0;
                    ent.Vm.GpuVramGb = 0;
                }

                string gKey = ent.GroupName ?? string.Empty;
                if (!shutdownQueueByGroup.TryGetValue(gKey, out var gList))
                {
                    gList = _rdListPool.Count > 0 ? _rdListPool.Pop() : new List<MsrHypervisorEngine.MsrRdVmEntry>(8);
                    shutdownQueueByGroup[gKey] = gList;
                }
                gList.Add(ent);
            }

            foreach (var kv in shutdownQueueByGroup)
            {
                var list = kv.Value;
                for (int i = 0; i < list.Count; i++)
                {
                    MsrHypervisorContext.RdDrainingEntries.Add(list[i]);
                }
                list.Clear();
                _rdListPool.Push(list);
            }
            shutdownQueueByGroup.Clear();

            for (int i = MsrHypervisorContext.RdDrainingEntries.Count - 1; i >= 0; i--)
            {
                MsrHypervisorEngine.MsrRdVmEntry ent = MsrHypervisorContext.RdDrainingEntries[i];
                float dur = ent.Vm.LifecycleDurationSec > 0.5f ? ent.Vm.LifecycleDurationSec : 2.5f;
                ent.Vm.LifecycleProgress = Mathf.Clamp01(ent.Vm.LifecycleProgress + dt / dur);
                if (ent.Vm.LifecycleProgress >= 0.999f)
                {
                    MsrLivingVmSim.ZeroVmLiveTelemetry(ent.Vm);
                    MsrHypervisorContext.RdDrainingEntries.RemoveAt(i);
                    continue;
                }

                float decay = Mathf.Lerp(0.35f, 0f, ent.Vm.LifecycleProgress);
                ent.EffectiveLoad = decay;
                ent.Vm.StatusNote = ent.Vm.LifecycleProgress < 0.65f
                    ? $"Checkpointing Lab SAN {ent.Vm.LifecycleProgress / 0.65f * 100f:F0}%"
                    : $"Shutting down {(ent.Vm.LifecycleProgress - 0.65f) / 0.35f * 100f:F0}%";
                ent.Vm.LiveWanGbps = 0f;

                if (hostById.TryGetValue(ent.Vm.HostComputeRefId, out MsrComputeHostSlot drainHost))
                {
                    float dPerf = Mathf.Clamp01(drainHost.PerformanceScale);
                    ent.Vm.LiveCpuMhz = Math.Min(ent.Vm.DemandCpuMhz, drainHost.FreeCpuMhz) * dPerf * decay;
                    ent.Vm.LiveRamGb = Math.Min(ent.Vm.RamGb, Math.Max(2f, ent.Vm.CpuCores * 1.5f)) * decay;
                    ent.Vm.LiveGpuMhz = Math.Min(ent.Vm.DemandGpuMhz, drainHost.FreeGpuMhz) * dPerf * decay;
                    drainHost.DeliveredCpuMhz += ent.Vm.LiveCpuMhz;
                    drainHost.LiveRamGb += ent.Vm.LiveRamGb;
                    drainHost.DeliveredGpuMhz += ent.Vm.LiveGpuMhz;
                }
                else
                {
                    ent.Vm.LiveCpuMhz = 0f;
                    ent.Vm.LiveRamGb = 0f;
                    ent.Vm.LiveGpuMhz = 0f;
                }
                ent.Vm.LiveStorageIoGbps = 0f;
                ent.Vm.LiveLanGbps = 0f;
            }

            // Rebuild live UI indices in stable alphabetical order
            var allLive = _allLiveScratch;
            allLive.Clear();
            for (int i = 0; i < MsrHypervisorContext.RdActiveWorkers.Count; i++)
                allLive.Add(MsrHypervisorContext.RdActiveWorkers[i]);
            for (int i = 0; i < MsrHypervisorContext.RdDrainingEntries.Count; i++)
                allLive.Add(MsrHypervisorContext.RdDrainingEntries[i]);
            allLive.Sort(_rdNameSortComparison);

            for (int i = 0; i < allLive.Count; i++)
                MsrHypervisorContext.RegisterRdVm(allLive[i]);
        }

        private static void RecycleScratchPools()
        {
            for (int i = 0; i < _labClusters.Count; i++)
            {
                _labClusters[i].Hosts.Clear();
                _labClusters[i].Bucket = null;
                _clusterPool.Push(_labClusters[i]);
            }
            _labClusters.Clear();
            _clusterByScopedKey.Clear();

            for (int i = 0; i < _allLabHosts.Count; i++)
            {
                _allLabHosts[i].Cluster = null;
                _allLabHosts[i].HostSlot = null;
                _hostPool.Push(_allLabHosts[i]);
            }
            _allLabHosts.Clear();
            _labHostByRefId.Clear();

            for (int i = 0; i < _activeLabVms.Count; i++)
            {
                _activeLabVms[i].Entry = null;
                _activeLabVms[i].Node = null;
                _activeLabVms[i].Cluster = null;
                _activeLabVms[i].Host = null;
                _schedPool.Push(_activeLabVms[i]);
            }
            _activeLabVms.Clear();
        }
    }
}
