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
        public float DishBandwidthCapGbps;
        public int BestTier;
        public int LatencyMs;
        public float RfJitterMs;
        public float SignalQuality01;
        public bool IsLinkUp;
        public bool IsLegacyNoDishGrace;
        public MsrTieredWanResult TieredWan;
        public string StatusNote;
    }

    internal sealed class MsrComputeHostSlot
    {
        public IMsrComputeHost Host;
        public MsrRack12U Rack;
        public MsrUnitCapacity Cap;
        public float PerformanceScale; // Single-application thermal clock multiplier [0..1]
        public int MaxVcpu;            // Physical CPU cores * Group Overcommit Cap
        public int FreeCpu;            // Remaining allocatable vCPU slots
        public float TotalCpuMhz;      // Unthrottled physical CPU MHz pool (Thermal PerformanceScale applied at delivery)
        public float UsedCpuMhz;       // Live customer runnable CPU MHz on this host
        public float DeliveredCpuMhz;  // Physically delivered CPU MHz (contracts + R&D) after contention & thermal scaling
        public float LiveRamGb;        // Sum of live active RAM used by hosted VMs + R&D workers
        public int MaxVgpu;            // Physical GPU cores * Group Overcommit Cap
        public int FreeGpuCores;       // Remaining allocatable vGPU core slots
        public float TotalGpuMhz;      // Unthrottled physical GPU MHz pool
        public float UsedGpuMhz;       // Live customer runnable GPU MHz on this host
        public float DeliveredGpuMhz;  // Physically delivered GPU MHz (contracts + R&D) after contention & thermal scaling
        public int FreeRam;            // Strict 1:1 ECC RAM
        public int FreeGpuVram;        // Strict 1:1 GPU VRAM
        public int AssignedVmCount;    // Strictly hosted VMs on this physical server
        public int AllocatedCustomerVcpu;
        public int AllocatedCustomerVgpu;
        public float HostCpuDelayMs;
        public float HostGpuDelayMs;
        public float CpuFairShare = 1f;
        public float GpuFairShare = 1f;
        public bool IsDraining;
        public MsrHostAffinityRole AffinityRole;
        public string HostDisplayName;
        public string RackDisplayName;

        public float FreeCpuMhz => Math.Max(0f, TotalCpuMhz - UsedCpuMhz);
        public float FreeGpuMhz => Math.Max(0f, TotalGpuMhz - UsedGpuMhz);

        public void Reset()
        {
            Host = null;
            Rack = null;
            Cap = default;
            PerformanceScale = 0f;
            MaxVcpu = 0;
            FreeCpu = 0;
            TotalCpuMhz = 0f;
            UsedCpuMhz = 0f;
            DeliveredCpuMhz = 0f;
            LiveRamGb = 0f;
            MaxVgpu = 0;
            FreeGpuCores = 0;
            TotalGpuMhz = 0f;
            UsedGpuMhz = 0f;
            DeliveredGpuMhz = 0f;
            FreeRam = 0;
            FreeGpuVram = 0;
            AssignedVmCount = 0;
            AllocatedCustomerVcpu = 0;
            AllocatedCustomerVgpu = 0;
            HostCpuDelayMs = 0f;
            HostGpuDelayMs = 0f;
            CpuFairShare = 1f;
            GpuFairShare = 1f;
            IsDraining = false;
            AffinityRole = MsrHostAffinityRole.Any;
            HostDisplayName = null;
            RackDisplayName = null;
        }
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

        // MSR-VE 3-Node Quorum & Failure-Domain topology counters (zero per-tick alloc)
        public readonly Dictionary<string, int> TotalRegisteredComputeByGroup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, int> OnlineActiveComputeByGroup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, int> PlannedMaintComputeByGroup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, int> DistinctComputeRackCountByGroup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, int> MaxComputeHostsInSingleRackByGroup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, bool> HasSingleRackQuorumRiskByGroup = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public int ManagedServers;
        public int TotalLanMaxServers;
        public float TotalLanFabricGbps;
        public MsrWanFabricState WanFabric;
        public float TotalWanBandwidthGbps => WanFabric.EffectiveBandwidthGbps;
        public int BestWanTier => WanFabric.BestTier;

        public MsrFirewallModuleItem PrimaryFirewall;
        public IMsrFirewallEndpoint PrimaryFirewallEndpoint;
        public bool PrimaryFirewallOnline;
        public int OnlineFirewallCount;
        public int PinnedOnlineFirewallCount;
        public int HardenedOnlineFirewallCount;
        public bool AllOnlineSharedFirewallsPinned => OnlineFirewallCount > 0 && PinnedOnlineFirewallCount == OnlineFirewallCount;
        public bool IsBridgedAirGapBroken;
        public MsrSecurityLevel SecurityLevel;

        private readonly MsrSiteEnterpriseFabric _unscopedFabric = new MsrSiteEnterpriseFabric();
        public MsrSiteEnterpriseFabric Fabric;

        public MsrNetworkBucket()
        {
            Fabric = _unscopedFabric;
        }

        public float ActiveWanTrafficGBps;
        public float ActiveLanTrafficGBps;
        public float LiveSanReplicationLanGBps;
        public float LiveSyncHaReplicationLanGBps;
        public bool LanShortfall => Fabric.Access.AnyPortShortfall || (ManagedServers > 0 && ManagedServers > TotalLanMaxServers);

        public readonly List<long> BridgedEstablishedScopes = new List<long>(4);
        public bool HasPendingBridgeMerge => BridgedEstablishedScopes.Count >= 2;

        // Per-tick unit & blade capacity cache populated in BuildNetworkBuckets and reused in ApplyRackLoads (zero stale risk)
        public readonly Dictionary<long, MsrUnitCapacity> UnitCapByRefId = new Dictionary<long, MsrUnitCapacity>(128);

        // Zero-GC per-tick Rack & Power-Feed fault domains for Stage 3 HA Storage & Stage 2 cross-rack LAN calculation
        public readonly Dictionary<long, int> RackPowerFeedIndexByRackId = new Dictionary<long, int>(32);
        public readonly Dictionary<long, MsrStorageFaultDomain> StorageFaultDomains = new Dictionary<long, MsrStorageFaultDomain>(64);

        public void Reset(Stack<MsrComputeHostSlot> slotPool, Stack<List<MsrComputeHostSlot>> slotListPool, Stack<List<IMsrStorageHost>> storListPool)
        {
            ScopeId = 0L;
            Racks.Clear();
            RackIds.Clear();
            foreach (var kv in ComputeByGroup)
            {
                List<MsrComputeHostSlot> list = kv.Value;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i] != null)
                        {
                            list[i].Reset();
                            slotPool.Push(list[i]);
                        }
                    }
                    list.Clear();
                    slotListPool.Push(list);
                }
            }
            ComputeByGroup.Clear();
            foreach (var kv in StorageByGroup)
            {
                List<IMsrStorageHost> list = kv.Value;
                if (list != null)
                {
                    list.Clear();
                    storListPool.Push(list);
                }
            }
            StorageByGroup.Clear();
            StorageTbByGroup.Clear();
            StorageIoByGroup.Clear();
            StorageUsedTbByGroup.Clear();
            StorageLiveTbByGroup.Clear();
            StorageActiveIoByGroup.Clear();
            AllGroupNames.Clear();
            RdActiveGroups.Clear();
            RdTransferGroups.Clear();
            SanFullGroups.Clear();
            TotalRegisteredComputeByGroup.Clear();
            OnlineActiveComputeByGroup.Clear();
            PlannedMaintComputeByGroup.Clear();
            DistinctComputeRackCountByGroup.Clear();
            MaxComputeHostsInSingleRackByGroup.Clear();
            HasSingleRackQuorumRiskByGroup.Clear();
            ManagedServers = 0;
            TotalLanMaxServers = 0;
            TotalLanFabricGbps = 0f;
            WanFabric = default;
            PrimaryFirewall = null;
            PrimaryFirewallEndpoint = null;
            PrimaryFirewallOnline = false;
            OnlineFirewallCount = 0;
            PinnedOnlineFirewallCount = 0;
            HardenedOnlineFirewallCount = 0;
            IsBridgedAirGapBroken = false;
            SecurityLevel = MsrSecurityLevel.AirGappedUnprotected;
            // Detach scope-owned Fabric before recycling this bucket onto the LIFO pool so two sites
            // never swap live MsrSiteEnterpriseFabric instances or previous-tick throttle/latency state.
            Fabric = _unscopedFabric;
            _unscopedFabric.FullReset();
            ActiveWanTrafficGBps = 0f;
            ActiveLanTrafficGBps = 0f;
            LiveSanReplicationLanGBps = 0f;
            LiveSyncHaReplicationLanGBps = 0f;
            BridgedEstablishedScopes.Clear();
            UnitCapByRefId.Clear();
            RackPowerFeedIndexByRackId.Clear();
            StorageFaultDomains.Clear();
        }
    }

    /// <summary>
    /// Partitions active 12U Racks into isolated Data Cable Network buckets, resolves deterministic network scopes,
    /// rebinds bridged group policies onto the active ScopeId, and evaluates weakest-link Firewall air-gaps.
    /// </summary>
    internal static class MsrHypervisorNetworkTopology
    {
        private static readonly Stack<MsrNetworkBucket> _bucketPool = new Stack<MsrNetworkBucket>(8);
        private static readonly Dictionary<long, MsrSiteEnterpriseFabric> _fabricByScopeId = new Dictionary<long, MsrSiteEnterpriseFabric>(8);
        private static readonly List<long> _staleFabricScopesScratch = new List<long>(8);
        private static readonly Stack<MsrComputeHostSlot> _slotPool = new Stack<MsrComputeHostSlot>(256);
        private static readonly Stack<List<MsrComputeHostSlot>> _slotListPool = new Stack<List<MsrComputeHostSlot>>(32);
        private static readonly Stack<List<IMsrStorageHost>> _storListPool = new Stack<List<IMsrStorageHost>>(32);
        private static readonly Dictionary<CableNetwork, MsrNetworkBucket> _byCable = new Dictionary<CableNetwork, MsrNetworkBucket>(8);
        private static readonly List<MsrNetworkBucket> _allBuckets = new List<MsrNetworkBucket>(8);
        private static readonly List<IMsrComputeHost> _bladeScratch = new List<IMsrComputeHost>(8);
        private static readonly List<MsrRack12U> _orderedRacksScratch = new List<MsrRack12U>(32);
        private static readonly Dictionary<CableNetwork, int> _powerFeedByNetScratch = new Dictionary<CableNetwork, int>(8);

        /// <summary>
        /// Most recent tick's network buckets (reused in-place each 0.5 s tick; read-only outside topology).
        /// </summary>
        public static List<MsrNetworkBucket> LastBuckets => _allBuckets;

        public static bool TryGetFabricForScope(long scopeId, out MsrSiteEnterpriseFabric fabric)
        {
            if (scopeId > 0L && _fabricByScopeId.TryGetValue(scopeId, out fabric) && fabric != null)
                return true;
            fabric = null;
            return false;
        }

        private static MsrSiteEnterpriseFabric GetOrCreateFabricForScope(long scopeId)
        {
            if (!_fabricByScopeId.TryGetValue(scopeId, out MsrSiteEnterpriseFabric fab) || fab == null)
            {
                fab = new MsrSiteEnterpriseFabric();
                _fabricByScopeId[scopeId] = fab;
            }
            return fab;
        }

        public static void ResetCache()
        {
            for (int i = 0; i < _allBuckets.Count; i++)
            {
                MsrNetworkBucket prev = _allBuckets[i];
                if (prev != null)
                    prev.Reset(_slotPool, _slotListPool, _storListPool);
            }
            foreach (var kv in _fabricByScopeId)
                kv.Value?.FullReset();
            _fabricByScopeId.Clear();
            _staleFabricScopesScratch.Clear();
            _allBuckets.Clear();
            _byCable.Clear();
            MsrSatelliteDishService.BeginTopologyPass();
            _bladeScratch.Clear();
            _orderedRacksScratch.Clear();
            _powerFeedByNetScratch.Clear();
            _rackHostCountsScratch.Clear();
            _bucketPool.Clear();
            _slotPool.Clear();
            _slotListPool.Clear();
            _storListPool.Clear();
        }

        private struct RackHostCount
        {
            public string Group;
            public long RackId;
            public int Count;
        }
        private static readonly List<RackHostCount> _rackHostCountsScratch = new List<RackHostCount>(32);

        public static List<MsrNetworkBucket> BuildNetworkBuckets()
        {
            for (int i = 0; i < _allBuckets.Count; i++)
            {
                MsrNetworkBucket prev = _allBuckets[i];
                if (prev != null)
                {
                    prev.Reset(_slotPool, _slotListPool, _storListPool);
                    _bucketPool.Push(prev);
                }
            }
            _allBuckets.Clear();
            _byCable.Clear();
            MsrSatelliteDishService.BeginTopologyPass();

            var byCable = _byCable;
            var all = _allBuckets;

            // Pass 1: Partition racks by Data Cable Network and compute deterministic minimum ReferenceId ScopeId
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;

                MsrNetworkBucket bucket;
                if (rack.DataCableNetwork != null)
                {
                    if (!byCable.TryGetValue(rack.DataCableNetwork, out bucket))
                    {
                        bucket = _bucketPool.Count > 0 ? _bucketPool.Pop() : new MsrNetworkBucket();
                        byCable[rack.DataCableNetwork] = bucket;
                        all.Add(bucket);
                    }
                }
                else
                {
                    bucket = _bucketPool.Count > 0 ? _bucketPool.Pop() : new MsrNetworkBucket();
                    all.Add(bucket);
                }

                bucket.Racks.Add(rack);
                bucket.RackIds.Add(rack.ReferenceId);
                if (rack.ReferenceId > 0L && (bucket.ScopeId == 0L || rack.ReferenceId < bucket.ScopeId))
                    bucket.ScopeId = rack.ReferenceId;
            }

            // Bind each bucket to its dedicated ScopeId-owned MsrSiteEnterpriseFabric AFTER ScopeId is finalized,
            // so previous-tick latencies/throttles and UI snapshots stay strictly pinned to their own site (0 cross-site aliasing!).
            for (int bi = 0; bi < all.Count; bi++)
            {
                MsrNetworkBucket b = all[bi];
                if (b.ScopeId > 0L)
                {
                    MsrSiteEnterpriseFabric scopeFab = GetOrCreateFabricForScope(b.ScopeId);
                    scopeFab.ResetForTick();
                    b.Fabric = scopeFab;
                }
                else
                {
                    b.Fabric.FullReset();
                }
            }
            if (_fabricByScopeId.Count > all.Count)
            {
                _staleFabricScopesScratch.Clear();
                foreach (long sc in _fabricByScopeId.Keys)
                {
                    bool alive = false;
                    for (int bi = 0; bi < all.Count; bi++)
                    {
                        if (all[bi].ScopeId == sc) { alive = true; break; }
                    }
                    if (!alive) _staleFabricScopesScratch.Add(sc);
                }
                for (int si = 0; si < _staleFabricScopesScratch.Count; si++)
                    _fabricByScopeId.Remove(_staleFabricScopesScratch[si]);
                _staleFabricScopesScratch.Clear();
            }

            // Pass 1.5: Evaluate Bridge Hold (2+ established networks on one wire stay non-destructively preserved;
            // 0 or 1 established network silently absorbs newly added / empty racks).
            for (int bi = 0; bi < all.Count; bi++)
                MsrNetworkBridgeMergeService.EvaluateBucketBridgeState(all[bi]);

            // Pass 1.6: Assign deterministic persistent SiteNumbers (NET-01, NET-02, ...) in ascending ScopeId order.
            // Wait 1 s after world load before minting brand-new site IDs so all late-settling cables/devices attach first.
            if (all.Count > 1)
                all.Sort((a, b) => a.ScopeId.CompareTo(b.ScopeId));
            bool allowMintNewSite = MsrHypervisorContext.WorldLoadGraceRemainingSec <= 2.0f;
            for (int bi = 0; bi < all.Count; bi++)
            {
                if (all[bi].ScopeId > 0L && !all[bi].HasPendingBridgeMerge)
                {
                    if (allowMintNewSite || MsrHypervisorContext.FindSiteNetworkConfig(all[bi].ScopeId) != null)
                        MsrHypervisorContext.EnsureSiteIdentity(all[bi].ScopeId);
                }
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
                    foreach (string k in MsrHypervisorContext.ClusterConfigs.Keys)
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
                                _bladeScratch.Clear();
                                container.CollectComputeHosts(_bladeScratch);
                                for (int b = 0; b < _bladeScratch.Count; b++)
                                {
                                    string bg = MsrServerGroups.SanitizeGroupName(_bladeScratch[b].HostGroupName);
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

                var cfgKeys = new List<string>(MsrHypervisorContext.ClusterConfigs.Keys);
                for (int i = 0; i < cfgKeys.Count; i++)
                {
                    if (MsrHypervisorContext.TryParseScopedGroupKey(cfgKeys[i], out long ks, out string grp))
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
                _rackHostCountsScratch.Clear();
                float wanCardT1 = 0f, wanCardT2 = 0f, wanCardT3 = 0f, wanCardT4 = 0f;
                int legacyBladeLanDemand = 0;
                MsrSiteNetworkConfig bucketSiteCfg = bucket.ScopeId > 0L
                    ? MsrHypervisorContext.FindSiteNetworkConfig(bucket.ScopeId)
                    : null;

                // Deterministic PWR-A / PWR-B / PWR-C ordering by Site RackOrder (then ascending ReferenceId):
                // cutting a cable mints a new CableNetwork instance, so deterministic rack order prevents PWR-A/B flips!
                // Unwired racks (PowerCable?.CableNetwork == null) strictly map to PowerFeedIndex = 0 (UNWIRED).
                ComputeBucketRackPowerFeeds(bucket);

                for (int ri = 0; ri < bucket.Racks.Count; ri++)
                {
                    MsrRack12U rack = bucket.Racks[ri];
                    bool rackActive = rack.IsEffectivelyOnline;
                    int rackPowerFeed = bucket.RackPowerFeedIndexByRackId.TryGetValue(rack.ReferenceId, out int pf) ? pf : 0;
                    var structs = rack.RailBoard?.Structures;
                    if (structs == null) continue;

                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;

                        if (unit is IMsrComputeHost compHost)
                        {
                            MsrUnitCapacity cap = compHost.ComputeHostCapacity();
                            bucket.UnitCapByRefId[compHost.HostRefId] = cap;
                            bucket.ManagedServers++;
                            bucket.Fabric.AddManagedServer(new MsrServerAccessInput
                            {
                                UnitRefId = compHost.HostRefId,
                                RackRefId = rack.ReferenceId,
                                PinnedSwitchRefId = bucketSiteCfg != null ? bucketSiteCfg.GetServerAccessPin(compHost.HostRefId) : 0L,
                                DualHomedRequested = bucketSiteCfg != null && bucketSiteCfg.IsServerDualHomed(compHost.HostRefId),
                                IsOnline = rackActive
                            });
                            RegisterComputeHostInBucket(bucket, rack, rackActive, compHost, cap);
                        }
                        else if (unit is IMsrComputeHostContainer container)
                        {
                            _bladeScratch.Clear();
                            container.CollectComputeHosts(_bladeScratch);
                            int seatedCount = _bladeScratch.Count;
                            if (seatedCount > 0)
                            {
                                legacyBladeLanDemand += (unit is MsrBladeChassis4U) ? 4 : container.LanPortDemand;
                                if (rackActive)
                                    bucket.Fabric.PopulatedBladeEnclosureCount++;
                                var encCap = new MsrUnitCapacity
                                {
                                    IdleWatts = MsrHardwareSpecs.BladeChassis4UIdleWatts,
                                    PeakLoadWatts = MsrHardwareSpecs.BladeChassis4UIdleWatts
                                };
                                for (int b = 0; b < seatedCount; b++)
                                {
                                    IMsrComputeHost blade = _bladeScratch[b];
                                    MsrUnitCapacity cap = blade.ComputeHostCapacity();
                                    bucket.UnitCapByRefId[blade.HostRefId] = cap;
                                    encCap.CpuCores += cap.CpuCores;
                                    encCap.CpuMhz += cap.CpuMhz;
                                    if (cap.MaxCpuClockGhz > encCap.MaxCpuClockGhz) encCap.MaxCpuClockGhz = cap.MaxCpuClockGhz;
                                    encCap.RamGb += cap.RamGb;
                                    encCap.GpuCores += cap.GpuCores;
                                    encCap.GpuMhz += cap.GpuMhz;
                                    if (cap.MaxGpuClockGhz > encCap.MaxGpuClockGhz) encCap.MaxGpuClockGhz = cap.MaxGpuClockGhz;
                                    encCap.GpuVramGb += cap.GpuVramGb;
                                    encCap.IdleWatts += cap.IdleWatts;
                                    encCap.PeakLoadWatts += cap.PeakLoadWatts;
                                    encCap.CpuDeltaWatts += cap.CpuDeltaWatts;
                                    encCap.RamDeltaWatts += cap.RamDeltaWatts;
                                    encCap.GpuDeltaWatts += cap.GpuDeltaWatts;
                                    RegisterComputeHostInBucket(bucket, rack, rackActive, blade, cap);
                                }
                                bucket.UnitCapByRefId[unit.ReferenceId] = encCap;
                            }
                            else
                            {
                                bucket.UnitCapByRefId[unit.ReferenceId] = default;
                            }
                        }
                        else if (unit is IMsrStorageHost storHost)
                        {
                            if (storHost is MsrStorageServer storSrv)
                                MsrHypervisorContext.StorageServerByRefId[storSrv.ReferenceId] = storSrv;
                            bucket.StorageFaultDomains[storHost.HostRefId] = new MsrStorageFaultDomain(rack.ReferenceId, rackPowerFeed);
                            MsrUnitCapacity cap = storHost.ComputeHostCapacity();
                            bucket.UnitCapByRefId[storHost.HostRefId] = cap;
                            bucket.ManagedServers++;
                            bucket.Fabric.AddManagedServer(new MsrServerAccessInput
                            {
                                UnitRefId = storHost.HostRefId,
                                RackRefId = rack.ReferenceId,
                                PinnedSwitchRefId = bucketSiteCfg != null ? bucketSiteCfg.GetServerAccessPin(storHost.HostRefId) : 0L,
                                DualHomedRequested = bucketSiteCfg != null && bucketSiteCfg.IsServerDualHomed(storHost.HostRefId),
                                IsOnline = rackActive
                            });
                            string g = MsrServerGroups.SanitizeGroupName(storHost.HostGroupName);
                            if (!string.IsNullOrEmpty(g))
                            {
                                bucket.AllGroupNames.Add(g);
                                if (rackActive)
                                {
                                    if (!bucket.StorageByGroup.TryGetValue(g, out var slist))
                                    {
                                        slist = _storListPool.Count > 0 ? _storListPool.Pop() : new List<IMsrStorageHost>(4);
                                        bucket.StorageByGroup[g] = slist;
                                    }
                                    slist.Add(storHost);
                                    if (MsrHypervisorContext.GetHostMaintenanceState(storHost.HostRefId) == MsrHostMaintenanceState.Active)
                                    {
                                        bucket.StorageTbByGroup[g] = (bucket.StorageTbByGroup.TryGetValue(g, out float tb) ? tb : 0f) + cap.StorageTb;
                                        bucket.StorageIoByGroup[g] = (bucket.StorageIoByGroup.TryGetValue(g, out float io) ? io : 0f) + cap.StorageThroughputGbps;
                                    }
                                }
                            }
                        }
                        else if (unit is MsrAccessSwitch accSw)
                        {
                            MsrUnitCapacity cap = MsrHardwareSpecs.ComputeUnitCapacity(unit);
                            bucket.UnitCapByRefId[unit.ReferenceId] = cap;
                            bucket.Fabric.AddAccessSwitch(new MsrAccessSwitchNode
                            {
                                UnitRefId = accSw.ReferenceId,
                                RackRefId = rack.ReferenceId,
                                PowerFeedIndex = rackPowerFeed,
                                TotalPorts = cap.LanMaxServers,
                                UplinkGbps = cap.LanFabricGbps,
                                IsOnline = rackActive,
                                IsStarterChassis = false
                            });
                            if (rackActive)
                            {
                                bucket.TotalLanMaxServers += cap.LanMaxServers;
                                bucket.TotalLanFabricGbps += cap.LanFabricGbps;
                            }
                        }
                        else if (unit is MsrCoreSwitch coreSw)
                        {
                            MsrUnitCapacity cap = MsrHardwareSpecs.ComputeUnitCapacity(unit);
                            bucket.UnitCapByRefId[unit.ReferenceId] = cap;
                            bucket.Fabric.AddCoreSwitch(new MsrCoreSwitchNode
                            {
                                UnitRefId = coreSw.ReferenceId,
                                RackRefId = rack.ReferenceId,
                                PowerFeedIndex = rackPowerFeed,
                                TrunkPorts = cap.CoreTrunkPorts,
                                BackplaneGbps = cap.CoreBackplaneGbps,
                                IsOnline = rackActive
                            });
                            if (rackActive)
                                bucket.TotalLanFabricGbps += cap.CoreBackplaneGbps;
                        }
                        else if (unit is MsrWanRouter wanRtr)
                        {
                            MsrUnitCapacity cap = MsrHardwareSpecs.ComputeUnitCapacity(unit);
                            bucket.UnitCapByRefId[unit.ReferenceId] = cap;
                            bucket.Fabric.WanRouterCount++;
                            if (rackActive)
                            {
                                bucket.Fabric.OnlineWanRouterCount++;
                                AccumulateUnitWanTiers(wanRtr, MsrWanRouter.ModuleBayCount, ref wanCardT1, ref wanCardT2, ref wanCardT3, ref wanCardT4);
                            }
                        }
                        else if (unit is MsrFirewallAppliance fwApp)
                        {
                            MsrUnitCapacity cap = MsrHardwareSpecs.ComputeUnitCapacity(unit);
                            bucket.UnitCapByRefId[unit.ReferenceId] = cap;

                            // Auto-release Dedicated Firewall binding if its bound contract finished/failed/disappeared
                            if (fwApp.IsDedicated && fwApp.BoundContractId > 0)
                            {
                                MsrActiveContract boundCon = MsrHypervisorContext.FindActiveContract(fwApp.BoundContractId);
                                if (boundCon == null || boundCon.Phase == MsrContractPhase.Completed || boundCon.Phase == MsrContractPhase.Failed)
                                    fwApp.SetDedicatedMode(isDedicated: true, boundContractId: 0);
                            }

                            ComputeFirewallCryptoWeightedOverhead(fwApp, MsrFirewallAppliance.ModuleBayCount, out float avgMult);
                            bool hasMod = cap.FirewallCount > 0;
                            bool fwOnline = rackActive && hasMod;
                            bucket.Fabric.AddFirewall(new MsrFirewallNode
                            {
                                UnitRefId = fwApp.ReferenceId,
                                RackRefId = rack.ReferenceId,
                                PowerFeedIndex = rackPowerFeed,
                                InspectedGbps = cap.FirewallInspectedGbps,
                                MaxVlans = cap.FirewallMaxVlans,
                                MaxTunnels = cap.FirewallMaxTunnels,
                                CryptoOverheadMult = avgMult,
                                BestTier = cap.BestFirewallTier,
                                IsOnline = rackActive,
                                HasInstalledModule = hasMod,
                                IsStarterLegacyModule = false,
                                HasPin = fwApp.HasPin,
                                WirelessEnabled = fwApp.WirelessEnabled,
                                IsDedicated = fwApp.IsDedicated,
                                BoundContractId = fwApp.BoundContractId,
                                WanThrottleScale = 1.0f
                            });

                            // Shared Firewall Appliances participate in site Primary Firewall & Wireless/Tunnel management
                            if (!fwApp.IsDedicated)
                            {
                                if (fwOnline)
                                {
                                    bucket.OnlineFirewallCount++;
                                    if (fwApp.HasPin)
                                        bucket.PinnedOnlineFirewallCount++;
                                    if (fwApp.HasPin && !fwApp.WirelessEnabled)
                                        bucket.HardenedOnlineFirewallCount++;
                                }
                                SelectPreferredPrimaryFirewall(bucket, fwApp, fwOnline);
                            }
                        }
                        else if (unit is MsrNetworkChassis netChassis)
                        {
                            MsrUnitCapacity cap = MsrHardwareSpecs.ComputeUnitCapacity(unit);
                            bucket.UnitCapByRefId[unit.ReferenceId] = cap;
                            bucket.Fabric.StarterChassisCount++;
                            if (rackActive)
                            {
                                bucket.Fabric.OnlineStarterChassisCount++;
                                bucket.TotalLanMaxServers += cap.LanMaxServers;
                                bucket.TotalLanFabricGbps += cap.LanFabricGbps;
                                AccumulateUnitWanTiers(netChassis, MsrNetworkChassis.ModuleBayCount, ref wanCardT1, ref wanCardT2, ref wanCardT3, ref wanCardT4);
                            }

                            if (cap.LanMaxServers > 0)
                            {
                                bucket.Fabric.AddAccessSwitch(new MsrAccessSwitchNode
                                {
                                    UnitRefId = netChassis.ReferenceId,
                                    RackRefId = rack.ReferenceId,
                                    PowerFeedIndex = rackPowerFeed,
                                    TotalPorts = cap.LanMaxServers,
                                    UplinkGbps = cap.LanFabricGbps,
                                    IsOnline = rackActive,
                                    IsStarterChassis = true
                                });
                            }

                            if (netChassis.Slots != null)
                            {
                                for (int s = 0; s < netChassis.Slots.Count; s++)
                                {
                                    if (netChassis.Slots[s]?.Get() is MsrFirewallModuleItem fw && !fw.IsBeingDestroyed)
                                    {
                                        bool fwOnline = rackActive;
                                        var fSpec = MsrHardwareSpecs.GetFirewall(fw.Tier);
                                        bucket.Fabric.AddFirewall(new MsrFirewallNode
                                        {
                                            UnitRefId = fw.ReferenceId,
                                            RackRefId = rack.ReferenceId,
                                            PowerFeedIndex = rackPowerFeed,
                                            InspectedGbps = fSpec.InspectedGbps,
                                            MaxVlans = fSpec.MaxVlans,
                                            MaxTunnels = fSpec.MaxTunnels,
                                            CryptoOverheadMult = fSpec.CryptoOverheadMult,
                                            BestTier = fSpec.Tier,
                                            IsOnline = rackActive,
                                            HasInstalledModule = true,
                                            IsStarterLegacyModule = true,
                                            HasPin = fw.HasPin,
                                            WirelessEnabled = fw.WirelessEnabled,
                                            IsDedicated = false,
                                            BoundContractId = 0,
                                            WanThrottleScale = 1.0f
                                        });
                                        if (fwOnline)
                                        {
                                            bucket.OnlineFirewallCount++;
                                            if (fw.HasPin)
                                                bucket.PinnedOnlineFirewallCount++;
                                            if (fw.HasPin && !fw.WirelessEnabled)
                                                bucket.HardenedOnlineFirewallCount++;
                                        }
                                        SelectPreferredPrimaryFirewall(bucket, fw, fwOnline);
                                    }
                                }
                            }
                        }
                    }
                }

                // Legacy Starter-only sites keep 4U Blade Enclosure's 4-port Starter LAN accounting;
                // Enterprise sites trunk 4U Blade Enclosures directly to the 2U Core Switch (0 Access Switch ports!).
                if (!bucket.Fabric.HasEnterpriseAppliances && legacyBladeLanDemand > 0)
                    bucket.ManagedServers += legacyBladeLanDemand;

                // Layer 1 (Satellite Dishes) -> Layer 2 (Per-Tier WAN Edge Routers)
                MsrSatelliteDishService.EvaluateBucketDishes(bucket, wanCardT1, wanCardT2, wanCardT3, wanCardT4);

                // Layer 5 (Access Switch Auto-Plug + Pinning + Dual-Homed HA)
                bucket.Fabric.Access = MsrNetworkFabricMath.EvaluateAccessSwitching(
                    bucket.Fabric.AccessSwitches,
                    bucket.Fabric.AccessSwitchCount,
                    bucket.Fabric.ServerInputs,
                    bucket.Fabric.ServerCount,
                    bucket.Fabric.ServerAssignments);

                // Layer 4 (Spine-Leaf Core Switch initial topology check; live backplane load finalized after Pass 1C)
                bucket.Fabric.Core = MsrNetworkFabricMath.EvaluateCoreBackbone(
                    bucket.Fabric.CoreSwitches,
                    bucket.Fabric.CoreSwitchCount,
                    bucket.Fabric.Access.EnterpriseAccessCount,
                    bucket.Fabric.OnlineStarterChassisCount,
                    bucket.Fabric.PopulatedBladeEnclosureCount,
                    bucket.Fabric.CountOnlineEnterpriseFirewalls(),
                    crossSwitchAndNorthSouthGbps: 0f);

                // Layer 3 (Shared Firewalls initial security state — Dedicated Enclaves excluded from site air-gap!)
                bucket.Fabric.Firewall = MsrNetworkFabricMath.EvaluateSharedFirewalls(
                    bucket.Fabric.Firewalls,
                    bucket.Fabric.FirewallCount,
                    sharedNorthSouthWanGbps: 0f,
                    sharedEncryptedOrTunnelGbps: 0f);

                bucket.SecurityLevel = bucket.Fabric.Firewall.SharedSecurityLevel;
                bucket.IsBridgedAirGapBroken = bucket.Fabric.Firewall.SharedBridgedAirGapBroken;

                FinalizeBucketQuorumRackDistribution(bucket);
            }

            return all;
        }

        private static void AccumulateUnitWanTiers(
            MsrRackUnit unit, int maxBays,
            ref float t1, ref float t2, ref float t3, ref float t4)
        {
            if (unit?.Slots == null) return;
            int cnt = Math.Min(unit.Slots.Count, maxBays);
            for (int i = 0; i < cnt; i++)
            {
                if (unit.Slots[i]?.Get() is MsrComponentItem comp && comp.Kind == MsrComponentKind.WanModule)
                {
                    var s = MsrHardwareSpecs.GetWan(comp.Tier);
                    if (s.Tier >= 4) t4 += s.BandwidthGbps;
                    else if (s.Tier == 3) t3 += s.BandwidthGbps;
                    else if (s.Tier == 2) t2 += s.BandwidthGbps;
                    else t1 += s.BandwidthGbps;
                }
            }
        }

        private static void ComputeFirewallCryptoWeightedOverhead(MsrRackUnit unit, int maxBays, out float avgMult)
        {
            avgMult = 1.40f;
            if (unit?.Slots == null) return;
            float wSum = 0f, bwSum = 0f;
            int cnt = Math.Min(unit.Slots.Count, maxBays);
            for (int i = 0; i < cnt; i++)
            {
                if (unit.Slots[i]?.Get() is MsrComponentItem comp && comp.Kind == MsrComponentKind.FirewallModule)
                {
                    var s = MsrHardwareSpecs.GetFirewall(comp.Tier);
                    wSum += s.CryptoOverheadMult * s.InspectedGbps;
                    bwSum += s.InspectedGbps;
                }
            }
            if (bwSum > 0.01f)
                avgMult = wSum / bwSum;
        }

        private static void SelectPreferredPrimaryFirewall(MsrNetworkBucket bucket, IMsrFirewallEndpoint cand, bool candOnline)
        {
            if (cand == null) return;
            // Maintain legacy PrimaryFirewall pointer whenever a MsrFirewallModuleItem exists
            if (cand is MsrFirewallModuleItem legacyMod)
            {
                bool prevLegacyOnline = bucket.PrimaryFirewall != null && bucket.PrimaryFirewall.IsFirewallOnline(out _);
                if (bucket.PrimaryFirewall == null ||
                    (candOnline && !prevLegacyOnline) ||
                    (candOnline == prevLegacyOnline && legacyMod.ReferenceId < bucket.PrimaryFirewall.ReferenceId))
                {
                    bucket.PrimaryFirewall = legacyMod;
                }
            }

            // Enterprise Shared MsrFirewallAppliance takes precedence over legacy starter card when online
            IMsrFirewallEndpoint cur = bucket.PrimaryFirewallEndpoint;
            if (cur == null)
            {
                bucket.PrimaryFirewallEndpoint = cand;
                bucket.PrimaryFirewallOnline = candOnline;
                return;
            }
            bool candIsAppliance = cand is MsrFirewallAppliance;
            bool curIsAppliance = cur is MsrFirewallAppliance;
            bool prefer = (candOnline && !bucket.PrimaryFirewallOnline) ||
                          (candOnline == bucket.PrimaryFirewallOnline && candIsAppliance && !curIsAppliance) ||
                          (candOnline == bucket.PrimaryFirewallOnline && candIsAppliance == curIsAppliance && cand.FirewallRefId < cur.FirewallRefId);
            if (prefer)
            {
                bucket.PrimaryFirewallEndpoint = cand;
                bucket.PrimaryFirewallOnline = candOnline;
            }
        }

        private static void ComputeBucketRackPowerFeeds(MsrNetworkBucket bucket)
        {
            bucket.RackPowerFeedIndexByRackId.Clear();
            if (bucket == null || bucket.Racks.Count == 0) return;

            _orderedRacksScratch.Clear();
            for (int i = 0; i < bucket.Racks.Count; i++)
            {
                MsrRack12U r = bucket.Racks[i];
                if (r != null) _orderedRacksScratch.Add(r);
            }

            MsrSiteNetworkConfig siteCfg = bucket.ScopeId > 0L
                ? MsrHypervisorContext.FindSiteNetworkConfig(bucket.ScopeId)
                : null;
            if (_orderedRacksScratch.Count > 1)
            {
                // Insertion sort (zero delegate/closure allocation!) using Site RackOrder -> ascending ReferenceId
                for (int i = 1; i < _orderedRacksScratch.Count; i++)
                {
                    MsrRack12U key = _orderedRacksScratch[i];
                    int keyOrd = siteCfg != null ? siteCfg.GetRackOrderIndex(key.ReferenceId) : -1;
                    int j = i - 1;
                    while (j >= 0)
                    {
                        MsrRack12U prev = _orderedRacksScratch[j];
                        int prevOrd = siteCfg != null ? siteCfg.GetRackOrderIndex(prev.ReferenceId) : -1;
                        bool keyBeforePrev;
                        if (keyOrd >= 0 && prevOrd >= 0)
                            keyBeforePrev = keyOrd < prevOrd;
                        else if (keyOrd >= 0)
                            keyBeforePrev = true;
                        else if (prevOrd >= 0)
                            keyBeforePrev = false;
                        else
                            keyBeforePrev = key.ReferenceId < prev.ReferenceId;
                        if (!keyBeforePrev) break;
                        _orderedRacksScratch[j + 1] = prev;
                        j--;
                    }
                    _orderedRacksScratch[j + 1] = key;
                }
            }

            _powerFeedByNetScratch.Clear();
            int nextFeedIdx = 1;
            for (int i = 0; i < _orderedRacksScratch.Count; i++)
            {
                MsrRack12U r = _orderedRacksScratch[i];
                CableNetwork pwrNet = r.PowerCable != null ? r.PowerCable.CableNetwork : null;
                if (pwrNet == null)
                {
                    bucket.RackPowerFeedIndexByRackId[r.ReferenceId] = 0; // UNWIRED
                }
                else
                {
                    if (!_powerFeedByNetScratch.TryGetValue(pwrNet, out int assigned))
                    {
                        assigned = nextFeedIdx++;
                        _powerFeedByNetScratch[pwrNet] = assigned;
                    }
                    bucket.RackPowerFeedIndexByRackId[r.ReferenceId] = assigned;
                }
            }
        }

        private static void FinalizeBucketQuorumRackDistribution(MsrNetworkBucket bucket)
        {
            foreach (var kv in bucket.TotalRegisteredComputeByGroup)
            {
                string grp = kv.Key;
                int total = kv.Value;
                int distinctRacks = 0;
                int maxInOneRack = 0;
                for (int i = 0; i < _rackHostCountsScratch.Count; i++)
                {
                    RackHostCount rh = _rackHostCountsScratch[i];
                    if (string.Equals(rh.Group, grp, StringComparison.OrdinalIgnoreCase))
                    {
                        distinctRacks++;
                        if (rh.Count > maxInOneRack) maxInOneRack = rh.Count;
                    }
                }
                bucket.DistinctComputeRackCountByGroup[grp] = distinctRacks;
                bucket.MaxComputeHostsInSingleRackByGroup[grp] = maxInOneRack;
                int quorumNeeded = (total / 2) + 1;
                bucket.HasSingleRackQuorumRiskByGroup[grp] = total >= 3 && (distinctRacks < 2 || maxInOneRack > (total - quorumNeeded));
            }
        }

        private static void RegisterComputeHostInBucket(
            MsrNetworkBucket bucket, MsrRack12U rack, bool rackActive, IMsrComputeHost compHost, MsrUnitCapacity cap)
        {
            string g = MsrServerGroups.SanitizeGroupName(compHost.HostGroupName);
            if (string.IsNullOrEmpty(g)) return;

            bucket.AllGroupNames.Add(g);
            bucket.TotalRegisteredComputeByGroup[g] = (bucket.TotalRegisteredComputeByGroup.TryGetValue(g, out int reg) ? reg : 0) + 1;

            bool foundRackEntry = false;
            for (int i = 0; i < _rackHostCountsScratch.Count; i++)
            {
                if (_rackHostCountsScratch[i].RackId == rack.ReferenceId &&
                    string.Equals(_rackHostCountsScratch[i].Group, g, StringComparison.OrdinalIgnoreCase))
                {
                    RackHostCount upd = _rackHostCountsScratch[i];
                    upd.Count++;
                    _rackHostCountsScratch[i] = upd;
                    foundRackEntry = true;
                    break;
                }
            }
            if (!foundRackEntry)
                _rackHostCountsScratch.Add(new RackHostCount { Group = g, RackId = rack.ReferenceId, Count = 1 });

            MsrHostMaintenanceState maintState = MsrHypervisorContext.GetHostMaintenanceState(compHost.HostRefId);
            if (maintState != MsrHostMaintenanceState.Active)
                bucket.PlannedMaintComputeByGroup[g] = (bucket.PlannedMaintComputeByGroup.TryGetValue(g, out int pm) ? pm : 0) + 1;

            if (maintState == MsrHostMaintenanceState.InMaintenance || !rackActive)
                return;

            if (maintState == MsrHostMaintenanceState.Active)
                bucket.OnlineActiveComputeByGroup[g] = (bucket.OnlineActiveComputeByGroup.TryGetValue(g, out int oa) ? oa : 0) + 1;

            if (!bucket.ComputeByGroup.TryGetValue(g, out var list))
            {
                list = _slotListPool.Count > 0 ? _slotListPool.Pop() : new List<MsrComputeHostSlot>(8);
                bucket.ComputeByGroup[g] = list;
            }
            long hostScopeId = bucket.HasPendingBridgeMerge
                ? MsrNetworkBridgeMergeService.ResolveOriginalScopeForRack(rack.ReferenceId, bucket.BridgedEstablishedScopes)
                : bucket.ScopeId;
            int ovcCap = MsrHypervisorContext.GetGroupOvercommitRatio(hostScopeId, g);
            float hostPerf = Mathf.Clamp01(rack.Thermal.PerformanceScale);
            MsrComputeHostSlot slot = _slotPool.Count > 0 ? _slotPool.Pop() : new MsrComputeHostSlot();
            slot.Host = compHost;
            slot.Rack = rack;
            slot.Cap = cap;
            slot.PerformanceScale = hostPerf;
            slot.MaxVcpu = cap.CpuCores * ovcCap;
            slot.FreeCpu = cap.CpuCores * ovcCap;
            slot.TotalCpuMhz = cap.CpuMhz;
            slot.UsedCpuMhz = 0f;
            slot.DeliveredCpuMhz = 0f;
            slot.LiveRamGb = 0f;
            slot.MaxVgpu = cap.GpuCores * ovcCap;
            slot.FreeGpuCores = cap.GpuCores * ovcCap;
            slot.TotalGpuMhz = cap.GpuMhz;
            slot.UsedGpuMhz = 0f;
            slot.DeliveredGpuMhz = 0f;
            slot.FreeRam = cap.RamGb;
            slot.FreeGpuVram = cap.GpuVramGb;
            slot.AssignedVmCount = 0;
            slot.AllocatedCustomerVcpu = 0;
            slot.AllocatedCustomerVgpu = 0;
            slot.HostCpuDelayMs = 0f;
            slot.HostGpuDelayMs = 0f;
            slot.CpuFairShare = 1f;
            slot.GpuFairShare = 1f;
            slot.IsDraining = (maintState == MsrHostMaintenanceState.Draining);
            slot.AffinityRole = MsrHypervisorContext.GetHostAffinityRole(compHost.HostRefId);
            string hDisp = compHost.HostDisplayName;
            slot.HostDisplayName = string.IsNullOrWhiteSpace(hDisp) ? "2U Compute Server" : hDisp;
            string rDisp = rack.FastDisplayName;
            slot.RackDisplayName = string.IsNullOrWhiteSpace(rDisp) ? "12U Server Rack" : rDisp;
            list.Add(slot);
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
