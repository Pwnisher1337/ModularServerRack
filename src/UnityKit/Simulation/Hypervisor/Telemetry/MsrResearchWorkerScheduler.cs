using System;
using System.Collections.Generic;
using System.Text;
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
            public string ScopedGroupKey;
            public MsrNetworkBucket Bucket;
            public float PendingLiveSanIoGBps;
            public float PendingWrittenSanGb;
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
            public float SanDelayMs;
            public readonly List<LabHostSlot> Hosts = new List<LabHostSlot>(8);
        }

        private sealed class LabHostSlot
        {
            public LabClusterState Cluster;
            public MsrComputeHostSlot HostSlot;
            public float AvgCpuClockGhz;
            public float AvgGpuClockGhz;
            public bool IsOnlineGpu;
            public string HostDisplayName;
            public string RackDisplayName;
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
        private static readonly List<LabHostSlot> _scaleCandidatesScratch = new List<LabHostSlot>(64);
        private static readonly Dictionary<string, MsrHypervisorEngine.MsrRdVmEntry> _existingBySlotScratch =
            new Dictionary<string, MsrHypervisorEngine.MsrRdVmEntry>(32, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<long, MsrComputeHostSlot> _hostByIdScratch = new Dictionary<long, MsrComputeHostSlot>(256);
        private static readonly Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>> _shutdownQueueByGroupScratch =
            new Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Stack<List<MsrHypervisorEngine.MsrRdVmEntry>> _rdListPool = new Stack<List<MsrHypervisorEngine.MsrRdVmEntry>>(16);
        private static readonly List<MsrHypervisorEngine.MsrRdVmEntry> _allLiveScratch = new List<MsrHypervisorEngine.MsrRdVmEntry>(128);
        private static readonly Comparison<MsrHypervisorEngine.MsrRdVmEntry> _rdNameSortComparison =
            (a, b) => string.Compare(a.Vm.Name, b.Vm.Name, StringComparison.OrdinalIgnoreCase);

        // Pre-cached indexed slot keys & zero-boxing StringBuilder for per-VM / per-cluster status notes
        private static readonly string[] _extWorkSlotKeys = BuildIndexedSlotKeys("ext", 128);
        private static readonly string[] _extCtrlSlotKeys = BuildIndexedSlotKeys("extc", 64);
        private static readonly string[] _extDbSlotKeys = BuildIndexedSlotKeys("extd", 64);
        private static readonly StringBuilder _noteSb = new StringBuilder(96);

        private struct CachedClusterNoteEntry
        {
            public byte Kind;
            public int RunningCount;
            public int AvgDelayInt;
            public string Note;
        }
        private static readonly Dictionary<string, CachedClusterNoteEntry> _clusterNoteCache =
            new Dictionary<string, CachedClusterNoteEntry>(16, StringComparer.OrdinalIgnoreCase);

        private static string[] BuildIndexedSlotKeys(string prefix, int maxIndex)
        {
            var arr = new string[maxIndex + 1];
            arr[0] = prefix + "0";
            for (int i = 1; i <= maxIndex; i++)
                arr[i] = prefix + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return arr;
        }

        private static string GetIndexedSlotKey(string[] table, string prefix, int idx)
        {
            if (idx >= 0 && idx < table.Length)
                return table[idx];
            return prefix + idx.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static void AppendNonNegInt(StringBuilder sb, int val)
        {
            if (val < 0)
            {
                sb.Append('-');
                val = -val;
            }
            if (val < 10)
            {
                sb.Append((char)('0' + val));
                return;
            }
            // Write digits in reverse into a small stack-only span loop (up to 10 digits)
            int start = sb.Length;
            while (val > 0)
            {
                int q = val / 10;
                sb.Append((char)('0' + (val - q * 10)));
                val = q;
            }
            int end = sb.Length - 1;
            while (start < end)
            {
                char tmp = sb[start];
                sb[start] = sb[end];
                sb[end] = tmp;
                start++;
                end--;
            }
        }

        private static void AppendFixed1(StringBuilder sb, int tenths)
        {
            if (tenths < 0)
            {
                sb.Append('-');
                tenths = -tenths;
            }
            AppendNonNegInt(sb, tenths / 10);
            sb.Append('.');
            sb.Append((char)('0' + (tenths % 10)));
        }

        private static string FormatVmRunningStatusNote(byte kind, int rpTenths, int delayInt, int expectedTier)
        {
            _noteSb.Clear();
            switch (kind)
            {
                case 1:
                    _noteSb.Append("Thermal throttle (");
                    AppendFixed1(_noteSb, rpTenths);
                    _noteSb.Append(" RP/s)");
                    break;
                case 2:
                    _noteSb.Append("[LAT] Delay ");
                    AppendNonNegInt(_noteSb, delayInt);
                    _noteSb.Append(" ms! (");
                    AppendFixed1(_noteSb, rpTenths);
                    _noteSb.Append(" RP/s)");
                    break;
                case 3:
                    _noteSb.Append("Clock Cap <T");
                    AppendNonNegInt(_noteSb, expectedTier);
                    _noteSb.Append(" (");
                    AppendFixed1(_noteSb, rpTenths);
                    _noteSb.Append(" RP/s)");
                    break;
                default:
                    _noteSb.Append("R&D (");
                    AppendFixed1(_noteSb, rpTenths);
                    _noteSb.Append(" RP/s \u00b7 ");
                    AppendNonNegInt(_noteSb, delayInt);
                    _noteSb.Append(" ms)");
                    break;
            }
            return _noteSb.ToString();
        }

        private static string FormatCachedClusterStatusNote(string clusterKey, byte kind, int runningCount, int avgDelayInt)
        {
            if (!string.IsNullOrEmpty(clusterKey) &&
                _clusterNoteCache.TryGetValue(clusterKey, out CachedClusterNoteEntry prev) &&
                prev.Kind == kind &&
                prev.RunningCount == runningCount &&
                prev.AvgDelayInt == avgDelayInt &&
                !string.IsNullOrEmpty(prev.Note))
            {
                return prev.Note;
            }

            _noteSb.Clear();
            if (kind == 1)
            {
                _noteSb.Append("Contended (");
                AppendNonNegInt(_noteSb, avgDelayInt);
                _noteSb.Append(" ms delay) \u2014 scale out hosts");
            }
            else
            {
                AppendNonNegInt(_noteSb, runningCount);
                _noteSb.Append(" Lab VM(s) \u00b7 ");
                AppendNonNegInt(_noteSb, avgDelayInt);
                _noteSb.Append(" ms avg");
            }

            string built = _noteSb.ToString();
            if (!string.IsNullOrEmpty(clusterKey))
            {
                if (_clusterNoteCache.Count > 256)
                    _clusterNoteCache.Clear();
                _clusterNoteCache[clusterKey] = new CachedClusterNoteEntry
                {
                    Kind = kind,
                    RunningCount = runningCount,
                    AvgDelayInt = avgDelayInt,
                    Note = built
                };
            }
            return built;
        }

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
            IMsrFirewallEndpoint primFw = net.PrimaryFirewallEndpoint ?? net.PrimaryFirewall;
            string fwCustom = primFw != null ? primFw.MgmtNetworkId : null;
            MsrSiteNetworkConfig siteCfg = net.ScopeId > 0L ? MsrHypervisorContext.FindSiteNetworkConfig(net.ScopeId) : null;
            if (siteCfg != null)
                return siteCfg.GetDisplayName(fwCustom);
            if (!string.IsNullOrWhiteSpace(fwCustom))
                return fwCustom.Trim();
            if (net.Racks.Count > 0 && !string.IsNullOrWhiteSpace(net.Racks[0].FastDisplayName))
                return net.Racks[0].FastDisplayName;
            return net.ScopeId > 0L ? MsrSiteNetworkConfig.FormatDefaultNetworkCode(1) : "Local Site";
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
                    int storSrvCount = net.StorageByGroup.TryGetValue(g, out var stList) ? stList.Count : 0;

                    // Exclude drained / Maintenance R&D Storage Servers and scope to selected Lab zpool (if set and online)
                    bool allLabStorageInMaint = false;
                    if (isLab && stList != null && stList.Count > 0)
                    {
                        string rdPrefPool = MsrHypervisorContext.GetGroupRdStoragePool(net.ScopeId, g);
                        bool filterPool = !string.IsNullOrEmpty(rdPrefPool);
                        string wantPoolNorm = filterPool && !MsrStorageArrayMath.IsDefaultPoolName(rdPrefPool)
                            ? MsrStorageArrayMath.SanitizePoolName(rdPrefPool)
                            : string.Empty;

                        float nonEvacTb = 0f;
                        float nonEvacIo = 0f;
                        int nonEvacCnt = 0;
                        float poolTb = 0f;
                        float poolMax1 = 0f, poolMax2 = 0f;
                        float poolIo = 0f;
                        float poolAllocTb = 0f;
                        float poolLiveTb = 0f;
                        float poolLiveIo = 0f;
                        int poolCnt = 0;
                        int maintCnt = 0;
                        bool anyExcluded = false;
                        for (int si = 0; si < stList.Count; si++)
                        {
                            IMsrStorageHost sh = stList[si];
                            if (sh == null) continue;
                            bool inMaint = MsrHypervisorContext.GetHostMaintenanceState(sh.HostRefId) != MsrHostMaintenanceState.Active;
                            if (inMaint) maintCnt++;
                            MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(sh.HostRefId);
                            bool isDrainedEvac = MsrHypervisorContext.RdEvacuatedStorageRefIds.Contains(sh.HostRefId) &&
                                                 (arr == null || arr.HostedVolumeCount == 0);
                            if (inMaint || isDrainedEvac)
                            {
                                anyExcluded = true;
                                continue;
                            }
                            if (net.UnitCapByRefId.TryGetValue(sh.HostRefId, out MsrUnitCapacity sCap))
                            {
                                nonEvacTb += sCap.StorageTb;
                                nonEvacIo += sCap.StorageThroughputGbps;
                                if (filterPool)
                                {
                                    string arrPoolNorm = arr != null ? MsrStorageArrayMath.SanitizePoolName(arr.PoolName) : string.Empty;
                                    if (string.Equals(arrPoolNorm, wantPoolNorm, StringComparison.OrdinalIgnoreCase))
                                    {
                                        poolTb += sCap.StorageTb;
                                        if (sCap.StorageTb >= poolMax1) { poolMax2 = poolMax1; poolMax1 = sCap.StorageTb; }
                                        else if (sCap.StorageTb > poolMax2) { poolMax2 = sCap.StorageTb; }
                                        poolIo += sCap.StorageThroughputGbps;
                                        if (arr != null)
                                        {
                                            poolAllocTb += arr.AllocatedTb;
                                            poolLiveTb += arr.LiveUsedTb;
                                            poolLiveIo += arr.LiveIoGbps;
                                        }
                                        poolCnt++;
                                    }
                                }
                            }
                            nonEvacCnt++;
                        }
                        if (maintCnt > 0 && nonEvacCnt == 0)
                        {
                            allLabStorageInMaint = true;
                            capTb = 0f;
                            capIo = 0f;
                            storSrvCount = 0;
                        }
                        else if (filterPool && poolCnt > 0 && poolTb > 0.01f)
                        {
                            MsrStoragePoolRedundancyMode rdPoolRed = MsrHypervisorContext.GetStoragePoolRedundancyMode(net.ScopeId, g, wantPoolNorm);
                            int rdPoolRf = MsrStorageHaMirrorMath.GetReplicationFactor(rdPoolRed);
                            float effPoolCapTb = rdPoolRf >= 2
                                ? MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(poolTb, poolMax1, poolMax2, poolCnt, rdPoolRed)
                                : poolTb;
                            // Exclude THIS R&D Lab's own RVOL reservation from poolAllocTb/poolLiveTb so MsrResearchEngine
                            // does not double-subtract R&D's own scratch storage (which caused false SAN FULL at <=50% fill!)
                            float rdOnPoolTb = 0f;
                            float rdGroupUsedTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, g);
                            if (rdGroupUsedTb > 0.01f)
                            {
                                string rdPoolKey = MsrHypervisorEngine.MakeScopedGroupKey(net.ScopeId, g);
                                if (MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(rdPoolKey, out var rdExtList) && rdExtList != null)
                                {
                                    for (int ei = 0; ei < rdExtList.Count; ei++)
                                    {
                                        MsrStorageArrayState eArr = MsrHypervisorContext.GetStorageArrayState(rdExtList[ei].StorageRefId);
                                        if (eArr == null) continue;
                                        string ePool = MsrStorageArrayMath.SanitizePoolName(eArr.PoolName);
                                        if (string.Equals(ePool, wantPoolNorm, StringComparison.OrdinalIgnoreCase))
                                            rdOnPoolTb += rdGroupUsedTb * rdExtList[ei].ShareWeight;
                                    }
                                }
                            }
                            float invRf = rdPoolRf >= 2 ? (1f / rdPoolRf) : 1f;
                            capTb = effPoolCapTb;
                            capIo = poolIo;
                            usedTb = Math.Max(0f, poolAllocTb * invRf - rdOnPoolTb);
                            liveCustTb = Math.Max(0f, poolLiveTb * invRf - rdOnPoolTb);
                            usedIo = poolLiveIo;
                            storSrvCount = poolCnt;
                        }
                        else if (anyExcluded)
                        {
                            capTb = MsrStorageHaHealService.ComputeGroupEffectiveStorageTbInBucket(net, g, excludeRdEvacuated: true);
                            capIo = nonEvacIo;
                            storSrvCount = nonEvacCnt;
                        }
                    }

                    float freeTb = Math.Min(Math.Max(0f, capTb - usedTb), Math.Max(0f, capTb * 0.85f - liveCustTb));
                    float freeIo = Math.Max(0f, capIo - usedIo);

                    if (!isLab || allLabStorageInMaint)
                    {
                        MsrResearchEngine.RecordGroupContribution(net.ScopeId, new MsrGroupRdTelemetry
                        {
                            ScopeId = net.ScopeId,
                            SiteName = siteName,
                            GroupName = g,
                            RdEnabled = isLab,
                            PhysicalStorageTb = capTb,
                            FreeStorageTb = freeTb,
                            FreeStorageIoGbps = freeIo,
                            StatusNote = allLabStorageInMaint
                                ? "Paused (Storage Server in Maintenance - 0% scratch loss)"
                                : (blackBoxLocked ? "Locked: Black-Box Dedicated" : "Production Role (Contracts)")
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

                    string skey = MsrHypervisorEngine.MakeScopedGroupKey(net.ScopeId, g);
                    LabClusterState cs = _clusterPool.Count > 0 ? _clusterPool.Pop() : new LabClusterState();
                    cs.ScopeId = net.ScopeId;
                    cs.SiteName = siteName;
                    cs.GroupName = g;
                    cs.ScopedGroupKey = skey;
                    cs.Bucket = net;
                    cs.PendingLiveSanIoGBps = 0f;
                    cs.PendingWrittenSanGb = 0f;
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
                    cs.SanDelayMs = 0f;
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
                            lhs.HostDisplayName = h.HostDisplayName ?? "Compute Host";
                            lhs.RackDisplayName = h.RackDisplayName ?? "12U Server Rack";
                            if (lhs.IsOnlineGpu) anyLabGpuHostOnline = true;

                            cs.Hosts.Add(lhs);
                            _allLabHosts.Add(lhs);
                            _labHostByRefId[h.Host.HostRefId] = lhs;
                        }
                    }

                    _labClusters.Add(cs);
                    if (!string.IsNullOrEmpty(skey))
                        _clusterByScopedKey[skey] = cs;
                }
            }

            // 2. Schedule Active Research Project(s) — up to 2 concurrently (1 HW + 1 SW when Low-Jitter Kernel unlocked)
            var activeNodes = MsrResearchEngine.FillActiveNodes(_activeNodesBuf);
            float speedMult = MsrDifficultyProfile.EffectiveResearchSpeedMult;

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

                if (_labClusters.Count == 0 || _allLabHosts.Count == 0)
                {
                    node.InvalidateAdviceCache();
                    node.ScaleOutAdvice = _labClusters.Count == 0
                        ? "Designate at least 1 empty MSR-VE cluster as R&D Lab."
                        : "Add at least 1 online Compute Host to an R&D Lab cluster.";
                    continue;
                }

                if (node.Phase == MsrResearchPhase.Downloading || node.Phase == MsrResearchPhase.Uploading)
                {
                    node.InvalidateAdviceCache();
                    node.ScaleOutAdvice = string.Empty;
                    ScheduleTransferWorkerForNode(node, dt);
                    continue;
                }

                if (node.Phase == MsrResearchPhase.Computing && !node.IsStorageStalled)
                {
                    ScheduleComputeFleetForNode(node, dt, simTime);
                }
                else
                {
                    node.InvalidateAdviceCache();
                    node.ScaleOutAdvice = string.Empty;
                }
            }

            // 3. Flush batched per-cluster live R&D SAN I/O + SSD wear & compute per-array SAN queue delay (transfers + compute!)
            for (int ci = 0; ci < _labClusters.Count; ci++)
            {
                LabClusterState cs = _labClusters[ci];
                string skey = cs.ScopedGroupKey;
                List<MsrVolumeExtent> rvolExt = null;
                if (!string.IsNullOrEmpty(skey))
                    MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(skey, out rvolExt);

                if (cs.PendingLiveSanIoGBps > 0f && rvolExt != null && rvolExt.Count > 0)
                    MsrStorageVolumeReconciler.AddExtentListLiveReadWriteIo(
                        rvolExt, cs.Bucket, cs.GroupName, cs.PendingLiveSanIoGBps * 0.45f, cs.PendingLiveSanIoGBps * 0.55f);
                if (cs.PendingWrittenSanGb > 0f && rvolExt != null && rvolExt.Count > 0)
                {
                    float rdLiveGb = MsrResearchEngine.GetGroupRdStorageUsedTb(cs.ScopeId, cs.GroupName) * 1024f;
                    MsrDiskWearService.RecordExtentListWrittenGb(rvolExt, cs.Bucket, cs.GroupName, cs.PendingWrittenSanGb, rdLiveGb, dt);
                }

                float actIo = cs.Bucket.StorageActiveIoByGroup.TryGetValue(cs.GroupName, out float sAct) ? sAct : 0f;
                MsrHypervisorContext.RecordRdGroupIoGbps(skey, actIo);

                float sanDelayMs = 0f;
                bool anyRvolArr = false;
                if (rvolExt != null)
                {
                    for (int ei = 0; ei < rvolExt.Count; ei++)
                    {
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(rvolExt[ei].StorageRefId);
                        if (arr == null || !arr.IsOnlineThisTick || arr.Health == MsrArrayHealth.Offline) continue;
                        float fill01 = arr.UsableTb > 0.01f ? (arr.LiveUsedTb / arr.UsableTb) : 0f;
                        float arrDelay = MsrStorageArrayMath.ComputeArraySanIoDelayMs(arr.LiveIoGbps, arr.EffectiveIoGbps, arr.IsSanFull, fill01);
                        arr.ArraySanIoDelayMs = arrDelay;
                        float totalArrDelay = arrDelay + arr.SanReplicationDelayMs;
                        if (totalArrDelay > sanDelayMs) sanDelayMs = totalArrDelay;
                        anyRvolArr = true;
                    }
                }
                if (!anyRvolArr)
                    sanDelayMs = MsrComputePhysics.EvaluateGroupSanIoDelayMs(actIo, cs.CapIoGBps, isSanFull: false);

                cs.SanDelayMs = sanDelayMs;
                if (!string.IsNullOrEmpty(skey))
                    MsrHypervisorContext.GroupSanIoDelayMsByKey[skey] = sanDelayMs;
            }

            // 4. Evaluate Closed-Form O(H) Lab Host Scheduling Delays + Live VM Telemetry & Exact RP/s!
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

                    float sanDelayMs = cs.SanDelayMs;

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

                    byte noteKind = throttled
                        ? (byte)1
                        : (ent.RoleKind == MsrResearchRoleKind.LatencyProbe && vmDelayMs > 18f)
                            ? (byte)2
                            : ent.IsClockBottlenecked
                                ? (byte)3
                                : (byte)4;
                    int rpTenths = Mathf.RoundToInt(Math.Max(0f, displayVmRp) * 10f);
                    int delayInt = (noteKind == 2 || noteKind == 4) ? Mathf.RoundToInt(Math.Max(0f, vmDelayMs)) : 0;
                    int expectedTier = noteKind == 3 ? node.ExpectedLabSiliconTier : 0;

                    if (ent.CachedNoteKind != noteKind ||
                        ent.CachedNoteRpTenths != rpTenths ||
                        ent.CachedNoteDelayInt != delayInt ||
                        ent.CachedNoteTier != expectedTier ||
                        string.IsNullOrEmpty(vm.StatusNote))
                    {
                        vm.StatusNote = FormatVmRunningStatusNote(noteKind, rpTenths, delayInt, expectedTier);
                        ent.CachedNoteKind = noteKind;
                        ent.CachedNoteRpTenths = rpTenths;
                        ent.CachedNoteDelayInt = delayInt;
                        ent.CachedNoteTier = expectedTier;
                    }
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

                string skeyForNote = cs.ScopedGroupKey;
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
                    note = FormatCachedClusterStatusNote(skeyForNote, 1, cs.RunningVmCount, Mathf.RoundToInt(avgDelay));
                else if (cs.RunningVmCount > 0)
                    note = FormatCachedClusterStatusNote(skeyForNote, 2, cs.RunningVmCount, Mathf.RoundToInt(avgDelay));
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
            LabClusterState cs = bestHost.Cluster;
            MsrComputeHostSlot h = bestHost.HostSlot;

            MsrHypervisorEngine.MsrRdVmEntry ent = FindOrSpawnWorker(
                node, cs, bestHost, slotKey,
                "rd", MsrResearchLabFleet.GetShortNodePrefix(node), isDl ? "dl" : "ul", indexedSuffix: -1,
                new MsrLabVmBlueprint(slotKey, "rd-xfer", MsrResearchRoleKind.Control, MsrVmClass.Control, MsrWorkloadArchetype.InteractiveBurst, 2, 4, 0, 0, 0.2f, 0.2f, 0, MsrLabRpFormula.Cpu),
                isCoreFleet: false, isSweepWorker: false, isTransferWorker: true, useSlotMap: false);

            if (ent == null) return;
            ent.DesiredThisTick = true;
            ent.CachedNoteKind = 0;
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
                cs.PendingLiveSanIoGBps += actualXferGBps;
                if (isDl)
                    cs.PendingWrittenSanGb += actualXferGBps * dt;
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

            float speedMult = MsrDifficultyProfile.EffectiveResearchSpeedMult;
            string shortPrefix = MsrResearchLabFleet.GetShortNodePrefix(node);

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
                        Name = $"{bp.RolePrefix}-{shortPrefix}-{bp.SlotKey}",
                        RoleKind = bp.RoleKind,
                        CpuCores = bp.CpuCores,
                        RamGb = bp.RamGb,
                        GpuCores = bp.GpuCores,
                        GpuVramGb = bp.GpuVramGb,
                        MissingReason = miss
                    });
                    continue;
                }

                MsrHypervisorEngine.MsrRdVmEntry ent = FindOrSpawnWorker(
                    node, chosen.Cluster, chosen, bp.SlotKey,
                    bp.RolePrefix, shortPrefix, bp.SlotKey, indexedSuffix: -1, bp,
                    isCoreFleet: true, isSweepWorker: false, isTransferWorker: false, useSlotMap: true);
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
                int extWorkIdx = 1;
                int extCtrlIdx = 1;
                int extDbIdx = 1;
                bool stopScaling = false;

                _scaleCandidatesScratch.Clear();
                for (int hi = 0; hi < _allLabHosts.Count; hi++)
                {
                    LabHostSlot cand = _allLabHosts[hi];
                    MsrComputeHostSlot ch = cand.HostSlot;
                    if (ch.Rack.Thermal.Status == MsrThermalStatus.Throttling) continue;
                    if (ch.AffinityRole != MsrHostAffinityRole.Any && ch.AffinityRole != sweepAff) continue;
                    if (!CanFitLabBpOnHost1To1(cand, sweepBp)) continue;
                    _scaleCandidatesScratch.Add(cand);
                }

                bool anyPlacedInPass = _scaleCandidatesScratch.Count > 0;
                while (anyPlacedInPass && !stopScaling && placedCount < MsrResearchLabFleet.MaxLabVmsPerProject)
                {
                    anyPlacedInPass = false;
                    int writeIdx = 0;
                    for (int ci = 0; ci < _scaleCandidatesScratch.Count; ci++)
                    {
                        LabHostSlot lhs = _scaleCandidatesScratch[ci];
                        if (stopScaling || placedCount >= MsrResearchLabFleet.MaxLabVmsPerProject)
                            break;
                        if (!CanFitLabBpOnHost1To1(lhs, sweepBp))
                            continue;

                        // Spawn coupled Control Coordinator (+1 per 6 workers) & DB Shard (+1 per 8 workers) before extra worker
                        int nextWorkers = activeWorkers + 1;
                        int neededCtrls = 1 + (nextWorkers - 1) / 6;
                        while (activeCtrls < neededCtrls)
                        {
                            if (placedCount >= MsrResearchLabFleet.MaxLabVmsPerProject) { stopScaling = true; break; }
                            string ctrlSlot = GetIndexedSlotKey(_extCtrlSlotKeys, "extc", extCtrlIdx);
                            MsrLabVmBlueprint ctrlBp = MsrResearchLabFleet.GetScaleCoordinatorBlueprint(node, ctrlSlot);
                            LabHostSlot ctrlHost = PickBestOrStickyLabHost(ctrlSlot, ctrlBp, needGpuOverall, strictPhysical1To1: true);
                            if (ctrlHost == null) { stopScaling = true; break; }

                            MsrHypervisorEngine.MsrRdVmEntry ctrlEnt = FindOrSpawnWorker(
                                node, ctrlHost.Cluster, ctrlHost, ctrlSlot,
                                ctrlBp.RolePrefix, shortPrefix, null, indexedSuffix: extCtrlIdx, ctrlBp,
                                isCoreFleet: false, isSweepWorker: true, isTransferWorker: false, useSlotMap: true);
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
                            string dbSlot = GetIndexedSlotKey(_extDbSlotKeys, "extd", extDbIdx);
                            MsrLabVmBlueprint dbBp = MsrResearchLabFleet.GetScaleDataShardBlueprint(node, dbSlot);
                            LabHostSlot dbHost = PickBestOrStickyLabHost(dbSlot, dbBp, needGpuOverall, strictPhysical1To1: true);
                            if (dbHost == null) { stopScaling = true; break; }

                            MsrHypervisorEngine.MsrRdVmEntry dbEnt = FindOrSpawnWorker(
                                node, dbHost.Cluster, dbHost, dbSlot,
                                dbBp.RolePrefix, shortPrefix, null, indexedSuffix: extDbIdx, dbBp,
                                isCoreFleet: false, isSweepWorker: true, isTransferWorker: false, useSlotMap: true);
                            RegisterPlacedLabVm(node, dbHost, dbBp, dbEnt, stageIdx, dt, simTime, speedMult);
                            placedCount++;
                            extDbIdx++;
                            activeDbs++;
                        }
                        if (stopScaling || placedCount >= MsrResearchLabFleet.MaxLabVmsPerProject) break;

                        // Re-verify physical 1:1 headroom on lhs (a coupled Ctrl/DB VM may have landed here)
                        if (!CanFitLabBpOnHost1To1(lhs, sweepBp)) continue;

                        string slotKey = GetIndexedSlotKey(_extWorkSlotKeys, "ext", extWorkIdx);
                        var bpCopy = new MsrLabVmBlueprint(
                            slotKey, sweepBp.RolePrefix, sweepBp.RoleKind, sweepBp.VmClass, sweepBp.Archetype,
                            sweepBp.CpuCores, sweepBp.RamGb, sweepBp.GpuCores, sweepBp.GpuVramGb,
                            sweepBp.StorageTb, sweepBp.StorageIoGbps, 1, sweepBp.RpFormula);

                        MsrHypervisorEngine.MsrRdVmEntry ent = FindOrSpawnWorker(
                            node, lhs.Cluster, lhs, slotKey,
                            sweepBp.RolePrefix, shortPrefix, null, indexedSuffix: extWorkIdx, bpCopy,
                            isCoreFleet: false, isSweepWorker: true, isTransferWorker: false, useSlotMap: true);
                        RegisterPlacedLabVm(node, lhs, bpCopy, ent, stageIdx, dt, simTime, speedMult);
                        placedCount++;
                        extWorkIdx++;
                        activeWorkers++;
                        anyPlacedInPass = true;

                        if (CanFitLabBpOnHost1To1(lhs, sweepBp))
                            _scaleCandidatesScratch[writeIdx++] = lhs;
                    }
                    if (writeIdx < _scaleCandidatesScratch.Count)
                        _scaleCandidatesScratch.RemoveRange(writeIdx, _scaleCandidatesScratch.Count - writeIdx);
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

        private static bool CanFitLabBpOnHost1To1(LabHostSlot lhs, MsrLabVmBlueprint bp)
        {
            if (!CanFitLabBpOnHost(lhs, bp)) return false;
            MsrComputeHostSlot h = lhs.HostSlot;
            int allocVcpu = Math.Max(0, h.MaxVcpu - h.FreeCpu);
            if (allocVcpu + bp.CpuCores > h.Cap.CpuCores) return false;
            if (bp.GpuCores > 0)
            {
                int allocVgpu = Math.Max(0, h.MaxVgpu - h.FreeGpuCores);
                if (allocVgpu + bp.GpuCores > h.Cap.GpuCores) return false;
            }
            return true;
        }

        private static LabHostSlot PickBestOrStickyLabHost(
            string slotKey, MsrLabVmBlueprint bp, bool preserveGpuHostsForGpuVms, bool strictPhysical1To1)
        {
            if (!string.IsNullOrEmpty(slotKey) &&
                _existingBySlotScratch.TryGetValue(slotKey, out var prevEnt) &&
                prevEnt.Vm.HostComputeRefId != 0L &&
                _labHostByRefId.TryGetValue(prevEnt.Vm.HostComputeRefId, out LabHostSlot prevLhs))
            {
                MsrHostAffinityRole bpAff = MsrHostAffinityHelper.ClassifyLabRoleAffinity(bp.RoleKind);
                MsrHostAffinityRole hAff = prevLhs.HostSlot.AffinityRole;
                bool affMatches = hAff == bpAff || hAff == MsrHostAffinityRole.Any;
                if (affMatches &&
                    prevLhs.HostSlot.Rack.Thermal.Status != MsrThermalStatus.Throttling &&
                    (strictPhysical1To1 ? CanFitLabBpOnHost1To1(prevLhs, bp) : CanFitLabBpOnHost(prevLhs, bp)))
                {
                    if (hAff == bpAff)
                        return prevLhs;
                }
            }
            return PickBestLabHostForBlueprint(bp, preserveGpuHostsForGpuVms, strictPhysical1To1);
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

        private static void EnsureHostDisplayNames(LabHostSlot lhs)
        {
            if (lhs.HostDisplayName == null)
                lhs.HostDisplayName = lhs.HostSlot.HostDisplayName ?? "Compute Host";
            if (lhs.RackDisplayName == null)
                lhs.RackDisplayName = lhs.HostSlot.RackDisplayName ?? "12U Server Rack";
        }

        private static string FormatNewRdVmName(string rolePrefix, string shortPrefix, string slotSuffix, int indexedSuffix)
        {
            if (indexedSuffix >= 0)
                return $"{rolePrefix}-{shortPrefix}-{indexedSuffix:00}";
            return $"{rolePrefix}-{shortPrefix}-{slotSuffix}";
        }

        private static MsrHypervisorEngine.MsrRdVmEntry FindOrSpawnWorker(
            MsrResearchNode node,
            LabClusterState cs,
            LabHostSlot lhs,
            string slotKey,
            string nameRolePrefix,
            string nameShortPrefix,
            string nameSlotSuffix,
            int indexedSuffix,
            MsrLabVmBlueprint bp,
            bool isCoreFleet,
            bool isSweepWorker,
            bool isTransferWorker,
            bool useSlotMap)
        {
            MsrHypervisorEngine.MsrRdVmEntry existing = null;
            if (useSlotMap)
            {
                _existingBySlotScratch.TryGetValue(slotKey, out existing);
            }
            else
            {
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
            }

            // Revive matching slot from draining buffer so rapid sweep resize never leaves duplicate active + draining VMs
            if (existing == null && MsrHypervisorContext.RdDrainingEntries.Count > 0)
            {
                for (int i = MsrHypervisorContext.RdDrainingEntries.Count - 1; i >= 0; i--)
                {
                    MsrHypervisorEngine.MsrRdVmEntry candidate = MsrHypervisorContext.RdDrainingEntries[i];
                    if (candidate.NodeId == node.Id &&
                        string.Equals(candidate.SlotKey, slotKey, StringComparison.OrdinalIgnoreCase))
                    {
                        MsrHypervisorContext.RdDrainingEntries.RemoveAt(i);
                        MsrHypervisorContext.RdActiveWorkers.Add(candidate);
                        if (useSlotMap)
                            _existingBySlotScratch[slotKey] = candidate;
                        existing = candidate;
                        break;
                    }
                }
            }

            long hostId = lhs.HostSlot.Host.HostRefId;
            EnsureHostDisplayNames(lhs);
            string hostName = lhs.HostDisplayName;
            string rackName = lhs.RackDisplayName;

            if (existing == null)
            {
                string vmName = FormatNewRdVmName(nameRolePrefix, nameShortPrefix, nameSlotSuffix, indexedSuffix);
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
                    ScopedGroupKey = cs.ScopedGroupKey,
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
                if (useSlotMap)
                    _existingBySlotScratch[slotKey] = existing;
            }
            else
            {
                if (existing.Vm.Status == MsrVmStatus.ShuttingDown)
                {
                    existing.Vm.Status = MsrVmStatus.Provisioning;
                    existing.Vm.LifecycleProgress = Mathf.Clamp(1f - existing.Vm.LifecycleProgress, 0.35f, 0.80f);
                    existing.Vm.LifecycleDurationSec = ComputeRdCloneSeconds(node);
                    existing.CachedNoteKind = 0;
                }
                existing.ScopeId = cs.ScopeId;
                existing.GroupName = cs.GroupName;
                existing.ScopedGroupKey = cs.ScopedGroupKey;
                existing.ProjectTitle = node.Title;
                existing.HostRackRefId = lhs.HostSlot.Rack.ReferenceId;
                existing.IsCoreFleet = isCoreFleet;
                existing.IsSweepWorker = isSweepWorker;
                existing.IsTransferWorker = isTransferWorker;
                existing.DesiredThisTick = true;

                if (string.IsNullOrEmpty(existing.Vm.Name))
                    existing.Vm.Name = FormatNewRdVmName(nameRolePrefix, nameShortPrefix, nameSlotSuffix, indexedSuffix);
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
                    ent.CachedNoteKind = 0;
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
                    cs.PendingLiveSanIoGBps += 0.45f;
                    cs.PendingWrittenSanGb += 0.45f * dt;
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
                cs.PendingLiveSanIoGBps += sanShare;
                cs.PendingWrittenSanGb += sanShare * MsrStorageArrayMath.RdComputeWriteFraction * dt;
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
            bool anyShutdownOrDrain = MsrHypervisorContext.RdDrainingEntries.Count > 0;
            if (!anyShutdownOrDrain)
            {
                for (int i = 0; i < MsrHypervisorContext.RdActiveWorkers.Count; i++)
                {
                    if (!MsrHypervisorContext.RdActiveWorkers[i].DesiredThisTick)
                    {
                        anyShutdownOrDrain = true;
                        break;
                    }
                }
            }

            var hostById = _hostByIdScratch;
            if (anyShutdownOrDrain)
            {
                hostById.Clear();
                for (int b = 0; b < buckets.Count; b++)
                {
                    foreach (var kv in buckets[b].ComputeByGroup)
                    {
                        var list = kv.Value;
                        for (int i = 0; i < list.Count; i++)
                            hostById[list[i].Host.HostRefId] = list[i];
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
                        ent.CachedNoteKind = 0;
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
                        MsrHypervisorContext.RdDrainingEntries.Add(list[i]);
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
                    ent.CachedNoteKind = 0;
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
            }

            // Rebuild live UI indices in stable alphabetical order
            var allLive = _allLiveScratch;
            allLive.Clear();
            for (int i = 0; i < MsrHypervisorContext.RdActiveWorkers.Count; i++)
                allLive.Add(MsrHypervisorContext.RdActiveWorkers[i]);
            for (int i = 0; i < MsrHypervisorContext.RdDrainingEntries.Count; i++)
                allLive.Add(MsrHypervisorContext.RdDrainingEntries[i]);

            bool needsSort = false;
            for (int i = 1; i < allLive.Count; i++)
            {
                if (string.Compare(allLive[i - 1].Vm.Name, allLive[i].Vm.Name, StringComparison.OrdinalIgnoreCase) > 0)
                {
                    needsSort = true;
                    break;
                }
            }
            if (needsSort)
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
                _allLabHosts[i].HostDisplayName = null;
                _allLabHosts[i].RackDisplayName = null;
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
