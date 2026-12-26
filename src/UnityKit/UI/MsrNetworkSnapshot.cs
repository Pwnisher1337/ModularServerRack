using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using LibConstruct;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal enum MsrUnitKind
    {
        Unknown = 0,
        Compute2U = 1,
        Storage2U = 2,
        Network1U = 3,
        Blanking1U = 4,
        Compute1U = 5,
        BladeChassis4U = 6,
        BladeCompute = 7,
        AccessSwitch1U = 8,
        CoreSwitch2U = 9,
        WanRouter1U = 10,
        FirewallAppliance1U = 11
    }

    internal sealed class MsrSlotSnapshot
    {
        public int SlotIndex;
        public string SlotLabel;
        public MsrComponentKind ExpectedKind;
        public MsrComponentKind InstalledKind;
        public int InstalledTier; // 0 = empty, 1..4 = T1..T4
        public string InstalledName;
        public MsrFirewallModuleItem FirewallRef;
        public byte SmartHealthPct = 100;
        public MsrBayRole BayRole = MsrBayRole.Empty;
        public float WearRateFactor = 1.0f;
        public string WearRateTag = string.Empty;
        public float EstLifeHours = -1f;
        public float JbodBayAllocatedTb;
        public float JbodBayLiveUsedTb;
        public bool IsOccupied => InstalledTier > 0 || InstalledKind != MsrComponentKind.None;
    }

    internal sealed class MsrUnitSnapshot
    {
        public long ReferenceId;
        public MsrRackUnit UnitRef;
        public MsrComputeBladeItem BladeRef;
        public Thing TargetThing => (Thing)BladeRef ?? UnitRef;
        public MsrUnitKind Kind;
        public string DisplayName;
        public int BottomU; // 0..11
        public int SpanU;   // 1, 2, or 4
        public int PopulatedSlots;
        public int TotalSlots;
        public int CpuSlotCount, RamSlotCount, GpuSlotCount;
        public readonly List<MsrSlotSnapshot> Slots = new List<MsrSlotSnapshot>();

        // 4U Blade Enclosure <-> Child Blade linkage
        public int BladeBayIndex = -1; // 0..7 (B1..B8) on BladeCompute; -1 otherwise
        public BladeModelKind BladeKind;
        public MsrUnitSnapshot ParentEnclosure;
        public MsrUnitSnapshot[] Blades; // length 8 on BladeChassis4U; null otherwise
        public int SeatedBladeCount;
        public int LanPortDemand;

        public bool IsCompute => Kind == MsrUnitKind.Compute2U || Kind == MsrUnitKind.Compute1U || Kind == MsrUnitKind.BladeCompute;
        public bool IsNetworkUnit => Kind == MsrUnitKind.Network1U ||
                                     Kind == MsrUnitKind.AccessSwitch1U ||
                                     Kind == MsrUnitKind.CoreSwitch2U ||
                                     Kind == MsrUnitKind.WanRouter1U ||
                                     Kind == MsrUnitKind.FirewallAppliance1U;

        // Quick summary badges for Compute / Storage / Network
        public int CpuCount, RamCount, GpuCount, SsdCount, LanCount, WanCount, FirewallCount;
        public byte WorstDriveHealthPct = 100;
        public byte WarnDriveCount;
        public byte FailedDriveCount;
        public int HealthySsdCount => Math.Max(0, SsdCount - FailedDriveCount - WarnDriveCount);

        // Per-server hardware storage array & LUN telemetry
        public MsrRaidMode ArrayMode = MsrRaidMode.Jbod;
        public MsrArrayHealth ArrayHealth = MsrArrayHealth.Empty;
        public byte ArrayMemberCount;
        public byte ArrayActiveMembers;
        public byte ArrayFaultCount;
        public sbyte ArraySpareBayIndex = -1;
        public sbyte ArrayRebuildingBayIndex = -1;
        public float ArrayRebuildProgress01;
        public float ArrayRebuildRateGBps;
        public bool ArrayIsProactiveRebuild;
        public float ArraySpareDelaySec;
        public float ArrayUsableTb;
        public float ArrayRawOnlineTb;
        public float ArrayEffectiveIoGbps;
        public float ArrayAllocatedTb;
        public float ArrayLiveUsedTb;
        public float ArrayReplicaReservedTb;
        public float ArrayLiveIoGbps;
        public float ArrayLiveReadIoGbps;
        public float ArrayLiveWriteIoGbps;
        public float ArrayTxgFlushGBps;
        public float ArraySanIoDelayMs;
        public float ArraySanReplicationDelayMs;
        public bool ArrayIsSanFull;
        public bool ArrayIsSanHigh;
        public int ArrayHostedVolumeCount;
        public bool ArrayHasMovingVolume;
        public byte ArrayEvictedFailedBayMask;
        public string ArrayPoolName = string.Empty;
        public bool ArrayHasPendingPoolMove;
        public string ArrayPendingPoolMoveTarget = string.Empty;
        public bool ArrayIsNvmeStandby;
        public long FaultDomainRackRefId;
        public int PowerFeedIndex; // 0 = UNWIRED; 1 = PWR-A, 2 = PWR-B...

        // Server Group / Cluster membership (Compute, Seated Blades & Storage Servers only; empty = Unassigned)
        public string GroupName = string.Empty;

        // Physical Stationeers spray-paint ColorSwatch index (-1 = unknown, 6 = default unpainted White, 0..15)
        public int PaintColorIndex = -1;

        // Live computed hardware specifications for this unit
        public MsrUnitCapacity Specs;

        // Maintenance & live workload telemetry synced from simulation
        public MsrHostMaintenanceState MaintenanceState = MsrHostMaintenanceState.Active;
        public float MaintenanceDrainProgress01;
        public int HostedLiveCustVms;
        public MsrHostAffinityRole AffinityRole = MsrHostAffinityRole.Any;
        public bool IsDraining => MaintenanceState == MsrHostMaintenanceState.Draining;
        public bool IsInMaintenance => MaintenanceState == MsrHostMaintenanceState.InMaintenance;

        public float HostCpuDelayMs => MsrHypervisorEngine.GetHostCpuDelayMs(ReferenceId);
        public float HostGpuDelayMs => MsrHypervisorEngine.GetHostGpuDelayMs(ReferenceId);
    }

    internal sealed class MsrGroupMemberSnapshot
    {
        public MsrRackSnapshot Rack;
        public MsrUnitSnapshot Unit;
    }

    /// <summary>
    /// Pooled Compute + Storage Cluster snapshot used for N+1 redundant Contract allocation.
    /// Shared LAN, WAN, and Firewall Security remain at the parent Data Cable Network level.
    /// </summary>
    internal sealed class MsrGroupSnapshot
    {
        public string GroupName = string.Empty;
        public bool IsUnassigned;

        public readonly List<MsrGroupMemberSnapshot> Members = new List<MsrGroupMemberSnapshot>();

        public int ComputeCount;
        public int OnlineComputeCount;
        public int TotalRegisteredComputeHosts;
        public int OnlineActiveComputeHosts;
        public int PlannedMaintComputeHosts;
        public int DistinctComputeRackCount;
        public bool HasSingleRackQuorumRisk;
        public int QuorumNeeded;
        public bool HasQuorum;
        public bool IsSplitQuorumFault;
        public int SplitQuorumOfflineVms;
        public MsrClusterHaPolicy HaPolicy = MsrClusterHaPolicy.AutoQuorum;
        public MsrClusterDrsMode DrsMode = MsrClusterDrsMode.Manual;
        public MsrClusterRole Role = MsrClusterRole.Production;
        public int ClusterColorIndex = -1;

        public int StorageCount;
        public int OnlineStorageCount;
        public int OnlineActiveStorageCount;
        public int PlannedMaintStorageCount;
        public int ProtectedStorageCount;
        public int OptimalArrayCount;
        public int DegradedArrayCount;
        public int RebuildingArrayCount;
        public int OfflineArrayCount;
        public int EvictedDriveCount;
        public bool HasUnprotectedJbodOnly => OnlineStorageCount > 0 && ProtectedStorageCount == 0;

        public int OnlineCpuCores;    // Physical cores (pCPU)
        public int TotalCpuCores;
        public float OnlineCpuMhz;    // Online physical clock pool (MHz)
        public float TotalCpuMhz;
        public float MaxCpuClockGhz;

        public int OnlineRamGb;
        public int TotalRamGb;

        public int OnlineGpuCores;    // Physical GPU cores (pGPU)
        public int TotalGpuCores;
        public float OnlineGpuMhz;    // Online physical GPU clock pool (MHz)
        public float TotalGpuMhz;
        public float MaxGpuClockGhz;
        public int OnlineGpuVramGb;
        public int TotalGpuVramGb;

        public float AvgCpuClockGhz => OnlineCpuCores > 0 ? (OnlineCpuMhz / (OnlineCpuCores * 1000f)) : 0f;
        public float AvgGpuClockGhz => OnlineGpuCores > 0 ? (OnlineGpuMhz / (OnlineGpuCores * 1000f)) : 0f;

        public float OnlineStorageTb;
        public float TotalStorageTb;
        public float OnlineStorageThroughputGbps;
        public float TotalStorageThroughputGbps;

        public float ActiveWatts;
        public float PeakWatts;
        public float MaxTempC;
        public bool HasOverheatMember;
        public bool HasOfflineMember;

        public int MemberCount => Members.Count;
        public bool HasComputeRedundancy => OnlineComputeCount >= 2;
        public bool HasStorageRedundancy => OnlineStorageCount >= 2;
    }

    internal sealed class MsrRackSnapshot
    {
        public long ReferenceId;
        public MsrRack12U RackRef;
        public string DisplayName;
        public int PaintColorIndex = -1;
        public bool IsCompleted;
        public bool IsOn;
        public bool IsPowered;
        public bool IsOnline => IsCompleted && IsOn && IsPowered;
        // Stationeers also clears Powered on devices that are switched off, so only an ON rack can have a power fault.
        public bool HasPowerFault => IsCompleted && IsOn && !IsPowered;
        public float Watts;
        public float IdleWatts;
        public float PeakWatts;
        public float ChassisTempC;
        public float AmbientTempC;
        public float AmbientPressureKpa;
        public float ConvectionEfficiency;
        public float PerformanceScale;
        public MsrThermalStatus ThermalStatus;
        public bool IsThermalShutdown;
        public bool IsInSealedRoom = true;
        public bool IsLowPressureShutdown;
        public bool IsEnvironmentFault => !IsInSealedRoom || IsLowPressureShutdown;
        public bool IsHalted => IsThermalShutdown || IsEnvironmentFault;
        public MsrRackCapacity Specs;
        public int UsedU;
        public int PowerFeedIndex; // 0 = UNWIRED; 1 = PWR-A, 2 = PWR-B...
        public readonly List<MsrUnitSnapshot> Units = new List<MsrUnitSnapshot>();
        public readonly MsrUnitSnapshot[] UnitByU = new MsrUnitSnapshot[RackSpecs.TotalUnits];
    }

    /// <summary>
    /// Live snapshot of connected 12U Racks, Servers, Hardware Slots, and Hot-Swap Firewall security state.
    /// Supports three strictly isolated scopes:
    ///   1. Wired Desktop Computer (ParentComputer.DeviceList() — strictly scoped to that Computer's Data Cable network)
    ///   2. Laptop Direct Tap / Wireless Firewall (CableNetwork.DataDeviceList)
    ///   3. Laptop Unwired Crash-Cart Tap (single standalone MsrRack12U)
    /// </summary>
    internal sealed class MsrSdnDiagnostics
    {
        public int OnlineFirewallCount;
        public int HardenedOnlineFirewallCount;
        public readonly List<MsrFirewallModuleItem> OnlineFirewalls = new List<MsrFirewallModuleItem>();
        public readonly List<string> DistinctNetworkIds = new List<string>();
        public bool HasConflictingNetworkIds;
        public string ConflictingNetworkIdsSummary = string.Empty;
        public bool IsBridgedAirGapBroken;
        public long OffendingFirewallRefId;
        public long OffendingFirewallRackRefId;
        public string OffendingFirewallDisplayName = string.Empty;
        public int ConnectedConsoleCount;

        // Non-destructive Bridge Hold state when 2+ established networks share one physical wire
        public readonly List<long> BridgedEstablishedScopes = new List<long>(4);
        public string BridgedNetworksSummary = string.Empty;

        public bool HasPendingBridgeMerge => BridgedEstablishedScopes.Count >= 2;
        public bool HasEnterpriseSharedFirewall;
        public bool HasMultipleOnlineFirewalls => OnlineFirewallCount > 1;
        public bool HasUnexpectedMultipleFirewalls => !HasEnterpriseSharedFirewall && OnlineFirewallCount > 1;
        public bool HasBridgedFault =>
            HasPendingBridgeMerge || IsBridgedAirGapBroken || HasConflictingNetworkIds || HasUnexpectedMultipleFirewalls;
    }

    internal sealed class MsrNetworkSnapshot
    {
        public string NetworkName = "NET-01";
        public long ScopeId;
        public long CableNetworkId;
        public int SiteNumber;
        public string CustomSiteName = string.Empty;
        public string TerminalLabel = string.Empty;
        internal CableNetwork SourceCableNetwork;
        public bool HasDataNetwork;
        public bool IsLocalSingleRack;
        public readonly MsrSdnDiagnostics SdnDiagnostics = new MsrSdnDiagnostics();

        public readonly List<MsrRackSnapshot> Racks = new List<MsrRackSnapshot>();

        public int TotalRacks => Racks.Count;
        public int OnlineRacks;
        public int StandbyRacks;
        public int UnpoweredRacks;

        public int UsedU;
        public int TotalU => Racks.Count * RackSpecs.TotalUnits;
        public float TotalWatts;
        public float TotalIdleWatts;
        public float TotalPeakWatts;

        // Live Thermal Aggregates
        public float MaxRackTempC;
        public int WarmRacks;
        public int ThrottlingRacks;
        public int ThermalShutdownRacks;
        public int EnvFaultRacks;

        public int ComputeServers;
        public int BladeEnclosures;
        public int StorageServers;
        public int NetworkChassis;
        public int BlankingPlates;
        public int ManagedLanPorts;
        public int ManagedServers => ManagedLanPorts;

        public int TotalCpus;
        public int TotalRams;
        public int TotalGpus;
        public int TotalSsds;
        public int WarnSsds;
        public int FailedSsds;
        public int TotalLanModules;
        public int TotalWanModules;
        public int TotalFirewallModules;

        // Live Aggregated Hardware Specifications (online, non-shutdown racks contribute active pool)
        public int TotalCpuCores;     // Physical cores (pCPU)
        public float TotalCpuMhz;     // Online physical clock pool (MHz)
        public float MaxCpuClockGhz;
        public int TotalRamGb;
        public int TotalGpuCores;     // Physical GPU cores (pGPU)
        public float TotalGpuMhz;     // Online physical GPU clock pool (MHz)
        public float MaxGpuClockGhz;
        public int TotalGpuVramGb;
        public float AvgCpuClockGhz => TotalCpuCores > 0 ? (TotalCpuMhz / (TotalCpuCores * 1000f)) : 0f;
        public float AvgGpuClockGhz => TotalGpuCores > 0 ? (TotalGpuMhz / (TotalGpuCores * 1000f)) : 0f;
        public float TotalStorageTb;
        public float TotalStorageThroughputGbps;
        public int TotalLanMaxServers;
        public float TotalLanFabricGbps;
        public float RawWanCardBandwidthGbps;
        public float TotalWanBandwidthGbps;
        public int TotalWanUplinks;
        public int BestWanTier;
        public int BestWanLatencyMs;
        public float WanRfJitterMs;
        public MsrSiteSatelliteSummary SatelliteSummary;
        public readonly List<MsrSatelliteDishLiveInfo> SatelliteDishes = new List<MsrSatelliteDishLiveInfo>();
        public MsrSecurityLevel SecurityLevel;
        public bool IsBridgedAirGapBroken;
        internal MsrSiteEnterpriseFabric LiveEnterpriseFabric;

        public bool LanCapacityShortfall => LiveEnterpriseFabric != null
            ? LiveEnterpriseFabric.Access.AnyPortShortfall
            : (ManagedServers > 0 && ManagedServers > TotalLanMaxServers);

        // Server Groups (Pooled Compute + Storage Clusters) on this Data Cable Network
        public readonly List<MsrGroupSnapshot> Groups = new List<MsrGroupSnapshot>();
        public readonly MsrGroupSnapshot UnassignedGroup = new MsrGroupSnapshot
        {
            GroupName = "Unassigned",
            IsUnassigned = true
        };

        // Per-tier counts across all tiered hardware on this network (index 0..3 -> T1..T4)
        public readonly int[] HardwareByTier = new int[4];

        // Hot-Swap Firewall & Management Security state detected on this network
        public readonly List<MsrFirewallModuleItem> InstalledFirewalls = new List<MsrFirewallModuleItem>();
        public readonly List<MsrFirewallAppliance> InstalledFirewallAppliances = new List<MsrFirewallAppliance>();
        public MsrFirewallModuleItem PrimaryFirewall;
        public IMsrFirewallEndpoint PrimaryFirewallEndpoint;
        public MsrRack12U PrimaryFirewallRack;
        public bool PrimaryFirewallRackOnline;

        // Wired Stationeers Landing Pads on this Data Cable Network (for Orbital Freight Trading)
        public readonly List<MsrLandingPadSnapshot> LandingPads = new List<MsrLandingPadSnapshot>();

        // Optional offline UI preview overrides (always null in-game)
        internal bool? PreviewHasFirewall;
        internal string PreviewSecurityNetworkId;
        internal bool? PreviewHasPin;
        internal bool? PreviewWirelessEnabled;
        internal bool? PreviewHideNetworkId;

        public bool HasFirewall => PreviewHasFirewall ?? (PrimaryFirewallEndpoint != null || PrimaryFirewall != null);
        public string SecurityNetworkId => !string.IsNullOrEmpty(PreviewSecurityNetworkId)
            ? PreviewSecurityNetworkId
            : (PrimaryFirewallEndpoint != null ? PrimaryFirewallEndpoint.MgmtNetworkId
                : (PrimaryFirewall != null ? PrimaryFirewall.MgmtNetworkId : string.Empty));
        public bool HasPin => PreviewHasPin ?? (PrimaryFirewallEndpoint != null ? PrimaryFirewallEndpoint.HasPin
            : (PrimaryFirewall != null && PrimaryFirewall.HasPin));
        public bool WirelessEnabled => PreviewWirelessEnabled ?? (PrimaryFirewallEndpoint != null ? PrimaryFirewallEndpoint.WirelessEnabled
            : (PrimaryFirewall != null && PrimaryFirewall.WirelessEnabled));
        public bool HideNetworkId => PreviewHideNetworkId ?? (PrimaryFirewallEndpoint != null ? PrimaryFirewallEndpoint.HideNetworkId
            : (PrimaryFirewall != null && PrimaryFirewall.HideNetworkId));

        /// <summary>
        /// Deterministic hash of all visible racks, power states, mounted units, installed parts, and Firewall config.
        /// Lets the 3D monitor skip UI rebuilds completely when nothing changed.
        /// </summary>
        public int StateFingerprint { get; private set; }

        public static MsrNetworkSnapshot CaptureEmpty(string name = "DATACENTER NOC", bool hasDataNetwork = false)
        {
            var snap = new MsrNetworkSnapshot
            {
                NetworkName = string.IsNullOrWhiteSpace(name) ? "DATACENTER NOC" : name,
                HasDataNetwork = hasDataNetwork
            };
            snap.ComputeFingerprint();
            return snap;
        }

        private static readonly List<MsrRackSnapshot> _orderedRacksScratch = new List<MsrRackSnapshot>(16);
        private static readonly List<string> _haPoolKeysScratch = new List<string>(8);

        private sealed class ScopeRackComparer : IComparer<MsrRackSnapshot>
        {
            public long ScopeId;
            public int Compare(MsrRackSnapshot a, MsrRackSnapshot b) =>
                MsrHypervisorEngine.CompareRacks(ScopeId, a.ReferenceId, a.DisplayName, b.ReferenceId, b.DisplayName);
        }

        private sealed class ScopeMemberComparer : IComparer<MsrGroupMemberSnapshot>
        {
            public long ScopeId;
            public int Compare(MsrGroupMemberSnapshot a, MsrGroupMemberSnapshot b)
            {
                int rc = MsrHypervisorEngine.CompareRacks(
                    ScopeId,
                    a.Rack != null ? a.Rack.ReferenceId : 0L, a.Rack?.DisplayName,
                    b.Rack != null ? b.Rack.ReferenceId : 0L, b.Rack?.DisplayName);
                if (rc != 0) return rc;
                int slotA = a.Unit != null ? a.Unit.BottomU : 0;
                int slotB = b.Unit != null ? b.Unit.BottomU : 0;
                if (slotA != slotB) return slotB.CompareTo(slotA);
                int bayA = a.Unit != null ? a.Unit.BladeBayIndex : -1;
                int bayB = b.Unit != null ? b.Unit.BladeBayIndex : -1;
                return bayA.CompareTo(bayB);
            }
        }

        private sealed class RackOrderComparer : IComparer<MsrRackSnapshot>
        {
            public MsrSiteNetworkConfig SiteCfg;
            public int Compare(MsrRackSnapshot a, MsrRackSnapshot b)
            {
                int oa = SiteCfg != null ? SiteCfg.GetRackOrderIndex(a.ReferenceId) : -1;
                int ob = SiteCfg != null ? SiteCfg.GetRackOrderIndex(b.ReferenceId) : -1;
                if (oa >= 0 && ob >= 0) return oa.CompareTo(ob);
                if (oa >= 0) return -1;
                if (ob >= 0) return 1;
                return a.ReferenceId.CompareTo(b.ReferenceId);
            }
        }

        private static readonly ScopeRackComparer _scopeRackComparer = new ScopeRackComparer();
        private static readonly ScopeMemberComparer _scopeMemberComparer = new ScopeMemberComparer();
        private static readonly RackOrderComparer _rackOrderComparer = new RackOrderComparer();

        internal static void SortSnapshotRacks(MsrNetworkSnapshot snap)
        {
            if (snap == null || snap.Racks.Count <= 1) return;
            _scopeRackComparer.ScopeId = snap.ScopeId;
            snap.Racks.Sort(_scopeRackComparer);
            _scopeMemberComparer.ScopeId = snap.ScopeId;
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                MsrGroupSnapshot grp = snap.Groups[g];
                if (grp == null || grp.Members.Count <= 1) continue;
                grp.Members.Sort(_scopeMemberComparer);
            }
        }

        /// <summary>
        /// Offline UI Preview helper: rolls up all synthetic <see cref="MsrRackSnapshot"/> entries into
        /// network-wide capacity totals, cluster/quorum summaries, and state fingerprint without touching Unity.
        /// </summary>
        internal static void FinalizePreviewSnapshot(MsrNetworkSnapshot snap, IEnumerable<string> extraDefinedGroups = null)
        {
            if (snap == null) return;
            snap.Racks.Sort((a, b) => MsrSiteNetworkConfig.CompareNaturalNames(a.DisplayName, b.DisplayName));

            snap.OnlineRacks = 0;
            snap.StandbyRacks = 0;
            snap.UnpoweredRacks = 0;
            snap.UsedU = 0;
            snap.TotalWatts = 0f;
            snap.TotalIdleWatts = 0f;
            snap.TotalPeakWatts = 0f;
            snap.MaxRackTempC = 0f;
            snap.WarmRacks = 0;
            snap.ThrottlingRacks = 0;
            snap.ThermalShutdownRacks = 0;
            snap.EnvFaultRacks = 0;
            snap.ComputeServers = 0;
            snap.BladeEnclosures = 0;
            snap.StorageServers = 0;
            snap.NetworkChassis = 0;
            snap.BlankingPlates = 0;
            snap.ManagedLanPorts = 0;
            snap.TotalCpus = 0;
            snap.TotalRams = 0;
            snap.TotalGpus = 0;
            snap.TotalSsds = 0;
            snap.WarnSsds = 0;
            snap.FailedSsds = 0;
            snap.TotalLanModules = 0;
            snap.TotalWanModules = 0;
            snap.TotalFirewallModules = 0;
            snap.TotalCpuCores = 0;
            snap.TotalCpuMhz = 0f;
            snap.MaxCpuClockGhz = 0f;
            snap.TotalRamGb = 0;
            snap.TotalGpuCores = 0;
            snap.TotalGpuMhz = 0f;
            snap.MaxGpuClockGhz = 0f;
            snap.TotalGpuVramGb = 0;
            snap.TotalStorageTb = 0f;
            snap.TotalStorageThroughputGbps = 0f;
            snap.TotalLanMaxServers = 0;
            snap.TotalLanFabricGbps = 0f;
            snap.TotalWanBandwidthGbps = 0f;
            snap.TotalWanUplinks = 0;
            snap.BestWanTier = 0;
            snap.BestWanLatencyMs = 0;
            Array.Clear(snap.HardwareByTier, 0, snap.HardwareByTier.Length);

            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rs = snap.Racks[r];
                if (rs.IsOnline) snap.OnlineRacks++;
                else if (rs.HasPowerFault) snap.UnpoweredRacks++;
                else snap.StandbyRacks++;

                snap.UsedU += rs.UsedU;
                snap.TotalWatts += rs.Watts;

                for (int u = 0; u < rs.Units.Count; u++)
                {
                    MsrUnitSnapshot us = rs.Units[u];
                    us.FaultDomainRackRefId = rs.ReferenceId;
                    us.PowerFeedIndex = rs.PowerFeedIndex;
                    switch (us.Kind)
                    {
                        case MsrUnitKind.Compute2U:
                        case MsrUnitKind.Compute1U:
                            snap.ComputeServers++;
                            snap.ManagedLanPorts++;
                            break;
                        case MsrUnitKind.BladeChassis4U:
                            snap.BladeEnclosures++;
                            snap.ManagedLanPorts += us.LanPortDemand;
                            if (us.Blades != null)
                            {
                                for (int b = 0; b < us.Blades.Length; b++)
                                {
                                    MsrUnitSnapshot bl = us.Blades[b];
                                    if (bl == null) continue;
                                    snap.ComputeServers++;
                                    snap.TotalCpus += bl.CpuCount;
                                    snap.TotalRams += bl.RamCount;
                                    snap.TotalGpus += bl.GpuCount;
                                    CountSlotsByTier(bl.Slots, snap.HardwareByTier);
                                }
                            }
                            break;
                        case MsrUnitKind.Storage2U:
                            snap.StorageServers++;
                            snap.ManagedLanPorts++;
                            break;
                        case MsrUnitKind.Network1U:
                        case MsrUnitKind.AccessSwitch1U:
                        case MsrUnitKind.CoreSwitch2U:
                        case MsrUnitKind.WanRouter1U:
                        case MsrUnitKind.FirewallAppliance1U:
                            snap.NetworkChassis++;
                            break;
                        case MsrUnitKind.Blanking1U:
                            snap.BlankingPlates++;
                            break;
                    }

                    snap.TotalCpus += us.CpuCount;
                    snap.TotalRams += us.RamCount;
                    snap.TotalGpus += us.GpuCount;
                    snap.TotalSsds += us.SsdCount;
                    if (us.Kind == MsrUnitKind.Storage2U)
                    {
                        byte worstPct = 100;
                        byte warnCnt = 0;
                        byte failCnt = 0;
                        for (int s = 0; s < us.Slots.Count; s++)
                        {
                            MsrSlotSnapshot ss = us.Slots[s];
                            if (ss == null || !ss.IsOccupied || ss.InstalledKind != MsrComponentKind.Drive) continue;
                            if (ss.SmartHealthPct < worstPct) worstPct = ss.SmartHealthPct;
                            if (ss.SmartHealthPct == 0) failCnt++;
                            else if (ss.SmartHealthPct < 15) warnCnt++;
                        }
                        us.WorstDriveHealthPct = worstPct;
                        us.WarnDriveCount = warnCnt;
                        us.FailedDriveCount = failCnt;
                        snap.WarnSsds += warnCnt;
                        snap.FailedSsds += failCnt;
                        MsrStorageArrayState previewArr = MsrHypervisorEngine.GetStorageArrayState(us.ReferenceId);
                        if (previewArr != null)
                        {
                            PopulateUnitArrayFields(us, previewArr);
                            float dTb = previewArr.UsableTb - us.Specs.StorageTb;
                            float dIo = previewArr.EffectiveIoGbps - us.Specs.StorageThroughputGbps;
                            us.Specs.StorageTb = previewArr.UsableTb;
                            us.Specs.StorageThroughputGbps = previewArr.EffectiveIoGbps;
                            if (previewArr.IsNvmeStandby)
                            {
                                float savedW = us.Specs.IdleWatts * (1f - MsrStorageArrayMath.NvmeStandbyIdleWattFactor);
                                us.Specs.IdleWatts -= savedW;
                                rs.Specs.IdleWatts = Mathf.Max(0f, rs.Specs.IdleWatts - savedW);
                                rs.IdleWatts = rs.Specs.IdleWatts;
                                if (rs.IsOnline && !rs.IsHalted)
                                    rs.Watts = Mathf.Max(rs.IdleWatts, rs.Watts - savedW);
                            }
                            rs.Specs.StorageTb = Mathf.Max(0f, rs.Specs.StorageTb + dTb);
                            rs.Specs.StorageThroughputGbps = Mathf.Max(0f, rs.Specs.StorageThroughputGbps + dIo);
                        }
                    }
                    snap.TotalLanModules += us.LanCount;
                    snap.TotalWanModules += us.WanCount;
                    snap.TotalFirewallModules += us.FirewallCount;
                    CountSlotsByTier(us.Slots, snap.HardwareByTier);
                }

                if (rs.IsOnline)
                {
                    snap.TotalIdleWatts += rs.IdleWatts;
                    snap.TotalPeakWatts += rs.PeakWatts;

                    if (rs.ChassisTempC > snap.MaxRackTempC || snap.OnlineRacks == 1)
                        snap.MaxRackTempC = rs.ChassisTempC;
                    if (rs.ThermalStatus == MsrThermalStatus.Warm) snap.WarmRacks++;
                    else if (rs.ThermalStatus == MsrThermalStatus.Throttling) snap.ThrottlingRacks++;
                    else if (rs.ThermalStatus == MsrThermalStatus.Shutdown) snap.ThermalShutdownRacks++;
                    else if (rs.ThermalStatus == MsrThermalStatus.NoRoom || rs.ThermalStatus == MsrThermalStatus.LowPressure) snap.EnvFaultRacks++;

                    if (!rs.IsHalted)
                    {
                        snap.TotalCpuCores += rs.Specs.CpuCores;
                        snap.TotalCpuMhz += rs.Specs.CpuMhz;
                        if (rs.Specs.MaxCpuClockGhz > snap.MaxCpuClockGhz) snap.MaxCpuClockGhz = rs.Specs.MaxCpuClockGhz;
                        snap.TotalRamGb += rs.Specs.RamGb;
                        snap.TotalGpuCores += rs.Specs.GpuCores;
                        snap.TotalGpuMhz += rs.Specs.GpuMhz;
                        if (rs.Specs.MaxGpuClockGhz > snap.MaxGpuClockGhz) snap.MaxGpuClockGhz = rs.Specs.MaxGpuClockGhz;
                        snap.TotalGpuVramGb += rs.Specs.GpuVramGb;
                        snap.TotalStorageTb += rs.Specs.StorageTb;
                        snap.TotalStorageThroughputGbps += rs.Specs.StorageThroughputGbps;
                        snap.TotalLanMaxServers += rs.Specs.LanMaxServers;
                        snap.TotalLanFabricGbps += rs.Specs.LanFabricGbps;
                        snap.TotalWanBandwidthGbps += rs.Specs.WanBandwidthGbps;
                        snap.TotalWanUplinks += rs.Specs.WanMaxUplinks;
                        if (rs.Specs.BestWanTier > snap.BestWanTier)
                        {
                            snap.BestWanTier = rs.Specs.BestWanTier;
                            snap.BestWanLatencyMs = rs.Specs.BestWanLatencyMs;
                        }
                    }
                }
            }

            if (snap.ScopeId == 0L)
                snap.ScopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            SortSnapshotRacks(snap);

            MsrNetworkBridgeMergeService.CollectBridgedEstablishedScopesFromSnapshot(snap, snap.SdnDiagnostics.BridgedEstablishedScopes);
            snap.SdnDiagnostics.BridgedNetworksSummary = MsrNetworkBridgeMergeService.BuildBridgedSummaryString(
                snap.SdnDiagnostics.BridgedEstablishedScopes, snap);

            snap.UnassignedGroup.Members.Clear();
            BuildServerGroupSnapshots(snap, extraDefinedGroups);
            if (!MsrUiRuntime.IsPreviewMode)
            {
                MsrLandingPadScanner.CapturePadsForCableNetwork(snap.SourceCableNetwork, snap.LandingPads);
                snap.RawWanCardBandwidthGbps = snap.TotalWanBandwidthGbps;
                if (snap.ScopeId > 0L && MsrSatelliteDishService.TryGetSiteSummary(snap.ScopeId, out var satSum))
                {
                    snap.SatelliteSummary = satSum;
                    snap.WanRfJitterMs = satSum.AverageRfJitterMs;
                    if (MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Enforced)
                    {
                        snap.TotalWanBandwidthGbps = satSum.EffectiveWanBandwidthGbps;
                        snap.BestWanTier = satSum.EffectiveWanTier;
                        snap.BestWanLatencyMs = satSum.EffectiveWanLatencyMs;
                    }
                    var dishes = MsrSatelliteDishService.GetSiteDishes(snap.ScopeId);
                    snap.SatelliteDishes.Clear();
                    if (dishes != null)
                    {
                        for (int di = 0; di < dishes.Count; di++)
                            if (dishes[di] != null)
                                snap.SatelliteDishes.Add(dishes[di].Clone());
                    }
                }
                else
                {
                    snap.SatelliteSummary = default;
                    snap.SatelliteDishes.Clear();
                    snap.WanRfJitterMs = 0f;
                }
            }
            else
            {
                snap.RawWanCardBandwidthGbps = snap.TotalWanBandwidthGbps;
            }
            snap.ComputeFingerprint();
        }

        private static void CountSlotsByTier(List<MsrSlotSnapshot> slots, int[] byTier)
        {
            if (slots == null) return;
            for (int i = 0; i < slots.Count; i++)
            {
                int t = slots[i].InstalledTier;
                if (t >= 1 && t <= 4)
                    byTier[t - 1]++;
            }
        }

        private static readonly Comparison<MsrRackSnapshot> CompareRacksNatural =
            (a, b) => MsrSiteNetworkConfig.CompareNaturalNames(a.DisplayName, b.DisplayName);
        private static readonly Comparison<MsrUnitSnapshot> CompareUnitsByBottomUDesc =
            (a, b) => b.BottomU.CompareTo(a.BottomU);

        private struct WallboardCacheEntry
        {
            public CableNetwork CableNet;
            public int SimRev;
            public int HwRev;
            public float CapturedAt;
            public MsrNetworkSnapshot Snapshot;
        }

        private static readonly Dictionary<long, WallboardCacheEntry> WallboardCache =
            new Dictionary<long, WallboardCacheEntry>(8);

        public static void ClearWallboardCache()
        {
            WallboardCache.Clear();
        }

        private static int ComputeCurrentSimRev() =>
            MsrHypervisorEngine.StateRevision
            ^ (MsrResearchEngine.ResearchRevision << 12)
            ^ (MsrGlobalMarketEngine.HistoryRevision << 20)
            ^ (MsrTradingEngine.TradingRevision << 6);

        private static readonly List<long> _scratchRackIds = new List<long>(8);
        private static readonly List<int> _scratchRackCounts = new List<int>(8);
        private static readonly HashSet<long> _seenRackIdsScratch = new HashSet<long>();
        private static readonly Dictionary<string, MsrGroupSnapshot> _groupSnapByNameScratch =
            new Dictionary<string, MsrGroupSnapshot>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] _cpuSlotLabels = BuildSlotLabels("CPU ", 8);
        private static readonly string[] _ramSlotLabels = BuildSlotLabels("RAM ", 16);
        private static readonly string[] _gpuSlotLabels = BuildSlotLabels("GPU ", 8);
        private static readonly string[] _ssdSlotLabels = BuildSlotLabels("SSD BAY ", 16);
        private static readonly string[] _modSlotLabels = BuildSlotLabels("MOD BAY ", 8);

        private static string[] BuildSlotLabels(string prefix, int maxOneBased)
        {
            var arr = new string[maxOneBased + 1];
            arr[0] = prefix + "0";
            for (int i = 1; i <= maxOneBased; i++)
                arr[i] = prefix + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return arr;
        }

        private static string GetSlotLabel(string[] table, string prefix, int oneBasedIdx)
        {
            if (oneBasedIdx >= 0 && oneBasedIdx < table.Length)
                return table[oneBasedIdx];
            return prefix + oneBasedIdx.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string ResolveFastDisplayName(Thing thing, string fallback)
        {
            if (thing == null) return fallback;
            string custom = thing.CustomName;
            if (!string.IsNullOrWhiteSpace(custom)) return custom;
            string prefab = thing.PrefabName;
            if (!string.IsNullOrEmpty(prefab) && MsrPrefabNames.DisplayNames.TryGetValue(prefab, out string mapped))
                return mapped;
            string disp = thing.DisplayName;
            return string.IsNullOrWhiteSpace(disp) ? fallback : disp;
        }

        public static MsrNetworkSnapshot Capture(
            IComputer computer, IEnumerable<string> extraDefinedGroups = null, bool includeDetailedSlots = true)
        {
            CableNetwork net = computer != null ? computer.DataCableNetwork : null;
            bool canShareWallboardCache = false;
            if (net != null)
            {
                bool hasExtraGroups = false;
                if (extraDefinedGroups != null)
                {
                    foreach (string g in extraDefinedGroups)
                    {
                        if (!string.IsNullOrWhiteSpace(g)) { hasExtraGroups = true; break; }
                    }
                }
                canShareWallboardCache = !hasExtraGroups;
            }

            if (!includeDetailedSlots && canShareWallboardCache)
            {
                int simRev = ComputeCurrentSimRev();
                int hwRev = MsrRack12U.HardwareRevision;
                float now = Time.unscaledTime;
                if (WallboardCache.TryGetValue(net.ReferenceId, out WallboardCacheEntry cached) &&
                    ReferenceEquals(cached.CableNet, net) &&
                    cached.SimRev == simRev &&
                    cached.HwRev == hwRev &&
                    (now - cached.CapturedAt) < 0.65f &&
                    cached.Snapshot != null)
                {
                    return cached.Snapshot;
                }

                MsrNetworkSnapshot built = CaptureCore(computer, extraDefinedGroups, includeDetailedSlots: false);
                if (WallboardCache.Count >= 32)
                    WallboardCache.Clear();
                WallboardCache[net.ReferenceId] = new WallboardCacheEntry
                {
                    CableNet = net,
                    SimRev = simRev,
                    HwRev = hwRev,
                    CapturedAt = now,
                    Snapshot = built
                };
                return built;
            }

            return CaptureCore(computer, extraDefinedGroups, includeDetailedSlots);
        }

        private static MsrNetworkSnapshot CaptureCore(
            IComputer computer, IEnumerable<string> extraDefinedGroups, bool includeDetailedSlots)
        {
            var snap = new MsrNetworkSnapshot();
            if (computer == null)
            {
                FinalizeSnapshot(snap, preferFirewallName: true, extraDefinedGroups);
                return snap;
            }

            if (includeDetailedSlots)
            {
                Thing compThing = computer.AsThing();
                if (compThing != null && DiegeticLabelKit.TryGetCustomLabel(compThing, out string customLabel))
                    snap.TerminalLabel = customLabel;
            }

            snap.SourceCableNetwork = computer.DataCableNetwork;
            snap.CableNetworkId = computer.DataCableNetwork != null ? computer.DataCableNetwork.ReferenceId : 0L;
            snap.HasDataNetwork = computer.DataCableNetwork != null;
            List<ILogicable> devices = computer.DeviceList();
            if (devices != null && devices.Count > 0)
            {
                _seenRackIdsScratch.Clear();
                for (int i = 0; i < devices.Count; i++)
                {
                    if (devices[i] is MsrRack12U rack && rack != null && !rack.IsBeingDestroyed && _seenRackIdsScratch.Add(rack.ReferenceId))
                        AddRackToSnapshot(rack, snap, includeDetailedSlots);
                }
            }

            FinalizeSnapshot(snap, preferFirewallName: true, extraDefinedGroups);
            return snap;
        }

        public static MsrNetworkSnapshot CaptureFromCableNetwork(
            CableNetwork net, string fallbackName = "NET-01", IEnumerable<string> extraDefinedGroups = null, bool includeDetailedSlots = true)
        {
            var snap = new MsrNetworkSnapshot
            {
                NetworkName = string.IsNullOrWhiteSpace(fallbackName) ? "NET-01" : fallbackName,
                SourceCableNetwork = net,
                CableNetworkId = net != null ? net.ReferenceId : 0L,
                HasDataNetwork = net != null
            };

            if (net != null)
            {
                List<Device> devices = net.DataDeviceList;
                if (devices != null)
                {
                    _seenRackIdsScratch.Clear();
                    for (int i = 0; i < devices.Count; i++)
                    {
                        if (devices[i] is MsrRack12U rack && rack != null && !rack.IsBeingDestroyed && _seenRackIdsScratch.Add(rack.ReferenceId))
                            AddRackToSnapshot(rack, snap, includeDetailedSlots);
                    }
                }
            }

            FinalizeSnapshot(snap, preferFirewallName: true, extraDefinedGroups);
            return snap;
        }

        public static MsrNetworkSnapshot CaptureSingleRack(
            MsrRack12U rack, IEnumerable<string> extraDefinedGroups = null, bool includeDetailedSlots = true)
        {
            var snap = new MsrNetworkSnapshot
            {
                SourceCableNetwork = rack != null ? rack.DataCableNetwork : null,
                CableNetworkId = rack != null && rack.DataCableNetwork != null ? rack.DataCableNetwork.ReferenceId : 0L,
                HasDataNetwork = false,
                IsLocalSingleRack = true
            };

            if (rack != null && !rack.IsBeingDestroyed)
            {
                snap.NetworkName = string.IsNullOrWhiteSpace(rack.DisplayName) ? "LOCAL RACK" : rack.DisplayName;
                AddRackToSnapshot(rack, snap, includeDetailedSlots);
            }

            FinalizeSnapshot(snap, preferFirewallName: true, extraDefinedGroups);
            return snap;
        }

        private static void AddRackToSnapshot(MsrRack12U rack, MsrNetworkSnapshot snap, bool includeDetailedSlots = true)
        {
            MsrRackSnapshot rs = CaptureRack(rack, snap, includeDetailedSlots);
            snap.Racks.Add(rs);

            if (rs.IsOnline) snap.OnlineRacks++;
            else if (rs.HasPowerFault) snap.UnpoweredRacks++;
            else snap.StandbyRacks++;

            snap.UsedU += rs.UsedU;
            snap.TotalWatts += rs.Watts;

            if (rs.IsOnline)
            {
                snap.TotalIdleWatts += rs.IdleWatts;
                snap.TotalPeakWatts += rs.PeakWatts;

                if (rs.ChassisTempC > snap.MaxRackTempC || snap.OnlineRacks == 1)
                    snap.MaxRackTempC = rs.ChassisTempC;
                if (rs.ThermalStatus == MsrThermalStatus.Warm) snap.WarmRacks++;
                else if (rs.ThermalStatus == MsrThermalStatus.Throttling) snap.ThrottlingRacks++;
                else if (rs.ThermalStatus == MsrThermalStatus.Shutdown) snap.ThermalShutdownRacks++;
                else if (rs.ThermalStatus == MsrThermalStatus.NoRoom || rs.ThermalStatus == MsrThermalStatus.LowPressure) snap.EnvFaultRacks++;

                // Active network hardware pool comes strictly from online, non-halted racks (sealed room, >=20 kPa, not overheated)
                if (!rs.IsHalted)
                {
                    snap.TotalCpuCores += rs.Specs.CpuCores;
                    snap.TotalCpuMhz += rs.Specs.CpuMhz;
                    if (rs.Specs.MaxCpuClockGhz > snap.MaxCpuClockGhz) snap.MaxCpuClockGhz = rs.Specs.MaxCpuClockGhz;
                    snap.TotalRamGb += rs.Specs.RamGb;
                    snap.TotalGpuCores += rs.Specs.GpuCores;
                    snap.TotalGpuMhz += rs.Specs.GpuMhz;
                    if (rs.Specs.MaxGpuClockGhz > snap.MaxGpuClockGhz) snap.MaxGpuClockGhz = rs.Specs.MaxGpuClockGhz;
                    snap.TotalGpuVramGb += rs.Specs.GpuVramGb;
                    snap.TotalStorageTb += rs.Specs.StorageTb;
                    snap.TotalStorageThroughputGbps += rs.Specs.StorageThroughputGbps;
                    snap.TotalLanMaxServers += rs.Specs.LanMaxServers;
                    snap.TotalLanFabricGbps += rs.Specs.LanFabricGbps;
                    snap.TotalWanBandwidthGbps += rs.Specs.WanBandwidthGbps;
                    snap.TotalWanUplinks += rs.Specs.WanMaxUplinks;
                    if (rs.Specs.BestWanTier > snap.BestWanTier)
                    {
                        snap.BestWanTier = rs.Specs.BestWanTier;
                        snap.BestWanLatencyMs = rs.Specs.BestWanLatencyMs;
                    }
                }
            }
        }

        private static void FinalizeSnapshot(
            MsrNetworkSnapshot snap, bool preferFirewallName, IEnumerable<string> extraDefinedGroups = null)
        {
            snap.Racks.Sort(CompareRacksNatural);

            // Pick deterministic Primary Shared Firewall Endpoint (Shared 1U Firewall Appliance preferred over legacy
            // Starter Chassis Firewall card; Dedicated Customer Enclave Firewalls are excluded from site air-gap!).
            MsrFirewallModuleItem bestOnlineLegacy = null;
            MsrRack12U bestOnlineLegacyRack = null;
            MsrFirewallModuleItem bestAnyLegacy = null;
            MsrRack12U bestAnyLegacyRack = null;
            IMsrFirewallEndpoint bestOnlineEp = null;
            MsrRack12U bestOnlineEpRack = null;
            IMsrFirewallEndpoint bestAnyEp = null;
            MsrRack12U bestAnyEpRack = null;
            IMsrFirewallEndpoint offendingEp = null;
            MsrRack12U offendingRack = null;
            int onlineFwCount = 0;
            int hardenedOnlineFwCount = 0;
            bool hasEnterpriseSharedFw = false;

            snap.SdnDiagnostics.OnlineFirewalls.Clear();
            snap.SdnDiagnostics.DistinctNetworkIds.Clear();

            void ConsiderSharedEndpoint(IMsrFirewallEndpoint ep)
            {
                if (ep == null || ep.IsEndpointDestroyed || ep.IsDedicatedEnclave) return;
                bool online = ep.IsFirewallOnline(out MsrRack12U fwRack);
                bool isAppliance = ep is MsrFirewallAppliance;
                if (online)
                {
                    onlineFwCount++;
                    if (isAppliance) hasEnterpriseSharedFw = true;
                    if (ep is MsrFirewallModuleItem legacyMod)
                        snap.SdnDiagnostics.OnlineFirewalls.Add(legacyMod);

                    string netId = string.IsNullOrWhiteSpace(ep.MgmtNetworkId)
                        ? MsrFirewallModuleItem.DefaultNetworkId
                        : ep.MgmtNetworkId.Trim();
                    bool seenNetId = false;
                    for (int n = 0; n < snap.SdnDiagnostics.DistinctNetworkIds.Count; n++)
                    {
                        if (string.Equals(snap.SdnDiagnostics.DistinctNetworkIds[n], netId, StringComparison.OrdinalIgnoreCase))
                        {
                            seenNetId = true;
                            break;
                        }
                    }
                    if (!seenNetId)
                        snap.SdnDiagnostics.DistinctNetworkIds.Add(netId);

                    if (ep.HasPin && !ep.WirelessEnabled)
                    {
                        hardenedOnlineFwCount++;
                    }
                    else if (offendingEp == null || ep.FirewallRefId < offendingEp.FirewallRefId)
                    {
                        offendingEp = ep;
                        offendingRack = fwRack;
                    }

                    bool preferOnline = bestOnlineEp == null ||
                                        (isAppliance && !(bestOnlineEp is MsrFirewallAppliance)) ||
                                        (isAppliance == (bestOnlineEp is MsrFirewallAppliance) && ep.FirewallRefId < bestOnlineEp.FirewallRefId);
                    if (preferOnline)
                    {
                        bestOnlineEp = ep;
                        bestOnlineEpRack = fwRack;
                    }
                    if (ep is MsrFirewallModuleItem lm && (bestOnlineLegacy == null || lm.ReferenceId < bestOnlineLegacy.ReferenceId))
                    {
                        bestOnlineLegacy = lm;
                        bestOnlineLegacyRack = fwRack;
                    }
                }
                bool preferAny = bestAnyEp == null ||
                                 (isAppliance && !(bestAnyEp is MsrFirewallAppliance)) ||
                                 (isAppliance == (bestAnyEp is MsrFirewallAppliance) && ep.FirewallRefId < bestAnyEp.FirewallRefId);
                if (preferAny)
                {
                    bestAnyEp = ep;
                    bestAnyEpRack = fwRack;
                }
                if (ep is MsrFirewallModuleItem lmAny && (bestAnyLegacy == null || lmAny.ReferenceId < bestAnyLegacy.ReferenceId))
                {
                    bestAnyLegacy = lmAny;
                    bestAnyLegacyRack = fwRack;
                }
            }

            for (int i = 0; i < snap.InstalledFirewallAppliances.Count; i++)
                ConsiderSharedEndpoint(snap.InstalledFirewallAppliances[i]);
            for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
                ConsiderSharedEndpoint(snap.InstalledFirewalls[i]);

            snap.PrimaryFirewall = bestOnlineLegacy ?? bestAnyLegacy;
            if (bestOnlineEp != null)
            {
                snap.PrimaryFirewallEndpoint = bestOnlineEp;
                snap.PrimaryFirewallRack = bestOnlineEpRack;
                snap.PrimaryFirewallRackOnline = true;
            }
            else if (bestAnyEp != null)
            {
                snap.PrimaryFirewallEndpoint = bestAnyEp;
                snap.PrimaryFirewallRack = bestAnyEpRack;
                snap.PrimaryFirewallRackOnline = false;
            }

            if (snap.PrimaryFirewallEndpoint != null && snap.PrimaryFirewallRackOnline && onlineFwCount > 0)
            {
                int unhardened = onlineFwCount - hardenedOnlineFwCount;
                if (hardenedOnlineFwCount > 0 && unhardened == 0)
                {
                    snap.SecurityLevel = MsrSecurityLevel.HardenedBlackBox;
                    snap.IsBridgedAirGapBroken = false;
                }
                else
                {
                    snap.SecurityLevel = MsrSecurityLevel.EncryptedPerimeter;
                    snap.IsBridgedAirGapBroken = hardenedOnlineFwCount > 0 && unhardened > 0;
                }
            }
            else
            {
                snap.SecurityLevel = MsrSecurityLevel.AirGappedUnprotected;
                snap.IsBridgedAirGapBroken = false;
            }

            MsrRack12U firstRack = snap.Racks.Count > 0 ? snap.Racks[0].RackRef : null;
            if (snap.CableNetworkId <= 0L && snap.SourceCableNetwork != null)
                snap.CableNetworkId = snap.SourceCableNetwork.ReferenceId;
            if (snap.CableNetworkId <= 0L && firstRack?.DataCableNetwork != null)
                snap.CableNetworkId = firstRack.DataCableNetwork.ReferenceId;

            snap.ScopeId = MsrHypervisorContext.GetNetworkScopeId(snap.SourceCableNetwork, firstRack);
            if (snap.ScopeId == 0L)
                snap.ScopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            if (snap.ScopeId > 0L && MsrHypervisorEngine.TryGetLiveSiteFabric(snap.ScopeId, out MsrSiteEnterpriseFabric liveFab))
                snap.LiveEnterpriseFabric = liveFab;
            SortSnapshotRacks(snap);

            // Match MsrHypervisorNetworkTopology: Enterprise sites trunk 4U Blade Enclosures directly to the 2U Core Switch
            // (0 Access Switch ports consumed), whereas legacy Starter-only sites keep the 4-port Starter LAN accounting.
            bool snapHasEnterpriseAppliances = false;
            int legacyBladePortsInSnap = 0;
            for (int ri = 0; ri < snap.Racks.Count; ri++)
            {
                var uList = snap.Racks[ri].Units;
                for (int ui = 0; ui < uList.Count; ui++)
                {
                    MsrUnitSnapshot un = uList[ui];
                    if (un.Kind == MsrUnitKind.AccessSwitch1U || un.Kind == MsrUnitKind.CoreSwitch2U ||
                        un.Kind == MsrUnitKind.WanRouter1U || un.Kind == MsrUnitKind.FirewallAppliance1U)
                    {
                        snapHasEnterpriseAppliances = true;
                    }
                    else if (un.Kind == MsrUnitKind.BladeChassis4U)
                    {
                        legacyBladePortsInSnap += un.LanPortDemand;
                    }
                }
            }
            if (snapHasEnterpriseAppliances && legacyBladePortsInSnap > 0)
                snap.ManagedLanPorts = Math.Max(0, snap.ManagedLanPorts - legacyBladePortsInSnap);

            MsrNetworkBridgeMergeService.CollectBridgedEstablishedScopesFromSnapshot(snap, snap.SdnDiagnostics.BridgedEstablishedScopes);
            snap.SdnDiagnostics.BridgedNetworksSummary = MsrNetworkBridgeMergeService.BuildBridgedSummaryString(
                snap.SdnDiagnostics.BridgedEstablishedScopes, snap);

            IMsrFirewallEndpoint primFwForName = snap.PrimaryFirewallEndpoint ?? snap.PrimaryFirewall;
            if (snap.SdnDiagnostics.HasPendingBridgeMerge)
            {
                // Bridge Hold active: display the primary (lowest SiteNumber) bridged network without allocating a new ID
                long leadScope = snap.SdnDiagnostics.BridgedEstablishedScopes[0];
                MsrSiteNetworkConfig leadCfg = MsrHypervisorContext.FindSiteNetworkConfig(leadScope);
                snap.SiteNumber = leadCfg != null ? leadCfg.SiteNumber : 1;
                snap.CustomSiteName = leadCfg != null ? (leadCfg.CustomSiteName ?? string.Empty) : string.Empty;
                string fwCustom = preferFirewallName && primFwForName != null
                    ? primFwForName.MgmtNetworkId
                    : null;
                snap.NetworkName = leadCfg != null
                    ? leadCfg.GetDisplayName(fwCustom)
                    : MsrSiteNetworkConfig.FormatDefaultNetworkCode(snap.SiteNumber);
            }
            else if (snap.ScopeId > 0L)
            {
                // Pure read-only lookup: NEVER mutate SiteNetworkConfigs from snapshot capture (avoids minting
                // phantom SITE| entries during CableNetwork.RebuildNetwork / Merge / XmlSaveLoad.LoadWorld!).
                MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.FindSiteNetworkConfig(snap.ScopeId);
                snap.SiteNumber = siteCfg != null ? siteCfg.SiteNumber : 0;
                snap.CustomSiteName = siteCfg != null ? (siteCfg.CustomSiteName ?? string.Empty) : string.Empty;
                string fwCustom = preferFirewallName && primFwForName != null
                    ? primFwForName.MgmtNetworkId
                    : null;
                snap.NetworkName = siteCfg != null
                    ? siteCfg.GetDisplayName(fwCustom)
                    : (!string.IsNullOrWhiteSpace(fwCustom) &&
                       !string.Equals(fwCustom, MsrFirewallModuleItem.DefaultNetworkId, StringComparison.OrdinalIgnoreCase)
                        ? fwCustom
                        : MsrSiteNetworkConfig.FormatDefaultNetworkCode(1));
            }
            else if (preferFirewallName && primFwForName != null &&
                     !string.IsNullOrWhiteSpace(primFwForName.MgmtNetworkId) &&
                     !string.Equals(primFwForName.MgmtNetworkId, MsrFirewallModuleItem.DefaultNetworkId, StringComparison.OrdinalIgnoreCase))
            {
                snap.NetworkName = primFwForName.MgmtNetworkId;
            }
            else
            {
                snap.NetworkName = snap.CableNetworkId > 0L
                    ? $"Unlinked (Wire #{snap.CableNetworkId})"
                    : "Unlinked Network";
            }

            int consoleCount = 0;
            foreach (MsrRackControlMotherboard mobo in MsrRackControlMotherboard.ActiveMotherboards)
            {
                if (mobo == null || mobo.IsBeingDestroyed || mobo.IsLaptopHost || mobo.ParentComputer == null)
                    continue;
                if (snap.SourceCableNetwork != null)
                {
                    if (mobo.ParentComputer.DataCableNetwork == snap.SourceCableNetwork)
                        consoleCount++;
                }
                else if (firstRack != null)
                {
                    var devList = mobo.ParentComputer.DeviceList();
                    if (devList != null && devList.Contains(firstRack))
                        consoleCount++;
                }
            }

            MsrSdnDiagnostics sdn = snap.SdnDiagnostics;
            sdn.OnlineFirewallCount = onlineFwCount;
            sdn.HardenedOnlineFirewallCount = hardenedOnlineFwCount;
            sdn.HasEnterpriseSharedFirewall = hasEnterpriseSharedFw;
            sdn.HasConflictingNetworkIds = sdn.DistinctNetworkIds.Count > 1;
            sdn.ConflictingNetworkIdsSummary = sdn.DistinctNetworkIds.Count > 1
                ? string.Join(" / ", sdn.DistinctNetworkIds)
                : string.Empty;
            sdn.IsBridgedAirGapBroken = snap.IsBridgedAirGapBroken;
            sdn.ConnectedConsoleCount = consoleCount;
            if (offendingEp != null)
            {
                sdn.OffendingFirewallRefId = offendingEp.FirewallRefId;
                sdn.OffendingFirewallRackRefId = offendingRack != null ? offendingRack.ReferenceId : 0L;
                sdn.OffendingFirewallDisplayName = string.IsNullOrWhiteSpace(offendingEp.MgmtNetworkId)
                    ? offendingEp.FirewallDisplayName
                    : $"{offendingEp.MgmtNetworkId} ({offendingEp.FirewallDisplayName})";
            }

            BuildServerGroupSnapshots(snap, extraDefinedGroups);
            if (!MsrUiRuntime.IsPreviewMode)
            {
                MsrLandingPadScanner.CapturePadsForCableNetwork(snap.SourceCableNetwork, snap.LandingPads);
                snap.RawWanCardBandwidthGbps = snap.TotalWanBandwidthGbps;
                if (snap.ScopeId > 0L && MsrSatelliteDishService.TryGetSiteSummary(snap.ScopeId, out var satSum))
                {
                    snap.SatelliteSummary = satSum;
                    snap.WanRfJitterMs = satSum.AverageRfJitterMs;
                    if (MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Enforced)
                    {
                        snap.TotalWanBandwidthGbps = satSum.EffectiveWanBandwidthGbps;
                        snap.BestWanTier = satSum.EffectiveWanTier;
                        snap.BestWanLatencyMs = satSum.EffectiveWanLatencyMs;
                    }
                    var dishes = MsrSatelliteDishService.GetSiteDishes(snap.ScopeId);
                    snap.SatelliteDishes.Clear();
                    if (dishes != null)
                    {
                        for (int di = 0; di < dishes.Count; di++)
                            if (dishes[di] != null)
                                snap.SatelliteDishes.Add(dishes[di].Clone());
                    }
                }
                else
                {
                    snap.SatelliteSummary = default;
                    snap.SatelliteDishes.Clear();
                    snap.WanRfJitterMs = 0f;
                }
            }
            else
            {
                snap.RawWanCardBandwidthGbps = snap.TotalWanBandwidthGbps;
            }

            // Multiplayer Client / pre-tick fallback: rebuild the 5-layer Enterprise Fabric deterministically
            // from local rack topology + Host-synced traffic telemetry (FTEL|/FUTL|/FDTL|) so MP clients see
            // exact Access port attachment, Core trunks/backplane, Dedicated Firewalls, and triage alerts!
            if (snap.LiveEnterpriseFabric == null && snap.Racks.Count > 0)
                snap.LiveEnterpriseFabric = BuildClientEnterpriseFabricFromSnapshot(snap);

            snap.ComputeFingerprint();
        }

        private static MsrSiteEnterpriseFabric BuildClientEnterpriseFabricFromSnapshot(MsrNetworkSnapshot snap)
        {
            var fab = new MsrSiteEnterpriseFabric();
            if (snap == null) return fab;

            MsrSiteNetworkConfig siteCfg = snap.ScopeId > 0L
                ? MsrHypervisorContext.FindSiteNetworkConfig(snap.ScopeId)
                : null;

            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rk = snap.Racks[r];
                if (rk == null) continue;
                bool rackActive = rk.IsOnline && !rk.IsHalted;
                int pFeed = rk.PowerFeedIndex;

                for (int u = 0; u < rk.Units.Count; u++)
                {
                    MsrUnitSnapshot un = rk.Units[u];
                    if (un == null) continue;
                    MsrUnitCapacity cap = un.Specs;

                    if (un.Kind == MsrUnitKind.Compute1U || un.Kind == MsrUnitKind.Compute2U || un.Kind == MsrUnitKind.Storage2U)
                    {
                        long pinSw = siteCfg != null ? siteCfg.GetServerAccessPin(un.ReferenceId) : 0L;
                        bool dualHomed = siteCfg != null && siteCfg.IsServerDualHomed(un.ReferenceId);
                        fab.AddManagedServer(new MsrServerAccessInput
                        {
                            UnitRefId = un.ReferenceId,
                            RackRefId = rk.ReferenceId,
                            PinnedSwitchRefId = pinSw,
                            DualHomedRequested = dualHomed,
                            IsOnline = rackActive
                        });
                    }
                    else if (un.Kind == MsrUnitKind.BladeChassis4U)
                    {
                        if (un.SeatedBladeCount > 0)
                            fab.PopulatedBladeEnclosureCount++;
                    }
                    else if (un.Kind == MsrUnitKind.AccessSwitch1U)
                    {
                        fab.AddAccessSwitch(new MsrAccessSwitchNode
                        {
                            UnitRefId = un.ReferenceId,
                            RackRefId = rk.ReferenceId,
                            PowerFeedIndex = pFeed,
                            TotalPorts = cap.LanMaxServers,
                            UplinkGbps = cap.LanFabricGbps,
                            IsOnline = rackActive,
                            IsStarterChassis = false
                        });
                    }
                    else if (un.Kind == MsrUnitKind.CoreSwitch2U)
                    {
                        fab.AddCoreSwitch(new MsrCoreSwitchNode
                        {
                            UnitRefId = un.ReferenceId,
                            RackRefId = rk.ReferenceId,
                            PowerFeedIndex = pFeed,
                            TrunkPorts = cap.CoreTrunkPorts,
                            BackplaneGbps = cap.CoreBackplaneGbps,
                            IsOnline = rackActive
                        });
                    }
                    else if (un.Kind == MsrUnitKind.WanRouter1U)
                    {
                        fab.WanRouterCount++;
                        if (rackActive) fab.OnlineWanRouterCount++;
                    }
                    else if (un.Kind == MsrUnitKind.FirewallAppliance1U)
                    {
                        MsrFirewallAppliance fwApp = un.UnitRef as MsrFirewallAppliance;
                        bool hasMod = cap.FirewallCount > 0;
                        float avgMult = ComputeSnapshotUnitCryptoOverhead(un);
                        fab.AddFirewall(new MsrFirewallNode
                        {
                            UnitRefId = un.ReferenceId,
                            RackRefId = rk.ReferenceId,
                            PowerFeedIndex = pFeed,
                            InspectedGbps = cap.FirewallInspectedGbps,
                            MaxVlans = cap.FirewallMaxVlans,
                            MaxTunnels = cap.FirewallMaxTunnels,
                            CryptoOverheadMult = avgMult,
                            BestTier = cap.BestFirewallTier,
                            IsOnline = rackActive,
                            HasInstalledModule = hasMod,
                            IsStarterLegacyModule = false,
                            HasPin = fwApp != null && fwApp.HasPin,
                            WirelessEnabled = fwApp != null && fwApp.WirelessEnabled,
                            IsDedicated = fwApp != null && fwApp.IsDedicated,
                            BoundContractId = fwApp != null ? fwApp.BoundContractId : 0,
                            WanThrottleScale = 1.0f
                        });
                    }
                    else if (un.Kind == MsrUnitKind.Network1U)
                    {
                        fab.StarterChassisCount++;
                        if (rackActive) fab.OnlineStarterChassisCount++;
                        if (cap.LanMaxServers > 0)
                        {
                            fab.AddAccessSwitch(new MsrAccessSwitchNode
                            {
                                UnitRefId = un.ReferenceId,
                                RackRefId = rk.ReferenceId,
                                PowerFeedIndex = pFeed,
                                TotalPorts = cap.LanMaxServers,
                                UplinkGbps = cap.LanFabricGbps,
                                IsOnline = rackActive,
                                IsStarterChassis = true
                            });
                        }
                        for (int sl = 0; sl < un.Slots.Count; sl++)
                        {
                            MsrSlotSnapshot ss = un.Slots[sl];
                            if (ss != null && ss.IsOccupied && ss.InstalledKind == MsrComponentKind.FirewallModule && ss.FirewallRef != null)
                            {
                                MsrFirewallModuleItem fw = ss.FirewallRef;
                                MsrFirewallSpec fSpec = MsrHardwareSpecs.GetFirewall(fw.Tier);
                                fab.AddFirewall(new MsrFirewallNode
                                {
                                    UnitRefId = fw.ReferenceId,
                                    RackRefId = rk.ReferenceId,
                                    PowerFeedIndex = pFeed,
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
                            }
                        }
                    }
                }
            }

            fab.Access = MsrNetworkFabricMath.EvaluateAccessSwitching(
                fab.AccessSwitches, fab.AccessSwitchCount, fab.ServerInputs, fab.ServerCount, fab.ServerAssignments);

            float totalSiteWanGbps = 0f;
            float totalSiteEncGbps = 0f;
            if (snap.ScopeId > 0L &&
                MsrHypervisorContext.SyncedFabricTelemetryByScopeId.TryGetValue(snap.ScopeId, out var tel) &&
                tel != null)
            {
                fab.TieredWan = tel.TieredWan;
                fab.CrossSwitchLanGbps = tel.CrossSwitchLanGbps;
                fab.NorthSouthSharedWanGbps = tel.NorthSouthSharedWanGbps;
                fab.NorthSouthSharedEncryptedGbps = tel.NorthSouthSharedEncryptedGbps;
                fab.TransferSharedWanGbps = tel.TransferSharedWanGbps;
                fab.TransferSharedEncryptedGbps = tel.TransferSharedEncryptedGbps;
                totalSiteWanGbps = tel.TotalSiteWanTrafficGbps;
                totalSiteEncGbps = tel.NorthSouthSharedEncryptedGbps + tel.TransferSharedEncryptedGbps;

                foreach (var kv in tel.AccessUplinkTrafficBySwitchId)
                    fab.RecordAccessSwitchUplinkTraffic(kv.Key, kv.Value);
                foreach (var kv in tel.DedicatedFwWanByRefId)
                {
                    float enc = tel.DedicatedFwEncByRefId.TryGetValue(kv.Key, out float eVal) ? eVal : 0f;
                    if (kv.Value > 0.001f)
                    {
                        fab.DedicatedFwLiveWanGbps[kv.Key] = kv.Value;
                        if (enc > 0.001f) fab.DedicatedFwLiveEncGbps[kv.Key] = enc;
                    }
                }
            }
            else if (snap.SatelliteSummary.TieredWan.TotalCardGbps > 0.001f)
            {
                fab.TieredWan = snap.SatelliteSummary.TieredWan;
            }

            fab.FinalizeLiveTrafficPhysics(totalSiteWanGbps, totalSiteEncGbps);
            return fab;
        }

        private static float ComputeSnapshotUnitCryptoOverhead(MsrUnitSnapshot un)
        {
            if (un?.Slots == null || un.Slots.Count == 0)
                return un != null && un.Specs.BestFirewallTier > 0 ? MsrHardwareSpecs.GetFirewall(un.Specs.BestFirewallTier).CryptoOverheadMult : 1.40f;
            float wSum = 0f, bwSum = 0f;
            for (int i = 0; i < un.Slots.Count; i++)
            {
                MsrSlotSnapshot ss = un.Slots[i];
                if (ss != null && ss.IsOccupied && ss.InstalledKind == MsrComponentKind.FirewallModule && ss.InstalledTier > 0)
                {
                    MsrFirewallSpec sp = MsrHardwareSpecs.GetFirewall(ss.InstalledTier);
                    wSum += sp.CryptoOverheadMult * sp.InspectedGbps;
                    bwSum += sp.InspectedGbps;
                }
            }
            return bwSum > 0.01f ? (wSum / bwSum) : 1.40f;
        }

        private static readonly Dictionary<CableNetwork, int> _snapPowerFeedScratch = new Dictionary<CableNetwork, int>(8);

        private static void AssignSnapshotRackPowerFeeds(MsrNetworkSnapshot snap)
        {
            if (snap == null || snap.Racks.Count == 0) return;

            bool anyLiveRack = false;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                if (snap.Racks[r]?.RackRef != null) { anyLiveRack = true; break; }
            }

            if (anyLiveRack)
            {
                // Match MsrHypervisorNetworkTopology's deterministic RackOrder -> ReferenceId ordering
                MsrSiteNetworkConfig siteCfg = snap.ScopeId > 0L
                    ? MsrHypervisorContext.FindSiteNetworkConfig(snap.ScopeId)
                    : null;
                _orderedRacksScratch.Clear();
                for (int r = 0; r < snap.Racks.Count; r++)
                    _orderedRacksScratch.Add(snap.Racks[r]);
                _rackOrderComparer.SiteCfg = siteCfg;
                _orderedRacksScratch.Sort(_rackOrderComparer);
                _rackOrderComparer.SiteCfg = null;

                _snapPowerFeedScratch.Clear();
                int nextIdx = 1;
                for (int i = 0; i < _orderedRacksScratch.Count; i++)
                {
                    MsrRackSnapshot rs = _orderedRacksScratch[i];
                    CableNetwork pNet = rs.RackRef != null && rs.RackRef.PowerCable != null
                        ? rs.RackRef.PowerCable.CableNetwork
                        : null;
                    if (pNet == null)
                    {
                        rs.PowerFeedIndex = 0;
                    }
                    else
                    {
                        if (!_snapPowerFeedScratch.TryGetValue(pNet, out int feedIdx))
                        {
                            feedIdx = nextIdx++;
                            _snapPowerFeedScratch[pNet] = feedIdx;
                        }
                        rs.PowerFeedIndex = feedIdx;
                    }
                }
                _orderedRacksScratch.Clear();
            }

            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rs = snap.Racks[r];
                if (rs == null) continue;
                for (int u = 0; u < rs.Units.Count; u++)
                {
                    MsrUnitSnapshot us = rs.Units[u];
                    if (us == null) continue;
                    us.FaultDomainRackRefId = rs.ReferenceId;
                    us.PowerFeedIndex = rs.PowerFeedIndex;
                }
            }
        }

        private static void BuildServerGroupSnapshots(MsrNetworkSnapshot snap, IEnumerable<string> extraDefinedGroups)
        {
            AssignSnapshotRackPowerFeeds(snap);
            var byName = _groupSnapByNameScratch;
            byName.Clear();

            if (extraDefinedGroups != null)
            {
                foreach (string raw in extraDefinedGroups)
                {
                    string clean = MsrServerGroups.SanitizeGroupName(raw);
                    if (!string.IsNullOrEmpty(clean) && !byName.ContainsKey(clean))
                        byName[clean] = new MsrGroupSnapshot { GroupName = clean };
                }
            }

            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                bool rackActive = rack.IsOnline && !rack.IsHalted;

                for (int u = 0; u < rack.Units.Count; u++)
                {
                    MsrUnitSnapshot unit = rack.Units[u];
                    if (unit.Kind == MsrUnitKind.BladeChassis4U && unit.Blades != null)
                    {
                        for (int b = 0; b < unit.Blades.Length; b++)
                        {
                            if (unit.Blades[b] != null)
                                AddMemberToGroupSnapshot(snap, byName, rack, rackActive, unit.Blades[b]);
                        }
                        continue;
                    }
                    if (!unit.IsCompute && unit.Kind != MsrUnitKind.Storage2U)
                        continue;

                    AddMemberToGroupSnapshot(snap, byName, rack, rackActive, unit);
                }
            }

            snap.Groups.Clear();
            foreach (var kv in byName)
                snap.Groups.Add(kv.Value);
            snap.Groups.Sort((a, b) => string.Compare(a.GroupName, b.GroupName, StringComparison.OrdinalIgnoreCase));

            for (int i = 0; i < snap.Groups.Count; i++)
            {
                MsrGroupSnapshot grp = snap.Groups[i];
                MsrVeClusterConfig cfg = snap.ScopeId != 0L
                    ? MsrHypervisorContext.FindClusterConfig(snap.ScopeId, grp.GroupName)
                    : null;
                grp.HaPolicy = cfg != null ? cfg.HaPolicy : MsrClusterHaPolicy.AutoQuorum;
                grp.DrsMode = cfg != null ? cfg.DrsMode : MsrClusterDrsMode.Manual;
                grp.Role = cfg != null ? cfg.Role : MsrClusterRole.Production;
                grp.ClusterColorIndex = cfg != null ? MsrHypervisorContext.NormalizeClusterColorIndex(cfg.ColorIndex) : -1;

                _scratchRackIds.Clear();
                _scratchRackCounts.Clear();
                int maxInRack = 0;
                for (int m = 0; m < grp.Members.Count; m++)
                {
                    MsrGroupMemberSnapshot mem = grp.Members[m];
                    if (mem?.Unit == null || !mem.Unit.IsCompute || mem.Rack == null)
                        continue;
                    long rid = mem.Rack.ReferenceId;
                    int foundIdx = -1;
                    for (int k = 0; k < _scratchRackIds.Count; k++)
                    {
                        if (_scratchRackIds[k] == rid) { foundIdx = k; break; }
                    }
                    if (foundIdx >= 0)
                    {
                        int c = _scratchRackCounts[foundIdx] + 1;
                        _scratchRackCounts[foundIdx] = c;
                        if (c > maxInRack) maxInRack = c;
                    }
                    else
                    {
                        _scratchRackIds.Add(rid);
                        _scratchRackCounts.Add(1);
                        if (1 > maxInRack) maxInRack = 1;
                    }
                }

                grp.DistinctComputeRackCount = _scratchRackIds.Count;
                int quorumNeeded = grp.TotalRegisteredComputeHosts >= 3
                    ? (grp.TotalRegisteredComputeHosts / 2) + 1
                    : 0;
                grp.QuorumNeeded = quorumNeeded;
                grp.HasSingleRackQuorumRisk = grp.TotalRegisteredComputeHosts >= 3 &&
                    (grp.DistinctComputeRackCount < 2 || maxInRack > grp.TotalRegisteredComputeHosts - quorumNeeded);
                grp.HasQuorum = grp.TotalRegisteredComputeHosts >= 3 &&
                                grp.HaPolicy == MsrClusterHaPolicy.AutoQuorum &&
                                (grp.OnlineActiveComputeHosts + grp.PlannedMaintComputeHosts) >= quorumNeeded &&
                                grp.OnlineActiveComputeHosts >= 2;

                int offlineSplitVms = 0;
                if (snap.ScopeId != 0L && grp.TotalRegisteredComputeHosts >= 2 && !grp.HasQuorum)
                {
                    var contracts = MsrHypervisorContext.ActiveContracts;
                    for (int ci = 0; ci < contracts.Count; ci++)
                    {
                        MsrActiveContract c = contracts[ci];
                        if (c == null) continue;
                        if (c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                        if (!string.Equals(c.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase)) continue;
                        bool inSnap = c.AnchorRackRefId == 0L;
                        if (!inSnap)
                        {
                            for (int r = 0; r < snap.Racks.Count; r++)
                            {
                                if (snap.Racks[r].ReferenceId == c.AnchorRackRefId) { inSnap = true; break; }
                            }
                        }
                        if (!inSnap) continue;
                        for (int vi = 0; vi < c.Vms.Count; vi++)
                        {
                            MsrVmInstance vm = c.Vms[vi];
                            if (vm == null || vm.IsMaintenanceParked || vm.Status != MsrVmStatus.Offline || vm.HostComputeRefId == 0L)
                                continue;
                            bool hostOnlineActive = false;
                            for (int m = 0; m < grp.Members.Count; m++)
                            {
                                MsrGroupMemberSnapshot mem = grp.Members[m];
                                if (mem?.Unit != null && mem.Rack != null &&
                                    mem.Unit.ReferenceId == vm.HostComputeRefId &&
                                    mem.Rack.IsOnline && !mem.Rack.IsHalted &&
                                    mem.Unit.MaintenanceState == MsrHostMaintenanceState.Active)
                                {
                                    hostOnlineActive = true;
                                    break;
                                }
                            }
                            if (!hostOnlineActive)
                                offlineSplitVms++;
                        }
                    }
                }
                grp.SplitQuorumOfflineVms = offlineSplitVms;
                grp.IsSplitQuorumFault = grp.TotalRegisteredComputeHosts >= 2 && !grp.HasQuorum && offlineSplitVms > 0;

                // Recompute OnlineStorageTb using Stage 3 disjoint-host water-filling bound per zpool (exact for RF=1/2/3!)
                if (grp.StorageCount > 0 && cfg != null)
                {
                    bool anyHaPool = cfg.DefaultPoolRedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
                    for (int sp = 0; !anyHaPool && sp < cfg.StoragePools.Count; sp++)
                        if (cfg.StoragePools[sp] != null && cfg.StoragePools[sp].RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                            anyHaPool = true;
                    if (anyHaPool)
                    {
                        float rawGroupOnlineStorageTb = grp.OnlineStorageTb;
                        _haPoolKeysScratch.Clear();
                        for (int m = 0; m < grp.Members.Count; m++)
                        {
                            MsrGroupMemberSnapshot mem = grp.Members[m];
                            if (mem?.Unit == null || mem.Unit.Kind != MsrUnitKind.Storage2U) continue;
                            if (mem.Rack == null || !mem.Rack.IsOnline || mem.Rack.IsHalted) continue;
                            if (mem.Unit.MaintenanceState != MsrHostMaintenanceState.Active) continue;
                            string pk = MsrStorageArrayMath.SanitizePoolName(mem.Unit.ArrayPoolName);
                            bool exists = false;
                            for (int j = 0; j < _haPoolKeysScratch.Count; j++)
                                if (string.Equals(_haPoolKeysScratch[j], pk, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                            if (!exists) _haPoolKeysScratch.Add(pk);
                        }
                        float effTotalTb = 0f;
                        for (int p = 0; p < _haPoolKeysScratch.Count; p++)
                        {
                            string pk = _haPoolKeysScratch[p];
                            MsrStoragePoolRedundancyMode rMode = cfg.GetStoragePoolRedundancyMode(pk);
                            float sum = 0f, max1 = 0f, max2 = 0f;
                            int cnt = 0;
                            for (int m = 0; m < grp.Members.Count; m++)
                            {
                                MsrGroupMemberSnapshot mem = grp.Members[m];
                                if (mem?.Unit == null || mem.Unit.Kind != MsrUnitKind.Storage2U) continue;
                                if (mem.Rack == null || !mem.Rack.IsOnline || mem.Rack.IsHalted) continue;
                                if (mem.Unit.MaintenanceState != MsrHostMaintenanceState.Active) continue;
                                if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(mem.Unit.ArrayPoolName), pk, StringComparison.OrdinalIgnoreCase)) continue;
                                float tb = mem.Unit.Specs.StorageTb;
                                if (tb <= 0.0001f) continue;
                                cnt++;
                                sum += tb;
                                if (tb >= max1) { max2 = max1; max1 = tb; }
                                else if (tb > max2) { max2 = tb; }
                            }
                            effTotalTb += MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(sum, max1, max2, cnt, rMode);
                        }
                        grp.OnlineStorageTb = effTotalTb;
                        float haDiff = rawGroupOnlineStorageTb - effTotalTb;
                        if (haDiff > 0.001f)
                            snap.TotalStorageTb = Mathf.Max(0f, snap.TotalStorageTb - haDiff);
                    }
                }
            }
        }

        private static void AddMemberToGroupSnapshot(
            MsrNetworkSnapshot snap,
            Dictionary<string, MsrGroupSnapshot> byName,
            MsrRackSnapshot rack,
            bool rackActive,
            MsrUnitSnapshot unit)
        {
            MsrGroupSnapshot targetGroup;
            if (string.IsNullOrEmpty(unit.GroupName))
            {
                targetGroup = snap.UnassignedGroup;
            }
            else
            {
                if (!byName.TryGetValue(unit.GroupName, out targetGroup))
                {
                    targetGroup = new MsrGroupSnapshot { GroupName = unit.GroupName };
                    byName[unit.GroupName] = targetGroup;
                }
            }

            targetGroup.Members.Add(new MsrGroupMemberSnapshot { Rack = rack, Unit = unit });

            if (unit.IsCompute)
            {
                targetGroup.ComputeCount++;
                targetGroup.TotalRegisteredComputeHosts++;
                if (unit.MaintenanceState != MsrHostMaintenanceState.Active)
                    targetGroup.PlannedMaintComputeHosts++;
                if (rackActive && unit.MaintenanceState == MsrHostMaintenanceState.Active)
                {
                    targetGroup.OnlineActiveComputeHosts++;
                    targetGroup.OnlineComputeCount++;
                }
            }
            else
            {
                targetGroup.StorageCount++;
                if (unit.MaintenanceState != MsrHostMaintenanceState.Active)
                    targetGroup.PlannedMaintStorageCount++;
                if (rackActive)
                {
                    targetGroup.OnlineStorageCount++;
                    if (unit.MaintenanceState == MsrHostMaintenanceState.Active)
                        targetGroup.OnlineActiveStorageCount++;
                    if (unit.ArrayMode != MsrRaidMode.Jbod && unit.ArrayHealth != MsrArrayHealth.Offline && unit.ArrayHealth != MsrArrayHealth.Empty)
                        targetGroup.ProtectedStorageCount++;
                    if (unit.ArrayHealth == MsrArrayHealth.Optimal) targetGroup.OptimalArrayCount++;
                    else if (unit.ArrayHealth == MsrArrayHealth.Degraded) targetGroup.DegradedArrayCount++;
                    else if (unit.ArrayHealth == MsrArrayHealth.Rebuilding) targetGroup.RebuildingArrayCount++;
                    else if (unit.ArrayHealth == MsrArrayHealth.Offline) targetGroup.OfflineArrayCount++;
                }
                if (unit.ArrayEvictedFailedBayMask != 0)
                    targetGroup.EvictedDriveCount += MsrStorageArrayMath.CountBits(unit.ArrayEvictedFailedBayMask);
            }

            targetGroup.TotalCpuCores += unit.Specs.CpuCores;
            targetGroup.TotalCpuMhz += unit.Specs.CpuMhz;
            targetGroup.TotalRamGb += unit.Specs.RamGb;
            targetGroup.TotalGpuCores += unit.Specs.GpuCores;
            targetGroup.TotalGpuMhz += unit.Specs.GpuMhz;
            targetGroup.TotalGpuVramGb += unit.Specs.GpuVramGb;
            targetGroup.TotalStorageTb += unit.Specs.StorageTb;
            targetGroup.TotalStorageThroughputGbps += unit.Specs.StorageThroughputGbps;
            targetGroup.PeakWatts += unit.Specs.PeakLoadWatts;

            if (rack.IsHalted) targetGroup.HasOverheatMember = true;
            if (!rack.IsOnline || rack.IsHalted) targetGroup.HasOfflineMember = true;

            if (targetGroup.Members.Count == 1 || rack.ChassisTempC > targetGroup.MaxTempC)
                targetGroup.MaxTempC = rack.ChassisTempC;

            if (rackActive)
            {
                targetGroup.ActiveWatts += unit.Specs.IdleWatts;
                if (unit.MaintenanceState == MsrHostMaintenanceState.Active)
                {
                    targetGroup.OnlineCpuCores += unit.Specs.CpuCores;
                    targetGroup.OnlineCpuMhz += unit.Specs.CpuMhz;
                    if (unit.Specs.MaxCpuClockGhz > targetGroup.MaxCpuClockGhz)
                        targetGroup.MaxCpuClockGhz = unit.Specs.MaxCpuClockGhz;
                    targetGroup.OnlineRamGb += unit.Specs.RamGb;
                    targetGroup.OnlineGpuCores += unit.Specs.GpuCores;
                    targetGroup.OnlineGpuMhz += unit.Specs.GpuMhz;
                    if (unit.Specs.MaxGpuClockGhz > targetGroup.MaxGpuClockGhz)
                        targetGroup.MaxGpuClockGhz = unit.Specs.MaxGpuClockGhz;
                    targetGroup.OnlineGpuVramGb += unit.Specs.GpuVramGb;
                    targetGroup.OnlineStorageTb += unit.Specs.StorageTb;
                    targetGroup.OnlineStorageThroughputGbps += unit.Specs.StorageThroughputGbps;
                }
            }
        }

        private void ComputeFingerprint()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + ScopeId.GetHashCode();
                h = h * 31 + CableNetworkId.GetHashCode();
                h = h * 31 + (NetworkName != null ? StringComparer.Ordinal.GetHashCode(NetworkName) : 0);
                h = h * 31 + (TerminalLabel != null ? StringComparer.Ordinal.GetHashCode(TerminalLabel) : 0);
                h = h * 31 + (HasDataNetwork ? 1 : 0);
                h = h * 31 + (IsLocalSingleRack ? 2 : 0);
                h = h * 31 + Racks.Count;
                h = h * 31 + Groups.Count;
                h = h * 31 + SdnDiagnostics.ConnectedConsoleCount * 16 + SdnDiagnostics.DistinctNetworkIds.Count + SdnDiagnostics.BridgedEstablishedScopes.Count * 128;
                for (int g = 0; g < Groups.Count; g++)
                {
                    MsrGroupSnapshot gs = Groups[g];
                    h = h * 31 + (gs.GroupName != null ? StringComparer.Ordinal.GetHashCode(gs.GroupName) : 0);
                    h = h * 31 + ((int)gs.Role * 16 + (int)gs.HaPolicy * 8 + (int)gs.DrsMode * 4 + (gs.HasQuorum ? 2 : 0) + (gs.IsSplitQuorumFault ? 1 : 0));
                    h = h * 31 + (gs.HasSingleRackQuorumRisk ? 64 : 0) + gs.PlannedMaintComputeHosts + gs.PlannedMaintStorageCount * 32 + (gs.ClusterColorIndex + 2) * 1024;
                }
                for (int i = 0; i < InstalledFirewallAppliances.Count; i++)
                {
                    MsrFirewallAppliance app = InstalledFirewallAppliances[i];
                    if (app == null || app.IsBeingDestroyed) continue;
                    h = h * 31 + app.ReferenceId.GetHashCode();
                    h = h * 31 + (app.MgmtNetworkId != null ? StringComparer.Ordinal.GetHashCode(app.MgmtNetworkId) : 0);
                    h = h * 31 + (app.AccessPin != null ? StringComparer.Ordinal.GetHashCode(app.AccessPin) : 0);
                    h = h * 31 + ((app.WirelessEnabled ? 8 : 0) | (app.HideNetworkId ? 4 : 0) | (app.IsDedicated ? 2 : 0));
                    h = h * 31 + app.BoundContractId * 17 + app.AuthEpoch;
                }
                for (int i = 0; i < InstalledFirewalls.Count; i++)
                {
                    MsrFirewallModuleItem fw = InstalledFirewalls[i];
                    if (fw == null || fw.IsBeingDestroyed) continue;
                    h = h * 31 + fw.ReferenceId.GetHashCode();
                    h = h * 31 + (fw.MgmtNetworkId != null ? StringComparer.Ordinal.GetHashCode(fw.MgmtNetworkId) : 0);
                    h = h * 31 + (fw.AccessPin != null ? StringComparer.Ordinal.GetHashCode(fw.AccessPin) : 0);
                    h = h * 31 + ((fw.WirelessEnabled ? 4 : 0) | (fw.HideNetworkId ? 2 : 0));
                    h = h * 31 + fw.AuthEpoch;
                }
                IMsrFirewallEndpoint primFp = PrimaryFirewallEndpoint ?? PrimaryFirewall;
                h = h * 31 + (primFp != null ? primFp.FirewallRefId.GetHashCode() : 0);
                h = h * 31 + (PrimaryFirewallRackOnline ? 1 : 0);
                h = h * 31 + (int)SecurityLevel * 16;
                h = h * 31 + (IsBridgedAirGapBroken ? 8 : 0);
                h = h * 31 + (SatelliteSummary.ClaimedDishes * 64 + SatelliteSummary.LockedDishes * 16 + SatelliteSummary.ObstructedDishes * 4 + SatelliteSummary.DegradedOrWeakDishes);
                h = h * 31 + ((SatelliteSummary.IsAlmanacSynced ? 8 : 0) | (SatelliteSummary.IsStormActive ? 4 : 0) | (SatelliteSummary.IsLegacyNoDishGrace ? 2 : 0));
                h = h * 31 + Mathf.RoundToInt(SatelliteSummary.TotalEffectiveDishGbps * 10f) + Mathf.RoundToInt(SatelliteSummary.AlmanacSyncProgress01 * 20f) * 4096;
                for (int i = 0; i < SatelliteDishes.Count; i++)
                {
                    MsrSatelliteDishLiveInfo sd = SatelliteDishes[i];
                    if (sd == null) continue;
                    h = h * 31 + sd.ReferenceId.GetHashCode();
                    h = h * 31 + ((int)sd.Eval.LinkState * 256 + (int)sd.Eval.LockedRelay * 16 + (sd.IsIgnoredTrading ? 8 : 0) + (sd.IsOnline ? 4 : 0) + (sd.IsObstructed ? 2 : 0));
                    h = h * 31 + sd.Eval.SignalPct;
                }
                for (int i = 0; i < Racks.Count; i++)
                {
                    MsrRackSnapshot r = Racks[i];
                    h = h * 31 + r.ReferenceId.GetHashCode();
                    h = h * 31 + (r.DisplayName != null ? StringComparer.Ordinal.GetHashCode(r.DisplayName) : 0);
                    h = h * 31 + r.PaintColorIndex;
                    h = h * 31 + r.PowerFeedIndex;
                    h = h * 31 + ((r.IsCompleted ? 4 : 0) | (r.IsOn ? 2 : 0) | (r.IsPowered ? 1 : 0));
                    h = h * 31 + ((int)r.ThermalStatus * 128 + Mathf.RoundToInt(r.ChassisTempC));
                    h = h * 31 + Mathf.RoundToInt(r.Watts * 10f);
                    h = h * 31 + r.Units.Count;
                    for (int u = 0; u < r.Units.Count; u++)
                    {
                        MsrUnitSnapshot us = r.Units[u];
                        h = h * 31 + us.ReferenceId.GetHashCode();
                        h = h * 31 + (us.DisplayName != null ? StringComparer.Ordinal.GetHashCode(us.DisplayName) : 0);
                        h = h * 31 + (us.GroupName != null ? StringComparer.Ordinal.GetHashCode(us.GroupName) : 0);
                        h = h * 31 + ((int)us.Kind * 32 + us.BottomU * 4 + us.SpanU);
                        h = h * 31 + ((int)us.MaintenanceState * 16 + (int)us.AffinityRole * 4 + (us.HostedLiveCustVms > 0 ? 1 : 0));
                        h = h * 31 + (us.WarnDriveCount * 16 + us.FailedDriveCount);
                        h = h * 31 + ((int)us.ArrayMode * 64 + (int)us.ArrayHealth * 8 + (us.ArrayIsSanFull ? 4 : 0) + (us.ArrayHasMovingVolume ? 2 : 0));
                        h = h * 31 + (us.ArrayRebuildingBayIndex + 3) * 32 + Mathf.RoundToInt(us.ArrayRebuildProgress01 * 100f);
                        h = h * 31 + (us.ArraySpareBayIndex + 2) * 16 + us.ArrayEvictedFailedBayMask + us.ArrayHostedVolumeCount * 128 + (us.ArrayIsNvmeStandby ? 4096 : 0);
                        h = h * 31 + (us.ArrayPoolName != null ? StringComparer.OrdinalIgnoreCase.GetHashCode(us.ArrayPoolName) : 0);
                        h = h * 31 + (us.ArrayHasPendingPoolMove ? 1 : 0);
                        if (us.ArrayHasPendingPoolMove && !string.IsNullOrEmpty(us.ArrayPendingPoolMoveTarget))
                            h = h * 31 + StringComparer.OrdinalIgnoreCase.GetHashCode(us.ArrayPendingPoolMoveTarget);
                        h = h * 31 + us.PaintColorIndex;
                        for (int s = 0; s < us.Slots.Count; s++)
                        {
                            MsrSlotSnapshot ss = us.Slots[s];
                            h = h * 31 + ((int)ss.InstalledKind * 8 + ss.InstalledTier + ss.SmartHealthPct * 256 + (int)ss.BayRole * 32768);
                        }
                        if (us.Blades != null)
                        {
                            for (int b = 0; b < us.Blades.Length; b++)
                            {
                                MsrUnitSnapshot bs = us.Blades[b];
                                if (bs == null) { h = h * 31; continue; }
                                h = h * 31 + bs.ReferenceId.GetHashCode();
                                h = h * 31 + (bs.DisplayName != null ? StringComparer.Ordinal.GetHashCode(bs.DisplayName) : 0);
                                h = h * 31 + (bs.GroupName != null ? StringComparer.Ordinal.GetHashCode(bs.GroupName) : 0);
                                h = h * 31 + ((int)bs.BladeKind * 16 + bs.PopulatedSlots);
                                h = h * 31 + ((int)bs.MaintenanceState * 16 + (int)bs.AffinityRole * 4 + (bs.HostedLiveCustVms > 0 ? 1 : 0));
                                h = h * 31 + bs.PaintColorIndex;
                            }
                        }
                    }
                }
                StateFingerprint = h;
            }
        }

        private static MsrRackSnapshot CaptureRack(MsrRack12U rack, MsrNetworkSnapshot agg, bool includeDetailedSlots)
        {
            bool online = rack.IsEffectivelyPowered;
            var rackCap = new MsrRackCapacity
            {
                IdleWatts = MsrHardwareSpecs.RackBaseIdleWatts,
                PeakLoadWatts = MsrHardwareSpecs.RackBaseIdleWatts
            };

            var rs = new MsrRackSnapshot
            {
                ReferenceId = rack.ReferenceId,
                RackRef = rack,
                DisplayName = rack.FastDisplayName,
                PaintColorIndex = MsrPaintColors.GetThingPaintIndex(rack),
                IsCompleted = rack.IsStructureCompleted,
                IsOn = rack.OnOff,
                IsPowered = rack.Powered || online,
                ChassisTempC = rack.Thermal.ChassisTempC,
                AmbientTempC = rack.Thermal.AmbientTempC,
                AmbientPressureKpa = rack.Thermal.AmbientPressureKpa,
                ConvectionEfficiency = rack.Thermal.ConvectionEfficiency,
                PerformanceScale = rack.Thermal.PerformanceScale,
                ThermalStatus = online ? rack.Thermal.Status : MsrThermalStatus.Offline,
                IsThermalShutdown = rack.Thermal.IsThermalShutdown,
                IsInSealedRoom = rack.Thermal.IsInSealedRoom,
                IsLowPressureShutdown = rack.Thermal.IsLowPressureShutdown
            };

            RackRailBoard board = rack.RailBoard;
            if (board != null && board.Structures != null)
            {
                for (int i = 0; i < board.Structures.Count; i++)
                {
                    if (!(board.Structures[i] is MsrRackUnit unit) || unit == null || unit.IsBeingDestroyed)
                        continue;

                    MsrUnitSnapshot us = CaptureUnit(board, unit, agg, includeDetailedSlots);
                    rs.Units.Add(us);
                    rs.UsedU += us.SpanU;

                    if (unit is MsrComputeServer) rackCap.ComputeServerCount++;
                    else if (unit is IMsrComputeHostContainer) rackCap.ComputeServerCount += us.LanPortDemand;
                    else if (unit is MsrStorageServer) rackCap.StorageServerCount++;
                    else if (unit is MsrNetworkChassis || unit is MsrNetworkApplianceBase) rackCap.NetworkChassisCount++;

                    MsrUnitCapacity u = us.Specs;
                    rackCap.CpuCores += u.CpuCores;
                    rackCap.CpuMhz += u.CpuMhz;
                    if (u.MaxCpuClockGhz > rackCap.MaxCpuClockGhz) rackCap.MaxCpuClockGhz = u.MaxCpuClockGhz;
                    rackCap.RamGb += u.RamGb;
                    rackCap.GpuCores += u.GpuCores;
                    rackCap.GpuMhz += u.GpuMhz;
                    if (u.MaxGpuClockGhz > rackCap.MaxGpuClockGhz) rackCap.MaxGpuClockGhz = u.MaxGpuClockGhz;
                    rackCap.GpuVramGb += u.GpuVramGb;
                    rackCap.StorageTb += u.StorageTb;
                    rackCap.StorageThroughputGbps += u.StorageThroughputGbps;
                    rackCap.WarnDriveCount += u.WarnDriveCount;
                    rackCap.FailedDriveCount += u.FailedDriveCount;
                    rackCap.LanMaxServers += u.LanMaxServers;
                    rackCap.LanFabricGbps += u.LanFabricGbps;
                    rackCap.CoreTrunkPorts += u.CoreTrunkPorts;
                    rackCap.CoreBackplaneGbps += u.CoreBackplaneGbps;
                    rackCap.WanBandwidthGbps += u.WanBandwidthGbps;
                    rackCap.WanMaxUplinks += u.WanMaxUplinks;
                    if (u.BestWanTier > rackCap.BestWanTier)
                    {
                        rackCap.BestWanTier = u.BestWanTier;
                        rackCap.BestWanLatencyMs = u.BestWanLatencyMs;
                    }
                    rackCap.FirewallCount += u.FirewallCount;
                    rackCap.FirewallInspectedGbps += u.FirewallInspectedGbps;
                    rackCap.IdleWatts += u.IdleWatts;
                    rackCap.PeakLoadWatts += u.PeakLoadWatts;

                    for (int dy = 0; dy < us.SpanU; dy++)
                    {
                        int uIdx = us.BottomU + dy;
                        if (uIdx >= 0 && uIdx < RackSpecs.TotalUnits)
                            rs.UnitByU[uIdx] = us;
                    }
                }

                // Sort top-to-bottom (U11 down to U0)
                rs.Units.Sort(CompareUnitsByBottomUDesc);
            }

            rack.Thermal.ApplyPowerFromCapacity(rack, in rackCap);
            rs.Watts = online ? rack.Thermal.CurrentWatts : 0f;
            rs.IdleWatts = rackCap.IdleWatts;
            rs.PeakWatts = rackCap.PeakLoadWatts;
            rs.Specs = rackCap;
            return rs;
        }

        private static MsrUnitSnapshot CaptureUnit(RackRailBoard board, MsrRackUnit unit, MsrNetworkSnapshot agg, bool includeDetailedSlots)
        {
            int bottomU = ResolveBottomU(board, unit);
            int spanU = Mathf.Clamp(unit.SpanUnits, 1, 4);

            string unitDisplayName = unit is MsrComputeServer csDisp ? csDisp.HostDisplayName
                                   : unit is MsrStorageServer ssDisp ? ssDisp.HostDisplayName
                                   : ResolveFastDisplayName(unit, unit.PrefabName);

            var us = new MsrUnitSnapshot
            {
                ReferenceId = unit.ReferenceId,
                UnitRef = unit,
                DisplayName = unitDisplayName,
                BottomU = bottomU,
                SpanU = spanU,
                GroupName = MsrServerGroups.CanBelongToGroup(unit)
                    ? MsrServerGroups.SanitizeGroupName(unit.GroupName)
                    : string.Empty,
                PaintColorIndex = MsrPaintColors.GetThingPaintIndex(unit)
            };

            if (unit is MsrComputeServer compute)
            {
                us.Kind = compute is MsrComputeServer1U ? MsrUnitKind.Compute1U : MsrUnitKind.Compute2U;
                agg.ComputeServers++;
                agg.ManagedLanPorts++;
                us.TotalSlots = compute.ComponentSlotCount;
                us.CpuSlotCount = compute.CpuSlotCount;
                us.RamSlotCount = compute.RamSlotCount;
                us.GpuSlotCount = compute.GpuSlotCount;
                MsrHostMaintenanceRecord mRec = MsrHypervisorEngine.GetHostMaintenanceRecord(compute.ReferenceId);
                us.MaintenanceState = mRec != null ? mRec.State : MsrHostMaintenanceState.Active;
                us.MaintenanceDrainProgress01 = mRec != null ? mRec.DrainFraction : 0f;
                us.HostedLiveCustVms = MsrHypervisorEngine.GetHostedLiveCustVms(compute.ReferenceId);
                us.AffinityRole = MsrHypervisorEngine.GetHostAffinityRole(compute.ReferenceId);
                if (includeDetailedSlots)
                    CaptureComputeSlots(compute, us, agg);
                us.Specs = MsrHardwareSpecs.ComputeUnitCapacity(unit);
            }
            else if (unit is MsrBladeChassis4U enclosure)
            {
                us.Kind = MsrUnitKind.BladeChassis4U;
                agg.BladeEnclosures++;
                us.TotalSlots = MsrBladeChassis4U.BayCount;
                us.Blades = new MsrUnitSnapshot[MsrBladeChassis4U.BayCount];
                CaptureBladeEnclosure(enclosure, us, agg, includeDetailedSlots);
                us.LanPortDemand = us.SeatedBladeCount > 0 ? 4 : 0;
                agg.ManagedLanPorts += us.LanPortDemand;
            }
            else if (unit is MsrStorageServer storage)
            {
                us.Kind = MsrUnitKind.Storage2U;
                agg.StorageServers++;
                agg.ManagedLanPorts++;
                us.TotalSlots = MsrStorageServer.DriveBayCount;
                MsrHostMaintenanceRecord sMaint = MsrHypervisorEngine.GetHostMaintenanceRecord(storage.ReferenceId);
                us.MaintenanceState = sMaint != null ? sMaint.State : MsrHostMaintenanceState.Active;
                us.MaintenanceDrainProgress01 = sMaint != null ? sMaint.DrainFraction : 0f;
                us.Specs = MsrHardwareSpecs.ComputeUnitCapacity(unit);
                if (includeDetailedSlots)
                {
                    CaptureStorageSlots(storage, us, agg);
                }
                else
                {
                    us.WarnDriveCount = us.Specs.WarnDriveCount;
                    us.FailedDriveCount = us.Specs.FailedDriveCount;
                    agg.WarnSsds += us.Specs.WarnDriveCount;
                    agg.FailedSsds += us.Specs.FailedDriveCount;
                }
                MsrStorageArrayState arrState = MsrHypervisorEngine.GetStorageArrayState(storage.ReferenceId);
                if (arrState != null)
                {
                    PopulateUnitArrayFields(us, arrState);
                    if (arrState.IsNvmeStandby)
                        us.Specs.IdleWatts *= MsrStorageArrayMath.NvmeStandbyIdleWattFactor;
                }
            }
            else if (unit is MsrNetworkChassis net)
            {
                us.Kind = MsrUnitKind.Network1U;
                agg.NetworkChassis++;
                us.TotalSlots = MsrNetworkChassis.ModuleBayCount;
                CaptureNetworkSlots(net, us, agg, includeDetailedSlots);
                us.Specs = MsrHardwareSpecs.ComputeUnitCapacity(unit);
            }
            else if (unit is MsrNetworkApplianceBase app)
            {
                us.Kind = app is MsrAccessSwitch ? MsrUnitKind.AccessSwitch1U
                        : app is MsrCoreSwitch   ? MsrUnitKind.CoreSwitch2U
                        : app is MsrWanRouter    ? MsrUnitKind.WanRouter1U
                        : MsrUnitKind.FirewallAppliance1U;
                agg.NetworkChassis++;
                if (app is MsrFirewallAppliance fwApp && !fwApp.IsBeingDestroyed)
                    agg.InstalledFirewallAppliances.Add(fwApp);
                us.TotalSlots = app.BayCount;
                CaptureNetworkApplianceSlots(app, us, agg, includeDetailedSlots);
                us.Specs = MsrHardwareSpecs.ComputeUnitCapacity(unit);
            }
            else if (unit is MsrBlankingPlate)
            {
                us.Kind = MsrUnitKind.Blanking1U;
                agg.BlankingPlates++;
            }
            else
            {
                us.Specs = MsrHardwareSpecs.ComputeUnitCapacity(unit);
            }

            return us;
        }

        private static void CaptureBladeEnclosure(MsrBladeChassis4U enclosure, MsrUnitSnapshot encSnap, MsrNetworkSnapshot agg, bool includeDetailedSlots)
        {
            var encCap = new MsrUnitCapacity();
            for (int bay = 0; bay < MsrBladeChassis4U.BayCount; bay++)
            {
                MsrComputeBladeItem blade = enclosure.GetBladeInBay(bay);
                if (blade == null || blade.IsBeingDestroyed) continue;

                MsrHostMaintenanceRecord bladeMaint = MsrHypervisorEngine.GetHostMaintenanceRecord(blade.ReferenceId);
                MsrUnitCapacity bCap = MsrHardwareSpecs.ComputeBladeCapacity(blade);
                var bs = new MsrUnitSnapshot
                {
                    ReferenceId = blade.ReferenceId,
                    UnitRef = enclosure,
                    BladeRef = blade,
                    Kind = MsrUnitKind.BladeCompute,
                    DisplayName = blade.HostDisplayName,
                    BottomU = encSnap.BottomU,
                    SpanU = encSnap.SpanU,
                    BladeBayIndex = bay,
                    BladeKind = blade.BladeKind,
                    ParentEnclosure = encSnap,
                    TotalSlots = blade.ComponentSlotCount,
                    CpuSlotCount = blade.CpuSlotCount,
                    RamSlotCount = blade.RamSlotCount,
                    GpuSlotCount = blade.GpuSlotCount,
                    GroupName = MsrServerGroups.SanitizeGroupName(blade.GroupName),
                    PaintColorIndex = MsrPaintColors.GetThingPaintIndex(blade),
                    Specs = bCap,
                    MaintenanceState = bladeMaint != null ? bladeMaint.State : MsrHostMaintenanceState.Active,
                    MaintenanceDrainProgress01 = bladeMaint != null ? bladeMaint.DrainFraction : 0f,
                    HostedLiveCustVms = MsrHypervisorEngine.GetHostedLiveCustVms(blade.ReferenceId),
                    AffinityRole = MsrHypervisorEngine.GetHostAffinityRole(blade.ReferenceId)
                };

                encCap.CpuCores += bCap.CpuCores;
                encCap.CpuMhz += bCap.CpuMhz;
                if (bCap.MaxCpuClockGhz > encCap.MaxCpuClockGhz) encCap.MaxCpuClockGhz = bCap.MaxCpuClockGhz;
                encCap.RamGb += bCap.RamGb;
                encCap.GpuCores += bCap.GpuCores;
                encCap.GpuMhz += bCap.GpuMhz;
                if (bCap.MaxGpuClockGhz > encCap.MaxGpuClockGhz) encCap.MaxGpuClockGhz = bCap.MaxGpuClockGhz;
                encCap.GpuVramGb += bCap.GpuVramGb;
                encCap.IdleWatts += bCap.IdleWatts;
                encCap.PeakLoadWatts += bCap.PeakLoadWatts;
                encCap.CpuDeltaWatts += bCap.CpuDeltaWatts;
                encCap.RamDeltaWatts += bCap.RamDeltaWatts;
                encCap.GpuDeltaWatts += bCap.GpuDeltaWatts;

                if (includeDetailedSlots)
                {
                    int[] rawHashes = blade.InstalledComponentHashes;
                    int slotCount = blade.ComponentSlotCount;
                    int[] hashes = (rawHashes != null && rawHashes.Length == slotCount)
                        ? rawHashes
                        : blade.NormalizeHashes(rawHashes);

                    for (int i = 0; i < hashes.Length; i++)
                    {
                        MsrComponentKind expected = blade.GetExpectedKindForSlot(i);
                        string label = expected == MsrComponentKind.Cpu
                            ? GetSlotLabel(_cpuSlotLabels, "CPU ", i + 1)
                            : expected == MsrComponentKind.Ram
                                ? GetSlotLabel(_ramSlotLabels, "RAM ", i - blade.CpuSlotCount + 1)
                                : GetSlotLabel(_gpuSlotLabels, "GPU ", i - blade.CpuSlotCount - blade.RamSlotCount + 1);

                        var ss = new MsrSlotSnapshot
                        {
                            SlotIndex = i,
                            SlotLabel = label,
                            ExpectedKind = expected
                        };

                        if (hashes[i] != 0 && Prefab.Find(hashes[i]) is MsrComponentItem comp)
                        {
                            ss.InstalledKind = comp.Kind;
                            ss.InstalledTier = comp.Tier;
                            ss.InstalledName = ResolveFastDisplayName(comp, comp.PrefabName);
                            bs.PopulatedSlots++;
                            RecordTier(agg, comp.Tier);
                            if (comp.Kind == MsrComponentKind.Cpu) { bs.CpuCount++; encSnap.CpuCount++; agg.TotalCpus++; }
                            else if (comp.Kind == MsrComponentKind.Ram) { bs.RamCount++; encSnap.RamCount++; agg.TotalRams++; }
                            else if (comp.Kind == MsrComponentKind.Gpu) { bs.GpuCount++; encSnap.GpuCount++; agg.TotalGpus++; }
                        }
                        bs.Slots.Add(ss);
                    }
                }

                encSnap.Blades[bay] = bs;
                encSnap.SeatedBladeCount++;
                encSnap.PopulatedSlots++;
                agg.ComputeServers++;
            }

            if (encSnap.SeatedBladeCount > 0)
            {
                encCap.IdleWatts += MsrHardwareSpecs.BladeChassis4UIdleWatts;
                encCap.PeakLoadWatts += MsrHardwareSpecs.BladeChassis4UIdleWatts;
            }
            encSnap.Specs = encCap;
        }

        private static int ResolveBottomU(RackRailBoard board, MsrRackUnit unit)
        {
            if (unit.BoardCells != null && unit.BoardCells.Length > 0)
            {
                int minGridY = int.MaxValue;
                for (int i = 0; i < unit.BoardCells.Length; i++)
                {
                    var cell = unit.BoardCells[i];
                    if (cell != null && cell.Position.y < minGridY)
                        minGridY = cell.Position.y;
                }
                if (minGridY < int.MaxValue)
                    return Mathf.Clamp(Mathf.RoundToInt(minGridY / 10f), 0, RackSpecs.TotalUnits - 1);
            }

            if (board != null && board.Origin != null)
            {
                var g = board.WorldToGrid(unit.transform.position);
                return Mathf.Clamp(Mathf.RoundToInt(g.y / 10f), 0, RackSpecs.TotalUnits - 1);
            }
            return 0;
        }

        private static void CaptureComputeSlots(MsrComputeServer compute, MsrUnitSnapshot us, MsrNetworkSnapshot agg)
        {
            if (compute.Slots == null) return;
            int count = Math.Min(compute.Slots.Count, compute.ComponentSlotCount);
            for (int i = 0; i < count; i++)
            {
                MsrComponentKind expected = compute.GetExpectedKindForSlot(i);
                string label = expected == MsrComponentKind.Cpu
                    ? GetSlotLabel(_cpuSlotLabels, "CPU ", i - compute.CpuSlotStart + 1)
                    : expected == MsrComponentKind.Ram
                        ? GetSlotLabel(_ramSlotLabels, "RAM ", i - compute.RamSlotStart + 1)
                        : GetSlotLabel(_gpuSlotLabels, "GPU ", i - compute.GpuSlotStart + 1);

                var ss = ReadSlot(compute.Slots[i], i, label, expected);
                us.Slots.Add(ss);
                if (ss.IsOccupied)
                {
                    us.PopulatedSlots++;
                    RecordTier(agg, ss.InstalledTier);
                    if (ss.InstalledKind == MsrComponentKind.Cpu) { us.CpuCount++; agg.TotalCpus++; }
                    else if (ss.InstalledKind == MsrComponentKind.Ram) { us.RamCount++; agg.TotalRams++; }
                    else if (ss.InstalledKind == MsrComponentKind.Gpu) { us.GpuCount++; agg.TotalGpus++; }
                }
            }
        }

        private static void CaptureStorageSlots(MsrStorageServer storage, MsrUnitSnapshot us, MsrNetworkSnapshot agg)
        {
            us.WorstDriveHealthPct = 100;
            us.WarnDriveCount = 0;
            us.FailedDriveCount = 0;
            if (storage.Slots == null) return;
            int count = Math.Min(storage.Slots.Count, MsrStorageServer.DriveBayCount);
            for (int i = 0; i < count; i++)
            {
                var ss = ReadSlot(storage.Slots[i], i, GetSlotLabel(_ssdSlotLabels, "SSD BAY ", i + 1), MsrComponentKind.Drive);
                us.Slots.Add(ss);
                if (ss.IsOccupied)
                {
                    us.PopulatedSlots++;
                    us.SsdCount++;
                    agg.TotalSsds++;
                    if (ss.InstalledKind == MsrComponentKind.Drive)
                    {
                        if (ss.SmartHealthPct < us.WorstDriveHealthPct)
                            us.WorstDriveHealthPct = ss.SmartHealthPct;
                        if (ss.SmartHealthPct == 0)
                        {
                            us.FailedDriveCount++;
                            agg.FailedSsds++;
                        }
                        else if (ss.SmartHealthPct < 15)
                        {
                            us.WarnDriveCount++;
                            agg.WarnSsds++;
                        }
                    }
                    RecordTier(agg, ss.InstalledTier);
                }
            }
        }

        private static void CaptureNetworkSlots(MsrNetworkChassis net, MsrUnitSnapshot us, MsrNetworkSnapshot agg, bool includeDetailedSlots)
        {
            if (net.Slots == null) return;
            int count = Math.Min(net.Slots.Count, MsrNetworkChassis.ModuleBayCount);
            if (!includeDetailedSlots)
            {
                for (int i = 0; i < count; i++)
                {
                    if (net.Slots[i]?.Get() is MsrFirewallModuleItem fw && !fw.IsBeingDestroyed)
                    {
                        us.FirewallCount++;
                        agg.TotalFirewallModules++;
                        agg.InstalledFirewalls.Add(fw);
                    }
                }
                return;
            }
            for (int i = 0; i < count; i++)
            {
                var ss = ReadSlot(net.Slots[i], i, GetSlotLabel(_modSlotLabels, "MOD BAY ", i + 1), MsrComponentKind.None);
                us.Slots.Add(ss);
                if (ss.IsOccupied)
                {
                    us.PopulatedSlots++;
                    if (ss.InstalledKind == MsrComponentKind.LanModule)
                    {
                        us.LanCount++;
                        agg.TotalLanModules++;
                        RecordTier(agg, ss.InstalledTier);
                    }
                    else if (ss.InstalledKind == MsrComponentKind.WanModule)
                    {
                        us.WanCount++;
                        agg.TotalWanModules++;
                        RecordTier(agg, ss.InstalledTier);
                    }
                    else if (ss.InstalledKind == MsrComponentKind.FirewallModule && ss.FirewallRef != null)
                    {
                        us.FirewallCount++;
                        agg.TotalFirewallModules++;
                        agg.InstalledFirewalls.Add(ss.FirewallRef);
                    }
                }
            }
        }

        private static void CaptureNetworkApplianceSlots(MsrNetworkApplianceBase app, MsrUnitSnapshot us, MsrNetworkSnapshot agg, bool includeDetailedSlots)
        {
            if (app.Slots == null) return;
            int count = Math.Min(app.Slots.Count, app.BayCount);
            if (!includeDetailedSlots)
            {
                for (int i = 0; i < count; i++)
                {
                    if (app.Slots[i]?.Get() is MsrComponentItem comp && !comp.IsBeingDestroyed)
                    {
                        if (comp.Kind == MsrComponentKind.FirewallModule)
                        {
                            us.FirewallCount++;
                            agg.TotalFirewallModules++;
                        }
                        else if (comp.Kind == MsrComponentKind.LanModule)
                        {
                            us.LanCount++;
                            agg.TotalLanModules++;
                        }
                        else if (comp.Kind == MsrComponentKind.WanModule)
                        {
                            us.WanCount++;
                            agg.TotalWanModules++;
                        }
                    }
                }
                return;
            }
            for (int i = 0; i < count; i++)
            {
                var ss = ReadSlot(app.Slots[i], i, GetSlotLabel(_modSlotLabels, "MOD BAY ", i + 1), app.AcceptedComponentKind);
                us.Slots.Add(ss);
                if (ss.IsOccupied)
                {
                    us.PopulatedSlots++;
                    if (ss.InstalledKind == MsrComponentKind.LanModule)
                    {
                        us.LanCount++;
                        agg.TotalLanModules++;
                        RecordTier(agg, ss.InstalledTier);
                    }
                    else if (ss.InstalledKind == MsrComponentKind.WanModule)
                    {
                        us.WanCount++;
                        agg.TotalWanModules++;
                        RecordTier(agg, ss.InstalledTier);
                    }
                    else if (ss.InstalledKind == MsrComponentKind.FirewallModule)
                    {
                        us.FirewallCount++;
                        agg.TotalFirewallModules++;
                        RecordTier(agg, ss.InstalledTier);
                    }
                }
            }
        }

        private static void PopulateUnitArrayFields(MsrUnitSnapshot us, MsrStorageArrayState arr)
        {
            if (us == null || arr == null) return;
            us.ArrayMode = arr.Mode;
            us.ArrayHealth = arr.Health;
            us.ArrayMemberCount = arr.MemberCount;
            us.ArrayActiveMembers = arr.ActiveLogicalMembers;
            us.ArrayFaultCount = arr.ActiveLogicalFaults;
            us.ArraySpareBayIndex = arr.SpareBayIndex;
            us.ArrayRebuildingBayIndex = arr.RebuildingBayIndex;
            us.ArrayRebuildProgress01 = arr.RebuildProgress01;
            us.ArrayRebuildRateGBps = arr.LastRebuildRateGBps;
            us.ArrayIsProactiveRebuild = arr.IsProactiveRebuild;
            us.ArraySpareDelaySec = arr.SpareDelaySec;
            us.ArrayUsableTb = arr.UsableTb;
            us.ArrayRawOnlineTb = arr.RawOnlineTb;
            us.ArrayEffectiveIoGbps = arr.EffectiveIoGbps;
            us.ArrayAllocatedTb = arr.AllocatedTb;
            us.ArrayLiveUsedTb = arr.LiveUsedTb;
            us.ArrayReplicaReservedTb = arr.ReplicaReservedTb;
            us.ArrayLiveIoGbps = arr.LiveIoGbps;
            us.ArrayLiveReadIoGbps = arr.LiveReadIoGbps;
            us.ArrayLiveWriteIoGbps = arr.LiveWriteIoGbps;
            us.ArrayTxgFlushGBps = arr.ActiveTxgFlushGBps;
            us.ArraySanIoDelayMs = arr.ArraySanIoDelayMs;
            us.ArraySanReplicationDelayMs = arr.SanReplicationDelayMs;
            us.ArrayIsSanFull = arr.IsSanFull;
            us.ArrayIsSanHigh = arr.IsSanHigh;
            us.ArrayHostedVolumeCount = arr.HostedVolumeCount;
            us.ArrayHasMovingVolume = arr.HasMovingVolume;
            us.ArrayEvictedFailedBayMask = arr.EvictedFailedBayMask;
            us.ArrayPoolName = arr.PoolName ?? string.Empty;
            us.ArrayHasPendingPoolMove = arr.HasPendingPoolMove;
            us.ArrayPendingPoolMoveTarget = arr.PendingPoolMoveTarget ?? string.Empty;
            us.ArrayIsNvmeStandby = arr.IsNvmeStandby;

            int bayCnt = Math.Min(us.Slots.Count, MsrStorageArrayState.BayCount);
            float wearMult = MsrDiskWearService.GetEffectiveWearMultiplier();
            for (int b = 0; b < bayCnt; b++)
            {
                MsrSlotSnapshot ss = us.Slots[b];
                if (ss == null) continue;
                ss.BayRole = arr.BayRoles[b];
                ss.JbodBayAllocatedTb = arr.JbodBayAllocatedTb[b];
                ss.JbodBayLiveUsedTb = arr.JbodBayLiveUsedTb[b];
                if (ss.IsOccupied && ss.InstalledKind == MsrComponentKind.Drive)
                {
                    if (arr.LastBayDriveRefId[b] != 0L)
                    {
                        ss.WearRateFactor = MsrStorageArrayMath.ComputeDriveWearFactor(arr.LastBayDriveRefId[b]);
                        ss.WearRateTag = MsrStorageArrayMath.GetWearRateTag(ss.WearRateFactor, ss.SmartHealthPct);
                    }
                    float flushGb = arr.LastFlushWriteGbByBay[b];
                    if (flushGb > 0.001f && wearMult > 0f && ss.SmartHealthPct > 0)
                    {
                        MsrDriveSpec ds = MsrHardwareSpecs.GetDrive(ss.InstalledTier);
                        float gbPerHr = flushGb * (3600f / MsrDiskWearService.FlushIntervalSeconds);
                        float effEndurance = ds.EnduranceGb / Math.Max(0.1f, wearMult * ss.WearRateFactor);
                        ss.EstLifeHours = ((ss.SmartHealthPct / 100f) * effEndurance) / Math.Max(0.01f, gbPerHr);
                    }
                }
            }
        }

        private static MsrSlotSnapshot ReadSlot(Slot slot, int index, string label, MsrComponentKind expected)
        {
            var ss = new MsrSlotSnapshot
            {
                SlotIndex = index,
                SlotLabel = label,
                ExpectedKind = expected
            };
            if (slot?.Get() is MsrComponentItem comp)
            {
                ss.InstalledKind = comp.Kind;
                ss.InstalledTier = Mathf.Clamp(comp.Tier, 1, 4);
                ss.InstalledName = ResolveFastDisplayName(comp, comp.PrefabName);
                ss.FirewallRef = comp as MsrFirewallModuleItem;
                if (comp.Kind == MsrComponentKind.Drive)
                {
                    ss.SmartHealthPct = (byte)comp.SmartHealthPct;
                    ss.WearRateFactor = MsrStorageArrayMath.ComputeDriveWearFactor(comp.ReferenceId);
                    ss.WearRateTag = MsrStorageArrayMath.GetWearRateTag(ss.WearRateFactor, ss.SmartHealthPct);
                }
                else
                {
                    ss.SmartHealthPct = 100;
                }
            }
            return ss;
        }

        private static void RecordTier(MsrNetworkSnapshot agg, int tier)
        {
            if (tier >= 1 && tier <= 4)
                agg.HardwareByTier[tier - 1]++;
        }

        public static void ToggleRackPower(MsrRack12U rack, MsrRackControlMotherboard viaMotherboard = null)
        {
            if (rack == null || rack.IsBeingDestroyed || rack.InteractOnOff == null) return;
            int targetState = rack.OnOff ? 0 : 1;
            if (viaMotherboard != null)
            {
                viaMotherboard.SendToggleRackPower(rack, targetState);
            }
            else if (GameManager.RunSimulation)
            {
                OnServer.Interact(rack.InteractOnOff, targetState, false);
            }
            else
            {
                rack.SetLogicValue(LogicType.On, targetState);
            }
        }
    }
}
