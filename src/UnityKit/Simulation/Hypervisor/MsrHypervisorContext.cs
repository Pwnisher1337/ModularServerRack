using System;
using System.Collections.Generic;
using System.Globalization;
using Assets.Scripts.Networks;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Shared runtime state, group policy maps, R&amp;D worker registries, ID counters,
    /// and Data Cable Network scoping helpers for the live Hypervisor subsystem.
    /// </summary>
    internal static class MsrHypervisorContext
    {
        public const float TickIntervalSeconds = 0.5f;
        public const float NetworkSyncIntervalSeconds = 1.0f;
        public const float FallbackDayLengthSeconds = 1200f;
        public const int MaxHistoryEntries = 14;

        public static readonly System.Random Rng = new System.Random();

        public static long AccountCredits;
        public static readonly MsrPathReputation[] Reputations = CreateDefaultReputations();
        public static readonly List<MsrContractOffer> AvailableOffers = new List<MsrContractOffer>();
        public static readonly List<MsrActiveContract> ActiveContracts = new List<MsrActiveContract>();
        public static readonly List<MsrCompletedLogEntry> RecentHistory = new List<MsrCompletedLogEntry>();

        // Authoritative per-cluster MSR-VE policy store keyed by MakeScopedGroupKey(scopeId, clusterName)
        public static readonly Dictionary<string, MsrVeClusterConfig> ClusterConfigs = new Dictionary<string, MsrVeClusterConfig>(StringComparer.OrdinalIgnoreCase);

        // Authoritative site-wide network & VLAN store keyed by Data Cable Network ScopeId
        public static readonly Dictionary<long, MsrSiteNetworkConfig> SiteNetworkConfigs = new Dictionary<long, MsrSiteNetworkConfig>();
        public static int NextSiteNumber = 1;

        // Runtime rack -> last non-bridged ScopeId map so accidental cable bridges remember original ownership
        public static readonly Dictionary<long, long> LastKnownScopeByRackId = new Dictionary<long, long>();

        // Federated Firewall-to-Firewall inter-site tunnels ordered by CreatedOrder
        public static readonly List<MsrSiteTunnelRecord> SiteTunnels = new List<MsrSiteTunnelRecord>();
        public static int NextTunnelCreatedOrder = 1;

        // Graceful Host Maintenance state keyed by compute host ReferenceId
        public static readonly Dictionary<long, MsrHostMaintenanceRecord> MaintenanceHosts = new Dictionary<long, MsrHostMaintenanceRecord>();
        public static readonly Dictionary<long, MsrHostAffinityRole> HostAffinityByRefId = new Dictionary<long, MsrHostAffinityRole>();

        // Live hosted customer (non-R&D) VM counts per compute host ReferenceId (populated every SimStep, zero alloc)
        public static readonly Dictionary<long, int> HostedLiveCustVmsByRefId = new Dictionary<long, int>();

        // 2.0 s unplanned dead-host HA Quorum failover debounce timer keyed by VmId
        public static readonly Dictionary<int, float> HaDebounceByVmId = new Dictionary<int, float>();

        // Runtime SAN FULL hysteresis tracker keyed by MakeScopedGroupKey(scopeId, groupName)
        public static readonly HashSet<string> GroupSanFullActive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Accumulated write-only SAN Gigabytes keyed by MakeScopedGroupKey(scopeId, groupName) — cleared on 5s wear flush/reset, NOT BeginSimTick
        public static readonly Dictionary<string, float> StorageWrittenGbByScopedGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public static float DiskWearAccumSec;

        // Per-server hardware storage arrays (SARR|), R&D Lab volumes (RVOL|), Stage 2 ZFS replication states (ZREP|), and per-server live load/lookup maps
        public static readonly Dictionary<long, MsrStorageArrayState> StorageArraysByRefId = new Dictionary<long, MsrStorageArrayState>();
        public static readonly Dictionary<string, List<MsrVolumeExtent>> RdVolumeExtentsByGroup = new Dictionary<string, List<MsrVolumeExtent>>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, MsrZpoolReplicationState> ZpoolReplicationStates = new Dictionary<string, MsrZpoolReplicationState>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<long, float> StorageServerLoadByRefId = new Dictionary<long, float>();
        public static readonly Dictionary<long, MsrStorageServer> StorageServerByRefId = new Dictionary<long, MsrStorageServer>();
        public static readonly HashSet<long> SanFullArraysActive = new HashSet<long>();
        public static readonly HashSet<long> RdEvacuatedStorageRefIds = new HashSet<long>();
        public static Dictionary<string, float> PrevTickRdIoByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public static Dictionary<string, float> CurrTickRdIoByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        // Client-side synced live enterprise network fabric traffic telemetry (FTEL|/FUTL|/FDTL|) keyed by ScopeId
        public sealed class MsrSyncedFabricTelemetry
        {
            public float CrossSwitchLanGbps;
            public float NorthSouthSharedWanGbps;
            public float NorthSouthSharedEncryptedGbps;
            public float TransferSharedWanGbps;
            public float TransferSharedEncryptedGbps;
            public float TotalSiteWanTrafficGbps;
            public MsrTieredWanResult TieredWan;
            public readonly Dictionary<long, float> AccessUplinkTrafficBySwitchId = new Dictionary<long, float>(8);
            public readonly Dictionary<long, float> DedicatedFwWanByRefId = new Dictionary<long, float>(4);
            public readonly Dictionary<long, float> DedicatedFwEncByRefId = new Dictionary<long, float>(4);
        }

        public static readonly Dictionary<long, MsrSyncedFabricTelemetry> SyncedFabricTelemetryByScopeId =
            new Dictionary<long, MsrSyncedFabricTelemetry>();

        public static MsrSyncedFabricTelemetry GetOrCreateSyncedFabricTelemetry(long scopeId)
        {
            if (scopeId <= 0L) return null;
            if (!SyncedFabricTelemetryByScopeId.TryGetValue(scopeId, out MsrSyncedFabricTelemetry tel))
            {
                tel = new MsrSyncedFabricTelemetry();
                SyncedFabricTelemetryByScopeId[scopeId] = tel;
            }
            return tel;
        }

        // Live per-unit & per-host telemetry for Console inspection & Rack LoadFactor / IC10 calculation
        public static readonly Dictionary<long, float> UnitLoadByRefId = new Dictionary<long, float>();
        public static readonly Dictionary<long, float> HostLiveCpuMhzByRefId = new Dictionary<long, float>();
        public static readonly Dictionary<long, int> HostAllocatedVcpuByRefId = new Dictionary<long, int>();
        public static readonly Dictionary<long, float> HostLiveGpuMhzByRefId = new Dictionary<long, float>();
        public static readonly Dictionary<long, int> HostAllocatedVgpuByRefId = new Dictionary<long, int>();
        public static readonly Dictionary<long, float> HostCpuDelayMsByRefId = new Dictionary<long, float>();
        public static readonly Dictionary<long, float> HostGpuDelayMsByRefId = new Dictionary<long, float>();
        public static readonly Dictionary<string, float> GroupSanIoDelayMsByKey = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<long, List<MsrVmInstance>> VmsByHostRefId = new Dictionary<long, List<MsrVmInstance>>();
        public static readonly Dictionary<long, float> RackWorstSlaByRefId = new Dictionary<long, float>();
        public static readonly HashSet<long> RackHasSlaIssueByRefId = new HashSet<long>();
        public static double SimClockSeconds;
        public static float MarketRateMultiplier = 1.0f;

        private readonly struct ScopedGroupCacheKey : IEquatable<ScopedGroupCacheKey>
        {
            public readonly long ScopeId;
            public readonly string GroupName;

            public ScopedGroupCacheKey(long scopeId, string groupName)
            {
                ScopeId = scopeId;
                GroupName = groupName;
            }

            public bool Equals(ScopedGroupCacheKey other) =>
                ScopeId == other.ScopeId &&
                string.Equals(GroupName, other.GroupName, StringComparison.OrdinalIgnoreCase);

            public override bool Equals(object obj) => obj is ScopedGroupCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                int h = ScopeId.GetHashCode();
                return (h * 397) ^ StringComparer.OrdinalIgnoreCase.GetHashCode(GroupName);
            }
        }

        private const int MaxScopedKeyCacheEntries = 2048;
        private static readonly Dictionary<ScopedGroupCacheKey, string> _scopedKeyCache =
            new Dictionary<ScopedGroupCacheKey, string>(64);
        private static readonly List<(string oldKey, string newKey, MsrVeClusterConfig cfg)> _rebindCfgScratch =
            new List<(string oldKey, string newKey, MsrVeClusterConfig cfg)>(8);
        private static readonly List<(long oldScope, MsrSiteNetworkConfig cfg)> _rebindSiteScratch =
            new List<(long oldScope, MsrSiteNetworkConfig cfg)>(8);
        private static readonly List<(string oldKey, string newKey, List<MsrVolumeExtent> extents)> _rebindRvolScratch =
            new List<(string oldKey, string newKey, List<MsrVolumeExtent> extents)>(8);
        private static readonly List<(string oldKey, string newKey, MsrZpoolReplicationState st)> _rebindRepScratch =
            new List<(string oldKey, string newKey, MsrZpoolReplicationState st)>(8);

        private static readonly Stack<List<MsrVmInstance>> _vmHostListPool = new Stack<List<MsrVmInstance>>(64);
        private static readonly Stack<List<MsrHypervisorEngine.MsrRdVmEntry>> _rdGroupListPool = new Stack<List<MsrHypervisorEngine.MsrRdVmEntry>>(16);

        // Live ephemeral R&D Worker VMs spawned across R&D Lab Cluster Compute Servers
        public static readonly List<MsrHypervisorEngine.MsrRdVmEntry> RdActiveWorkers = new List<MsrHypervisorEngine.MsrRdVmEntry>(64);
        public static readonly List<MsrHypervisorEngine.MsrRdVmEntry> RdDrainingEntries = new List<MsrHypervisorEngine.MsrRdVmEntry>();
        public static readonly List<MsrHypervisorEngine.MsrRdVmEntry> ActiveRdVms = new List<MsrHypervisorEngine.MsrRdVmEntry>();
        public static readonly Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>> RdVmsByGroup = new Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>>(StringComparer.OrdinalIgnoreCase);

        // Live per-server status LED flags (updated every 0.5 s sim tick, zero allocations)
        public static Dictionary<long, byte> UnitLedFlagsByRefId = new Dictionary<long, byte>();
        public static Dictionary<long, byte> PrevUnitLedFlagsByRefId = new Dictionary<long, byte>();

        public static int NextOfferId = 100;
        public static int NextContractId = 1;
        public static int NextVmId = 1;
        public static int NextOrderId = 1;
        public static int LastOfferRefreshSeed;
        public static readonly HashSet<int> ProcessedPayoutTxIds = new HashSet<int>();
        public static float TickAccumulator;
        public static float OfferRefreshTimer;
        public static float NextTenderArrivalSec;
        public static float NetworkSyncAccumulator;
        public static float WorldLoadGraceRemainingSec;
        public static bool NetworkSyncImmediateRequested;
        public static bool WasRunning;
        public static int StateRevision;
        public static bool HasImportedWorldSimThisLoad;
        public static bool OnboardingDismissed;
        public static string LegacyRdMigrationNotice = string.Empty;

        // Armed when loading a V1/V2 world save so pre-existing rack-mounted groups without an explicit GOVC line keep 4:1
        public static bool PendingLegacyV2GroupOvercommitMigration;

        private static float _lastObservedOrbitalTod = -1f;
        private static float _orbitalTodStallSeconds;

        private static MsrPathReputation[] CreateDefaultReputations()
        {
            var arr = new MsrPathReputation[8];
            for (int i = 0; i < 8; i++)
                arr[i] = new MsrPathReputation { Path = (MsrHostingPathKind)i, Xp = 0, CompletedContracts = 0 };
            return arr;
        }

        public static void BeginWorldLoad()
        {
            HasImportedWorldSimThisLoad = false;
            WorldLoadGraceRemainingSec = 3.0f;
            MsrRackAudioSystem.OnWorldReset();
        }

        public static void MarkWorldSimImported() => HasImportedWorldSimThisLoad = true;

        public static void RequestImmediateNetworkSync() => NetworkSyncImmediateRequested = true;

        public static void SwapUnitLedBuffers()
        {
            var swapLed = PrevUnitLedFlagsByRefId;
            PrevUnitLedFlagsByRefId = UnitLedFlagsByRefId;
            UnitLedFlagsByRefId = swapLed;
        }

        public static void SwapRdIoBuffers()
        {
            var swapRdIo = PrevTickRdIoByGroup;
            PrevTickRdIoByGroup = CurrTickRdIoByGroup;
            CurrTickRdIoByGroup = swapRdIo;
            CurrTickRdIoByGroup.Clear();
        }

        public static void RecordRdGroupIoGbps(string scopedGroupKey, float ioGbps)
        {
            if (string.IsNullOrEmpty(scopedGroupKey) || ioGbps <= 0.001f) return;
            CurrTickRdIoByGroup[scopedGroupKey] = ioGbps;
        }

        public static float GetLastTickRdIoGbps(string scopedGroupKey)
        {
            return !string.IsNullOrEmpty(scopedGroupKey) && PrevTickRdIoByGroup.TryGetValue(scopedGroupKey, out float v) ? v : 0f;
        }

        internal static List<MsrVmInstance> RentVmHostList()
        {
            return _vmHostListPool.Count > 0 ? _vmHostListPool.Pop() : new List<MsrVmInstance>(8);
        }

        private static void ReturnPooledTickLists()
        {
            foreach (var kv in VmsByHostRefId)
            {
                if (kv.Value != null)
                {
                    kv.Value.Clear();
                    _vmHostListPool.Push(kv.Value);
                }
            }
            VmsByHostRefId.Clear();

            foreach (var kv in RdVmsByGroup)
            {
                if (kv.Value != null)
                {
                    kv.Value.Clear();
                    _rdGroupListPool.Push(kv.Value);
                }
            }
            RdVmsByGroup.Clear();
        }

        public static void BeginSimTick(float dt)
        {
            SimClockSeconds += dt;
            MsrGlobalMarketEngine.Tick(dt);
            if (WorldLoadGraceRemainingSec > 0f)
                WorldLoadGraceRemainingSec = Math.Max(0f, WorldLoadGraceRemainingSec - dt);
            UpdateOrbitalClockStall(dt);
            SwapUnitLedBuffers();
            SwapRdIoBuffers();
            UnitLedFlagsByRefId.Clear();
            UnitLoadByRefId.Clear();
            HostLiveCpuMhzByRefId.Clear();
            HostAllocatedVcpuByRefId.Clear();
            HostLiveGpuMhzByRefId.Clear();
            HostAllocatedVgpuByRefId.Clear();
            HostCpuDelayMsByRefId.Clear();
            HostGpuDelayMsByRefId.Clear();
            HostedLiveCustVmsByRefId.Clear();
            GroupSanIoDelayMsByKey.Clear();
            SyncedFabricTelemetryByScopeId.Clear();
            StorageServerLoadByRefId.Clear();
            StorageServerByRefId.Clear();
            ReturnPooledTickLists();
            RackWorstSlaByRefId.Clear();
            RackHasSlaIssueByRefId.Clear();
            ActiveRdVms.Clear();
            for (int i = 0; i < RdActiveWorkers.Count; i++)
                RdActiveWorkers[i].DesiredThisTick = false;
            MsrResearchEngine.BeginTickTelemetry();
        }

        private static void UpdateOrbitalClockStall(float dt)
        {
            if (OrbitalSimulation.IsValid &&
                OrbitalSimulation.GetTimeScale() > 1e-7 &&
                OrbitalSimulation.GetDayLengthSeconds() > 0)
            {
                float rawTod = OrbitalSimulation.TimeOfDay;
                if (!float.IsNaN(rawTod) && !float.IsInfinity(rawTod))
                {
                    if (_lastObservedOrbitalTod >= 0f && Mathf.Abs(rawTod - _lastObservedOrbitalTod) < 1e-6f)
                        _orbitalTodStallSeconds = Mathf.Min(60f, _orbitalTodStallSeconds + Mathf.Max(0f, dt));
                    else
                        _orbitalTodStallSeconds = 0f;

                    _lastObservedOrbitalTod = rawTod;
                    return;
                }
            }

            _orbitalTodStallSeconds = 60f;
        }

        public static float GetNormalizedTimeOfDay01()
        {
            if (OrbitalSimulation.IsValid &&
                OrbitalSimulation.GetTimeScale() > 1e-7 &&
                OrbitalSimulation.GetDayLengthSeconds() > 0 &&
                _orbitalTodStallSeconds < 10f)
            {
                float tod = OrbitalSimulation.TimeOfDay;
                if (!float.IsNaN(tod) && !float.IsInfinity(tod))
                {
                    tod %= 1f;
                    if (tod < 0f) tod += 1f;
                    return tod;
                }
            }

            double fb = (SimClockSeconds / FallbackDayLengthSeconds) % 1.0;
            if (fb < 0.0) fb += 1.0;
            return (float)fb;
        }

        public static void ResetAll()
        {
            ResetStateInternal(preservePrevLedsAndBeacon: false);
            MsrHypervisorNetworkTopology.ResetCache();
            MsrStorageVolumeScheduler.ResetScratchState();
            MsrSatelliteDishService.ResetAll();
            UI.MsrNetworkSnapshot.ClearWallboardCache();
            MsrResearchEngine.ResetAll();
            MsrTradingEngine.ResetAll();
            MsrStoryArcService.ResetWorldProgress();
            StateRevision++;
        }

        internal static void NormalizeExtentShareWeights(List<MsrVolumeExtent> extents)
        {
            if (extents == null || extents.Count == 0) return;
            if (extents.Count == 1)
            {
                extents[0].ShareWeight = 1.0f;
                return;
            }
            float sum = 0f;
            for (int i = 0; i < extents.Count; i++)
                sum += Math.Max(0f, extents[i].ShareWeight);
            if (sum <= 0.0001f)
            {
                float eq = 1.0f / extents.Count;
                for (int i = 0; i < extents.Count; i++)
                    extents[i].ShareWeight = eq;
                return;
            }
            float inv = 1.0f / sum;
            for (int i = 0; i < extents.Count; i++)
                extents[i].ShareWeight = Math.Max(0f, extents[i].ShareWeight) * inv;
        }

        public static void ResetStateInternal(bool preservePrevLedsAndBeacon)
        {
            AccountCredits = 0;
            for (int i = 0; i < Reputations.Length; i++)
            {
                Reputations[i].Xp = 0;
                Reputations[i].CompletedContracts = 0;
            }
            AvailableOffers.Clear();
            ActiveContracts.Clear();
            RecentHistory.Clear();
            ClusterConfigs.Clear();
            SiteNetworkConfigs.Clear();
            _scopedKeyCache.Clear();
            _scopedPoolKeyCache.Clear();
            NextSiteNumber = 1;
            LastKnownScopeByRackId.Clear();
            SiteTunnels.Clear();
            NextTunnelCreatedOrder = 1;
            MaintenanceHosts.Clear();
            HostAffinityByRefId.Clear();
            HostedLiveCustVmsByRefId.Clear();
            HaDebounceByVmId.Clear();
            GroupSanFullActive.Clear();
            StorageWrittenGbByScopedGroup.Clear();
            StorageArraysByRefId.Clear();
            RdVolumeExtentsByGroup.Clear();
            ZpoolReplicationStates.Clear();
            StorageServerLoadByRefId.Clear();
            StorageServerByRefId.Clear();
            SanFullArraysActive.Clear();
            RdEvacuatedStorageRefIds.Clear();
            PrevTickRdIoByGroup.Clear();
            CurrTickRdIoByGroup.Clear();
            DiskWearAccumSec = 0f;
            PendingLegacyV2GroupOvercommitMigration = false;
            UnitLoadByRefId.Clear();
            UnitLedFlagsByRefId.Clear();
            if (!preservePrevLedsAndBeacon)
            {
                PrevUnitLedFlagsByRefId.Clear();
                MsrLocateBeacon.Stop();
                MsrGlobalMarketEngine.Reset();
            }
            HostLiveCpuMhzByRefId.Clear();
            HostAllocatedVcpuByRefId.Clear();
            HostLiveGpuMhzByRefId.Clear();
            HostAllocatedVgpuByRefId.Clear();
            HostCpuDelayMsByRefId.Clear();
            HostGpuDelayMsByRefId.Clear();
            HostedLiveCustVmsByRefId.Clear();
            GroupSanIoDelayMsByKey.Clear();
            SyncedFabricTelemetryByScopeId.Clear();
            StorageServerLoadByRefId.Clear();
            StorageServerByRefId.Clear();
            ReturnPooledTickLists();
            RackWorstSlaByRefId.Clear();
            RackHasSlaIssueByRefId.Clear();
            RdActiveWorkers.Clear();
            RdDrainingEntries.Clear();
            ActiveRdVms.Clear();
            SimClockSeconds = 0.0;
            MarketRateMultiplier = 1.0f;
            NextOfferId = 100;
            NextContractId = 1;
            NextVmId = 1;
            NextOrderId = 1;
            LastOfferRefreshSeed = 0;
            ProcessedPayoutTxIds.Clear();
            TickAccumulator = 0f;
            OfferRefreshTimer = 0f;
            NextTenderArrivalSec = 0f;
            NetworkSyncAccumulator = 0f;
            WorldLoadGraceRemainingSec = 0f;
            NetworkSyncImmediateRequested = false;
            OnboardingDismissed = false;
            LegacyRdMigrationNotice = string.Empty;
            _lastObservedOrbitalTod = -1f;
            _orbitalTodStallSeconds = 0f;
        }

        public static HashSet<string> BuildExcludedOfferTitles(bool includeAvailableOffers)
        {
            var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(ActiveContracts[i].Title))
                    excluded.Add(ActiveContracts[i].Title);
            }
            if (includeAvailableOffers)
            {
                for (int i = 0; i < AvailableOffers.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(AvailableOffers[i].Title))
                        excluded.Add(AvailableOffers[i].Title);
                }
            }
            return excluded;
        }

        public static HashSet<string> CollectActiveDeploymentPrefixes()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                if (!string.IsNullOrEmpty(ActiveContracts[i].VmPrefix))
                    set.Add(ActiveContracts[i].VmPrefix);
            }
            return set;
        }

        public static float ComputeOffboardNoticeSeconds(int tier)
        {
            switch (Mathf.Clamp(tier, 1, 4))
            {
                case 1: return 300f;  // 5 min
                case 2: return 420f;  // 7 min
                case 3: return 540f;  // 9 min
                default: return 720f; // 12 min
            }
        }

        public static float ComputeContractCloneSeconds(MsrActiveContract c)
        {
            return 2.8f + Mathf.Clamp(c != null ? c.Tier : 1, 1, 4) * 0.7f;
        }

        public static MsrActiveContract FindActiveContract(int contractId)
        {
            for (int i = 0; i < ActiveContracts.Count; i++)
                if (ActiveContracts[i].ContractId == contractId) return ActiveContracts[i];
            return null;
        }

        public static float GetRackWorstSlaHealth(long rackRefId)
        {
            return rackRefId != 0L && RackWorstSlaByRefId.TryGetValue(rackRefId, out float sla) ? sla : 100f;
        }

        public static bool HasRackSlaFault(long rackRefId)
        {
            return rackRefId != 0L && RackHasSlaIssueByRefId.Contains(rackRefId);
        }

        public static void RecordRackSlaTelemetry(long rackRefId, float slaHealth, bool hasFault)
        {
            if (rackRefId == 0L) return;
            float clamped = Mathf.Clamp(slaHealth, 0f, 100f);
            if (!RackWorstSlaByRefId.TryGetValue(rackRefId, out float cur) || clamped < cur)
                RackWorstSlaByRefId[rackRefId] = clamped;
            if (hasFault)
                RackHasSlaIssueByRefId.Add(rackRefId);
        }

        public static float GetUnitLoad(long unitRefId)
        {
            return UnitLoadByRefId.TryGetValue(unitRefId, out float v) ? v : 0f;
        }

        public static byte GetUnitLedFlags(long unitRefId)
        {
            return UnitLedFlagsByRefId.TryGetValue(unitRefId, out byte f) ? f : (byte)0;
        }

        public static float GetHostLiveCpuMhz(long computeUnitRefId)
        {
            return HostLiveCpuMhzByRefId.TryGetValue(computeUnitRefId, out float v) ? v : 0f;
        }

        public static int GetHostAllocatedVcpu(long computeUnitRefId)
        {
            return HostAllocatedVcpuByRefId.TryGetValue(computeUnitRefId, out int v) ? v : 0;
        }

        public static float GetHostLiveGpuMhz(long computeUnitRefId)
        {
            return HostLiveGpuMhzByRefId.TryGetValue(computeUnitRefId, out float v) ? v : 0f;
        }

        public static int GetHostAllocatedVgpu(long computeUnitRefId)
        {
            return HostAllocatedVgpuByRefId.TryGetValue(computeUnitRefId, out int v) ? v : 0;
        }

        public static float GetHostCpuDelayMs(long computeUnitRefId)
        {
            return HostCpuDelayMsByRefId.TryGetValue(computeUnitRefId, out float v) ? v : 0f;
        }

        public static float GetHostGpuDelayMs(long computeUnitRefId)
        {
            return HostGpuDelayMsByRefId.TryGetValue(computeUnitRefId, out float v) ? v : 0f;
        }

        public static float GetGroupSanIoDelayMs(long scopeId, string groupName)
        {
            string key = MakeScopedGroupKey(scopeId, groupName);
            return !string.IsNullOrEmpty(key) && GroupSanIoDelayMsByKey.TryGetValue(key, out float v) ? v : 0f;
        }

        public static void RecordSanWrittenGb(long scopeId, string groupName, float writtenGb)
        {
            if (writtenGb <= 0f || string.IsNullOrEmpty(groupName)) return;
            if (MsrDifficultyProfile.EffectiveDiskWearMult <= 0f) return;
            string key = MakeScopedGroupKey(scopeId, groupName);
            if (string.IsNullOrEmpty(key)) return;
            StorageWrittenGbByScopedGroup[key] =
                (StorageWrittenGbByScopedGroup.TryGetValue(key, out float cur) ? cur : 0f) + writtenGb;
        }

        public static MsrStorageArrayState GetOrCreateStorageArray(long storageRefId)
        {
            if (storageRefId == 0L) return null;
            if (!StorageArraysByRefId.TryGetValue(storageRefId, out MsrStorageArrayState arr))
            {
                arr = new MsrStorageArrayState
                {
                    StorageRefId = storageRefId,
                    Mode = MsrRaidMode.Jbod,
                    Health = MsrArrayHealth.Empty
                };
                StorageArraysByRefId[storageRefId] = arr;
            }
            return arr;
        }

        public static MsrStorageArrayState GetStorageArrayState(long storageRefId)
        {
            if (storageRefId == 0L) return null;
            return StorageArraysByRefId.TryGetValue(storageRefId, out MsrStorageArrayState arr) ? arr : null;
        }

        public static bool HasStorageAllocatedVolumes(long storageRefId)
        {
            if (storageRefId == 0L) return false;
            if (StorageArraysByRefId.TryGetValue(storageRefId, out MsrStorageArrayState arr) &&
                (arr.AllocatedTb > 0.01f || arr.ReplicaReservedTb > 0.01f || arr.HostedVolumeCount > 0))
                return true;

            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                for (int e = 0; e < c.VolumeExtents.Count; e++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[e];
                    if (ext.NeedsResync && !c.AwaitingReplicaFailover) continue;
                    if (ext.ReferencesStorage(storageRefId))
                        return true;
                }
                for (int e = 0; e < c.MigrationDestExtents.Count; e++)
                {
                    MsrVolumeExtent ext = c.MigrationDestExtents[e];
                    if (ext.NeedsResync) continue;
                    if (ext.ReferencesStorage(storageRefId))
                        return true;
                }
            }

            foreach (var kv in RdVolumeExtentsByGroup)
            {
                List<MsrVolumeExtent> list = kv.Value;
                if (list == null) continue;
                for (int e = 0; e < list.Count; e++)
                {
                    if (list[e].NeedsResync) continue;
                    if (list[e].ReferencesStorage(storageRefId))
                        return true;
                }
            }
            return false;
        }

        public static List<MsrVmInstance> GetHostedVms(long computeUnitRefId)
        {
            if (VmsByHostRefId.TryGetValue(computeUnitRefId, out var list))
                return list;
            return null;
        }

        public static int GetHostedLiveCustVms(long computeUnitRefId)
        {
            return HostedLiveCustVmsByRefId.TryGetValue(computeUnitRefId, out int count) ? count : 0;
        }

        public static List<MsrHypervisorEngine.MsrRdVmEntry> GetRdVmsForSnapshot(MsrNetworkSnapshot snap)
        {
            var result = new List<MsrHypervisorEngine.MsrRdVmEntry>();
            if (snap == null || ActiveRdVms.Count == 0) return result;
            var rackIds = new HashSet<long>();
            for (int i = 0; i < snap.Racks.Count; i++)
                rackIds.Add(snap.Racks[i].ReferenceId);
            for (int i = 0; i < ActiveRdVms.Count; i++)
                if (rackIds.Contains(ActiveRdVms[i].HostRackRefId))
                    result.Add(ActiveRdVms[i]);
            return result;
        }

        public static void RegisterRdVm(MsrHypervisorEngine.MsrRdVmEntry entry)
        {
            ActiveRdVms.Add(entry);

            string grpKey = !string.IsNullOrEmpty(entry.ScopedGroupKey)
                ? entry.ScopedGroupKey
                : MakeScopedGroupKey(entry.ScopeId, entry.GroupName);
            if (!string.IsNullOrEmpty(grpKey))
            {
                if (!RdVmsByGroup.TryGetValue(grpKey, out var gList))
                {
                    gList = _rdGroupListPool.Count > 0 ? _rdGroupListPool.Pop() : new List<MsrHypervisorEngine.MsrRdVmEntry>(4);
                    RdVmsByGroup[grpKey] = gList;
                }
                gList.Add(entry);
            }

            if (entry.Vm.HostComputeRefId != 0L)
            {
                if (!VmsByHostRefId.TryGetValue(entry.Vm.HostComputeRefId, out var hostList))
                {
                    hostList = RentVmHostList();
                    VmsByHostRefId[entry.Vm.HostComputeRefId] = hostList;
                }
                hostList.Add(entry.Vm);
            }
        }

        public static int GetReputationRank(MsrHostingPathKind path)
        {
            int idx = (int)path;
            return (idx >= 0 && idx < Reputations.Length) ? Reputations[idx].Rank : 1;
        }

        public static int GetHighestRank()
        {
            int best = 1;
            for (int i = 0; i < Reputations.Length; i++)
                if (Reputations[i].Rank > best) best = Reputations[i].Rank;
            return best;
        }

        public static List<MsrActiveContract> GetContractsForSnapshot(MsrNetworkSnapshot snap)
        {
            var result = new List<MsrActiveContract>();
            if (snap == null) return result;

            var groupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < snap.Groups.Count; i++)
                groupNames.Add(snap.Groups[i].GroupName);

            var rackIds = new HashSet<long>();
            for (int i = 0; i < snap.Racks.Count; i++)
                rackIds.Add(snap.Racks[i].ReferenceId);

            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                bool match;
                if (c.AnchorRackRefId != 0L && DoesActiveRackExist(c.AnchorRackRefId))
                {
                    match = rackIds.Contains(c.AnchorRackRefId);
                }
                else
                {
                    match =
                        (!string.IsNullOrEmpty(c.GroupName) && groupNames.Contains(c.GroupName)) ||
                        (!string.IsNullOrEmpty(c.MigratingToGroup) && groupNames.Contains(c.MigratingToGroup));
                }
                if (match)
                    result.Add(c);
            }
            return result;
        }

        public static long GetNetworkScopeId(CableNetwork dataNet, MsrRack12U fallbackRack = null)
        {
            if (dataNet != null)
            {
                long minId = long.MaxValue;
                foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
                {
                    if (r != null && !r.IsBeingDestroyed && !r.IsCursor && r.DataCableNetwork == dataNet && r.ReferenceId > 0L)
                    {
                        if (r.ReferenceId < minId) minId = r.ReferenceId;
                    }
                }
                if (minId == long.MaxValue && dataNet.DataDeviceList != null)
                {
                    var list = dataNet.DataDeviceList;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i] is MsrRack12U r && r != null && !r.IsBeingDestroyed && !r.IsCursor && r.ReferenceId > 0L && r.ReferenceId < minId)
                            minId = r.ReferenceId;
                    }
                }
                if (minId != long.MaxValue)
                    return minId;
            }
            if (fallbackRack != null && !fallbackRack.IsBeingDestroyed && !fallbackRack.IsCursor && fallbackRack.ReferenceId > 0L)
                return fallbackRack.ReferenceId;
            return 0L;
        }

        public static long GetNetworkScopeId(MsrRack12U anchorRack)
        {
            if (anchorRack == null || anchorRack.IsBeingDestroyed || anchorRack.IsCursor) return 0L;
            return GetNetworkScopeId(anchorRack.DataCableNetwork, anchorRack);
        }

        public static long GetNetworkScopeId(MsrNetworkSnapshot snap)
        {
            if (snap == null || snap.Racks.Count == 0) return 0L;
            long minId = long.MaxValue;
            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRack12U r = snap.Racks[i].RackRef;
                if (r != null && r.DataCableNetwork != null)
                    return GetNetworkScopeId(r.DataCableNetwork, r);
                long rid = snap.Racks[i].ReferenceId;
                if (rid > 0L && rid < minId) minId = rid;
            }
            return minId != long.MaxValue ? minId : 0L;
        }

        public static string MakeScopedGroupKey(long scopeId, string groupName)
        {
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            if (scopeId <= 0L) return clean;

            var cacheKey = new ScopedGroupCacheKey(scopeId, clean);
            if (_scopedKeyCache.TryGetValue(cacheKey, out string cached))
                return cached;

            string built = "#" + scopeId.ToString(CultureInfo.InvariantCulture) + ":" + clean;
            if (_scopedKeyCache.Count < MaxScopedKeyCacheEntries)
                _scopedKeyCache[cacheKey] = built;
            return built;
        }

        /// <summary>
        /// Zero-allocation fast path extracting the leading positive ScopeId from a scoped key ("#&lt;scopeId&gt;:&lt;group&gt;").
        /// Returns false for unscoped/legacy keys or malformed strings without allocating any substrings.
        /// </summary>
        public static bool TryExtractScopeIdFromKey(string rawKey, out long scopeId)
        {
            scopeId = 0L;
            if (string.IsNullOrEmpty(rawKey)) return false;

            int start = 0;
            int len = rawKey.Length;
            while (start < len && char.IsWhiteSpace(rawKey[start])) start++;
            if (start + 2 >= len || rawKey[start] != '#') return false;

            int pos = start + 1;
            long acc = 0L;
            int digits = 0;
            while (pos < len)
            {
                char c = rawKey[pos];
                if (c == ':')
                {
                    if (digits == 0 || acc <= 0L || pos + 1 >= len)
                        return false;
                    scopeId = acc;
                    return true;
                }
                if (c < '0' || c > '9')
                    return false;
                int d = c - '0';
                if (acc > (long.MaxValue - d) / 10L)
                    return false;
                acc = acc * 10L + d;
                digits++;
                pos++;
            }
            return false;
        }

        public static bool TryParseScopedGroupKey(string rawKey, out long scopeId, out string cleanGroupName)
        {
            scopeId = 0L;
            cleanGroupName = string.Empty;
            if (string.IsNullOrWhiteSpace(rawKey)) return false;

            int start = 0;
            int end = rawKey.Length - 1;
            while (start <= end && char.IsWhiteSpace(rawKey[start])) start++;
            while (end >= start && char.IsWhiteSpace(rawKey[end])) end--;
            if (start > end) return false;

            if (end - start >= 2 && rawKey[start] == '#')
            {
                int pos = start + 1;
                long acc = 0L;
                int digits = 0;
                bool validDigits = true;
                while (pos <= end && rawKey[pos] != ':')
                {
                    char c = rawKey[pos];
                    if (c < '0' || c > '9')
                    {
                        validDigits = false;
                        break;
                    }
                    int d = c - '0';
                    if (acc > (long.MaxValue - d) / 10L)
                    {
                        validDigits = false;
                        break;
                    }
                    acc = acc * 10L + d;
                    digits++;
                    pos++;
                }

                if (validDigits && digits > 0 && acc > 0L && pos < end && rawKey[pos] == ':')
                {
                    cleanGroupName = MsrServerGroups.SanitizeGroupName(rawKey.Substring(pos + 1, end - pos));
                    if (string.IsNullOrEmpty(cleanGroupName)) return false;
                    scopeId = acc;
                    return true;
                }
            }

            string trimmed = (start == 0 && end == rawKey.Length - 1)
                ? rawKey
                : rawKey.Substring(start, end - start + 1);
            cleanGroupName = MsrServerGroups.SanitizeGroupName(trimmed);
            return !string.IsNullOrEmpty(cleanGroupName);
        }

        public static List<long> CollectActiveNetworkScopeIdsWithGroup(long excludeScopeId, string cleanGroupName)
        {
            var result = new List<long>();
            if (string.IsNullOrEmpty(cleanGroupName)) return result;
            var seen = new HashSet<long>();
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                long scopeId = GetNetworkScopeId(rack.DataCableNetwork, rack);
                if (scopeId <= 0L || scopeId == excludeScopeId) continue;
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                    if (unit is IMsrComputeHostContainer container)
                    {
                        var blades = new List<IMsrComputeHost>(8);
                        container.CollectComputeHosts(blades);
                        bool matched = false;
                        for (int b = 0; b < blades.Count; b++)
                        {
                            if (string.Equals(MsrServerGroups.SanitizeGroupName(blades[b].HostGroupName), cleanGroupName, StringComparison.OrdinalIgnoreCase))
                            {
                                matched = true;
                                break;
                            }
                        }
                        if (matched)
                        {
                            if (seen.Add(scopeId)) result.Add(scopeId);
                            break;
                        }
                    }
                    else if (MsrServerGroups.CanBelongToGroup(unit) &&
                        string.Equals(MsrServerGroups.SanitizeGroupName(unit.GroupName), cleanGroupName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (seen.Add(scopeId)) result.Add(scopeId);
                        break;
                    }
                }
            }
            return result;
        }

        public static bool DoesActiveRackExist(long refId)
        {
            if (refId == 0L) return false;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r != null && !r.IsBeingDestroyed && !r.IsCursor && r.ReferenceId == refId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Automatically rebinds any #&lt;memberRackRefId&gt;:&lt;GroupName&gt; policy keys onto the resolved ScopeId
        /// whenever separate Data Cable Networks are bridged or a lower-ReferenceId rack joins the fabric.
        /// </summary>
        public static void RebindBridgedNetworkPolicies(long resolvedScopeId, HashSet<long> memberRackIds)
        {
            if (resolvedScopeId <= 0L || memberRackIds == null || memberRackIds.Count <= 1)
                return;

            bool changed = false;

            _rebindCfgScratch.Clear();
            foreach (var kv in ClusterConfigs)
            {
                if (TryExtractScopeIdFromKey(kv.Key, out long ks) &&
                    ks > 0L && ks != resolvedScopeId && memberRackIds.Contains(ks) &&
                    TryParseScopedGroupKey(kv.Key, out _, out string grp))
                {
                    string newKey = MakeScopedGroupKey(resolvedScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        _rebindCfgScratch.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < _rebindCfgScratch.Count; i++)
            {
                var move = _rebindCfgScratch[i];
                ClusterConfigs.Remove(move.oldKey);
                if (ClusterConfigs.TryGetValue(move.newKey, out MsrVeClusterConfig existingCfg))
                    MergeClusterConfigsStrict(existingCfg, move.cfg);
                else
                    ClusterConfigs[move.newKey] = move.cfg;
                changed = true;
            }
            _rebindCfgScratch.Clear();

            _rebindSiteScratch.Clear();
            foreach (var kv in SiteNetworkConfigs)
            {
                if (kv.Key > 0L && kv.Key != resolvedScopeId && memberRackIds.Contains(kv.Key))
                    _rebindSiteScratch.Add((kv.Key, kv.Value));
            }
            for (int i = 0; i < _rebindSiteScratch.Count; i++)
            {
                var move = _rebindSiteScratch[i];
                SiteNetworkConfigs.Remove(move.oldScope);
                if (SiteNetworkConfigs.TryGetValue(resolvedScopeId, out MsrSiteNetworkConfig dstSite))
                    MergeSiteNetworkConfigs(dstSite, move.cfg);
                else
                    SiteNetworkConfigs[resolvedScopeId] = move.cfg;
                changed = true;
            }
            _rebindSiteScratch.Clear();

            _rebindRvolScratch.Clear();
            foreach (var kv in RdVolumeExtentsByGroup)
            {
                if (TryExtractScopeIdFromKey(kv.Key, out long ks) &&
                    ks > 0L && ks != resolvedScopeId && memberRackIds.Contains(ks) &&
                    TryParseScopedGroupKey(kv.Key, out _, out string grp))
                {
                    string newKey = MakeScopedGroupKey(resolvedScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        _rebindRvolScratch.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < _rebindRvolScratch.Count; i++)
            {
                var move = _rebindRvolScratch[i];
                RdVolumeExtentsByGroup.Remove(move.oldKey);
                if (RdVolumeExtentsByGroup.TryGetValue(move.newKey, out List<MsrVolumeExtent> existingList))
                {
                    if (move.extents != null)
                    {
                        existingList.AddRange(move.extents);
                        NormalizeExtentShareWeights(existingList);
                    }
                }
                else
                {
                    RdVolumeExtentsByGroup[move.newKey] = move.extents;
                }
                changed = true;
            }
            _rebindRvolScratch.Clear();

            if (ZpoolReplicationStates.Count > 0)
            {
                _rebindRepScratch.Clear();
                foreach (var kv in ZpoolReplicationStates)
                {
                    if (kv.Value != null && kv.Value.ScopeId > 0L && kv.Value.ScopeId != resolvedScopeId &&
                        memberRackIds.Contains(kv.Value.ScopeId))
                    {
                        string nk = MakeScopedPoolKey(resolvedScopeId, kv.Value.GroupName, kv.Value.PrimaryPoolName);
                        if (!string.IsNullOrEmpty(nk) && !string.Equals(kv.Key, nk, StringComparison.OrdinalIgnoreCase))
                            _rebindRepScratch.Add((kv.Key, nk, kv.Value));
                    }
                }
                for (int i = 0; i < _rebindRepScratch.Count; i++)
                {
                    var move = _rebindRepScratch[i];
                    ZpoolReplicationStates.Remove(move.oldKey);
                    move.st.ScopeId = resolvedScopeId;
                    if (!ZpoolReplicationStates.ContainsKey(move.newKey))
                        ZpoolReplicationStates[move.newKey] = move.st;
                    changed = true;
                }
                _rebindRepScratch.Clear();
            }

            if (changed) StateRevision++;
        }

        private static void MergeSiteNetworkConfigs(MsrSiteNetworkConfig dst, MsrSiteNetworkConfig src)
        {
            if (dst == null || src == null) return;
            if (src.SiteNumber > 0 && (dst.SiteNumber <= 0 || src.SiteNumber < dst.SiteNumber))
                dst.SiteNumber = src.SiteNumber;
            if (string.IsNullOrWhiteSpace(dst.CustomSiteName) && !string.IsNullOrWhiteSpace(src.CustomSiteName))
                dst.CustomSiteName = src.CustomSiteName;
            for (int i = 0; i < src.Vlans.Count; i++)
            {
                MsrVlanConfig sv = src.Vlans[i];
                if (sv == null || sv.IsDefault) continue;
                if (dst.FindVlan(sv.VlanId) == null)
                    dst.UpsertVlan(sv.VlanId, sv.Name, sv.RoutingMode, sv.TenancyMode, sv.WanQosCapPct);
            }
            dst.AppendRackOrder(src.RackOrder);
            dst.MergeAccessTopologyPrefsFrom(src);
            dst.AppendIgnoredSatelliteDishes(src.IgnoredSatelliteDishRefIds);
            if (src.AlmanacExpiresAtCalendarSec > dst.AlmanacExpiresAtCalendarSec)
                dst.AlmanacExpiresAtCalendarSec = src.AlmanacExpiresAtCalendarSec;
        }

        internal static void MergeClusterConfigsStrict(MsrVeClusterConfig dst, MsrVeClusterConfig src)
        {
            if (dst == null || src == null) return;
            dst.OvercommitRatio = Math.Min(NormalizeOvercommitRatio(dst.OvercommitRatio), NormalizeOvercommitRatio(src.OvercommitRatio));
            dst.SanThinRatio = Math.Min(NormalizeSanThinRatio(dst.SanThinRatio), NormalizeSanThinRatio(src.SanThinRatio));
            if (dst.Role == MsrClusterRole.Production || src.Role == MsrClusterRole.Production)
                dst.Role = MsrClusterRole.Production;
            if (dst.ColorIndex < 0 && src.ColorIndex >= 0)
                dst.ColorIndex = NormalizeClusterColorIndex(src.ColorIndex);
            if (string.IsNullOrEmpty(dst.RdPreferredPool) && !string.IsNullOrEmpty(src.RdPreferredPool))
                dst.RdPreferredPool = MsrStorageArrayMath.NormalizePreferredPoolStored(src.RdPreferredPool);
            if (dst.DefaultPoolRedundancyMode == MsrStoragePoolRedundancyMode.SingleHostOpenZfs &&
                src.DefaultPoolRedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                dst.DefaultPoolRedundancyMode = src.DefaultPoolRedundancyMode;

            // Step 1: Upsert missing custom pools into dst first (respecting MaxStoragePoolsPerCluster) BEFORE linking replication targets
            for (int i = 0; i < src.StoragePools.Count; i++)
            {
                MsrStoragePoolConfig sp = src.StoragePools[i];
                if (sp != null && !string.IsNullOrEmpty(sp.PoolName) && dst.FindStoragePool(sp.PoolName) == null)
                {
                    MsrStoragePoolConfig added = dst.UpsertStoragePool(sp.PoolName, sp.Policy, sp.VdevMode);
                    if (added != null)
                        added.RedundancyMode = sp.RedundancyMode;
                }
            }

            // Step 2: Copy Default pool replication target only if target exists in dst and creates no cycle/chain
            if (string.IsNullOrEmpty(dst.DefaultPoolReplicaTarget) && !string.IsNullOrEmpty(src.DefaultPoolReplicaTarget))
            {
                string tgtKey = MsrStorageArrayMath.SanitizePoolName(src.DefaultPoolReplicaTarget);
                bool targetExists = string.IsNullOrEmpty(tgtKey) || dst.FindStoragePool(tgtKey) != null;
                if (targetExists &&
                    MsrStorageHaMirrorMath.ValidateReplicationPair(
                        string.Empty, tgtKey, dst.HasOutboundReplication(tgtKey), dst.IsPoolReplicaTarget(string.Empty), out _))
                {
                    dst.DefaultPoolReplicaTarget = src.DefaultPoolReplicaTarget;
                    dst.DefaultPoolSnapshotRpoSeconds = MsrVeClusterConfig.NormalizeSnapshotRpoSeconds(src.DefaultPoolSnapshotRpoSeconds);
                    dst.DefaultPoolAutoFailover = src.DefaultPoolAutoFailover;
                }
            }

            // Step 3: Copy per-pool replication targets from src only if target exists in dst and creates no cycle/chain
            for (int i = 0; i < src.StoragePools.Count; i++)
            {
                MsrStoragePoolConfig sp = src.StoragePools[i];
                if (sp == null || string.IsNullOrEmpty(sp.PoolName) || string.IsNullOrEmpty(sp.ReplicaTargetPoolName)) continue;
                MsrStoragePoolConfig dstSp = dst.FindStoragePool(sp.PoolName);
                if (dstSp == null || !string.IsNullOrEmpty(dstSp.ReplicaTargetPoolName)) continue;
                string pk = MsrStorageArrayMath.SanitizePoolName(dstSp.PoolName);
                string tgtKey = MsrStorageArrayMath.SanitizePoolName(sp.ReplicaTargetPoolName);
                bool targetExists = string.IsNullOrEmpty(tgtKey) || dst.FindStoragePool(tgtKey) != null;
                if (targetExists &&
                    MsrStorageHaMirrorMath.ValidateReplicationPair(
                        pk, tgtKey, dst.HasOutboundReplication(tgtKey), dst.IsPoolReplicaTarget(pk), out _))
                {
                    dstSp.ReplicaTargetPoolName = sp.ReplicaTargetPoolName;
                    dstSp.SnapshotRpoSeconds = MsrVeClusterConfig.NormalizeSnapshotRpoSeconds(sp.SnapshotRpoSeconds);
                    dstSp.AutoFailoverEnabled = sp.AutoFailoverEnabled;
                }
            }
        }

        private static MsrVeClusterConfig CloneClusterConfig(MsrVeClusterConfig src)
        {
            var copy = new MsrVeClusterConfig
            {
                OvercommitRatio = NormalizeOvercommitRatio(src.OvercommitRatio),
                PlacementPolicy = src.PlacementPolicy,
                DefaultStoragePolicy = MsrPlacementPolicy.Balanced,
                DefaultPoolVdevMode = src.DefaultPoolVdevMode,
                DefaultPoolRedundancyMode = src.DefaultPoolRedundancyMode,
                DefaultPoolReplicaTarget = src.DefaultPoolReplicaTarget ?? string.Empty,
                DefaultPoolSnapshotRpoSeconds = MsrVeClusterConfig.NormalizeSnapshotRpoSeconds(src.DefaultPoolSnapshotRpoSeconds),
                DefaultPoolAutoFailover = src.DefaultPoolAutoFailover,
                RdPreferredPool = MsrStorageArrayMath.NormalizePreferredPoolStored(src.RdPreferredPool),
                SanThinRatio = NormalizeSanThinRatio(src.SanThinRatio),
                HaPolicy = src.HaPolicy,
                DrsMode = src.DrsMode,
                Role = src.Role,
                ColorIndex = NormalizeClusterColorIndex(src.ColorIndex),
                DrsCooldownRemainingSec = src.DrsCooldownRemainingSec
            };
            for (int i = 0; i < src.StoragePools.Count; i++)
            {
                MsrStoragePoolConfig sp = src.StoragePools[i];
                if (sp != null && !string.IsNullOrEmpty(sp.PoolName))
                {
                    MsrStoragePoolConfig cloned = copy.UpsertStoragePool(sp.PoolName, sp.Policy, sp.VdevMode);
                    if (cloned != null)
                    {
                        cloned.RedundancyMode = sp.RedundancyMode;
                        cloned.ReplicaTargetPoolName = sp.ReplicaTargetPoolName ?? string.Empty;
                        cloned.SnapshotRpoSeconds = MsrVeClusterConfig.NormalizeSnapshotRpoSeconds(sp.SnapshotRpoSeconds);
                        cloned.AutoFailoverEnabled = sp.AutoFailoverEnabled;
                    }
                }
            }
            return copy;
        }

        public static void OnRackDestroying(MsrRack12U dyingRack)
        {
            if (dyingRack == null || dyingRack.IsCursor || dyingRack.ReferenceId <= 0L) return;

            long nextScopeId = 0L;
            if (dyingRack.DataCableNetwork != null)
            {
                long minId = long.MaxValue;
                foreach (MsrRack12U other in MsrRack12U.ActiveRacks)
                {
                    if (other != null && other != dyingRack && !other.IsBeingDestroyed && !other.IsCursor &&
                        other.DataCableNetwork == dyingRack.DataCableNetwork && other.ReferenceId > 0L && other.ReferenceId < minId)
                    {
                        minId = other.ReferenceId;
                    }
                }
                if (minId != long.MaxValue)
                    nextScopeId = minId;
            }
            if (nextScopeId <= 0L) return;

            bool changed = false;
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                if (ActiveContracts[i].AnchorRackRefId == dyingRack.ReferenceId)
                {
                    ActiveContracts[i].AnchorRackRefId = nextScopeId;
                    changed = true;
                }
                if (ActiveContracts[i].MigratingToScopeId == dyingRack.ReferenceId)
                {
                    ActiveContracts[i].MigratingToScopeId = nextScopeId;
                    changed = true;
                }
            }

            var cfgToMove = new List<(string oldKey, string newKey, MsrVeClusterConfig cfg)>();
            foreach (var kv in ClusterConfigs)
            {
                if (TryParseScopedGroupKey(kv.Key, out long ks, out string grp) && ks == dyingRack.ReferenceId)
                {
                    string newKey = MakeScopedGroupKey(nextScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        cfgToMove.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < cfgToMove.Count; i++)
            {
                ClusterConfigs.Remove(cfgToMove[i].oldKey);
                if (ClusterConfigs.TryGetValue(cfgToMove[i].newKey, out MsrVeClusterConfig existingCfg))
                    MergeClusterConfigsStrict(existingCfg, cfgToMove[i].cfg);
                else
                    ClusterConfigs[cfgToMove[i].newKey] = cfgToMove[i].cfg;
                changed = true;
            }

            var rvolToMove = new List<(string oldKey, string newKey, List<MsrVolumeExtent> extents)>();
            foreach (var kv in RdVolumeExtentsByGroup)
            {
                if (TryParseScopedGroupKey(kv.Key, out long ks, out string grp) && ks == dyingRack.ReferenceId)
                {
                    string newKey = MakeScopedGroupKey(nextScopeId, grp);
                    if (!string.IsNullOrEmpty(newKey) && !string.Equals(kv.Key, newKey, StringComparison.OrdinalIgnoreCase))
                        rvolToMove.Add((kv.Key, newKey, kv.Value));
                }
            }
            for (int i = 0; i < rvolToMove.Count; i++)
            {
                RdVolumeExtentsByGroup.Remove(rvolToMove[i].oldKey);
                if (rvolToMove[i].extents == null || rvolToMove[i].extents.Count == 0) continue;
                if (RdVolumeExtentsByGroup.TryGetValue(rvolToMove[i].newKey, out List<MsrVolumeExtent> existingRvol))
                {
                    existingRvol.AddRange(rvolToMove[i].extents);
                    NormalizeExtentShareWeights(existingRvol);
                }
                else
                {
                    RdVolumeExtentsByGroup[rvolToMove[i].newKey] = rvolToMove[i].extents;
                }
                changed = true;
            }

            if (SiteNetworkConfigs.TryGetValue(dyingRack.ReferenceId, out MsrSiteNetworkConfig dyingSite))
            {
                SiteNetworkConfigs.Remove(dyingRack.ReferenceId);
                if (SiteNetworkConfigs.TryGetValue(nextScopeId, out MsrSiteNetworkConfig targetSite))
                    MergeSiteNetworkConfigs(targetSite, dyingSite);
                else
                    SiteNetworkConfigs[nextScopeId] = dyingSite;
                changed = true;
            }

            if (ZpoolReplicationStates.Count > 0)
            {
                var repToMove = new List<(string oldKey, string newKey, MsrZpoolReplicationState st)>();
                foreach (var kv in ZpoolReplicationStates)
                {
                    if (kv.Value != null && kv.Value.ScopeId == dyingRack.ReferenceId)
                    {
                        string nk = MakeScopedPoolKey(nextScopeId, kv.Value.GroupName, kv.Value.PrimaryPoolName);
                        if (!string.IsNullOrEmpty(nk))
                            repToMove.Add((kv.Key, nk, kv.Value));
                    }
                }
                for (int i = 0; i < repToMove.Count; i++)
                {
                    ZpoolReplicationStates.Remove(repToMove[i].oldKey);
                    repToMove[i].st.ScopeId = nextScopeId;
                    if (!ZpoolReplicationStates.ContainsKey(repToMove[i].newKey))
                        ZpoolReplicationStates[repToMove[i].newKey] = repToMove[i].st;
                    changed = true;
                }
            }

            // Update cached LastBuckets scope immediately so child MsrStorageServer.OnDestroy() firing on the next line resolves nextScopeId!
            var lastBuckets = MsrHypervisorNetworkTopology.LastBuckets;
            if (lastBuckets != null)
            {
                for (int bi = 0; bi < lastBuckets.Count; bi++)
                {
                    if (lastBuckets[bi] != null && lastBuckets[bi].ScopeId == dyingRack.ReferenceId)
                        lastBuckets[bi].ScopeId = nextScopeId;
                }
            }

            if (changed) StateRevision++;
        }

        public static void OnGroupRenamed(long scopeId, HashSet<long> networkRackIds, string oldName, string newName)
        {
            string cleanOld = MsrServerGroups.SanitizeGroupName(oldName);
            string cleanNew = MsrServerGroups.SanitizeGroupName(newName);
            if (string.IsNullOrEmpty(cleanOld) || string.IsNullOrEmpty(cleanNew)) return;
            bool changed = false;
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                bool onRenamedNetwork = networkRackIds == null || c.AnchorRackRefId == 0L || networkRackIds.Contains(c.AnchorRackRefId);
                if (onRenamedNetwork && string.Equals(c.GroupName, cleanOld, StringComparison.OrdinalIgnoreCase))
                {
                    c.GroupName = cleanNew;
                    changed = true;
                }
                bool migTargetsRenamedNetwork = !string.IsNullOrEmpty(c.MigratingToGroup) &&
                    string.Equals(c.MigratingToGroup, cleanOld, StringComparison.OrdinalIgnoreCase) &&
                    ((c.MigratingToScopeId == 0L && onRenamedNetwork) ||
                     (scopeId > 0L && c.MigratingToScopeId == scopeId) ||
                     (networkRackIds != null && c.MigratingToScopeId > 0L && networkRackIds.Contains(c.MigratingToScopeId)));
                if (migTargetsRenamedNetwork)
                {
                    c.MigratingToGroup = cleanNew;
                    changed = true;
                }
            }

            string oldScoped = MakeScopedGroupKey(scopeId, cleanOld);
            string newScoped = MakeScopedGroupKey(scopeId, cleanNew);
            if (ClusterConfigs.TryGetValue(oldScoped, out MsrVeClusterConfig movedCfg))
            {
                ClusterConfigs.Remove(oldScoped);
                ClusterConfigs[newScoped] = movedCfg;
                changed = true;
            }
            string legacyOld = MakeScopedGroupKey(0L, cleanOld);
            if (scopeId > 0L && ClusterConfigs.TryGetValue(legacyOld, out MsrVeClusterConfig legacyCfg))
            {
                ClusterConfigs.Remove(legacyOld);
                ClusterConfigs[newScoped] = legacyCfg;
                var otherScopes = CollectActiveNetworkScopeIdsWithGroup(scopeId, cleanOld);
                for (int i = 0; i < otherScopes.Count; i++)
                {
                    string ok = MakeScopedGroupKey(otherScopes[i], cleanOld);
                    if (!ClusterConfigs.ContainsKey(ok))
                        ClusterConfigs[ok] = CloneClusterConfig(legacyCfg);
                }
                changed = true;
            }
            GroupSanFullActive.Remove(oldScoped);
            GroupSanFullActive.Remove(legacyOld);
            if (RdVolumeExtentsByGroup.TryGetValue(oldScoped, out List<MsrVolumeExtent> movedRvol))
            {
                RdVolumeExtentsByGroup.Remove(oldScoped);
                RdVolumeExtentsByGroup[newScoped] = movedRvol;
                changed = true;
            }

            if (ZpoolReplicationStates.Count > 0)
            {
                var repRen = new List<(string oldKey, string newKey, MsrZpoolReplicationState st)>();
                foreach (var kv in ZpoolReplicationStates)
                {
                    MsrZpoolReplicationState st = kv.Value;
                    if (st != null && (st.ScopeId == scopeId || scopeId <= 0L) &&
                        string.Equals(st.GroupName, cleanOld, StringComparison.OrdinalIgnoreCase))
                    {
                        string nk = MakeScopedPoolKey(st.ScopeId, cleanNew, st.PrimaryPoolName);
                        if (!string.IsNullOrEmpty(nk))
                            repRen.Add((kv.Key, nk, st));
                    }
                }
                for (int i = 0; i < repRen.Count; i++)
                {
                    ZpoolReplicationStates.Remove(repRen[i].oldKey);
                    repRen[i].st.GroupName = cleanNew;
                    ZpoolReplicationStates[repRen[i].newKey] = repRen[i].st;
                    changed = true;
                }
            }

            MsrResearchEngine.OnGroupRenamed(scopeId, cleanOld, cleanNew);
            if (changed) StateRevision++;
        }

        public static void OnGroupDeleted(long scopeId, string groupName)
        {
            string clean = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(clean)) return;
            string scopedKey = MakeScopedGroupKey(scopeId, clean);
            bool changed = ClusterConfigs.Remove(scopedKey);
            GroupSanFullActive.Remove(scopedKey);
            if (RdVolumeExtentsByGroup.Remove(scopedKey))
                changed = true;
            if (ZpoolReplicationStates.Count > 0)
            {
                var delKeys = new List<string>();
                foreach (var kv in ZpoolReplicationStates)
                {
                    MsrZpoolReplicationState st = kv.Value;
                    if (st != null && (st.ScopeId == scopeId || scopeId <= 0L) &&
                        string.Equals(st.GroupName, clean, StringComparison.OrdinalIgnoreCase))
                        delKeys.Add(kv.Key);
                }
                for (int i = 0; i < delKeys.Count; i++)
                {
                    ZpoolReplicationStates.Remove(delKeys[i]);
                    changed = true;
                }
            }
            string legacy = MakeScopedGroupKey(0L, clean);
            GroupSanFullActive.Remove(legacy);
            if (scopeId > 0L && ClusterConfigs.TryGetValue(legacy, out MsrVeClusterConfig legacyCfg))
            {
                ClusterConfigs.Remove(legacy);
                var otherScopes = CollectActiveNetworkScopeIdsWithGroup(scopeId, clean);
                for (int i = 0; i < otherScopes.Count; i++)
                {
                    string ok = MakeScopedGroupKey(otherScopes[i], clean);
                    if (!ClusterConfigs.ContainsKey(ok))
                        ClusterConfigs[ok] = CloneClusterConfig(legacyCfg);
                }
                changed = true;
            }
            if (changed) StateRevision++;
        }

        internal static MsrSiteNetworkConfig FindSiteNetworkConfig(long scopeId)
        {
            if (SiteNetworkConfigs.TryGetValue(scopeId, out MsrSiteNetworkConfig cfg))
                return cfg;
            if (scopeId > 0L && SiteNetworkConfigs.TryGetValue(0L, out cfg))
                return cfg;
            return null;
        }

        internal static MsrSiteNetworkConfig GetOrCreateSiteNetworkConfig(long scopeId)
        {
            if (SiteNetworkConfigs.TryGetValue(scopeId, out MsrSiteNetworkConfig cfg))
                return cfg;
            cfg = new MsrSiteNetworkConfig();
            if (scopeId > 0L && SiteNetworkConfigs.TryGetValue(0L, out MsrSiteNetworkConfig legacy))
                MergeSiteNetworkConfigs(cfg, legacy);
            SiteNetworkConfigs[scopeId] = cfg;
            return cfg;
        }

        internal static int AllocateNextSiteNumber()
        {
            int candidate = Math.Max(1, NextSiteNumber);
            bool used;
            do
            {
                used = false;
                foreach (var kv in SiteNetworkConfigs)
                {
                    if (kv.Value != null && kv.Value.SiteNumber == candidate)
                    {
                        used = true;
                        candidate++;
                        break;
                    }
                }
            } while (used);

            NextSiteNumber = candidate + 1;
            return candidate;
        }

        internal static MsrSiteNetworkConfig EnsureSiteIdentity(long scopeId)
        {
            if (scopeId <= 0L) return null;
            MsrSiteNetworkConfig cfg = GetOrCreateSiteNetworkConfig(scopeId);
            if (cfg != null && cfg.SiteNumber <= 0)
            {
                cfg.SiteNumber = AllocateNextSiteNumber();
                StateRevision++;
            }
            return cfg;
        }

        internal static bool HasCustomRackOrder(long scopeId)
        {
            MsrSiteNetworkConfig cfg = FindSiteNetworkConfig(scopeId);
            return cfg != null && cfg.RackOrder.Count > 0;
        }

        internal static bool SetSiteRackOrder(long scopeId, IReadOnlyList<long> orderedRackIds)
        {
            MsrSiteNetworkConfig cfg = scopeId > 0L
                ? EnsureSiteIdentity(scopeId)
                : GetOrCreateSiteNetworkConfig(0L);
            if (cfg == null) return false;
            if (!cfg.SetRackOrder(orderedRackIds)) return false;
            StateRevision++;
            return true;
        }

        internal static bool SetSatelliteDishIgnored(long scopeId, long dishRefId, bool ignored)
        {
            if (dishRefId == 0L) return false;
            MsrSiteNetworkConfig cfg = scopeId > 0L
                ? EnsureSiteIdentity(scopeId)
                : GetOrCreateSiteNetworkConfig(0L);
            if (cfg == null) return false;
            if (!cfg.SetSatelliteDishIgnored(dishRefId, ignored)) return false;
            StateRevision++;
            return true;
        }

        internal static int CompareRacks(long scopeId, long refIdA, string nameA, long refIdB, string nameB)
        {
            MsrSiteNetworkConfig cfg = FindSiteNetworkConfig(scopeId);
            if (cfg != null && cfg.RackOrder.Count > 0)
            {
                int idxA = cfg.GetRackOrderIndex(refIdA);
                int idxB = cfg.GetRackOrderIndex(refIdB);
                if (idxA >= 0 || idxB >= 0)
                {
                    if (idxA < 0) return 1;
                    if (idxB < 0) return -1;
                    if (idxA != idxB) return idxA.CompareTo(idxB);
                }
            }
            int nat = MsrSiteNetworkConfig.CompareNaturalNames(nameA, nameB);
            if (nat != 0) return nat;
            return refIdA.CompareTo(refIdB);
        }

        internal static bool RenameSiteNetwork(long scopeId, string newName)
        {
            if (scopeId <= 0L) return false;
            MsrSiteNetworkConfig cfg = EnsureSiteIdentity(scopeId);
            if (cfg == null) return false;
            string clean = MsrSiteNetworkConfig.SanitizeSiteName(newName);
            if (string.Equals(clean, MsrSiteNetworkConfig.FormatDefaultNetworkCode(cfg.SiteNumber), StringComparison.OrdinalIgnoreCase))
                clean = string.Empty;
            if (string.Equals(cfg.CustomSiteName ?? string.Empty, clean, StringComparison.Ordinal))
                return true;
            cfg.CustomSiteName = clean;
            StateRevision++;
            RequestImmediateNetworkSync();
            return true;
        }

        internal static MsrVlanConfig GetSiteVlan(long scopeId, int vlanId)
        {
            MsrSiteNetworkConfig cfg = FindSiteNetworkConfig(scopeId);
            return cfg != null ? cfg.GetVlan(vlanId) : MsrVlanConfig.DefaultReadOnly;
        }

        internal static MsrVeClusterConfig FindClusterConfig(long scopeId, string groupName)
        {
            string scoped = MakeScopedGroupKey(scopeId, groupName);
            if (!string.IsNullOrEmpty(scoped) && ClusterConfigs.TryGetValue(scoped, out MsrVeClusterConfig cfg))
                return cfg;
            if (scopeId > 0L)
            {
                string legacy = MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && ClusterConfigs.TryGetValue(legacy, out cfg))
                    return cfg;
            }
            return null;
        }

        internal static MsrVeClusterConfig GetOrCreateClusterConfig(long scopeId, string groupName, bool allowAutoDrsDefault = true)
        {
            string scoped = MakeScopedGroupKey(scopeId, groupName);
            if (string.IsNullOrEmpty(scoped))
                return null;
            if (ClusterConfigs.TryGetValue(scoped, out MsrVeClusterConfig cfg))
                return cfg;
            if (scopeId > 0L)
            {
                string legacy = MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && ClusterConfigs.TryGetValue(legacy, out MsrVeClusterConfig legacyCfg))
                {
                    cfg = CloneClusterConfig(legacyCfg);
                    ClusterConfigs[scoped] = cfg;
                    return cfg;
                }
            }
            cfg = new MsrVeClusterConfig
            {
                DrsMode = allowAutoDrsDefault && MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs)
                    ? MsrClusterDrsMode.AutoLatencyAware
                    : MsrClusterDrsMode.Manual
            };
            ClusterConfigs[scoped] = cfg;
            return cfg;
        }

        public static bool HasExplicitGroupOvercommit(long scopeId, string groupName)
        {
            return FindClusterConfig(scopeId, groupName) != null;
        }

        public static int NormalizeOvercommitRatio(int raw)
        {
            if (raw <= 1) return 1;
            if (raw <= 2) return 2;
            if (raw <= 4) return 4;
            return 6;
        }

        public static int GetGroupOvercommitRatio(long scopeId, string groupName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, groupName);
            return cfg != null ? NormalizeOvercommitRatio(cfg.OvercommitRatio) : MsrHypervisorEngine.DefaultOvercommitRatio;
        }

        public static void SetGroupOvercommitRatio(long scopeId, string groupName, int ratio)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, groupName);
            if (cfg == null) return;
            cfg.OvercommitRatio = NormalizeOvercommitRatio(ratio);
            StateRevision++;
        }

        public static MsrPlacementPolicy NormalizePlacementPolicy(int raw)
        {
            return raw == (int)MsrPlacementPolicy.Consolidated
                ? MsrPlacementPolicy.Consolidated
                : MsrPlacementPolicy.Balanced;
        }

        public static string FormatPlacementPolicyShort(MsrPlacementPolicy policy)
        {
            return policy == MsrPlacementPolicy.Consolidated ? "Consolidated" : "Balanced";
        }

        public static MsrPlacementPolicy GetGroupPlacementPolicy(long scopeId, string groupName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, groupName);
            return cfg != null ? cfg.PlacementPolicy : MsrHypervisorEngine.DefaultPlacementPolicy;
        }

        public static MsrPlacementPolicy GetStoragePoolPolicy(long scopeId, string groupName, string poolName)
        {
            return MsrPlacementPolicy.Balanced; // Pure OpenZFS dynamic striping across active VDEVs
        }

        public static MsrRaidMode GetStoragePoolVdevMode(long scopeId, string groupName, string poolName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, groupName);
            if (cfg != null)
                return cfg.GetStoragePoolVdevMode(poolName);
            return MsrRaidMode.Raid5; // OpenZFS default: RAIDZ1
        }

        public static MsrStoragePoolRedundancyMode GetStoragePoolRedundancyMode(long scopeId, string groupName, string poolName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, groupName);
            return cfg != null ? cfg.GetStoragePoolRedundancyMode(poolName) : MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
        }

        public static bool SetStoragePoolRedundancyMode(long scopeId, string groupName, string poolName, MsrStoragePoolRedundancyMode mode)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, groupName);
            if (cfg == null) return false;
            if (!cfg.SetStoragePoolRedundancyMode(poolName, mode)) return false;
            StateRevision++;
            return true;
        }

        public static void GetStoragePoolReplicationConfig(
            long scopeId, string groupName, string poolName,
            out string replicaTargetStored, out int snapshotRpoSeconds, out bool autoFailover)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, groupName);
            if (cfg != null)
            {
                cfg.GetStoragePoolReplicationConfig(poolName, out replicaTargetStored, out snapshotRpoSeconds, out autoFailover);
                return;
            }
            replicaTargetStored = string.Empty;
            snapshotRpoSeconds = 60;
            autoFailover = false;
        }

        public static bool IsPoolReplicaTarget(long scopeId, string groupName, string poolName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, groupName);
            return cfg != null && cfg.IsPoolReplicaTarget(poolName);
        }

        private readonly struct ScopedPoolCacheKey : IEquatable<ScopedPoolCacheKey>
        {
            public readonly long ScopeId;
            public readonly string Group;
            public readonly string Pool;

            public ScopedPoolCacheKey(long scopeId, string group, string pool)
            {
                ScopeId = scopeId;
                Group = group ?? string.Empty;
                Pool = pool ?? string.Empty;
            }

            public bool Equals(ScopedPoolCacheKey other) =>
                ScopeId == other.ScopeId &&
                string.Equals(Group, other.Group, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Pool, other.Pool, StringComparison.OrdinalIgnoreCase);

            public override bool Equals(object obj) => obj is ScopedPoolCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = ScopeId.GetHashCode();
                    h = (h * 397) ^ StringComparer.OrdinalIgnoreCase.GetHashCode(Group);
                    h = (h * 397) ^ StringComparer.OrdinalIgnoreCase.GetHashCode(Pool);
                    return h;
                }
            }
        }

        private static readonly Dictionary<ScopedPoolCacheKey, string> _scopedPoolKeyCache =
            new Dictionary<ScopedPoolCacheKey, string>(64);

        public static string MakeScopedPoolKey(long scopeId, string groupName, string poolName)
        {
            string cleanGrp = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(cleanGrp)) return string.Empty;
            string pk = MsrStorageArrayMath.SanitizePoolName(poolName);
            var cacheKey = new ScopedPoolCacheKey(scopeId, cleanGrp, pk);
            if (_scopedPoolKeyCache.TryGetValue(cacheKey, out string cached))
                return cached;

            string grpKey = MakeScopedGroupKey(scopeId, cleanGrp);
            if (string.IsNullOrEmpty(grpKey)) return string.Empty;
            string built = grpKey + "::" + (string.IsNullOrEmpty(pk) ? "Default" : pk);
            if (_scopedPoolKeyCache.Count > 256)
                _scopedPoolKeyCache.Clear();
            _scopedPoolKeyCache[cacheKey] = built;
            return built;
        }

        public static MsrZpoolReplicationState FindReplicationState(long scopeId, string groupName, string primaryPoolName)
        {
            if (ZpoolReplicationStates.Count == 0) return null;
            string pk = MsrStorageArrayMath.SanitizePoolName(primaryPoolName);
            string key = MakeScopedPoolKey(scopeId, groupName, pk);
            if (!string.IsNullOrEmpty(key) && ZpoolReplicationStates.TryGetValue(key, out MsrZpoolReplicationState st))
                return st;
            if (scopeId > 0L)
            {
                string legKey = MakeScopedPoolKey(0L, groupName, pk);
                if (!string.IsNullOrEmpty(legKey) && ZpoolReplicationStates.TryGetValue(legKey, out st))
                    return st;
            }
            return null;
        }

        public static MsrZpoolReplicationState GetOrCreateReplicationState(long scopeId, string groupName, string primaryPoolName, string replicaPoolName)
        {
            string cleanGrp = MsrServerGroups.SanitizeGroupName(groupName);
            string pk = MsrStorageArrayMath.SanitizePoolName(primaryPoolName);
            string rk = MsrStorageArrayMath.SanitizePoolName(replicaPoolName);
            string key = MakeScopedPoolKey(scopeId, cleanGrp, pk);
            if (string.IsNullOrEmpty(key)) return null;
            if (!ZpoolReplicationStates.TryGetValue(key, out MsrZpoolReplicationState st) || st == null)
            {
                st = new MsrZpoolReplicationState
                {
                    ScopeId = scopeId,
                    GroupName = cleanGrp,
                    PrimaryPoolName = pk,
                    ReplicaPoolName = rk
                };
                ZpoolReplicationStates[key] = st;
            }
            else
            {
                bool targetChanged = !string.Equals(st.ReplicaPoolName, rk, StringComparison.OrdinalIgnoreCase);
                st.ScopeId = scopeId;
                st.GroupName = cleanGrp;
                st.PrimaryPoolName = pk;
                st.ReplicaPoolName = rk;
                if (targetChanged)
                {
                    // Never allow a mismatched/retargeted pool to inherit another pool's snapshot validity!
                    st.HasValidSnapshot = false;
                    st.SeedDoneGb = 0f;
                    st.SeedTotalGb = 0f;
                    st.DirtyDeltaGb = 0f;
                    st.SecondsSinceLastSnapshot = 0f;
                    st.PrimaryOfflineSeconds = 0f;
                    st.IsPausedStale = false;
                    st.ReservedReplicaTb = 0f;
                }
            }
            return st;
        }

        public static void RemoveReplicationState(long scopeId, string groupName, string primaryPoolName)
        {
            string pk = MsrStorageArrayMath.SanitizePoolName(primaryPoolName);
            string key = MakeScopedPoolKey(scopeId, groupName, pk);
            if (!string.IsNullOrEmpty(key))
                ZpoolReplicationStates.Remove(key);
            if (scopeId > 0L)
            {
                string legKey = MakeScopedPoolKey(0L, groupName, pk);
                if (!string.IsNullOrEmpty(legKey))
                    ZpoolReplicationStates.Remove(legKey);
            }
        }

        public static bool SetStoragePoolVdevMode(long scopeId, string groupName, string poolName, MsrRaidMode vdevMode)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, groupName);
            if (cfg == null) return false;
            if (MsrStorageArrayMath.IsDefaultPoolName(poolName))
            {
                cfg.DefaultPoolVdevMode = vdevMode;
            }
            else
            {
                if (cfg.UpsertStoragePool(poolName, MsrPlacementPolicy.Balanced, vdevMode) == null)
                    return false;
            }
            StateRevision++;
            return true;
        }

        public static bool SetStoragePoolPolicy(long scopeId, string groupName, string poolName, MsrPlacementPolicy policy)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, groupName);
            if (cfg == null) return false;
            if (!MsrStorageArrayMath.IsDefaultPoolName(poolName))
            {
                if (cfg.UpsertStoragePool(poolName, MsrPlacementPolicy.Balanced) == null)
                    return false;
            }
            StateRevision++;
            return true;
        }

        public static string GetGroupRdStoragePool(long scopeId, string groupName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, groupName);
            return cfg != null ? MsrStorageArrayMath.NormalizePreferredPoolStored(cfg.RdPreferredPool) : string.Empty;
        }

        public static bool SetGroupRdStoragePool(long scopeId, string groupName, string rawPoolName)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, groupName);
            if (cfg == null) return false;
            string norm = MsrStorageArrayMath.NormalizePreferredPoolStored(rawPoolName);
            if (!string.IsNullOrEmpty(norm) && !MsrStorageArrayMath.IsDefaultPoolName(norm) && cfg.FindStoragePool(norm) == null)
            {
                if (cfg.UpsertStoragePool(norm, MsrPlacementPolicy.Balanced, cfg.DefaultPoolVdevMode) == null)
                    return false;
            }
            if (!string.Equals(cfg.RdPreferredPool ?? string.Empty, norm, StringComparison.OrdinalIgnoreCase))
            {
                cfg.RdPreferredPool = norm;
                StateRevision++;
            }
            return true;
        }

        public static bool DeleteStoragePool(long scopeId, string groupName, string poolName)
        {
            string cleanPool = MsrStorageArrayMath.SanitizePoolName(poolName);
            if (string.IsNullOrEmpty(cleanPool)) return false;

            bool changed = false;
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, groupName);
            if (cfg != null)
            {
                if (cfg.RemoveStoragePool(cleanPool))
                    changed = true;
                if (string.Equals(cfg.RdPreferredPool, cleanPool, StringComparison.OrdinalIgnoreCase))
                {
                    cfg.RdPreferredPool = string.Empty;
                    changed = true;
                }
                // Unlink any inbound replication pointing at the dissolved pool
                if (!string.IsNullOrEmpty(cfg.DefaultPoolReplicaTarget) &&
                    string.Equals(MsrStorageArrayMath.SanitizePoolName(cfg.DefaultPoolReplicaTarget), cleanPool, StringComparison.OrdinalIgnoreCase))
                {
                    cfg.DefaultPoolReplicaTarget = string.Empty;
                    cfg.DefaultPoolAutoFailover = false;
                    RemoveReplicationState(scopeId, groupName, string.Empty);
                    changed = true;
                }
                for (int pi = 0; pi < cfg.StoragePools.Count; pi++)
                {
                    MsrStoragePoolConfig sp = cfg.StoragePools[pi];
                    if (sp != null && !string.IsNullOrEmpty(sp.ReplicaTargetPoolName) &&
                        string.Equals(MsrStorageArrayMath.SanitizePoolName(sp.ReplicaTargetPoolName), cleanPool, StringComparison.OrdinalIgnoreCase))
                    {
                        sp.ReplicaTargetPoolName = string.Empty;
                        sp.AutoFailoverEnabled = false;
                        RemoveReplicationState(scopeId, groupName, sp.PoolName);
                        changed = true;
                    }
                }
                RemoveReplicationState(scopeId, groupName, cleanPool);
            }

            // Strictly scope pool deletion to (scopeId, groupName) so identically named clusters/zpools on other Sites are untouched!
            HashSet<long> scopeRackIds = null;
            if (scopeId > 0L)
            {
                scopeRackIds = new HashSet<long>();
                foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
                {
                    if (r == null || r.IsBeingDestroyed || r.IsCursor) continue;
                    if (GetNetworkScopeId(r.DataCableNetwork, r) == scopeId)
                        scopeRackIds.Add(r.ReferenceId);
                }
            }

            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r == null || r.IsBeingDestroyed || r.IsCursor || r.RailBoard?.Structures == null) continue;
                if (scopeId > 0L && GetNetworkScopeId(r.DataCableNetwork, r) != scopeId) continue;
                var structs = r.RailBoard.Structures;
                for (int si = 0; si < structs.Count; si++)
                {
                    if (!(structs[si] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), groupName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (StorageArraysByRefId.TryGetValue(srv.ReferenceId, out MsrStorageArrayState arr) && arr != null)
                    {
                        if (string.Equals(arr.PoolName, cleanPool, StringComparison.OrdinalIgnoreCase))
                        {
                            arr.PoolName = string.Empty;
                            changed = true;
                        }
                        if (arr.HasPendingPoolMove &&
                            string.Equals(arr.PendingPoolMoveTarget, cleanPool, StringComparison.OrdinalIgnoreCase))
                        {
                            arr.HasPendingPoolMove = false;
                            arr.PendingPoolMoveTarget = string.Empty;
                            changed = true;
                        }
                    }
                }
            }

            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                if (c == null) continue;
                bool anchorInScope = scopeId <= 0L || c.AnchorRackRefId == 0L || c.AnchorRackRefId == scopeId ||
                                     (scopeRackIds != null && scopeRackIds.Contains(c.AnchorRackRefId));
                if (anchorInScope &&
                    string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(c.PreferredStoragePool, cleanPool, StringComparison.OrdinalIgnoreCase))
                {
                    c.PreferredStoragePool = string.Empty;
                    changed = true;
                }
                bool migInScope = !string.IsNullOrEmpty(c.MigratingToGroup) &&
                    string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(c.MigratingToPool, cleanPool, StringComparison.OrdinalIgnoreCase) &&
                    ((c.MigratingToScopeId == 0L && anchorInScope) ||
                     (scopeId > 0L && (c.MigratingToScopeId == scopeId || (scopeRackIds != null && scopeRackIds.Contains(c.MigratingToScopeId)))));
                if (migInScope)
                {
                    c.MigratingToPool = string.Empty;
                    changed = true;
                }
            }

            if (changed) StateRevision++;
            return changed;
        }

        public static void SetGroupPlacementPolicy(long scopeId, string groupName, MsrPlacementPolicy policy)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, groupName);
            if (cfg == null) return;
            cfg.PlacementPolicy = policy;
            StateRevision++;
        }

        public static float NormalizeSanThinRatio(float raw)
        {
            if (raw <= 1.25f) return 1.0f;
            if (raw <= 1.75f) return 1.5f;
            if (raw <= 2.50f) return 2.0f;
            return 3.0f;
        }

        public static string FormatSanThinRatioShort(float ratio)
        {
            float r = NormalizeSanThinRatio(ratio);
            if (r <= 1.01f) return "1:1 Thick";
            if (Mathf.Abs(r - 1.5f) < 0.1f) return "1.5:1 Thin";
            return $"{r:F0}:1 Thin";
        }

        public static float GetGroupSanThinRatio(long scopeId, string groupName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, groupName);
            return cfg != null ? NormalizeSanThinRatio(cfg.SanThinRatio) : MsrHypervisorEngine.DefaultSanThinRatio;
        }

        public static void SetGroupSanThinRatio(long scopeId, string groupName, float ratio)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, groupName);
            if (cfg == null) return;
            cfg.SanThinRatio = NormalizeSanThinRatio(ratio);
            StateRevision++;
        }

        public static MsrClusterHaPolicy GetClusterHaPolicy(long scopeId, string clusterName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, clusterName);
            return cfg != null ? cfg.HaPolicy : MsrClusterHaPolicy.AutoQuorum;
        }

        public static void SetClusterHaPolicy(long scopeId, string clusterName, MsrClusterHaPolicy policy)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, clusterName);
            if (cfg == null) return;
            cfg.HaPolicy = policy;
            StateRevision++;
        }

        public static MsrClusterDrsMode GetClusterDrsMode(long scopeId, string clusterName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, clusterName);
            return cfg != null ? cfg.DrsMode : MsrClusterDrsMode.Manual;
        }

        public static void SetClusterDrsMode(long scopeId, string clusterName, MsrClusterDrsMode mode)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, clusterName);
            if (cfg == null) return;
            cfg.DrsMode = mode;
            if (mode == MsrClusterDrsMode.Manual)
                cfg.DrsCooldownRemainingSec = 0f;
            StateRevision++;
        }

        public static MsrClusterRole GetClusterRole(long scopeId, string clusterName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, clusterName);
            return cfg != null ? cfg.Role : MsrClusterRole.Production;
        }

        public static int NormalizeClusterColorIndex(int raw) =>
            raw >= 0 && raw < 16 ? raw : -1;

        public static int GetClusterColorIndex(long scopeId, string clusterName)
        {
            MsrVeClusterConfig cfg = FindClusterConfig(scopeId, clusterName);
            return cfg != null ? NormalizeClusterColorIndex(cfg.ColorIndex) : -1;
        }

        public static void SetClusterColorIndex(long scopeId, string clusterName, int colorIndex)
        {
            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, clusterName);
            if (cfg == null) return;
            int norm = NormalizeClusterColorIndex(colorIndex);
            if (cfg.ColorIndex == norm) return;
            cfg.ColorIndex = norm;
            StateRevision++;
        }

        public static int CountContractsBlockingResearchRole(long scopeId, string clusterName)
        {
            string clean = MsrServerGroups.SanitizeGroupName(clusterName);
            if (string.IsNullOrEmpty(clean)) return 0;

            HashSet<long> netRackIds = null;
            if (scopeId > 0L)
            {
                foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
                {
                    if (r == null || r.IsBeingDestroyed || r.IsCursor) continue;
                    if (GetNetworkScopeId(r.DataCableNetwork, r) == scopeId)
                    {
                        if (netRackIds == null) netRackIds = new HashSet<long>();
                        netRackIds.Add(r.ReferenceId);
                    }
                }
            }

            int count = 0;
            for (int i = 0; i < ActiveContracts.Count; i++)
            {
                MsrActiveContract c = ActiveContracts[i];
                bool hostedMatch = string.Equals(c.GroupName, clean, StringComparison.OrdinalIgnoreCase) &&
                                   (scopeId <= 0L || c.AnchorRackRefId == 0L || c.AnchorRackRefId == scopeId ||
                                    (netRackIds != null && netRackIds.Contains(c.AnchorRackRefId)));
                bool migratingInMatch = c.Phase == MsrContractPhase.Migrating &&
                                        string.Equals(c.MigratingToGroup, clean, StringComparison.OrdinalIgnoreCase) &&
                                        (scopeId <= 0L ||
                                         (c.MigratingToScopeId > 0L
                                             ? c.MigratingToScopeId == scopeId
                                             : (c.AnchorRackRefId == 0L || c.AnchorRackRefId == scopeId ||
                                                (netRackIds != null && netRackIds.Contains(c.AnchorRackRefId)))));
                if (hostedMatch || migratingInMatch)
                    count++;
            }
            return count;
        }

        public static bool SetClusterRole(long scopeId, string clusterName, MsrClusterRole role, out string feedback)
        {
            string clean = MsrServerGroups.SanitizeGroupName(clusterName);
            if (string.IsNullOrEmpty(clean))
            {
                feedback = "Invalid cluster name.";
                return false;
            }

            if (role == MsrClusterRole.ResearchLab)
            {
                int blocking = CountContractsBlockingResearchRole(scopeId, clean);
                if (blocking > 0)
                {
                    feedback = $"Cannot convert '{clean}' to R&D Lab — {blocking} active or incoming contract(s) must finish or evacuate first.";
                    return false;
                }
            }

            MsrVeClusterConfig cfg = GetOrCreateClusterConfig(scopeId, clean);
            if (cfg == null)
            {
                feedback = $"Cluster '{clean}' not found.";
                return false;
            }

            cfg.Role = role;
            StateRevision++;
            feedback = role == MsrClusterRole.ResearchLab
                ? $"Cluster '{clean}' dedicated to R&D Lab workloads (Contracts locked out)."
                : $"Cluster '{clean}' set to Production (Client Contracts allowed).";
            return true;
        }

        public static MsrHostMaintenanceRecord GetHostMaintenanceRecord(long hostRefId)
        {
            return hostRefId != 0L && MaintenanceHosts.TryGetValue(hostRefId, out MsrHostMaintenanceRecord rec)
                ? rec
                : null;
        }

        public static MsrHostMaintenanceState GetHostMaintenanceState(long hostRefId)
        {
            MsrHostMaintenanceRecord rec = GetHostMaintenanceRecord(hostRefId);
            return rec != null ? rec.State : MsrHostMaintenanceState.Active;
        }

        public static MsrHostAffinityRole GetHostAffinityRole(long hostRefId)
        {
            return hostRefId != 0L && HostAffinityByRefId.TryGetValue(hostRefId, out MsrHostAffinityRole role)
                ? role
                : MsrHostAffinityRole.Any;
        }

        public static void SetHostAffinityRole(long hostRefId, MsrHostAffinityRole role)
        {
            if (hostRefId == 0L) return;
            if (role == MsrHostAffinityRole.Any)
                HostAffinityByRefId.Remove(hostRefId);
            else
                HostAffinityByRefId[hostRefId] = role;
            StateRevision++;
        }
    }

    internal struct MsrVlanGroupKey : IEquatable<MsrVlanGroupKey>
    {
        public readonly string GroupName;
        public readonly int VlanId;

        public MsrVlanGroupKey(string groupName, int vlanId)
        {
            GroupName = groupName ?? string.Empty;
            VlanId = vlanId <= 1 ? 1 : vlanId;
        }

        public bool Equals(MsrVlanGroupKey other) =>
            VlanId == other.VlanId && string.Equals(GroupName, other.GroupName, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object obj) => obj is MsrVlanGroupKey other && Equals(other);

        public override int GetHashCode()
        {
            int h = StringComparer.OrdinalIgnoreCase.GetHashCode(GroupName);
            return (h * 397) ^ VlanId;
        }
    }
}
