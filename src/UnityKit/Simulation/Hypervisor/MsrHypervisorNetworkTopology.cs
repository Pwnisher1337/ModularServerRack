using System;
using System.Collections.Generic;
using Assets.Scripts.Networks;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Shared contract for any host (Rack Unit or Seated Blade) assignable to a Server Group.
    /// </summary>
    public interface IMsrGroupAssignable
    {
        long HostRefId { get; }
        string HostGroupName { get; }
        void SetHostGroupName(string rawGroup);
    }

    /// <summary>
    /// Hardware-agnostic contract for compute-capable rack hosts (1U/2U Compute Servers and seated 4U Compute Blades).
    /// </summary>
    public interface IMsrComputeHost : IMsrGroupAssignable
    {
        string HostDisplayName { get; }
        MsrUnitCapacity ComputeHostCapacity();
    }

    /// <summary>
    /// Hardware-agnostic contract for storage-capable rack hosts (e.g. 2U Storage Servers).
    /// </summary>
    public interface IMsrStorageHost : IMsrGroupAssignable
    {
        string HostDisplayName { get; }
        MsrUnitCapacity ComputeHostCapacity();
    }

    /// <summary>
    /// Rack-mounted enclosure hosting multiple independent slotted compute nodes (such as the 4U Twin-Node Blade Enclosure).
    /// </summary>
    public interface IMsrComputeHostContainer
    {
        int SeatedHostCount { get; }
        int LanPortDemand { get; }
        void CollectComputeHosts(List<IMsrComputeHost> dst);
    }

    /// <summary>
    /// Decoupled external WAN fabric summary for a Data Cable Network bucket.
    /// Isolates external uplink capacity and signal quality from 1U WAN chassis scanning
    /// so future link types (e.g. Rooftop Comms Dishes) plug into one seam.
    /// </summary>
    internal struct MsrWanFabricState
    {
        public float RawBandwidthGbps;
        public float EffectiveBandwidthGbps;
        public int BestTier;
        public int LatencyMs;
        public float SignalQuality01;
        public bool IsLinkUp;
        public string StatusNote;
    }

    internal sealed class MsrComputeHostSlot
    {
        public IMsrComputeHost Host;
        public MsrRack12U Rack;
        public MsrUnitCapacity Cap;
        public float PerformanceScale; // Single-application thermal clock multiplier [0..1]
        public int MaxVcpu;         // Physical cores * Group Overcommit Cap
        public int FreeCpu;         // Remaining allocatable vCPU slots
        public float TotalCpuMhz;   // Unthrottled physical MHz pool (Thermal PerformanceScale applied at delivery)
        public float UsedCpuMhz;    // Live customer demanded MHz on this host
        public float DeliveredCpuMhz; // Physically delivered MHz (contracts + R&D) after contention & thermal scaling
        public float LiveRamGb;       // Sum of live active RAM used by hosted VMs + R&D workers
        public float DeliveredGpuTflops; // Sum of live delivered GPU TFLOPS (contracts + R&D) after thermal scaling
        public int FreeRam;         // Strict 1:1 ECC RAM
        public float FreeGpuTf;     // Strict 1:1 GPU TFLOPS
        public int FreeGpuVram;     // Strict 1:1 GPU VRAM
        public int AssignedVmCount; // Strictly hosted VMs on this physical server

        public float FreeCpuMhz => Math.Max(0f, TotalCpuMhz - UsedCpuMhz);
    }

    internal sealed class MsrNetworkBucket
    {
        public long ScopeId;
        public readonly List<MsrRack12U> Racks = new List<MsrRack12U>();
        public readonly HashSet<long> RackIds = new HashSet<long>();
        public readonly Dictionary<string, List<MsrComputeHostSlot>> ComputeByGroup = new Dictionary<string, List<MsrComputeHostSlot>>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, List<IMsrStorageHost>> StorageByGroup = new Dictionary<string, List<IMsrStorageHost>>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, float> StorageTbByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, float> StorageIoByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, float> StorageUsedTbByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, float> StorageLiveTbByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, float> StorageActiveIoByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> AllGroupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> RdActiveGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> RdTransferGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> SanFullGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public int ManagedServers;
        public int TotalLanMaxServers;
        public float TotalLanFabricGbps;
        public MsrWanFabricState WanFabric;
        public float TotalWanBandwidthGbps => WanFabric.EffectiveBandwidthGbps;
        public int BestWanTier => WanFabric.BestTier;

        public MsrFirewallModuleItem PrimaryFirewall;
        public bool PrimaryFirewallOnline;
        public int OnlineFirewallCount;
        public int HardenedOnlineFirewallCount;
        public bool IsBridgedAirGapBroken;
        public MsrSecurityLevel SecurityLevel;

        public float ActiveWanTrafficGBps;
        public float ActiveLanTrafficGBps;
        public bool LanShortfall => ManagedServers > 0 && ManagedServers > TotalLanMaxServers;
    }

    /// <summary>
    /// Partitions active 12U Racks into isolated Data Cable Network buckets, resolves deterministic network scopes,
    /// rebinds bridged group policies onto the active ScopeId, and evaluates weakest-link Firewall air-gaps.
    /// </summary>
    internal static class MsrHypervisorNetworkTopology
    {
        public static List<MsrNetworkBucket> BuildNetworkBuckets()
        {
            var byCable = new Dictionary<CableNetwork, MsrNetworkBucket>();
            var all = new List<MsrNetworkBucket>();

            // Pass 1: Partition racks by Data Cable Network and compute deterministic minimum ReferenceId ScopeId
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;

                MsrNetworkBucket bucket;
                if (rack.DataCableNetwork != null)
                {
                    if (!byCable.TryGetValue(rack.DataCableNetwork, out bucket))
                    {
                        bucket = new MsrNetworkBucket();
                        byCable[rack.DataCableNetwork] = bucket;
                        all.Add(bucket);
                    }
                }
                else
                {
                    bucket = new MsrNetworkBucket();
                    all.Add(bucket);
                }

                bucket.Racks.Add(rack);
                bucket.RackIds.Add(rack.ReferenceId);
                if (rack.ReferenceId > 0L && (bucket.ScopeId == 0L || rack.ReferenceId < bucket.ScopeId))
                    bucket.ScopeId = rack.ReferenceId;
            }

            // Pass 1.5: Auto-rebind crossed/bridged network policies onto the resolved ScopeId before reading caps
            for (int bi = 0; bi < all.Count; bi++)
            {
                MsrNetworkBucket bucket = all[bi];
                if (bucket.ScopeId > 0L && bucket.RackIds.Count > 1)
                    MsrHypervisorContext.RebindBridgedNetworkPolicies(bucket.ScopeId, bucket.RackIds);
            }

            // V1/V2 -> V3 one-time migration guard: runs AFTER RebindBridgedNetworkPolicies so an explicit
            // 6:1 GOVC on any rack in a bridged network is never downgraded to 4:1 when AnchorRackRefId != ScopeId.
            if (MsrHypervisorContext.PendingLegacyV2GroupOvercommitMigration)
            {
                long ResolveBucketScope(long rackOrScopeId, out bool mappedToBucket)
                {
                    if (rackOrScopeId > 0L)
                    {
                        for (int bi = 0; bi < all.Count; bi++)
                        {
                            if (all[bi].ScopeId == rackOrScopeId || all[bi].RackIds.Contains(rackOrScopeId))
                            {
                                mappedToBucket = true;
                                return all[bi].ScopeId;
                            }
                        }
                    }
                    mappedToBucket = false;
                    return rackOrScopeId;
                }

                bool HasAnyExplicitOvercommitForGroupName(string cleanGrp)
                {
                    foreach (string k in MsrHypervisorContext.GroupOvercommitCap.Keys)
                    {
                        if (MsrHypervisorContext.TryParseScopedGroupKey(k, out _, out string kg) &&
                            string.Equals(kg, cleanGrp, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    return false;
                }

                void SeedLegacy4To1AfterRebind(long rawScopeId, string rawGroup)
                {
                    string g = MsrServerGroups.SanitizeGroupName(rawGroup);
                    if (string.IsNullOrEmpty(g)) return;
                    long resolved = ResolveBucketScope(rawScopeId, out bool mapped);
                    if (MsrHypervisorContext.HasExplicitGroupOvercommit(resolved, g)) return;
                    if (!mapped && HasAnyExplicitOvercommitForGroupName(g)) return;
                    MsrHypervisorContext.SetGroupOvercommitRatio(resolved, g, 4);
                }

                for (int bi = 0; bi < all.Count; bi++)
                {
                    MsrNetworkBucket bucket = all[bi];
                    for (int ri = 0; ri < bucket.Racks.Count; ri++)
                    {
                        var structs = bucket.Racks[ri].RailBoard?.Structures;
                        if (structs == null) continue;
                        for (int si = 0; si < structs.Count; si++)
                        {
                            if (!(structs[si] is MsrRackUnit u) || u.IsBeingDestroyed) continue;
                            if (u is IMsrComputeHostContainer container)
                            {
                                var blades = new List<IMsrComputeHost>(8);
                                container.CollectComputeHosts(blades);
                                for (int b = 0; b < blades.Count; b++)
                                {
                                    string bg = MsrServerGroups.SanitizeGroupName(blades[b].HostGroupName);
                                    if (!string.IsNullOrEmpty(bg) && !MsrHypervisorContext.HasExplicitGroupOvercommit(bucket.ScopeId, bg))
                                        MsrHypervisorContext.SetGroupOvercommitRatio(bucket.ScopeId, bg, 4);
                                }
                                continue;
                            }
                            string g = (u is IMsrComputeHost ch) ? MsrServerGroups.SanitizeGroupName(ch.HostGroupName)
                                     : (u is IMsrStorageHost sh) ? MsrServerGroups.SanitizeGroupName(sh.HostGroupName)
                                     : string.Empty;
                            if (!string.IsNullOrEmpty(g) && !MsrHypervisorContext.HasExplicitGroupOvercommit(bucket.ScopeId, g))
                                MsrHypervisorContext.SetGroupOvercommitRatio(bucket.ScopeId, g, 4);
                        }
                    }
                }

                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    SeedLegacy4To1AfterRebind(c.AnchorRackRefId, c.GroupName);
                    SeedLegacy4To1AfterRebind(c.AnchorRackRefId, c.MigratingToGroup);
                }

                var polKeys = new List<string>(MsrHypervisorContext.GroupPlacementPolicy.Keys);
                for (int i = 0; i < polKeys.Count; i++)
                {
                    if (MsrHypervisorContext.TryParseScopedGroupKey(polKeys[i], out long ks, out string grp))
                        SeedLegacy4To1AfterRebind(ks, grp);
                }

                foreach (string rawKey in MsrResearchEngine.RdEnabledGroups)
                {
                    if (MsrHypervisorContext.TryParseScopedGroupKey(rawKey, out long ks, out string grp))
                        SeedLegacy4To1AfterRebind(ks, grp);
                }

                MsrHypervisorContext.PendingLegacyV2GroupOvercommitMigration = false;
            }

            // Pass 2: Populate hardware & group pools using each bucket's resolved ScopeId
            for (int bi = 0; bi < all.Count; bi++)
            {
                MsrNetworkBucket bucket = all[bi];
                float rawWanGbps = 0f;
                int bestWanTier = 0;

                for (int ri = 0; ri < bucket.Racks.Count; ri++)
                {
                    MsrRack12U rack = bucket.Racks[ri];
                    bool rackActive = rack.IsStructureCompleted && rack.OnOff && rack.Powered && !rack.Thermal.IsHalted;
                    var structs = rack.RailBoard?.Structures;
                    if (structs == null) continue;

                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;

                        if (unit is IMsrComputeHost compHost)
                        {
                            MsrUnitCapacity cap = compHost.ComputeHostCapacity();
                            bucket.ManagedServers++;
                            RegisterComputeHostInBucket(bucket, rack, rackActive, compHost, cap);
                        }
                        else if (unit is IMsrComputeHostContainer container)
                        {
                            int lanDemand = container.LanPortDemand;
                            if (lanDemand > 0)
                                bucket.ManagedServers += lanDemand;
                            var blades = new List<IMsrComputeHost>(8);
                            container.CollectComputeHosts(blades);
                            for (int b = 0; b < blades.Count; b++)
                            {
                                IMsrComputeHost blade = blades[b];
                                MsrUnitCapacity cap = blade.ComputeHostCapacity();
                                RegisterComputeHostInBucket(bucket, rack, rackActive, blade, cap);
                            }
                        }
                        else if (unit is IMsrStorageHost storHost)
                        {
                            MsrUnitCapacity cap = storHost.ComputeHostCapacity();
                            bucket.ManagedServers++;
                            string g = MsrServerGroups.SanitizeGroupName(storHost.HostGroupName);
                            if (!string.IsNullOrEmpty(g))
                            {
                                bucket.AllGroupNames.Add(g);
                                if (rackActive)
                                {
                                    if (!bucket.StorageByGroup.TryGetValue(g, out var slist))
                                    {
                                        slist = new List<IMsrStorageHost>();
                                        bucket.StorageByGroup[g] = slist;
                                    }
                                    slist.Add(storHost);
                                    bucket.StorageTbByGroup[g] = (bucket.StorageTbByGroup.TryGetValue(g, out float tb) ? tb : 0f) + cap.StorageTb;
                                    bucket.StorageIoByGroup[g] = (bucket.StorageIoByGroup.TryGetValue(g, out float io) ? io : 0f) + cap.StorageThroughputGbps;
                                }
                            }
                        }
                        else if (unit is MsrNetworkChassis netChassis)
                        {
                            if (rackActive)
                            {
                                MsrUnitCapacity cap = MsrHardwareSpecs.ComputeUnitCapacity(unit);
                                bucket.TotalLanMaxServers += cap.LanMaxServers;
                                bucket.TotalLanFabricGbps += cap.LanFabricGbps;
                                rawWanGbps += cap.WanBandwidthGbps;
                                if (cap.BestWanTier > bestWanTier) bestWanTier = cap.BestWanTier;
                            }

                            if (netChassis.Slots != null)
                            {
                                for (int s = 0; s < netChassis.Slots.Count; s++)
                                {
                                    if (netChassis.Slots[s]?.Get() is MsrFirewallModuleItem fw && !fw.IsBeingDestroyed)
                                    {
                                        bool fwOnline = rackActive;
                                        if (fwOnline)
                                        {
                                            bucket.OnlineFirewallCount++;
                                            if (fw.HasPin && !fw.WirelessEnabled)
                                                bucket.HardenedOnlineFirewallCount++;
                                        }
                                        if (bucket.PrimaryFirewall == null ||
                                            (fwOnline && !bucket.PrimaryFirewallOnline) ||
                                            (fwOnline == bucket.PrimaryFirewallOnline && fw.ReferenceId < bucket.PrimaryFirewall.ReferenceId))
                                        {
                                            bucket.PrimaryFirewall = fw;
                                            bucket.PrimaryFirewallOnline = fwOnline;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                bool linkUp = rawWanGbps > 0.01f;
                bucket.WanFabric = new MsrWanFabricState
                {
                    RawBandwidthGbps = rawWanGbps,
                    EffectiveBandwidthGbps = rawWanGbps,
                    BestTier = bestWanTier,
                    LatencyMs = bestWanTier > 0 ? MsrHardwareSpecs.GetWan(bestWanTier).LatencyMs : 0,
                    SignalQuality01 = linkUp ? 1f : 0f,
                    IsLinkUp = linkUp,
                    StatusNote = linkUp ? string.Empty : "No online WAN Uplink"
                };

                bucket.SecurityLevel = MsrHardwareSpecs.EvaluateNetworkSecurityLevel(
                    bucket.PrimaryFirewall,
                    bucket.PrimaryFirewallOnline,
                    bucket.OnlineFirewallCount,
                    bucket.HardenedOnlineFirewallCount,
                    out bucket.IsBridgedAirGapBroken);
            }

            return all;
        }

        private static void RegisterComputeHostInBucket(
            MsrNetworkBucket bucket, MsrRack12U rack, bool rackActive, IMsrComputeHost compHost, MsrUnitCapacity cap)
        {
            string g = MsrServerGroups.SanitizeGroupName(compHost.HostGroupName);
            if (string.IsNullOrEmpty(g)) return;

            bucket.AllGroupNames.Add(g);
            if (!rackActive) return;

            if (!bucket.ComputeByGroup.TryGetValue(g, out var list))
            {
                list = new List<MsrComputeHostSlot>();
                bucket.ComputeByGroup[g] = list;
            }
            int ovcCap = MsrHypervisorContext.GetGroupOvercommitRatio(bucket.ScopeId, g);
            float hostPerf = Mathf.Clamp01(rack.Thermal.PerformanceScale);
            list.Add(new MsrComputeHostSlot
            {
                Host = compHost,
                Rack = rack,
                Cap = cap,
                PerformanceScale = hostPerf,
                MaxVcpu = cap.CpuCores * ovcCap,
                FreeCpu = cap.CpuCores * ovcCap,
                TotalCpuMhz = cap.CpuMhz,
                UsedCpuMhz = 0f,
                FreeRam = cap.RamGb,
                FreeGpuTf = cap.GpuTflops,
                FreeGpuVram = cap.GpuVramGb
            });
        }

        public static MsrNetworkBucket FindBucketForContract(List<MsrNetworkBucket> buckets, MsrActiveContract c)
        {
            if (c.AnchorRackRefId != 0L)
            {
                for (int i = 0; i < buckets.Count; i++)
                    if (buckets[i].RackIds.Contains(c.AnchorRackRefId))
                        return buckets[i];

                if (MsrHypervisorContext.DoesActiveRackExist(c.AnchorRackRefId))
                    return null;
            }
            if (!string.IsNullOrEmpty(c.GroupName))
            {
                for (int i = 0; i < buckets.Count; i++)
                {
                    if (buckets[i].AllGroupNames.Contains(c.GroupName))
                    {
                        c.AnchorRackRefId = buckets[i].ScopeId != 0L
                            ? buckets[i].ScopeId
                            : (buckets[i].Racks.Count > 0 ? buckets[i].Racks[0].ReferenceId : 0L);
                        return buckets[i];
                    }
                }
            }
            return null;
        }
    }
}
