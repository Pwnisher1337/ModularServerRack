using System;
using System.Collections.Generic;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal enum MsrBottleneckSeverity : byte
    {
        Critical = 0,
        Warning = 1,
        Advisory = 2
    }

    internal enum MsrBottleneckCategory : byte
    {
        ThermalAndPower = 0,
        NoisyNeighborDelay = 1,
        SiliconClockCap = 2,
        PlacementAndPinning = 3,
        BatchDeadline = 4,
        SanStorageAndIo = 5,
        NetworkFabric = 6
    }

    internal enum MsrBottleneckJumpKind : byte
    {
        None = 0,
        InspectRack = 1,
        InspectHost = 2,
        FilterHostVms = 3,
        FilterVms = 4,
        OpenContract = 5,
        OpenGroup = 6,
        OpenSecurity = 7,
        OpenSatellite = 8,
        OpenCoreAndAccess = 9
    }

    internal struct MsrBottleneckItem
    {
        public MsrBottleneckSeverity Severity;
        public MsrBottleneckCategory Category;
        public float SortScore;
        public string SiteNetworkId;
        public string BadgeText;
        public Vector4 BadgeColor;
        public string TargetLabel;
        public string Diagnosis;
        public long LocateRackRefId;
        public long LocateUnitRefId;
        public string LocateLabel;
        public MsrBottleneckJumpKind JumpKind;
        public long JumpRackRefId;
        public long JumpUnitRefId;
        public long JumpSiteScopeId;
        public int JumpContractId;
        public string JumpGroupName;
        public MsrVeNodeKind JumpVeKind;
        public bool JumpFocusTunnels;
        public MsrVmTriageFilter JumpVmFilter;
        public string PrimaryActionLabel;
    }

    /// <summary>
    /// Zero-closure root-cause diagnostic collector for the Monitoring tab.
    /// Evaluates physical rack thermals, per-host noisy neighbors, silicon clock caps,
    /// pinned-host faults, Batch deadline ETA overruns, Cluster SAN queues, LAN/WAN/VLAN QoS,
    /// Bridged SDN faults, Split-Quorum HA faults, and Cross-Site Tunnel faults once per 0.5s refresh.
    /// </summary>
    internal sealed class MsrBottleneckCollector
    {
        private sealed class BottleneckComparer : IComparer<MsrBottleneckItem>
        {
            public int Compare(MsrBottleneckItem a, MsrBottleneckItem b)
            {
                int sev = a.Severity.CompareTo(b.Severity);
                if (sev != 0) return sev;
                return b.SortScore.CompareTo(a.SortScore);
            }
        }

        private readonly struct UnitRackPair
        {
            public readonly MsrRackSnapshot Rack;
            public readonly MsrUnitSnapshot Unit;
            public UnitRackPair(MsrRackSnapshot rack, MsrUnitSnapshot unit)
            {
                Rack = rack;
                Unit = unit;
            }
        }

        private readonly struct QosCapKey : IEquatable<QosCapKey>
        {
            public readonly long ScopeId;
            public readonly string ClusterName;
            public readonly int VlanId;

            public QosCapKey(long scopeId, string clusterName, int vlanId)
            {
                ScopeId = scopeId;
                ClusterName = clusterName ?? string.Empty;
                VlanId = vlanId;
            }

            public bool Equals(QosCapKey other) =>
                ScopeId == other.ScopeId && VlanId == other.VlanId &&
                string.Equals(ClusterName, other.ClusterName, StringComparison.OrdinalIgnoreCase);

            public override bool Equals(object obj) => obj is QosCapKey o && Equals(o);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = ScopeId.GetHashCode();
                    h = (h * 397) ^ VlanId;
                    h = (h * 397) ^ StringComparer.OrdinalIgnoreCase.GetHashCode(ClusterName);
                    return h;
                }
            }
        }

        private static readonly BottleneckComparer ItemComparer = new BottleneckComparer();

        private readonly List<MsrBottleneckItem> _items = new List<MsrBottleneckItem>(32);
        private readonly Dictionary<int, MsrActiveContract> _vmIdToContract = new Dictionary<int, MsrActiveContract>(128);
        private readonly Dictionary<long, UnitRackPair> _unitByRefId = new Dictionary<long, UnitRackPair>(128);
        private readonly Dictionary<string, MsrGroupSnapshot> _groupByName = new Dictionary<string, MsrGroupSnapshot>(StringComparer.OrdinalIgnoreCase);
        private readonly List<MsrNetworkSnapshot> _singleSnapBuf = new List<MsrNetworkSnapshot>(1);
        private readonly HashSet<QosCapKey> _emittedQosCaps = new HashSet<QosCapKey>();
        private readonly List<string> _poolKeysScratch = new List<string>(8);
        private readonly HashSet<long> _haRackIdsScratch = new HashSet<long>();
        private readonly HashSet<int> _haPowerFeedsScratch = new HashSet<int>();

        public IReadOnlyList<MsrBottleneckItem> Items => _items;
        public int CriticalCount { get; private set; }
        public int WarningCount { get; private set; }
        public int AdvisoryCount { get; private set; }

        // Cached KPI summary fields updated during Collect()
        public float MaxHostDelayMs { get; private set; }
        public string WorstHostName { get; private set; } = string.Empty;
        public long WorstHostRefId { get; private set; }
        public string WorstHostGroupName { get; private set; } = string.Empty;
        public int ClockCappedVmCount { get; private set; }
        public int HealthyCustomerVms { get; private set; }
        public int TotalCustomerVms { get; private set; }
        public int IssueVmCount { get; private set; }
        public int PinnedVmCount { get; private set; }
        public int RdVmCount { get; private set; }
        public float WorstGroupSanDelayMs { get; private set; }
        public float LiveSanIoGBps { get; private set; }
        public float CapSanIoGBps { get; private set; }
        public bool AnySanFull { get; private set; }
        public bool AnySanHigh { get; private set; }
        public float LiveWanGbps { get; private set; }

        public void Reset()
        {
            _items.Clear();
            _vmIdToContract.Clear();
            _unitByRefId.Clear();
            _groupByName.Clear();
            _emittedQosCaps.Clear();
            CriticalCount = 0;
            WarningCount = 0;
            AdvisoryCount = 0;
            MaxHostDelayMs = 0f;
            WorstHostName = string.Empty;
            WorstHostRefId = 0L;
            WorstHostGroupName = string.Empty;
            ClockCappedVmCount = 0;
            HealthyCustomerVms = 0;
            TotalCustomerVms = 0;
            IssueVmCount = 0;
            PinnedVmCount = 0;
            RdVmCount = 0;
            WorstGroupSanDelayMs = 0f;
            LiveSanIoGBps = 0f;
            CapSanIoGBps = 0f;
            AnySanFull = false;
            AnySanHigh = false;
            LiveWanGbps = 0f;
        }

        public void Collect(
            MsrNetworkSnapshot snap,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            _singleSnapBuf.Clear();
            if (snap != null) _singleSnapBuf.Add(snap);
            CollectMultiSite(null, _singleSnapBuf, contracts, rdVms);
        }

        public void CollectMultiSite(
            MsrConsoleContext ctx,
            IReadOnlyList<MsrNetworkSnapshot> snaps,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            Reset();
            if (snaps == null || snaps.Count == 0) return;

            bool multiSite = snaps.Count > 1;
            MsrNetworkSnapshot primarySnap = snaps[0];

            // Index contracts by VmId and calculate VM triage KPI aggregates
            float liveWan = 0f;
            float liveSanIo = 0f;
            if (contracts != null)
            {
                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract con = contracts[ci];
                    if (con == null) continue;

                    MsrNetworkSnapshot conSnap = FindOwningSnapshot(snaps, con) ?? primarySnap;
                    long conScopeId = conSnap != null ? conSnap.ScopeId : 0L;
                    string conSiteId = conSnap != null ? (conSnap.NetworkName ?? string.Empty) : string.Empty;

                    liveWan += con.TotalLiveWanGbps;
                    liveSanIo += con.TotalLiveStorageIoGbps;
                    if (con.Phase == MsrContractPhase.Downloading || con.Phase == MsrContractPhase.Uploading ||
                        (con.Phase == MsrContractPhase.Terminating && !con.IsInOffboardNotice))
                    {
                        float xfer = Math.Max(0f, con.LastTransferRateGBps);
                        liveSanIo += xfer;
                        liveWan += xfer * 8f;
                    }
                    else if (con.Phase == MsrContractPhase.Migrating)
                    {
                        liveSanIo += Math.Max(0f, con.LastMigrationRateGBps) * 2f;
                    }

                    if (con.AwaitingReplicaFailover)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Critical,
                            Category = MsrBottleneckCategory.SanStorageAndIo,
                            SortScore = 99.5f,
                            SiteNetworkId = conSiteId,
                            BadgeText = "REPL FAILOVER",
                            BadgeColor = MsrImGuiStyle.StatusErr,
                            TargetLabel = PrefixSite(multiSite, conSiteId, $"{con.Title} ({con.GroupName})"),
                            Diagnosis = "Primary zpool lost — ZFS Replica snapshot is ready! Open MSR-VE -> Storage and click Failover to Replica (~4s RTO, no breach).",
                            JumpKind = MsrBottleneckJumpKind.OpenGroup,
                            JumpSiteScopeId = conScopeId,
                            JumpGroupName = con.GroupName,
                            JumpVeKind = MsrVeNodeKind.ClusterStorage,
                            PrimaryActionLabel = "Failover"
                        });
                    }
                    else if (con.HasAnyVolumeNeedingResync)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Critical,
                            Category = MsrBottleneckCategory.SanStorageAndIo,
                            SortScore = 99f,
                            SiteNetworkId = conSiteId,
                            BadgeText = "VOLUME LOST",
                            BadgeColor = MsrImGuiStyle.StatusErr,
                            TargetLabel = PrefixSite(multiSite, conSiteId, $"{con.Title} ({con.GroupName})"),
                            Diagnosis = "Contract ZVOL lost due to failed Stripe SSD or faulted VDEV — open MSR-VE -> Storage and click Resync from WAN (35%).",
                            JumpKind = MsrBottleneckJumpKind.OpenGroup,
                            JumpSiteScopeId = conScopeId,
                            JumpGroupName = con.GroupName,
                            JumpVeKind = MsrVeNodeKind.ClusterStorage,
                            PrimaryActionLabel = "Resync"
                        });
                    }

                    // Site-wide VLAN & Security Compliance + WAN QoS Cap checks
                    if ((con.Phase == MsrContractPhase.Running || con.Phase == MsrContractPhase.Downloading || con.Phase == MsrContractPhase.Uploading) &&
                        conSnap != null && !string.IsNullOrEmpty(con.GroupName))
                    {
                        MsrVlanConfig vCfg = MsrHypervisorEngine.GetSiteVlan(conScopeId, con.VlanId);
                        bool conUsesWan = con.TotalWanGbps > 0.01f || con.Phase == MsrContractPhase.Downloading || con.UploadResultGb > 0.01f;
                        float breachEta = MsrWorkloadSlaEvaluator.EstimateSecondsToBreach(con);
                        string etaSuffix = !float.IsInfinity(breachEta) && breachEta > 0.5f
                            ? $" (Breach ~{MsrConsoleFormatters.FormatTimeShort(breachEta)})"
                            : string.Empty;

                        // 1. VLAN LAN-Only Route Blocking WAN
                        if (vCfg != null && vCfg.RoutingMode == MsrVlanRoutingMode.InternalSanOnly && conUsesWan)
                        {
                            AddItem(new MsrBottleneckItem
                            {
                                Severity = MsrBottleneckSeverity.Critical,
                                Category = MsrBottleneckCategory.NetworkFabric,
                                SortScore = 97f,
                                SiteNetworkId = conSiteId,
                                BadgeText = "VLAN ROUTE",
                                BadgeColor = MsrImGuiStyle.StatusErr,
                                TargetLabel = PrefixSite(multiSite, conSiteId, $"{con.Title} (VLAN {con.VlanId})"),
                                Diagnosis = $"Site VLAN {con.VlanId} ({vCfg.Name}) is LAN-Only — external WAN blocked{etaSuffix}. Re-tag VLAN in Active Contracts or change VLAN routing.",
                                JumpKind = MsrBottleneckJumpKind.OpenContract,
                                JumpSiteScopeId = conScopeId,
                                JumpContractId = con.ContractId,
                                PrimaryActionLabel = "Re-Tag VLAN"
                            });
                        }

                        // 2. VLAN Isolation Violation (Dedicated / Black-Box on Shared VLAN, or >1 tenant sharing Isolated VLAN)
                        bool needsIsoVlan = con.IsDedicatedGroup || con.RequiresBlackBoxL2;
                        bool sharedWhenIsoNeeded = needsIsoVlan && (vCfg == null || vCfg.TenancyMode != MsrVlanTenancyMode.SingleClientIsolated);
                        bool isoDoubleBooked = vCfg != null && vCfg.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated &&
                                               MsrGroupAdmissionService.TryFindSiteVlanOccupant(conSnap, conScopeId, vCfg.VlanId, con.ContractId, out _);
                        if (sharedWhenIsoNeeded || isoDoubleBooked)
                        {
                            AddItem(new MsrBottleneckItem
                            {
                                Severity = MsrBottleneckSeverity.Critical,
                                Category = MsrBottleneckCategory.NetworkFabric,
                                SortScore = 98f,
                                SiteNetworkId = conSiteId,
                                BadgeText = "VLAN ISO",
                                BadgeColor = MsrImGuiStyle.StatusErr,
                                TargetLabel = PrefixSite(multiSite, conSiteId, $"{con.Title} (VLAN {con.VlanId})"),
                                Diagnosis = sharedWhenIsoNeeded
                                    ? $"Dedicated/Black-Box contract is on Shared VLAN {con.VlanId} — move to a Single-Client Isolated Site VLAN via Live Migrate{etaSuffix}."
                                    : $"Isolated Site VLAN {con.VlanId} has multiple contracts — re-tag one onto its own Isolated VLAN{etaSuffix}.",
                                JumpKind = MsrBottleneckJumpKind.OpenContract,
                                JumpSiteScopeId = conScopeId,
                                JumpContractId = con.ContractId,
                                PrimaryActionLabel = "Re-Tag VLAN"
                            });
                        }

                        // 3. Firewall / Perimeter Security Policy Breach (Dedicated Enclave OR Shared Site Firewall)
                        bool needsL2Sec = con.RequiresBlackBoxL2 || (vCfg != null && vCfg.RoutingMode == MsrVlanRoutingMode.AirGapEnclave);
                        bool needsPinSec = con.RequiresPinFirewall || (vCfg != null && vCfg.RoutingMode == MsrVlanRoutingMode.FirewallPin);
                        MsrSiteEnterpriseFabric conFab = conSnap.LiveEnterpriseFabric;
                        if (con.DedicatedFirewallRefId != 0L)
                        {
                            MsrFirewallNode dedNode = default;
                            bool dedAlive = conFab != null && conFab.TryGetFirewallNode(con.DedicatedFirewallRefId, out dedNode) &&
                                            dedNode.IsOperational && dedNode.IsDedicated;
                            if (!dedAlive)
                            {
                                AddItem(new MsrBottleneckItem
                                {
                                    Severity = MsrBottleneckSeverity.Critical,
                                    Category = MsrBottleneckCategory.NetworkFabric,
                                    SortScore = 97.5f,
                                    SiteNetworkId = conSiteId,
                                    BadgeText = "DEDICATED FW",
                                    BadgeColor = MsrImGuiStyle.StatusErr,
                                    TargetLabel = PrefixSite(multiSite, conSiteId, $"{con.Title} ({con.GroupName})"),
                                    Diagnosis = $"Bound Dedicated 1U Firewall Appliance is offline or unpopulated{etaSuffix} — restore rack power & Firewall Module in MSR-VE -> Network & SDN.",
                                    JumpKind = MsrBottleneckJumpKind.OpenSecurity,
                                    JumpSiteScopeId = conScopeId,
                                    JumpFocusTunnels = false,
                                    PrimaryActionLabel = "Firewalls"
                                });
                            }
                            else
                            {
                                bool dedViolated = (needsL2Sec && !dedNode.IsHardenedL2) || (needsPinSec && !dedNode.HasPin);
                                if (dedViolated)
                                {
                                    AddItem(new MsrBottleneckItem
                                    {
                                        Severity = MsrBottleneckSeverity.Critical,
                                        Category = MsrBottleneckCategory.NetworkFabric,
                                        SortScore = 96.5f,
                                        SiteNetworkId = conSiteId,
                                        BadgeText = "ENCLAVE L2",
                                        BadgeColor = MsrImGuiStyle.StatusErr,
                                        TargetLabel = PrefixSite(multiSite, conSiteId, $"{con.Title} ({con.GroupName})"),
                                        Diagnosis = needsL2Sec
                                            ? $"Dedicated Firewall enclave requires PIN ON + Wireless OFF (Black-Box L2){etaSuffix} — edit its policy in MSR-VE -> Network & SDN."
                                            : $"Dedicated Firewall enclave requires Access PIN ON{etaSuffix} — edit its policy in MSR-VE -> Network & SDN.",
                                        JumpKind = MsrBottleneckJumpKind.OpenSecurity,
                                        JumpSiteScopeId = conScopeId,
                                        JumpFocusTunnels = false,
                                        PrimaryActionLabel = "Enclave FW"
                                    });
                                }
                            }
                        }
                        else if (con.RequiresDedicatedFirewall && !con.IsLegacyNetworkGrace && conFab != null && conFab.HasEnterpriseAppliances)
                        {
                            AddItem(new MsrBottleneckItem
                            {
                                Severity = MsrBottleneckSeverity.Critical,
                                Category = MsrBottleneckCategory.NetworkFabric,
                                SortScore = 97f,
                                SiteNetworkId = conSiteId,
                                BadgeText = "DEDICATED FW",
                                BadgeColor = MsrImGuiStyle.StatusErr,
                                TargetLabel = PrefixSite(multiSite, conSiteId, $"{con.Title} ({con.GroupName})"),
                                Diagnosis = $"VIP / Black-Box contract requires a Dedicated 1U Firewall Appliance enclave{etaSuffix} — mount a 1U Firewall Appliance and switch it to Dedicated mode.",
                                JumpKind = MsrBottleneckJumpKind.OpenSecurity,
                                JumpSiteScopeId = conScopeId,
                                JumpFocusTunnels = false,
                                PrimaryActionLabel = "Firewalls"
                            });
                        }
                        else
                        {
                            bool secViolated = (needsL2Sec && conSnap.SecurityLevel != MsrSecurityLevel.HardenedBlackBox) ||
                                               (needsPinSec && !(conSnap.HasFirewall && conSnap.PrimaryFirewallRackOnline && conSnap.HasPin));
                            if (secViolated)
                            {
                                string secDetail = needsL2Sec
                                    ? (conSnap.IsBridgedAirGapBroken
                                        ? "Bridged Firewall air-gap broken (Wireless ON or missing PIN)"
                                        : "Requires Hardened L2 Air-Gap (Online Firewall · PIN ON · Wireless OFF)")
                                    : "Requires online Firewall Module with Access PIN enabled";
                                AddItem(new MsrBottleneckItem
                                {
                                    Severity = MsrBottleneckSeverity.Critical,
                                    Category = MsrBottleneckCategory.NetworkFabric,
                                    SortScore = 96f,
                                    SiteNetworkId = conSiteId,
                                    BadgeText = "SEC POLICY",
                                    BadgeColor = MsrImGuiStyle.StatusErr,
                                    TargetLabel = PrefixSite(multiSite, conSiteId, $"{con.Title} ({con.GroupName})"),
                                    Diagnosis = $"Security compliance fault: {secDetail}{etaSuffix} — configure in MSR-VE -> Network & SDN.",
                                    JumpKind = MsrBottleneckJumpKind.OpenSecurity,
                                    JumpSiteScopeId = conScopeId,
                                    JumpFocusTunnels = false,
                                    PrimaryActionLabel = "Firewall"
                                });
                            }
                        }

                        // 4. Site-wide VLAN WAN QoS Cap bottleneck check
                        bool xferSaysVlan = !string.IsNullOrEmpty(con.TransferBottleneck) &&
                                            con.TransferBottleneck.IndexOf("VLAN", StringComparison.OrdinalIgnoreCase) >= 0;
                        float vlanWanCap = (vCfg != null && conSnap.TotalWanBandwidthGbps > 0.01f)
                            ? conSnap.TotalWanBandwidthGbps * (vCfg.WanQosCapPct / 100f)
                            : float.MaxValue;
                        float conLiveWan = con.GetOfferedWanGbps();
                        bool runtimeVlanCapped = vCfg != null && vCfg.WanQosCapPct < 100 &&
                                                 conSnap.TotalWanBandwidthGbps > 0.01f &&
                                                 conLiveWan > vlanWanCap + 0.05f;

                        if ((xferSaysVlan || runtimeVlanCapped) &&
                            _emittedQosCaps.Add(new QosCapKey(conScopeId, string.Empty, con.VlanId)))
                        {
                            int capPct = vCfg != null ? vCfg.WanQosCapPct : 100;
                            string capNote = conSnap.TotalWanBandwidthGbps > 0.01f
                                ? $"{vlanWanCap:F1}/{conSnap.TotalWanBandwidthGbps:F1} Gbps ({capPct}% QoS cap)"
                                : $"{capPct}% QoS cap";
                            AddItem(new MsrBottleneckItem
                            {
                                Severity = MsrBottleneckSeverity.Warning,
                                Category = MsrBottleneckCategory.NetworkFabric,
                                SortScore = 58f + (100 - capPct) * 0.25f,
                                SiteNetworkId = conSiteId,
                                BadgeText = "VLAN QOS",
                                BadgeColor = MsrImGuiStyle.StatusWarn,
                                TargetLabel = PrefixSite(multiSite, conSiteId, $"Site VLAN {con.VlanId} ({vCfg?.Name ?? "Default"})"),
                                Diagnosis = $"Site VLAN {con.VlanId} WAN throughput throttled at {capNote} — adjust QoS % in MSR-VE -> Network & SDN.",
                                JumpKind = MsrBottleneckJumpKind.OpenGroup,
                                JumpSiteScopeId = conScopeId,
                                JumpGroupName = con.GroupName,
                                JumpVeKind = MsrVeNodeKind.ClusterVlans,
                                PrimaryActionLabel = "Site VLANs"
                            });
                        }
                    }

                    bool checkPlacementFault = con.Phase == MsrContractPhase.Running || con.Phase == MsrContractPhase.Migrating;
                    int pinnedOfflineCount = 0;
                    int unplacedCount = 0;
                    int maxUnplacedCpu = 0;
                    int maxUnplacedRam = 0;
                    int maxUnplacedVram = 0;

                    for (int vi = 0; vi < con.Vms.Count; vi++)
                    {
                        MsrVmInstance vm = con.Vms[vi];
                        if (vm == null) continue;
                        if (vm.VmId > 0)
                            _vmIdToContract[vm.VmId] = con;

                        TotalCustomerVms++;
                        if (vm.IsHostPinned) PinnedVmCount++;
                        bool isCapped = vm.IsCpuClockCapped || vm.IsGpuClockCapped;
                        if (isCapped) ClockCappedVmCount++;

                        bool isDelayBad = IsVmDelayBreaching(con.Archetype, vm.EffectiveDelayMs);
                        bool isUnplacedFault = checkPlacementFault && vm.HostComputeRefId == 0L;
                        bool isStatusFault = vm.Status == MsrVmStatus.Offline || vm.Status == MsrVmStatus.Degraded;
                        if (isStatusFault || isUnplacedFault || isCapped || isDelayBad)
                            IssueVmCount++;
                        else if (vm.Status == MsrVmStatus.Running || vm.Status == MsrVmStatus.Downloading ||
                                 vm.Status == MsrVmStatus.Provisioning || vm.Status == MsrVmStatus.Migrating)
                            HealthyCustomerVms++;

                        if (checkPlacementFault)
                        {
                            if (vm.IsHostPinned && isStatusFault)
                            {
                                pinnedOfflineCount++;
                            }
                            else if (vm.HostComputeRefId == 0L)
                            {
                                unplacedCount++;
                                if (vm.CpuCores > maxUnplacedCpu) maxUnplacedCpu = vm.CpuCores;
                                if (vm.RamGb > maxUnplacedRam) maxUnplacedRam = vm.RamGb;
                                if (vm.GpuVramGb > maxUnplacedVram) maxUnplacedVram = vm.GpuVramGb;
                            }
                        }
                    }

                    if (pinnedOfflineCount > 0)
                    {
                        for (int vi = 0; vi < con.Vms.Count; vi++)
                        {
                            MsrVmInstance pvm = con.Vms[vi];
                            if (pvm == null || !pvm.IsHostPinned) continue;
                            if (pvm.Status != MsrVmStatus.Offline && pvm.Status != MsrVmStatus.Degraded) continue;

                            long pHostId = pvm.HostComputeRefId;
                            MsrUnitSnapshot hUnit = null;
                            MsrRackSnapshot hRack = pHostId != 0L ? FindRackForUnitLinear(conSnap, pHostId, out hUnit) : null;
                            string hLbl = hUnit != null && hRack != null
                                ? $"{hUnit.DisplayName} ({hRack.DisplayName})"
                                : (string.IsNullOrEmpty(pvm.HostComputeName) ? "missing host" : $"{pvm.HostComputeName} ({pvm.HostRackName})");
                            AddItem(new MsrBottleneckItem
                            {
                                Severity = MsrBottleneckSeverity.Critical,
                                Category = MsrBottleneckCategory.PlacementAndPinning,
                                SortScore = 92f,
                                SiteNetworkId = conSiteId,
                                BadgeText = "PIN OFFLINE",
                                BadgeColor = MsrImGuiStyle.StatusErr,
                                TargetLabel = PrefixSite(multiSite, conSiteId, pvm.Name),
                                Diagnosis = $"Pinned VM '{pvm.Name}' ('{con.Title}') cannot run on pinned host '{hLbl}' (host offline or lacks 1:1 RAM/VRAM) — restore host or unpin/move VM.",
                                LocateRackRefId = hRack != null ? hRack.ReferenceId : 0L,
                                LocateUnitRefId = hUnit != null ? hUnit.ReferenceId : 0L,
                                LocateLabel = hLbl,
                                JumpKind = MsrBottleneckJumpKind.FilterVms,
                                JumpGroupName = con.GroupName,
                                JumpVmFilter = MsrVmTriageFilter.Pinned,
                                PrimaryActionLabel = "Filter VMs"
                            });
                        }
                    }

                    if (unplacedCount > 0)
                    {
                        bool critUnplaced = (con.Mode == MsrWorkloadMode.SlaContinuous && con.SlaHealth < 95f) ||
                                            con.Mode == MsrWorkloadMode.BatchJob;
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = critUnplaced ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                            Category = MsrBottleneckCategory.PlacementAndPinning,
                            SortScore = critUnplaced ? 84f : 55f,
                            SiteNetworkId = conSiteId,
                            BadgeText = "UNPLACED VM",
                            BadgeColor = critUnplaced ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                            TargetLabel = PrefixSite(multiSite, conSiteId, con.Title),
                            Diagnosis = $"{unplacedCount}/{con.ActiveVmCount} VM(s) on '{con.Title}' have no single host in Cluster '{con.GroupName}' with {maxUnplacedCpu}v / {MsrHardwareSpecs.FormatCapacityGb(maxUnplacedRam)} RAM{(maxUnplacedVram > 0 ? $" / {maxUnplacedVram}G VRAM" : "")} free.",
                            JumpKind = MsrBottleneckJumpKind.FilterVms,
                            JumpGroupName = con.GroupName,
                            JumpVmFilter = MsrVmTriageFilter.IssuesOnly,
                            PrimaryActionLabel = "Filter VMs"
                        });
                    }
                }
            }

            if (rdVms != null)
            {
                RdVmCount = rdVms.Count;
                for (int ri = 0; ri < rdVms.Count; ri++)
                {
                    MsrVmInstance rvm = rdVms[ri].Vm;
                    if (rvm != null)
                    {
                        if (rvm.IsCpuClockCapped || rvm.IsGpuClockCapped)
                            ClockCappedVmCount++;
                        if (rvm.IsHoldingPoolResources)
                        {
                            liveWan += rvm.LiveWanGbps;
                            liveSanIo += rvm.LiveStorageIoGbps;
                        }
                    }
                }
            }
            LiveWanGbps = liveWan;
            LiveSanIoGBps = liveSanIo;

            float totalCapSanIo = 0f;
            for (int si = 0; si < snaps.Count; si++)
            {
                MsrNetworkSnapshot snap = snaps[si];
                if (snap == null) continue;

                long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
                string siteId = snap.NetworkName ?? string.Empty;
                totalCapSanIo += snap.TotalStorageThroughputGbps;

                _groupByName.Clear();
                for (int g = 0; g < snap.Groups.Count; g++)
                {
                    MsrGroupSnapshot gs = snap.Groups[g];
                    if (!string.IsNullOrEmpty(gs.GroupName))
                        _groupByName[gs.GroupName] = gs;
                }

                // Index Racks + Units + Evaluate Rule 1 (Thermal/Power) and Rule 2 & 3 (Host Delay / Noisy Neighbor / Clock Cap)
                MsrUnitSnapshot primaryLanNet = null;
                MsrRackSnapshot primaryLanNetRack = null;
                MsrUnitSnapshot primaryWanNet = null;
                MsrRackSnapshot primaryWanNetRack = null;

                for (int ri = 0; ri < snap.Racks.Count; ri++)
                {
                    MsrRackSnapshot rack = snap.Racks[ri];
                    EvaluateRackThermalAndPower(rack, siteId, multiSite);
                    bool rackActive = rack.IsOnline && !rack.IsHalted;

                    for (int ui = 0; ui < rack.Units.Count; ui++)
                    {
                        MsrUnitSnapshot unit = rack.Units[ui];
                        _unitByRefId[unit.ReferenceId] = new UnitRackPair(rack, unit);

                        if (unit.IsNetworkUnit && rackActive)
                        {
                            if (unit.WanCount > 0 && (primaryWanNet == null || unit.Specs.WanBandwidthGbps > primaryWanNet.Specs.WanBandwidthGbps))
                            {
                                primaryWanNet = unit;
                                primaryWanNetRack = rack;
                            }
                            if (unit.LanCount > 0 && unit.Kind != MsrUnitKind.CoreSwitch2U &&
                                (primaryLanNet == null || unit.Specs.LanMaxServers > primaryLanNet.Specs.LanMaxServers))
                            {
                                primaryLanNet = unit;
                                primaryLanNetRack = rack;
                            }
                        }

                        if (unit.Kind == MsrUnitKind.BladeChassis4U && unit.Blades != null)
                        {
                            for (int bi = 0; bi < unit.Blades.Length; bi++)
                            {
                                MsrUnitSnapshot blade = unit.Blades[bi];
                                if (blade == null) continue;
                                _unitByRefId[blade.ReferenceId] = new UnitRackPair(rack, blade);
                                if (rackActive && blade.IsCompute)
                                    EvaluateComputeHost(snap, scopeId, siteId, rack, blade, multiSite);
                            }
                        }
                        else if (rackActive && unit.IsCompute)
                        {
                            EvaluateComputeHost(snap, scopeId, siteId, rack, unit, multiSite);
                        }
                        else if (unit.Kind == MsrUnitKind.Storage2U)
                        {
                            EvaluateStorageServerDiskWear(siteId, rack, unit, multiSite);
                        }
                    }
                }

                // Rule 5: Batch Deadline ETA Overrun & Checkpoint Rollback Alerts for contracts on this site
                if (contracts != null)
                {
                    for (int ci = 0; ci < contracts.Count; ci++)
                    {
                        MsrActiveContract con = contracts[ci];
                        if (con == null || con.Mode != MsrWorkloadMode.BatchJob) continue;
                        if (con.Phase != MsrContractPhase.Downloading && con.Phase != MsrContractPhase.Running && con.Phase != MsrContractPhase.Uploading)
                            continue;
                        if ((FindOwningSnapshot(snaps, con) ?? primarySnap) != snap)
                            continue;

                        EvaluateBatchDeadline(snap, siteId, con, multiSite);
                    }
                }

                // Rule 6: SAN Storage & I/O Wait + Storage Redundancy (Stage 2/3) + HA Split-Quorum per Cluster
                for (int gi = 0; gi < snap.Groups.Count; gi++)
                {
                    MsrGroupSnapshot grp = snap.Groups[gi];
                    EvaluateGroupSan(snap, scopeId, siteId, grp, multiSite);
                    EvaluateGroupStorageRedundancy(snaps, snap, primarySnap, scopeId, siteId, grp, contracts, multiSite);

                    if (grp.IsSplitQuorumFault)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Critical,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = 97f + grp.SplitQuorumOfflineVms * 0.5f,
                            SiteNetworkId = siteId,
                            BadgeText = "SPLIT QUORUM",
                            BadgeColor = MsrImGuiStyle.StatusErr,
                            TargetLabel = PrefixSite(multiSite, siteId, $"Cluster '{grp.GroupName}'"),
                            Diagnosis = $"HA Split-Quorum ({grp.OnlineActiveComputeHosts}/{grp.QuorumNeeded} active compute hosts needed) — {grp.SplitQuorumOfflineVms} VM(s) held offline; restore hosts or Force-Recover Split-Quorum.",
                            JumpKind = MsrBottleneckJumpKind.OpenGroup,
                            JumpSiteScopeId = scopeId,
                            JumpGroupName = grp.GroupName,
                            JumpVeKind = MsrVeNodeKind.ClusterRoot,
                            PrimaryActionLabel = "Cluster HA"
                        });
                    }
                }

                // Rule 7: Shared Network Fabric + Bridged-Cable SDN Faults
                if (snap.LanCapacityShortfall)
                {
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = MsrBottleneckSeverity.Critical,
                        Category = MsrBottleneckCategory.NetworkFabric,
                        SortScore = 88f,
                        SiteNetworkId = siteId,
                        BadgeText = "LAN PORTS",
                        BadgeColor = MsrImGuiStyle.StatusErr,
                        TargetLabel = snap.NetworkName,
                        Diagnosis = $"{snap.ManagedServers}/{snap.TotalLanMaxServers} access ports — mount a 1U Access Switch or install higher-tier LAN Switch Modules.",
                        LocateRackRefId = primaryLanNetRack != null ? primaryLanNetRack.ReferenceId : 0L,
                        LocateUnitRefId = primaryLanNet != null ? primaryLanNet.ReferenceId : 0L,
                        LocateLabel = primaryLanNet != null && primaryLanNetRack != null ? $"{primaryLanNet.DisplayName} ({primaryLanNetRack.DisplayName})" : string.Empty,
                        JumpKind = MsrBottleneckJumpKind.OpenCoreAndAccess,
                        JumpSiteScopeId = scopeId,
                        PrimaryActionLabel = "Switching"
                    });
                }

                // Rule 7c: 5-Layer Enterprise Networking & Security Fabric Triage (Core, Access Uplinks, Firewall Inspection, Starter Cap)
                MsrSiteEnterpriseFabric fab = snap.LiveEnterpriseFabric;
                if (fab != null)
                {
                    if (fab.Core.CoreRequiredMissing)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Critical,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = 95f,
                            SiteNetworkId = siteId,
                            BadgeText = "CORE REQUIRED",
                            BadgeColor = MsrImGuiStyle.StatusErr,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = "2U Core Switch required (2+ Access Switches, 2+ Firewalls, or 4U Blade + Access) — mount a 2U Core Switch with LAN Trunk Modules.",
                            JumpKind = MsrBottleneckJumpKind.OpenCoreAndAccess,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Core Spine"
                        });
                    }
                    else if (fab.Core.TrunkShortfall)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Critical,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = 92f,
                            SiteNetworkId = siteId,
                            BadgeText = "CORE TRUNKS",
                            BadgeColor = MsrImGuiStyle.StatusErr,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = $"Core Switch trunk ports exhausted ({fab.Core.PrimaryTrunkDemand}/{fab.Core.TotalTrunkPorts} trunks needed) — add LAN Trunk Modules or a 2nd 2U Core Switch.",
                            JumpKind = MsrBottleneckJumpKind.OpenCoreAndAccess,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Core Spine"
                        });
                    }
                    else if (fab.Core.CoreSpof)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Advisory,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = 38f,
                            SiteNetworkId = siteId,
                            BadgeText = "CORE SPOF",
                            BadgeColor = MsrImGuiStyle.AccentOrange,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = "Single 2U Core Switch is a single point of failure — mount a 2nd Core Switch in a separate rack for Active/Active dual-spine HA.",
                            JumpKind = MsrBottleneckJumpKind.OpenCoreAndAccess,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Core Spine"
                        });
                    }

                    if (fab.Core.BackplaneSaturated || fab.Core.FabricLatencyMs > 1.0f)
                    {
                        bool sat = fab.Core.BackplaneSaturated;
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = sat ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = (sat ? 84f : 64f) + fab.Core.FabricLatencyMs * 0.3f,
                            SiteNetworkId = siteId,
                            BadgeText = sat ? "CORE SAT" : "CORE LOAD",
                            BadgeColor = sat ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = $"Core Backplane at {fab.Core.LiveBackplaneTrafficGbps:F1}/{fab.Core.TotalBackplaneGbps:F0} Gbps (+{fab.Core.FabricLatencyMs:F1} ms fabric delay) — upgrade Core LAN Modules or add a 2nd Spine Core.",
                            JumpKind = MsrBottleneckJumpKind.OpenCoreAndAccess,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Core Spine"
                        });
                    }

                    if (fab.Access.AnyUplinkSaturated || fab.Access.WorstUplinkLatencyMs > 1.0f)
                    {
                        bool sat = fab.Access.AnyUplinkSaturated;
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = sat ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = (sat ? 82f : 62f) + fab.Access.WorstUplinkLatencyMs * 0.3f,
                            SiteNetworkId = siteId,
                            BadgeText = "ACCESS UPLINK",
                            BadgeColor = sat ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = $"Access Switch uplink congested (+{fab.Access.WorstUplinkLatencyMs:F1} ms delay) — pin Compute & Storage to the same Access Switch or upgrade LAN Switch Modules.",
                            JumpKind = MsrBottleneckJumpKind.OpenCoreAndAccess,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Access"
                        });
                    }

                    if (fab.Access.DualHomedDegradedCount > 0)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Warning,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = 54f,
                            SiteNetworkId = siteId,
                            BadgeText = "DUAL-HOMED",
                            BadgeColor = MsrImGuiStyle.StatusWarn,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = $"{fab.Access.DualHomedDegradedCount} Dual-Homed HA server(s) degraded to single Access Switch — restore backup Access Switch.",
                            JumpKind = MsrBottleneckJumpKind.OpenCoreAndAccess,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Access"
                        });
                    }

                    if (fab.Firewall.SharedInspectionSaturated || fab.Firewall.SharedInspectionLatencyMs > 1.0f)
                    {
                        bool sat = fab.Firewall.SharedInspectionSaturated;
                        string thrPart = sat ? $" · WAN throttled to {fab.Firewall.SharedWanThrottleScale * 100f:F0}%" : string.Empty;
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = sat ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = (sat ? 86f : 66f) + fab.Firewall.SharedInspectionLatencyMs * 0.3f,
                            SiteNetworkId = siteId,
                            BadgeText = "FW INSPECT",
                            BadgeColor = sat ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = $"Shared Firewall inspection load at {fab.Firewall.SharedLiveLoadGbps:F1}/{fab.Firewall.SharedInspectedGbps:F0} Gbps (+{fab.Firewall.SharedInspectionLatencyMs:F1} ms{thrPart}) — upgrade Firewall Modules (T2–T4) or add a 2nd Shared Firewall.",
                            JumpKind = MsrBottleneckJumpKind.OpenSecurity,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Firewalls"
                        });
                    }

                    for (int f = 0; f < fab.FirewallCount; f++)
                    {
                        MsrFirewallNode dfw = fab.Firewalls[f];
                        if (!dfw.IsDedicated || !dfw.IsOperational) continue;
                        if (dfw.WanThrottleScale > 0.001f && dfw.WanThrottleScale < 0.995f || dfw.InspectionLatencyMs > 1.0f)
                        {
                            bool sat = dfw.WanThrottleScale > 0.001f && dfw.WanThrottleScale < 0.995f;
                            AddItem(new MsrBottleneckItem
                            {
                                Severity = sat ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                                Category = MsrBottleneckCategory.NetworkFabric,
                                SortScore = sat ? 85f : 65f,
                                SiteNetworkId = siteId,
                                BadgeText = "DED FW SAT",
                                BadgeColor = sat ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                                TargetLabel = PrefixSite(multiSite, siteId, $"Dedicated FW #{dfw.UnitRefId}"),
                                Diagnosis = $"Dedicated Firewall inspection at {dfw.LiveInspectedLoadGbps:F1}/{dfw.InspectedGbps:F0} Gbps (+{dfw.InspectionLatencyMs:F1} ms) — install higher-tier Firewall Modules (T2–T4).",
                                JumpKind = MsrBottleneckJumpKind.OpenSecurity,
                                JumpSiteScopeId = scopeId,
                                PrimaryActionLabel = "Firewalls"
                            });
                        }
                    }

                    if (fab.IsLegacyStarterOnlySite)
                    {
                        bool hasLegacyGraceContract = false;
                        if (contracts != null)
                        {
                            for (int ci = 0; ci < contracts.Count; ci++)
                            {
                                if (contracts[ci].IsLegacyNetworkGrace && (contracts[ci].Tier >= 2 || contracts[ci].RequiresDedicatedFirewall))
                                {
                                    hasLegacyGraceContract = true;
                                    break;
                                }
                            }
                        }
                        if (hasLegacyGraceContract || snap.ManagedServers >= 6)
                        {
                            AddItem(new MsrBottleneckItem
                            {
                                Severity = MsrBottleneckSeverity.Advisory,
                                Category = MsrBottleneckCategory.NetworkFabric,
                                SortScore = 32f,
                                SiteNetworkId = siteId,
                                BadgeText = "STARTER CAP",
                                BadgeColor = MsrImGuiStyle.AccentOrange,
                                TargetLabel = snap.NetworkName,
                                Diagnosis = "Site uses 1U Starter Network Chassis (T1 Shared cap; legacy T2–T4 kept in Grace) — upgrade to Enterprise Access/WAN/Firewall appliances for new T2–T4 contracts.",
                                JumpKind = MsrBottleneckJumpKind.OpenCoreAndAccess,
                                JumpSiteScopeId = scopeId,
                                PrimaryActionLabel = "Upgrade Net"
                            });
                        }
                    }
                }

                // Rule 7b: Vanilla Satellite Dish Uplink Health & RF Signal Triage
                if (MsrConfig.SatelliteDishMode == MsrSatelliteDishMode.Enforced && snap.RawWanCardBandwidthGbps > 0.01f)
                {
                    MsrSiteSatelliteSummary sat = snap.SatelliteSummary;
                    if (sat.ObstructedDishes > 0)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Critical,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = 89f,
                            SiteNetworkId = siteId,
                            BadgeText = "DISH BLOCKED",
                            BadgeColor = MsrImGuiStyle.StatusErr,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = $"{sat.ObstructedDishes} Satellite Dish(es) obstructed (indoor room or solid block in aim beam) — place dishes outdoors with clear sky.",
                            JumpKind = MsrBottleneckJumpKind.OpenSatellite,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Satellites"
                        });
                    }
                    else if (sat.ClaimedDishes == 0 && !sat.IsLegacyNoDishGrace)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Critical,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = 87f,
                            SiteNetworkId = siteId,
                            BadgeText = "NO SAT DISH",
                            BadgeColor = MsrImGuiStyle.StatusErr,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = "No Stationeers Satellite Dish wired onto this Data Cable — build a Small/Medium/Large Dish outdoors to bring WAN uplinks online.",
                            JumpKind = MsrBottleneckJumpKind.OpenSatellite,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Satellites"
                        });
                    }
                    else if (sat.ClaimedDishes > 0 && sat.LockedDishes == 0)
                    {
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Critical,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = 88f,
                            SiteNetworkId = siteId,
                            BadgeText = "NO SAT LOCK",
                            BadgeColor = MsrImGuiStyle.StatusErr,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = $"{sat.ClaimedDishes} Satellite Dish(es) wired, 0 locked onto an orbital relay — check power and aim at a public anchor (GEO / Lagrange L1–L5) to sync the TLE Almanac, or track IGSO / Walker LEO.",
                            JumpKind = MsrBottleneckJumpKind.OpenSatellite,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Sky Radar"
                        });
                    }
                    else if (sat.DegradedOrWeakDishes > 0 || (sat.TotalEffectiveDishGbps + 0.05f < snap.RawWanCardBandwidthGbps && !sat.IsLegacyNoDishGrace))
                    {
                        string satMsg = sat.IsStormActive
                            ? $"Storm attenuating Satellite RF ({sat.WeightedSignal01 * 100f:F0}% signal, +{sat.AverageRfJitterMs:F0} ms jitter, {sat.TotalEffectiveDishGbps:F1}/{snap.RawWanCardBandwidthGbps:F1} Gbps) — boost Dish Setting watts or add a backup Dish."
                            : $"Satellite Dish link capped at {sat.TotalEffectiveDishGbps:F1}/{snap.RawWanCardBandwidthGbps:F1} Gbps ({sat.WeightedSignal01 * 100f:F0}% signal, +{sat.AverageRfJitterMs:F0} ms jitter) — check dish aim, Setting watts, or upgrade dish size.";
                        AddItem(new MsrBottleneckItem
                        {
                            Severity = MsrBottleneckSeverity.Warning,
                            Category = MsrBottleneckCategory.NetworkFabric,
                            SortScore = 64f + sat.AverageRfJitterMs * 0.5f,
                            SiteNetworkId = siteId,
                            BadgeText = sat.IsStormActive ? "STORM RF FADE" : "SAT RF CAP",
                            BadgeColor = MsrImGuiStyle.StatusWarn,
                            TargetLabel = snap.NetworkName,
                            Diagnosis = satMsg,
                            JumpKind = MsrBottleneckJumpKind.OpenSatellite,
                            JumpSiteScopeId = scopeId,
                            PrimaryActionLabel = "Satellites"
                        });
                    }
                }

                MsrSdnDiagnostics sdn = snap.SdnDiagnostics;
                if ((sdn != null && sdn.HasBridgedFault) || snap.IsBridgedAirGapBroken)
                {
                    bool conflict = sdn != null && sdn.HasConflictingNetworkIds;
                    string diag = conflict
                        ? $"Bridged Data Cable fault: {sdn.OnlineFirewallCount} Firewalls with conflicting Network IDs ({sdn.ConflictingNetworkIdsSummary}) — separate site cables."
                        : (sdn != null && sdn.IsBridgedAirGapBroken)
                            ? $"Air-Gapped L2 cable network is bridged to {(string.IsNullOrEmpty(sdn.OffendingFirewallDisplayName) ? "a WAN/Wireless Firewall" : sdn.OffendingFirewallDisplayName)} — isolate Data cables or disable Wireless."
                            : "Air-Gapped L2 cable network is bridged to a WAN Uplink or unsecured wireless Firewall — isolate Data cables.";

                    AddItem(new MsrBottleneckItem
                    {
                        Severity = MsrBottleneckSeverity.Critical,
                        Category = MsrBottleneckCategory.NetworkFabric,
                        SortScore = 96f,
                        SiteNetworkId = siteId,
                        BadgeText = conflict ? "BRIDGED SDN" : "AIR-GAP",
                        BadgeColor = MsrImGuiStyle.StatusErr,
                        TargetLabel = PrefixSite(multiSite, siteId, snap.SecurityNetworkId),
                        Diagnosis = diag,
                        LocateRackRefId = sdn != null ? sdn.OffendingFirewallRackRefId : 0L,
                        LocateUnitRefId = sdn != null ? sdn.OffendingFirewallRefId : 0L,
                        LocateLabel = sdn != null ? sdn.OffendingFirewallDisplayName : string.Empty,
                        JumpKind = MsrBottleneckJumpKind.OpenSecurity,
                        JumpSiteScopeId = scopeId,
                        PrimaryActionLabel = "Site Security"
                    });
                }

                float siteLiveWan = ComputeSiteLiveWanGbps(snap, contracts);
                if (snap.TotalWanBandwidthGbps > 0.01f && siteLiveWan >= snap.TotalWanBandwidthGbps * 0.92f)
                {
                    float wanPct = (siteLiveWan / snap.TotalWanBandwidthGbps) * 100f;
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = MsrBottleneckSeverity.Warning,
                        Category = MsrBottleneckCategory.NetworkFabric,
                        SortScore = 60f + wanPct * 0.2f,
                        SiteNetworkId = siteId,
                        BadgeText = "WAN SAT",
                        BadgeColor = MsrImGuiStyle.StatusWarn,
                        TargetLabel = snap.NetworkName,
                        Diagnosis = $"WAN uplink at {wanPct:F0}% ({siteLiveWan:F1}/{snap.TotalWanBandwidthGbps:F1} Gbps) — transfers & Interactive traffic throttled.",
                        LocateRackRefId = primaryWanNetRack != null ? primaryWanNetRack.ReferenceId : 0L,
                        LocateUnitRefId = primaryWanNet != null ? primaryWanNet.ReferenceId : 0L,
                        LocateLabel = primaryWanNet != null && primaryWanNetRack != null ? $"{primaryWanNet.DisplayName} ({primaryWanNetRack.DisplayName})" : string.Empty,
                        JumpKind = primaryWanNet != null ? MsrBottleneckJumpKind.InspectHost : MsrBottleneckJumpKind.None,
                        JumpRackRefId = primaryWanNetRack != null ? primaryWanNetRack.ReferenceId : 0L,
                        JumpUnitRefId = primaryWanNet != null ? primaryWanNet.ReferenceId : 0L,
                        PrimaryActionLabel = primaryWanNet != null ? "Inspect" : "Configure"
                    });
                }
            }
            CapSanIoGBps = totalCapSanIo;

            // Rule 8 (Milestone D): Blocked / Invalidated / Down WAN Site Tunnels
            if (ctx != null && ctx.Snapshot != null)
            {
                for (int i = 0; i < ctx.LinkedSites.Count; i++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                    if (ls.TunnelStatus != MsrTunnelStatus.BlockedSecurityMismatch &&
                        ls.TunnelStatus != MsrTunnelStatus.InvalidatedAuthEpoch &&
                        ls.TunnelStatus != MsrTunnelStatus.PausedFirewallOrWanDown)
                        continue;

                    bool crit = ls.TunnelStatus == MsrTunnelStatus.BlockedSecurityMismatch ||
                                ls.TunnelStatus == MsrTunnelStatus.InvalidatedAuthEpoch;
                    string badge = ls.TunnelStatus == MsrTunnelStatus.InvalidatedAuthEpoch ? "AUTH REVOKED"
                                 : ls.TunnelStatus == MsrTunnelStatus.BlockedSecurityMismatch ? "TUNNEL BLOCK"
                                 : "TUNNEL DOWN";
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = crit ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                        Category = MsrBottleneckCategory.NetworkFabric,
                        SortScore = crit ? 91f : 62f,
                        SiteNetworkId = ctx.Snapshot.NetworkName ?? string.Empty,
                        BadgeText = badge,
                        BadgeColor = crit ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                        TargetLabel = $"Tunnel -> '{ls.SiteName}'",
                        Diagnosis = string.IsNullOrEmpty(ls.TunnelReason)
                            ? $"Site tunnel to '{ls.SiteName}' is {ls.TunnelStatus}."
                            : ls.TunnelReason,
                        JumpKind = MsrBottleneckJumpKind.OpenSecurity,
                        JumpSiteScopeId = ctx.Snapshot.ScopeId,
                        JumpFocusTunnels = true,
                        PrimaryActionLabel = "Tunnels"
                    });
                }
            }

            _items.Sort(ItemComparer);
        }

        private void AddItem(in MsrBottleneckItem item)
        {
            _items.Add(item);
            if (item.Severity == MsrBottleneckSeverity.Critical) CriticalCount++;
            else if (item.Severity == MsrBottleneckSeverity.Warning) WarningCount++;
            else AdvisoryCount++;
        }

        private void EvaluateRackThermalAndPower(MsrRackSnapshot rack, string siteId, bool multiSite)
        {
            if (rack == null) return;
            string targetLbl = PrefixSite(multiSite, siteId, rack.DisplayName);
            if (rack.IsOnline && !rack.IsInSealedRoom)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Critical,
                    Category = MsrBottleneckCategory.ThermalAndPower,
                    SortScore = 100f,
                    SiteNetworkId = siteId,
                    BadgeText = "NO ROOM",
                    BadgeColor = MsrImGuiStyle.StatusErr,
                    TargetLabel = targetLbl,
                    Diagnosis = $"Rack '{rack.DisplayName}' is outside a sealed pressurized room — all servers halted.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateLabel = rack.DisplayName,
                    JumpKind = MsrBottleneckJumpKind.InspectRack,
                    JumpRackRefId = rack.ReferenceId,
                    PrimaryActionLabel = "Inspect Rack"
                });
            }
            else if (rack.IsOnline && rack.IsLowPressureShutdown)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Critical,
                    Category = MsrBottleneckCategory.ThermalAndPower,
                    SortScore = 98f,
                    SiteNetworkId = siteId,
                    BadgeText = "LOW AIR",
                    BadgeColor = MsrImGuiStyle.StatusErr,
                    TargetLabel = targetLbl,
                    Diagnosis = $"Rack '{rack.DisplayName}' halted at {rack.AmbientPressureKpa:F0} kPa (requires >= 20 kPa for convective cooling).",
                    LocateRackRefId = rack.ReferenceId,
                    LocateLabel = rack.DisplayName,
                    JumpKind = MsrBottleneckJumpKind.InspectRack,
                    JumpRackRefId = rack.ReferenceId,
                    PrimaryActionLabel = "Inspect Rack"
                });
            }
            else if (rack.IsThermalShutdown)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Critical,
                    Category = MsrBottleneckCategory.ThermalAndPower,
                    SortScore = 99f,
                    SiteNetworkId = siteId,
                    BadgeText = "OVERHEAT",
                    BadgeColor = MsrImGuiStyle.StatusErr,
                    TargetLabel = targetLbl,
                    Diagnosis = $"Rack '{rack.DisplayName}' hit thermal shutdown ({rack.ChassisTempC:F1}°C > {MsrRackThermalState.ShutdownTempC:F0}°C).",
                    LocateRackRefId = rack.ReferenceId,
                    LocateLabel = rack.DisplayName,
                    JumpKind = MsrBottleneckJumpKind.InspectRack,
                    JumpRackRefId = rack.ReferenceId,
                    PrimaryActionLabel = "Inspect Rack"
                });
            }
            else if (rack.HasPowerFault)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Critical,
                    Category = MsrBottleneckCategory.ThermalAndPower,
                    SortScore = 96f,
                    SiteNetworkId = siteId,
                    BadgeText = "NO PWR",
                    BadgeColor = MsrImGuiStyle.StatusErr,
                    TargetLabel = targetLbl,
                    Diagnosis = $"Rack '{rack.DisplayName}' is switched ON without sufficient grid power.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateLabel = rack.DisplayName,
                    JumpKind = MsrBottleneckJumpKind.InspectRack,
                    JumpRackRefId = rack.ReferenceId,
                    PrimaryActionLabel = "Inspect Rack"
                });
            }
            else if (rack.IsOnline && rack.ThermalStatus == MsrThermalStatus.Throttling)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Warning,
                    Category = MsrBottleneckCategory.ThermalAndPower,
                    SortScore = 65f + rack.ChassisTempC,
                    SiteNetworkId = siteId,
                    BadgeText = "THROTTLE",
                    BadgeColor = MsrImGuiStyle.StatusWarn,
                    TargetLabel = targetLbl,
                    Diagnosis = $"{rack.ChassisTempC:F1}°C — silicon clocks throttled to {rack.PerformanceScale * 100f:F0}%; improve room cooling.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateLabel = rack.DisplayName,
                    JumpKind = MsrBottleneckJumpKind.InspectRack,
                    JumpRackRefId = rack.ReferenceId,
                    PrimaryActionLabel = "Inspect Rack"
                });
            }
            else if (rack.IsOnline && rack.ChassisTempC >= 53f)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Advisory,
                    Category = MsrBottleneckCategory.ThermalAndPower,
                    SortScore = rack.ChassisTempC,
                    SiteNetworkId = siteId,
                    BadgeText = "WARM RACK",
                    BadgeColor = MsrImGuiStyle.AccentOrange,
                    TargetLabel = targetLbl,
                    Diagnosis = $"Pre-throttle warning ({rack.ChassisTempC:F1}°C / {MsrRackThermalState.ThrottleTempC:F0}°C limit) — check AC return flow.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateLabel = rack.DisplayName,
                    JumpKind = MsrBottleneckJumpKind.InspectRack,
                    JumpRackRefId = rack.ReferenceId,
                    PrimaryActionLabel = "Inspect Rack"
                });
            }
        }

        private void EvaluateComputeHost(
            MsrNetworkSnapshot snap,
            long scopeId,
            string siteId,
            MsrRackSnapshot rack,
            MsrUnitSnapshot unit,
            bool multiSite)
        {
            MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(unit.ReferenceId);
            float hDelay = Math.Max(hs.HostCpuDelayMs, hs.HostGpuDelayMs);
            if (hDelay >= MaxHostDelayMs)
            {
                MaxHostDelayMs = hDelay;
                WorstHostName = unit.DisplayName;
                WorstHostRefId = unit.ReferenceId;
                WorstHostGroupName = unit.GroupName ?? string.Empty;
            }

            if (hs.VmCount == 0 || hs.HostedVms == null || hs.HostedVms.Count == 0)
                return;

            string unitTarget = PrefixSite(multiSite, siteId, FormatUnitTargetLabel(rack, unit));
            string posStr = MsrConsoleFormatters.FormatUnitURange(unit);
            string locLabel = $"{unit.DisplayName} ({posStr} on {rack.DisplayName})";

            bool hasBatchOrHot = hs.UnitLoad >= 0.85f;
            MsrVmInstance worstVictim = null;
            MsrWorkloadArchetype worstVictimArch = MsrWorkloadArchetype.InteractiveBurst;
            float worstVictimDelay = 0f;

            int cappedCount = 0;
            bool critCap = false;
            int maxTargetTier = 1;
            float maxTargetGhz = 0f;
            bool anyRdCpuCap = false;
            bool anyRdGpuCap = false;
            int rdVmCountOnHost = 0;
            float worstRdDelay = 0f;

            for (int vi = 0; vi < hs.HostedVms.Count; vi++)
            {
                MsrVmInstance vm = hs.HostedVms[vi];
                if (vm == null) continue;
                if (vm.VmId < 0)
                {
                    rdVmCountOnHost++;
                    if (vm.Status == MsrVmStatus.Running)
                    {
                        if (vm.EffectiveDelayMs > worstRdDelay) worstRdDelay = vm.EffectiveDelayMs;
                        if (vm.IsCpuClockCapped || vm.IsGpuClockCapped)
                        {
                            cappedCount++;
                            int labTier = MsrResearchWorkerScheduler.ResolveExpectedLabSiliconTierForRdVm(vm.VmId);
                            if (labTier > maxTargetTier) maxTargetTier = labTier;
                            if (vm.IsCpuClockCapped) anyRdCpuCap = true;
                            if (vm.IsGpuClockCapped) anyRdGpuCap = true;
                            float reqGhz = (vm.IsGpuClockCapped && !vm.IsCpuClockCapped)
                                ? MsrComputePhysics.GetRefGpuClockGhz(labTier)
                                : MsrComputePhysics.GetRefCpuClockGhz(labTier);
                            if (reqGhz > maxTargetGhz) maxTargetGhz = reqGhz;
                        }
                    }
                    continue;
                }

                _vmIdToContract.TryGetValue(vm.VmId, out MsrActiveContract hCon);
                MsrWorkloadArchetype arch = hCon != null ? hCon.Archetype : MsrWorkloadArchetype.InteractiveBurst;
                if (arch == MsrWorkloadArchetype.ThroughputBatch)
                    hasBatchOrHot = true;

                if (vm.Status == MsrVmStatus.Running)
                {
                    // Only attribute victim delay to host noisy-neighbor contention when this Compute Host actually has CPU/GPU ready-queue delay!
                    // (SAN I/O wait is diagnosed once at cluster level via SAN I/O WAIT, and clock caps via CLOCK CAP.)
                    bool victimMatch = hDelay >= 5f &&
                                       ((arch == MsrWorkloadArchetype.LatencyCritical && vm.EffectiveDelayMs > 12f) ||
                                        (arch == MsrWorkloadArchetype.InteractiveBurst && vm.EffectiveDelayMs > 22f));
                    if (victimMatch && vm.EffectiveDelayMs > worstVictimDelay)
                    {
                        worstVictim = vm;
                        worstVictimArch = arch;
                        worstVictimDelay = vm.EffectiveDelayMs;
                    }

                    if (vm.IsCpuClockCapped || vm.IsGpuClockCapped)
                    {
                        cappedCount++;
                        int tier = hCon != null ? hCon.Tier : 1;
                        if (tier > maxTargetTier) maxTargetTier = tier;
                        float reqGhz = vm.IsGpuClockCapped
                            ? MsrComputePhysics.GetRefGpuClockGhz(tier)
                            : MsrComputePhysics.GetRefCpuClockGhz(tier);
                        if (reqGhz > maxTargetGhz) maxTargetGhz = reqGhz;
                        if (hCon != null && (hCon.StrictZeroThrottle || hCon.Mode == MsrWorkloadMode.BatchJob))
                            critCap = true;
                    }
                }
            }

            bool isLabHostOnly = rdVmCountOnHost > 0 && rdVmCountOnHost == hs.HostedVms.Count;
            if (isLabHostOnly)
            {
                // LAB DELAY strictly diagnoses Compute Host CPU/GPU ready-queue contention (hDelay).
                // Cluster SAN queue delay is reported once via SAN I/O WAIT, and silicon GHz caps via LAB CLOCK CAP below.
                if (hDelay >= 15f)
                {
                    float dShow = hDelay;
                    bool crit = dShow >= 30f;
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = crit ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                        Category = MsrBottleneckCategory.NoisyNeighborDelay,
                        SortScore = 38f + dShow,
                        SiteNetworkId = siteId,
                        BadgeText = "LAB DELAY",
                        BadgeColor = crit ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                        TargetLabel = unitTarget,
                        Diagnosis = $"R&D Lab host ready queue at {dShow:F0} ms ({hs.AllocVcpu}v on {unit.Specs.CpuCores}pCPU) — slows RP/s & threatens >=75% Clean Certification; scale out Lab Compute.",
                        LocateRackRefId = rack.ReferenceId,
                        LocateUnitRefId = unit.ReferenceId,
                        LocateLabel = locLabel,
                        JumpKind = MsrBottleneckJumpKind.FilterHostVms,
                        JumpRackRefId = rack.ReferenceId,
                        JumpUnitRefId = unit.ReferenceId,
                        JumpGroupName = unit.GroupName ?? string.Empty,
                        JumpVmFilter = MsrVmTriageFilter.HighDelay,
                        PrimaryActionLabel = "Filter VMs"
                    });
                }

                if (cappedCount > 0)
                {
                    bool labCapIsGpuOnly = anyRdGpuCap && !anyRdCpuCap;
                    float hostGhz = labCapIsGpuOnly ? unit.Specs.AvgGpuClockGhz : unit.Specs.AvgCpuClockGhz;
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = MsrBottleneckSeverity.Warning,
                        Category = MsrBottleneckCategory.SiliconClockCap,
                        SortScore = 34f + cappedCount * 3f,
                        SiteNetworkId = siteId,
                        BadgeText = "LAB CLOCK CAP",
                        BadgeColor = MsrImGuiStyle.StatusWarn,
                        TargetLabel = unitTarget,
                        Diagnosis = $"{cappedCount} R&D Lab VM(s) below T{maxTargetTier} ref ({hostGhz:F2} GHz < {maxTargetGhz:F2} GHz) — slows RP/s; upgrade Lab silicon to T{maxTargetTier}+.",
                        LocateRackRefId = rack.ReferenceId,
                        LocateUnitRefId = unit.ReferenceId,
                        LocateLabel = locLabel,
                        JumpKind = MsrBottleneckJumpKind.FilterHostVms,
                        JumpRackRefId = rack.ReferenceId,
                        JumpUnitRefId = unit.ReferenceId,
                        JumpGroupName = unit.GroupName ?? string.Empty,
                        JumpVmFilter = MsrVmTriageFilter.ClockCapped,
                        PrimaryActionLabel = "Filter VMs"
                    });
                }
                return;
            }

            if (hasBatchOrHot && worstVictim != null)
            {
                bool crit = (worstVictimArch == MsrWorkloadArchetype.LatencyCritical && worstVictimDelay > 15f) ||
                            worstVictimDelay > 35f;
                string archTag = MsrComputePhysics.GetArchetypeShortTag(worstVictimArch);
                AddItem(new MsrBottleneckItem
                {
                    Severity = crit ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                    Category = MsrBottleneckCategory.NoisyNeighborDelay,
                    SortScore = 70f + worstVictimDelay,
                    SiteNetworkId = siteId,
                    BadgeText = "NOISY HOST",
                    BadgeColor = crit ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                    TargetLabel = unitTarget,
                    Diagnosis = $"'{worstVictim.Name}' ({archTag}, {worstVictimDelay:F0} ms delay) shares host with Batch/heavy load ({hDelay:F0} ms queue) — right-click VM host to Move & Pin.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.FilterHostVms,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    JumpGroupName = unit.GroupName ?? string.Empty,
                    JumpVmFilter = MsrVmTriageFilter.All,
                    PrimaryActionLabel = "Filter VMs"
                });
            }
            else if (hDelay >= 15f || worstVictim != null)
            {
                bool crit = hDelay >= 30f || (worstVictim != null && worstVictimDelay > 25f);
                int ovc = !string.IsNullOrEmpty(unit.GroupName)
                    ? MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, unit.GroupName)
                    : MsrHypervisorEngine.DefaultOvercommitRatio;
                AddItem(new MsrBottleneckItem
                {
                    Severity = crit ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                    Category = MsrBottleneckCategory.NoisyNeighborDelay,
                    SortScore = 50f + Math.Max(hDelay, worstVictimDelay),
                    SiteNetworkId = siteId,
                    BadgeText = "HOST DELAY",
                    BadgeColor = crit ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                    TargetLabel = unitTarget,
                    Diagnosis = $"Host CPU/GPU ready queue at {hDelay:F0} ms ({hs.AllocVcpu}v on {unit.Specs.CpuCores}pCPU @ {ovc}:1) — add Compute hosts or lower Cluster overcommit.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.FilterHostVms,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    JumpGroupName = unit.GroupName ?? string.Empty,
                    JumpVmFilter = MsrVmTriageFilter.HighDelay,
                    PrimaryActionLabel = "Filter VMs"
                });
            }

            if (cappedCount > 0)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = critCap ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                    Category = MsrBottleneckCategory.SiliconClockCap,
                    SortScore = 40f + cappedCount * 3f + (maxTargetTier * 5f),
                    SiteNetworkId = siteId,
                    BadgeText = "CLOCK CAP",
                    BadgeColor = critCap ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                    TargetLabel = unitTarget,
                    Diagnosis = $"{cappedCount} VM(s) clock-capped on {unit.Specs.AvgCpuClockGhz:F2} GHz silicon (requires {maxTargetGhz:F2} GHz T{maxTargetTier} ref) — upgrade silicon tier or Move & Pin.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.FilterHostVms,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    JumpGroupName = unit.GroupName ?? string.Empty,
                    JumpVmFilter = MsrVmTriageFilter.ClockCapped,
                    PrimaryActionLabel = "Filter VMs"
                });
            }
        }

        private void EvaluateStorageServerDiskWear(string siteId, MsrRackSnapshot rack, MsrUnitSnapshot unit, bool multiSite)
        {
            if (rack == null || unit == null)
                return;

            string targetLabel = PrefixSite(multiSite, siteId, FormatUnitTargetLabel(rack, unit));
            string locLabel = $"{unit.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(unit)} on {rack.DisplayName})";

            // Array-level health & per-server ZPOOL FULL diagnostics
            if (unit.ArrayHealth == MsrArrayHealth.Offline)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Critical,
                    Category = MsrBottleneckCategory.SanStorageAndIo,
                    SortScore = 96f,
                    SiteNetworkId = siteId,
                    BadgeText = "VDEV FAULTED",
                    BadgeColor = MsrImGuiStyle.StatusErr,
                    TargetLabel = targetLabel,
                    Diagnosis = $"{MsrStorageArrayMath.FormatRaidModeShort(unit.ArrayMode)} VDEV faulted — exceeded fault tolerance. Replace failed SSDs and resync lost ZVOLs from WAN.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.InspectHost,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    PrimaryActionLabel = "Inspect"
                });
            }
            else if (unit.ArrayHealth == MsrArrayHealth.Rebuilding || unit.ArrayRebuildingBayIndex >= 0)
            {
                bool isFmtInit = unit.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Advisory,
                    Category = MsrBottleneckCategory.SanStorageAndIo,
                    SortScore = 30f,
                    SiteNetworkId = siteId,
                    BadgeText = isFmtInit ? "INITIALIZING" : "RESILVERING",
                    BadgeColor = MsrImGuiStyle.AccentCyan,
                    TargetLabel = targetLabel,
                    Diagnosis = isFmtInit
                        ? $"Initializing / formatting {MsrStorageArrayMath.FormatRaidModeShort(unit.ArrayMode)} VDEV ({unit.ArrayRebuildProgress01 * 100f:F0}%) — unavailable for ZVOL placement until 100%."
                        : $"Resilvering {MsrStorageArrayMath.FormatRaidModeShort(unit.ArrayMode)} ({unit.ArrayRebuildProgress01 * 100f:F0}%{(unit.ArrayIsProactiveRebuild ? " · 1.5x proactive" : "")}) — avoid pulling healthy members.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.InspectHost,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    PrimaryActionLabel = "Inspect"
                });
            }
            else if (unit.ArrayHealth == MsrArrayHealth.Degraded)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Warning,
                    Category = MsrBottleneckCategory.SanStorageAndIo,
                    SortScore = 72f,
                    SiteNetworkId = siteId,
                    BadgeText = "VDEV DEGRADED",
                    BadgeColor = MsrImGuiStyle.StatusWarn,
                    TargetLabel = targetLabel,
                    Diagnosis = $"{MsrStorageArrayMath.FormatRaidModeShort(unit.ArrayMode)} VDEV degraded ({unit.ArrayFaultCount} fault) — insert replacement SSD or assign Hot Spare.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.InspectHost,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    PrimaryActionLabel = "Inspect"
                });
            }

            if (unit.ArrayIsSanFull)
            {
                float uUsable = unit.ArrayUsableTb > 0.01f ? unit.ArrayUsableTb : unit.Specs.StorageTb;
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Critical,
                    Category = MsrBottleneckCategory.SanStorageAndIo,
                    SortScore = 93f,
                    SiteNetworkId = siteId,
                    BadgeText = "ZPOOL FULL",
                    BadgeColor = MsrImGuiStyle.StatusErr,
                    TargetLabel = targetLabel,
                    Diagnosis = $"VDEV full ({MsrHardwareSpecs.FormatStorageTb(unit.ArrayLiveUsedTb)} / {MsrHardwareSpecs.FormatStorageTb(uUsable)}) — add SSDs, add a 2U VDEV, or Rebalance in MSR-VE -> Storage.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.InspectHost,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    PrimaryActionLabel = "Inspect"
                });
            }

            int evictedCount = MsrStorageArrayMath.CountBits(unit.ArrayEvictedFailedBayMask);
            if (evictedCount > 0)
            {
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Warning,
                    Category = MsrBottleneckCategory.SanStorageAndIo,
                    SortScore = 44f,
                    SiteNetworkId = siteId,
                    BadgeText = "EVICTED SSD",
                    BadgeColor = MsrImGuiStyle.StatusWarn,
                    TargetLabel = targetLabel,
                    Diagnosis = $"{evictedCount} evicted 0% SSD{(evictedCount == 1 ? "" : "s")} seated after Hot Spare promotion — safe to pull & recycle.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.InspectHost,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    PrimaryActionLabel = "Inspect"
                });
            }

            if (unit.FailedDriveCount == 0 && unit.WarnDriveCount == 0)
                return;

            int worstFailBay = -1;
            int worstWarnBay = -1;
            int worstWarnPct = 100;
            for (int b = 0; b < unit.Slots.Count; b++)
            {
                MsrSlotSnapshot ss = unit.Slots[b];
                if (ss == null || !ss.IsOccupied || ss.InstalledKind != MsrComponentKind.Drive) continue;
                if (ss.BayRole == MsrBayRole.EvictedFailed) continue;
                if (ss.SmartHealthPct == 0)
                {
                    if (worstFailBay < 0) worstFailBay = b + 1;
                }
                else if (ss.SmartHealthPct < 15 && ss.SmartHealthPct < worstWarnPct)
                {
                    worstWarnPct = ss.SmartHealthPct;
                    worstWarnBay = b + 1;
                }
            }

            if (worstFailBay > 0)
            {
                string plural = unit.FailedDriveCount == 1 ? "" : "s";
                string bayInfo = $"Bay {worstFailBay} at 0% SMART";
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Critical,
                    Category = MsrBottleneckCategory.SanStorageAndIo,
                    SortScore = 88f + Math.Min(6f, unit.FailedDriveCount),
                    SiteNetworkId = siteId,
                    BadgeText = "SSD FAILED",
                    BadgeColor = MsrImGuiStyle.StatusErr,
                    TargetLabel = targetLabel,
                    Diagnosis = $"{unit.FailedDriveCount} SSD{plural} failed ({bayInfo}) — Hot-swap fresh SSD at rack front and recycle dead drive.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.InspectHost,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    PrimaryActionLabel = "Inspect"
                });
            }

            if (unit.WarnDriveCount > 0)
            {
                string plural = unit.WarnDriveCount == 1 ? "" : "s";
                string bayInfo = worstWarnBay > 0 ? $"worst Bay {worstWarnBay} at {worstWarnPct}%" : $"worst {worstWarnPct}%";
                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Warning,
                    Category = MsrBottleneckCategory.SanStorageAndIo,
                    SortScore = 48f + Math.Min(5f, unit.WarnDriveCount),
                    SiteNetworkId = siteId,
                    BadgeText = "SMART WARN",
                    BadgeColor = MsrImGuiStyle.StatusWarn,
                    TargetLabel = targetLabel,
                    Diagnosis = $"{unit.WarnDriveCount} SSD{plural} <15% ({bayInfo}) — Replace soon via rack front hot-swap.",
                    LocateRackRefId = rack.ReferenceId,
                    LocateUnitRefId = unit.ReferenceId,
                    LocateLabel = locLabel,
                    JumpKind = MsrBottleneckJumpKind.InspectHost,
                    JumpRackRefId = rack.ReferenceId,
                    JumpUnitRefId = unit.ReferenceId,
                    PrimaryActionLabel = "Inspect"
                });
            }
        }

        private void EvaluateBatchDeadline(MsrNetworkSnapshot snap, string siteId, MsrActiveContract con, bool multiSite)
        {
            bool hasFaultNote = !string.IsNullOrEmpty(con.HealthNote) &&
                                (con.HealthNote.Contains("Rolled back") || con.HealthNote.Contains("stalled") || con.HealthNote.Contains("SAN FULL"));

            float estEtaSec = 0f;
            if (con.Phase == MsrContractPhase.Running &&
                !string.IsNullOrEmpty(con.GroupName) &&
                _groupByName.TryGetValue(con.GroupName, out MsrGroupSnapshot grp))
            {
                estEtaSec = MsrComputePhysics.EstimateBatchEtaOnCluster(
                    con.Tier,
                    con.TransferTotalGb,
                    con.TransferDoneGb,
                    con.BatchTotalUnits,
                    con.BatchProgressUnits,
                    con.UploadResultGb,
                    0f,
                    con.Phase,
                    grp.OnlineCpuCores,
                    grp.OnlineGpuCores,
                    grp.AvgCpuClockGhz,
                    grp.AvgGpuClockGhz,
                    con.LiveBatchSpeedRatio,
                    snap.TotalWanBandwidthGbps,
                    snap.TotalLanFabricGbps,
                    grp.OnlineStorageThroughputGbps);
            }

            bool etaOver = con.Phase == MsrContractPhase.Running && estEtaSec > con.BatchDeadlineRemainingSec;
            bool tightOrSlow = con.Phase == MsrContractPhase.Running &&
                               (con.LiveBatchSpeedRatio < 0.85f || estEtaSec > con.BatchDeadlineRemainingSec * 0.88f);

            if (!hasFaultNote && !etaOver && !tightOrSlow) return;

            float chkPct = con.BatchTotalUnits > 0.01f ? (con.BatchLastCheckpointUnits / con.BatchTotalUnits) * 100f : 0f;
            string etaStr = estEtaSec > 0.5f ? MsrConsoleFormatters.FormatTimeShort(estEtaSec) : "—";
            string remStr = MsrConsoleFormatters.FormatTimeShort(con.BatchDeadlineRemainingSec);
            bool isCrit = hasFaultNote || etaOver;

            AddItem(new MsrBottleneckItem
            {
                Severity = isCrit ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                Category = MsrBottleneckCategory.BatchDeadline,
                SortScore = isCrit ? 90f : 52f,
                SiteNetworkId = siteId,
                BadgeText = hasFaultNote ? "BATCH FAULT" : "BATCH ETA",
                BadgeColor = isCrit ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                TargetLabel = PrefixSite(multiSite, siteId, con.Title),
                Diagnosis = hasFaultNote
                    ? $"{con.HealthNote} (Deadline {remStr} left · chk {chkPct:F0}%)."
                    : $"Batch '{con.Title}' running at {con.LiveBatchSpeedRatio:F2}x speed (projected ETA {etaStr} vs {remStr} deadline; checkpoint {chkPct:F0}%).",
                JumpKind = MsrBottleneckJumpKind.OpenContract,
                JumpContractId = con.ContractId,
                PrimaryActionLabel = "Contract"
            });
        }

        private void EvaluateGroupSan(MsrNetworkSnapshot snap, long scopeId, string siteId, MsrGroupSnapshot grp, bool multiSite)
        {
            if (grp == null || string.IsNullOrEmpty(grp.GroupName)) return;
            MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);
            float sanDelay = Math.Max(alloc.GroupSanIoDelayMs, MsrHypervisorEngine.GetGroupSanIoDelayMs(scopeId, grp.GroupName));
            if (sanDelay > WorstGroupSanDelayMs) WorstGroupSanDelayMs = sanDelay;
            if (alloc.IsSanFull) AnySanFull = true;
            if (alloc.IsSanHigh) AnySanHigh = true;

            MsrRackSnapshot primStorRack = null;
            MsrUnitSnapshot primStorUnit = null;
            MsrRackSnapshot hotStorRack = null;
            MsrUnitSnapshot hotStorUnit = null;
            MsrRackSnapshot haSyncLagRack = null;
            MsrUnitSnapshot haSyncLagUnit = null;
            MsrRackSnapshot fullStorRack = null;
            MsrUnitSnapshot fullStorUnit = null;
            bool anyPerVdevFull = false;

            // Detect highest active VM iowait stall fraction in this cluster for crisp root-cause diagnosis
            float worstClusterIoWaitFrac = 0f;
            foreach (var kvC in _vmIdToContract)
            {
                MsrActiveContract cc = kvC.Value;
                if (cc != null && string.Equals(cc.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase) &&
                    cc.WorstVmIoWaitFrac > worstClusterIoWaitFrac)
                {
                    worstClusterIoWaitFrac = cc.WorstVmIoWaitFrac;
                }
            }

            for (int mi = 0; mi < grp.Members.Count; mi++)
            {
                MsrGroupMemberSnapshot gm = grp.Members[mi];
                MsrUnitSnapshot u = gm.Unit;
                if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                if (u.ArrayIsSanFull)
                    anyPerVdevFull = true;
                if (u.IsInMaintenance || u.IsDraining) continue;

                if (primStorUnit == null || u.Specs.StorageTb > primStorUnit.Specs.StorageTb)
                {
                    primStorUnit = u;
                    primStorRack = gm.Rack;
                }

                bool rackOk = gm.Rack != null && gm.Rack.IsOnline && !gm.Rack.IsHalted;
                if (!rackOk || u.ArrayHealth == MsrArrayHealth.Offline) continue;

                float effTb = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                if (effTb <= 0.05f) continue;

                if (u.ArraySanIoDelayMs >= 5f && (hotStorUnit == null || u.ArraySanIoDelayMs > hotStorUnit.ArraySanIoDelayMs))
                {
                    hotStorUnit = u;
                    hotStorRack = gm.Rack;
                }
                if (u.ArraySanReplicationDelayMs >= 5f && (haSyncLagUnit == null || u.ArraySanReplicationDelayMs > haSyncLagUnit.ArraySanReplicationDelayMs))
                {
                    haSyncLagUnit = u;
                    haSyncLagRack = gm.Rack;
                }
                if (u.ArrayIsSanFull && fullStorUnit == null)
                {
                    fullStorUnit = u;
                    fullStorRack = gm.Rack;
                }
            }

            // Count active non-Maintenance sibling VDEVs within the SAME zpool as hotStorUnit / fullStorUnit
            int hotIdleSiblings = 0;
            int hotFreeSpaceSiblings = 0;
            int fullFreeSpaceSiblings = 0;
            string hotPool = hotStorUnit != null ? MsrStorageArrayMath.SanitizePoolName(hotStorUnit.ArrayPoolName) : null;
            string fullPool = fullStorUnit != null ? MsrStorageArrayMath.SanitizePoolName(fullStorUnit.ArrayPoolName) : null;
            if (hotStorUnit != null || fullStorUnit != null)
            {
                for (int mi = 0; mi < grp.Members.Count; mi++)
                {
                    MsrGroupMemberSnapshot gm = grp.Members[mi];
                    MsrUnitSnapshot u = gm.Unit;
                    if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                    if (u.IsInMaintenance || u.IsDraining) continue;
                    bool rackOk = gm.Rack != null && gm.Rack.IsOnline && !gm.Rack.IsHalted;
                    if (!rackOk || u.ArrayHealth == MsrArrayHealth.Offline || u.ArrayIsSanFull) continue;

                    float effTb = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                    float effIo = u.ArrayEffectiveIoGbps > 0.01f ? u.ArrayEffectiveIoGbps : u.Specs.StorageThroughputGbps;
                    if (effTb <= 0.05f) continue;

                    string uPool = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                    if (hotStorUnit != null && u.ReferenceId != hotStorUnit.ReferenceId &&
                        string.Equals(uPool, hotPool, StringComparison.OrdinalIgnoreCase))
                    {
                        if (effIo > 0.1f && u.ArrayLiveIoGbps < effIo * 0.65f)
                            hotIdleSiblings++;
                        if ((effTb - u.ArrayLiveUsedTb) >= 1.0f)
                            hotFreeSpaceSiblings++;
                    }
                    if (fullStorUnit != null && u.ReferenceId != fullStorUnit.ReferenceId &&
                        string.Equals(uPool, fullPool, StringComparison.OrdinalIgnoreCase) &&
                        (effTb - u.ArrayLiveUsedTb) >= 1.0f)
                    {
                        fullFreeSpaceSiblings++;
                    }
                }
            }

            string locLbl = primStorUnit != null && primStorRack != null
                ? $"{primStorUnit.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(primStorUnit)} on {primStorRack.DisplayName})"
                : string.Empty;
            string clusTarget = PrefixSite(multiSite, siteId, $"Cluster '{grp.GroupName}'");

            if (alloc.IsSanFull)
            {
                // Avoid duplicate ZPOOL FULL cards when per-VDEV ZPOOL FULL already fired for a shelf in this cluster
                if (!anyPerVdevFull)
                {
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = MsrBottleneckSeverity.Critical,
                        Category = MsrBottleneckCategory.SanStorageAndIo,
                        SortScore = 93f,
                        SiteNetworkId = siteId,
                        BadgeText = "ZPOOL FULL",
                        BadgeColor = MsrImGuiStyle.StatusErr,
                        TargetLabel = clusTarget,
                        Diagnosis = $"Physical ZFS pool at 100% ({MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}) — checkpoints & downloads stalled!",
                        LocateRackRefId = primStorRack != null ? primStorRack.ReferenceId : 0L,
                        LocateUnitRefId = primStorUnit != null ? primStorUnit.ReferenceId : 0L,
                        LocateLabel = locLbl,
                        JumpKind = MsrBottleneckJumpKind.OpenGroup,
                        JumpSiteScopeId = scopeId,
                        JumpGroupName = grp.GroupName,
                        JumpVeKind = MsrVeNodeKind.ClusterStorage,
                        PrimaryActionLabel = "Storage"
                    });
                }
            }
            else if (sanDelay >= 10f || (haSyncLagUnit != null && haSyncLagUnit.ArraySanReplicationDelayMs >= 6f))
            {
                float syncDelay = haSyncLagUnit != null ? haSyncLagUnit.ArraySanReplicationDelayMs : 0f;
                float localDelay = hotStorUnit != null ? hotStorUnit.ArraySanIoDelayMs : 0f;
                bool isHaSyncDominated = haSyncLagUnit != null && syncDelay >= 6f && syncDelay >= localDelay;
                string ioWaitSuffix = worstClusterIoWaitFrac >= 0.03f
                    ? $" (stalling VM compute -{worstClusterIoWaitFrac * 100f:F0}% iowait)"
                    : string.Empty;

                if (isHaSyncDominated)
                {
                    bool critSync = syncDelay > 18f || worstClusterIoWaitFrac >= 0.25f;
                    string syncLocLbl = haSyncLagRack != null
                        ? $"{haSyncLagUnit.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(haSyncLagUnit)} on {haSyncLagRack.DisplayName})"
                        : locLbl;
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = critSync ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                        Category = MsrBottleneckCategory.SanStorageAndIo,
                        SortScore = 46f + syncDelay,
                        SiteNetworkId = siteId,
                        BadgeText = "HA SYNC LAN",
                        BadgeColor = critSync ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                        TargetLabel = clusTarget,
                        Diagnosis = $"Compute stalled on HA Sync LAN iowait (+{syncDelay:F0} ms on '{haSyncLagUnit.DisplayName}'{ioWaitSuffix}) — upgrade LAN switches or add cross-rack LAN capacity.",
                        LocateRackRefId = haSyncLagRack != null ? haSyncLagRack.ReferenceId : 0L,
                        LocateUnitRefId = haSyncLagUnit.ReferenceId,
                        LocateLabel = syncLocLbl,
                        JumpKind = MsrBottleneckJumpKind.OpenGroup,
                        JumpSiteScopeId = scopeId,
                        JumpGroupName = grp.GroupName,
                        JumpVeKind = MsrVeNodeKind.ClusterStorage,
                        PrimaryActionLabel = "Storage"
                    });
                }
                else
                {
                    bool crit = sanDelay > 25f || worstClusterIoWaitFrac >= 0.30f;
                    bool singleHotWithIdleSiblings = hotStorUnit != null &&
                                                     (hotIdleSiblings > 0 || (hotStorUnit.ArrayIsSanFull && hotFreeSpaceSiblings > 0));
                    MsrRackSnapshot targetRk = singleHotWithIdleSiblings && hotStorRack != null ? hotStorRack : primStorRack;
                    MsrUnitSnapshot targetUn = singleHotWithIdleSiblings ? hotStorUnit : primStorUnit;
                    string targetLocLbl = targetUn != null && targetRk != null
                        ? $"{targetUn.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(targetUn)} on {targetRk.DisplayName})"
                        : locLbl;

                    string diag;
                    if (singleHotWithIdleSiblings)
                    {
                        float hotTb = hotStorUnit.ArrayUsableTb > 0.01f ? hotStorUnit.ArrayUsableTb : hotStorUnit.Specs.StorageTb;
                        float hotIo = hotStorUnit.ArrayEffectiveIoGbps > 0.01f ? hotStorUnit.ArrayEffectiveIoGbps : hotStorUnit.Specs.StorageThroughputGbps;
                        if (hotStorUnit.ArrayIsSanFull)
                        {
                            diag = $"'{hotStorUnit.DisplayName}' is 100% full ({MsrHardwareSpecs.FormatStorageTb(hotStorUnit.ArrayLiveUsedTb)} / {MsrHardwareSpecs.FormatStorageTb(hotTb)}){ioWaitSuffix} — click Rebalance in MSR-VE -> Storage to spread ZVOL blocks onto free sibling VDEVs!";
                        }
                        else if (hotStorUnit.ArrayHealth == MsrArrayHealth.Rebuilding || hotStorUnit.ArrayRebuildingBayIndex != -1)
                        {
                            diag = $"'{hotStorUnit.DisplayName}' I/O queue at +{sanDelay:F0} ms ({hotStorUnit.ArrayLiveIoGbps:F1}/{hotIo:F1} GB/s during ZFS resilver{ioWaitSuffix}; {hotIdleSiblings} sibling VDEV(s) idle) — rebalance the zpool or Evacuate if latency-sensitive.";
                        }
                        else
                        {
                            diag = $"'{hotStorUnit.DisplayName}' I/O hot-spot at +{sanDelay:F0} ms ({hotStorUnit.ArrayLiveIoGbps:F1}/{hotIo:F1} GB/s{ioWaitSuffix}; {hotIdleSiblings} sibling VDEV(s) have headroom) — click Rebalance in MSR-VE -> Storage.";
                        }
                    }
                    else
                    {
                        float fillFrac = grp.OnlineStorageTb > 0.01f ? (alloc.LiveTotalStorageTb / grp.OnlineStorageTb) : 0f;
                        diag = fillFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac
                            ? $"ZFS CoW low-slack wait at +{sanDelay:F0} ms ({fillFrac * 100f:F0}% written >= 80% CoW ceiling{ioWaitSuffix}) — add a 2U VDEV or higher-tier NVMe SSDs."
                            : $"ZFS Pool I/O queue at +{sanDelay:F0} ms ({alloc.LiveStorageIoGbps:F1}/{grp.OnlineStorageThroughputGbps:F1} GB/s{ioWaitSuffix}) — add a 2U VDEV or NVMe SSDs.";
                    }

                    AddItem(new MsrBottleneckItem
                    {
                        Severity = crit ? MsrBottleneckSeverity.Critical : MsrBottleneckSeverity.Warning,
                        Category = MsrBottleneckCategory.SanStorageAndIo,
                        SortScore = 45f + sanDelay,
                        SiteNetworkId = siteId,
                        BadgeText = singleHotWithIdleSiblings && hotStorUnit.ArrayIsSanFull ? "VDEV FULL" : "ZFS I/O WAIT",
                        BadgeColor = crit || (singleHotWithIdleSiblings && hotStorUnit.ArrayIsSanFull) ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                        TargetLabel = clusTarget,
                        Diagnosis = diag,
                        LocateRackRefId = targetRk != null ? targetRk.ReferenceId : 0L,
                        LocateUnitRefId = targetUn != null ? targetUn.ReferenceId : 0L,
                        LocateLabel = targetLocLbl,
                        JumpKind = MsrBottleneckJumpKind.OpenGroup,
                        JumpSiteScopeId = scopeId,
                        JumpGroupName = grp.GroupName,
                        JumpVeKind = MsrVeNodeKind.ClusterStorage,
                        PrimaryActionLabel = "Storage"
                    });
                }
            }
            else if (alloc.IsSanHigh)
            {
                bool singleVdevSkewed = fullStorUnit != null && fullFreeSpaceSiblings > 0;
                MsrRackSnapshot targetRk = singleVdevSkewed && fullStorRack != null ? fullStorRack : primStorRack;
                MsrUnitSnapshot targetUn = singleVdevSkewed ? fullStorUnit : primStorUnit;
                string targetLocLbl = targetUn != null && targetRk != null
                    ? $"{targetUn.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(targetUn)} on {targetRk.DisplayName})"
                    : locLbl;
                float fullTb = singleVdevSkewed
                    ? (fullStorUnit.ArrayUsableTb > 0.01f ? fullStorUnit.ArrayUsableTb : fullStorUnit.Specs.StorageTb)
                    : 0f;

                AddItem(new MsrBottleneckItem
                {
                    Severity = MsrBottleneckSeverity.Warning,
                    Category = MsrBottleneckCategory.SanStorageAndIo,
                    SortScore = singleVdevSkewed ? 76f : 42f,
                    SiteNetworkId = siteId,
                    BadgeText = singleVdevSkewed ? "VDEV SKEWED" : "ZFS CoW HIGH",
                    BadgeColor = MsrImGuiStyle.StatusWarn,
                    TargetLabel = clusTarget,
                    Diagnosis = singleVdevSkewed
                        ? $"'{fullStorUnit.DisplayName}' is 100% full ({MsrHardwareSpecs.FormatStorageTb(fullStorUnit.ArrayLiveUsedTb)} / {MsrHardwareSpecs.FormatStorageTb(fullTb)}) with {fullFreeSpaceSiblings} sibling VDEV(s) free — click Rebalance in MSR-VE -> Storage."
                        : $"Physical ZFS fill >= 80% CoW ceiling ({MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}; {MsrHardwareSpecs.FormatStorageTb(alloc.CommittedStorageTb)} virt reserved).",
                    LocateRackRefId = targetRk != null ? targetRk.ReferenceId : 0L,
                    LocateUnitRefId = targetUn != null ? targetUn.ReferenceId : 0L,
                    LocateLabel = targetLocLbl,
                    JumpKind = MsrBottleneckJumpKind.OpenGroup,
                    JumpSiteScopeId = scopeId,
                    JumpGroupName = grp.GroupName,
                    JumpVeKind = MsrVeNodeKind.ClusterStorage,
                    PrimaryActionLabel = "Storage"
                });
            }
        }

        private void EvaluateGroupStorageRedundancy(
            IReadOnlyList<MsrNetworkSnapshot> snaps,
            MsrNetworkSnapshot snap,
            MsrNetworkSnapshot primarySnap,
            long scopeId,
            string siteId,
            MsrGroupSnapshot grp,
            List<MsrActiveContract> contracts,
            bool multiSite)
        {
            if (grp == null || string.IsNullOrEmpty(grp.GroupName)) return;

            _poolKeysScratch.Clear();
            bool hasDefault = false;
            for (int mi = 0; mi < grp.Members.Count; mi++)
            {
                MsrUnitSnapshot u = grp.Members[mi].Unit;
                if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                string pk = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                if (string.IsNullOrEmpty(pk))
                {
                    if (!hasDefault)
                    {
                        hasDefault = true;
                        _poolKeysScratch.Add(string.Empty);
                    }
                }
                else
                {
                    bool exists = false;
                    for (int k = 0; k < _poolKeysScratch.Count; k++)
                    {
                        if (string.Equals(_poolKeysScratch[k], pk, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                    }
                    if (!exists) _poolKeysScratch.Add(pk);
                }
            }

            if (_poolKeysScratch.Count == 0) return;

            for (int pi = 0; pi < _poolKeysScratch.Count; pi++)
            {
                string pk = _poolKeysScratch[pi];
                string poolDisp = MsrStorageArrayMath.FormatPoolDisplayName(pk);
                string poolTarget = PrefixSite(multiSite, siteId, $"{poolDisp} ({grp.GroupName})");

                // 1. Stage 2 ZFS Replication: Stale / Target Full warning
                MsrZpoolReplicationState repl = MsrHypervisorEngine.FindReplicationState(scopeId, grp.GroupName, pk);
                if (repl != null && repl.IsPausedStale)
                {
                    string tgtDisp = MsrStorageArrayMath.FormatPoolDisplayName(repl.ReplicaPoolName);
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = MsrBottleneckSeverity.Warning,
                        Category = MsrBottleneckCategory.SanStorageAndIo,
                        SortScore = 68f,
                        SiteNetworkId = siteId,
                        BadgeText = "REPLICA STALE",
                        BadgeColor = MsrImGuiStyle.StatusWarn,
                        TargetLabel = poolTarget,
                        Diagnosis = $"ZFS Replication to '{tgtDisp}' paused/stale ({repl.SecondsSinceLastSnapshot:F0}s since last snap) — check Replica '{tgtDisp}' online status or free capacity.",
                        JumpKind = MsrBottleneckJumpKind.OpenGroup,
                        JumpSiteScopeId = scopeId,
                        JumpGroupName = grp.GroupName,
                        JumpVeKind = MsrVeNodeKind.ClusterStorage,
                        PrimaryActionLabel = "Storage"
                    });
                }

                // 2. Stage 3 Multi-Host HA Storage (RF=2 / RF=3): Degraded & Fault-Domain risks
                MsrStoragePoolRedundancyMode rMode = MsrHypervisorEngine.GetStoragePoolRedundancyMode(scopeId, grp.GroupName, pk);
                if (rMode == MsrStoragePoolRedundancyMode.SingleHostOpenZfs) continue;

                int rf = MsrStorageHaMirrorMath.GetReplicationFactor(rMode);
                int activeShelves = 0;
                int unwiredShelves = 0;
                _haRackIdsScratch.Clear();
                _haPowerFeedsScratch.Clear();

                for (int mi = 0; mi < grp.Members.Count; mi++)
                {
                    MsrGroupMemberSnapshot gm = grp.Members[mi];
                    MsrUnitSnapshot u = gm.Unit;
                    if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                    string uPk = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                    if (!string.Equals(uPk, pk, StringComparison.OrdinalIgnoreCase)) continue;
                    if (u.IsInMaintenance || u.IsDraining) continue;
                    bool rackOk = gm.Rack != null && gm.Rack.IsOnline && !gm.Rack.IsHalted;
                    if (!rackOk || u.ArrayHealth == MsrArrayHealth.Offline) continue;
                    float effTb = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                    if (effTb <= 0.05f) continue;

                    activeShelves++;
                    if (gm.Rack != null && gm.Rack.ReferenceId != 0L)
                        _haRackIdsScratch.Add(gm.Rack.ReferenceId);
                    if (u.PowerFeedIndex > 0)
                        _haPowerFeedsScratch.Add(u.PowerFeedIndex);
                    else
                        unwiredShelves++;
                }

                bool anyDegradedExtent = false;
                if (contracts != null)
                {
                    for (int ci = 0; ci < contracts.Count && !anyDegradedExtent; ci++)
                    {
                        MsrActiveContract con = contracts[ci];
                        if (con == null || con.VolumeExtents == null || con.VolumeExtents.Count == 0) continue;
                        if (!string.Equals(con.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase)) continue;
                        if ((FindOwningSnapshot(snaps, con) ?? primarySnap) != snap) continue;
                        for (int ei = 0; ei < con.VolumeExtents.Count; ei++)
                        {
                            MsrVolumeExtent ex = con.VolumeExtents[ei];
                            if (!_unitByRefId.TryGetValue(ex.StorageRefId, out UnitRackPair extPair) || extPair.Unit == null)
                                continue;
                            string extPk = MsrStorageArrayMath.SanitizePoolName(extPair.Unit.ArrayPoolName);
                            if (!string.Equals(extPk, pk, StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (ex.PrimaryDirtyGb > 0.05f || ex.Replica1DirtyGb > 0.05f || ex.Replica2DirtyGb > 0.05f ||
                                (ex.ReplicaFlags & MsrVolumeExtent.FlagHealing) != 0 ||
                                (rf >= 2 && ex.Replica1StorageRefId == 0L) ||
                                (rf >= 3 && ex.Replica2StorageRefId == 0L))
                            {
                                anyDegradedExtent = true;
                                break;
                            }
                        }
                    }
                }
                if (!anyDegradedExtent)
                {
                    string rdScopeKey = MsrHypervisorContext.MakeScopedGroupKey(scopeId, grp.GroupName);
                    if (!string.IsNullOrEmpty(rdScopeKey) &&
                        MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(rdScopeKey, out var rdExts) &&
                        rdExts != null)
                    {
                        for (int ei = 0; ei < rdExts.Count; ei++)
                        {
                            MsrVolumeExtent ex = rdExts[ei];
                            if (!_unitByRefId.TryGetValue(ex.StorageRefId, out UnitRackPair extPair) || extPair.Unit == null)
                                continue;
                            string extPk = MsrStorageArrayMath.SanitizePoolName(extPair.Unit.ArrayPoolName);
                            if (!string.Equals(extPk, pk, StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (ex.PrimaryDirtyGb > 0.05f || ex.Replica1DirtyGb > 0.05f || ex.Replica2DirtyGb > 0.05f ||
                                (ex.ReplicaFlags & MsrVolumeExtent.FlagHealing) != 0 ||
                                (rf >= 2 && ex.Replica1StorageRefId == 0L) ||
                                (rf >= 3 && ex.Replica2StorageRefId == 0L))
                            {
                                anyDegradedExtent = true;
                                break;
                            }
                        }
                    }
                }

                MsrHaFaultDomainStatus fdStatus = MsrStorageHaMirrorMath.EvaluatePoolFaultDomainStatus(
                    rMode, activeShelves, _haRackIdsScratch.Count, _haPowerFeedsScratch.Count, unwiredShelves);

                if (fdStatus == MsrHaFaultDomainStatus.UnderReplicated || anyDegradedExtent)
                {
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = MsrBottleneckSeverity.Warning,
                        Category = MsrBottleneckCategory.SanStorageAndIo,
                        SortScore = 78f,
                        SiteNetworkId = siteId,
                        BadgeText = "HA DEGRADED",
                        BadgeColor = MsrImGuiStyle.StatusWarn,
                        TargetLabel = poolTarget,
                        Diagnosis = fdStatus == MsrHaFaultDomainStatus.UnderReplicated
                            ? $"{MsrStorageHaMirrorMath.FormatRedundancyModeShort(rMode)} has only {activeShelves}/{rf} online VDEVs — restore or add a 2U Storage Host to restore redundancy."
                            : $"{MsrStorageHaMirrorMath.FormatRedundancyModeShort(rMode)} is healing or running on reduced replica copies — avoid pulling healthy VDEVs until synced.",
                        JumpKind = MsrBottleneckJumpKind.OpenGroup,
                        JumpSiteScopeId = scopeId,
                        JumpGroupName = grp.GroupName,
                        JumpVeKind = MsrVeNodeKind.ClusterStorage,
                        PrimaryActionLabel = "Storage"
                    });
                }
                else if (fdStatus == MsrHaFaultDomainStatus.SingleRackRisk || fdStatus == MsrHaFaultDomainStatus.PartialSharedPower)
                {
                    bool singleRack = fdStatus == MsrHaFaultDomainStatus.SingleRackRisk;
                    AddItem(new MsrBottleneckItem
                    {
                        Severity = MsrBottleneckSeverity.Advisory,
                        Category = MsrBottleneckCategory.SanStorageAndIo,
                        SortScore = 36f,
                        SiteNetworkId = siteId,
                        BadgeText = singleRack ? "HA RACK RISK" : "HA PWR RISK",
                        BadgeColor = MsrImGuiStyle.AccentOrange,
                        TargetLabel = poolTarget,
                        Diagnosis = singleRack
                            ? $"{MsrStorageHaMirrorMath.FormatRedundancyModeShort(rMode)} VDEVs all share 1 physical 12U Rack — spread across {rf}+ Racks to survive a rack overheat or blackout."
                            : $"{MsrStorageHaMirrorMath.FormatRedundancyModeShort(rMode)} VDEVs share a single power grid ({_haPowerFeedsScratch.Count}/{rf} distinct PWR feeds) — wire racks to separate APC/Battery circuits.",
                        JumpKind = MsrBottleneckJumpKind.OpenGroup,
                        JumpSiteScopeId = scopeId,
                        JumpGroupName = grp.GroupName,
                        JumpVeKind = MsrVeNodeKind.ClusterStorage,
                        PrimaryActionLabel = "Storage"
                    });
                }
            }
        }

        public static void ExecuteJump(MsrConsoleContext ctx, in MsrBottleneckItem item)
        {
            if (ctx == null) return;
            switch (item.JumpKind)
            {
                case MsrBottleneckJumpKind.InspectRack:
                    ctx.InspectRack(item.JumpRackRefId, 0L);
                    break;
                case MsrBottleneckJumpKind.InspectHost:
                    if (item.JumpUnitRefId != 0L) ctx.InspectRack(item.JumpRackRefId, item.JumpUnitRefId);
                    else ctx.InspectHostByRefId(item.JumpRackRefId);
                    break;
                case MsrBottleneckJumpKind.FilterHostVms:
                    ctx.OpenMonitoringForHost(item.JumpUnitRefId, item.JumpGroupName, item.JumpVmFilter);
                    break;
                case MsrBottleneckJumpKind.FilterVms:
                    ctx.OpenMonitoringVms(item.JumpVmFilter, item.JumpGroupName);
                    break;
                case MsrBottleneckJumpKind.OpenContract:
                    ctx.OpenContract(item.JumpContractId);
                    break;
                case MsrBottleneckJumpKind.OpenGroup:
                    MsrVeNodeKind kind = item.JumpVeKind == MsrVeNodeKind.DatacenterRoot
                        ? MsrVeNodeKind.ClusterRoot
                        : item.JumpVeKind;
                    ctx.OpenCluster(item.JumpGroupName, kind, item.JumpSiteScopeId);
                    break;
                case MsrBottleneckJumpKind.OpenSecurity:
                    ctx.OpenSiteSecurity(item.JumpSiteScopeId, item.JumpFocusTunnels);
                    break;
                case MsrBottleneckJumpKind.OpenSatellite:
                    ctx.OpenSiteNetwork(item.JumpSiteScopeId, MsrSiteNetworkSubTab.SatelliteUplinks);
                    break;
                case MsrBottleneckJumpKind.OpenCoreAndAccess:
                    ctx.OpenSiteNetwork(item.JumpSiteScopeId, MsrSiteNetworkSubTab.CoreAndAccess);
                    break;
            }
        }

        private static string PrefixSite(bool multiSite, string siteId, string label) =>
            multiSite && !string.IsNullOrEmpty(siteId) ? $"[{siteId}] {label}" : label;

        private static MsrNetworkSnapshot FindOwningSnapshot(IReadOnlyList<MsrNetworkSnapshot> snaps, MsrActiveContract con)
        {
            if (snaps == null || snaps.Count == 0) return null;
            if (con != null && con.AnchorRackRefId != 0L)
            {
                for (int s = 0; s < snaps.Count; s++)
                {
                    MsrNetworkSnapshot sn = snaps[s];
                    if (sn == null) continue;
                    for (int r = 0; r < sn.Racks.Count; r++)
                    {
                        if (sn.Racks[r].ReferenceId == con.AnchorRackRefId) return sn;
                    }
                }
            }
            return snaps[0];
        }

        private static float ComputeSiteLiveWanGbps(MsrNetworkSnapshot snap, List<MsrActiveContract> contracts)
        {
            if (snap == null || contracts == null) return 0f;
            float sum = 0f;
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                if (c == null) continue;
                bool owned = c.AnchorRackRefId == 0L;
                if (!owned)
                {
                    for (int ri = 0; ri < snap.Racks.Count; ri++)
                    {
                        if (snap.Racks[ri].ReferenceId == c.AnchorRackRefId) { owned = true; break; }
                    }
                }
                if (!owned) continue;
                sum += c.TotalLiveWanGbps;
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                    (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                    sum += Math.Max(0f, c.LastTransferRateGBps) * 8f;
            }
            return sum;
        }

        public static bool IsVmDelayBreaching(MsrWorkloadArchetype archetype, float effectiveDelayMs)
        {
            switch (archetype)
            {
                case MsrWorkloadArchetype.LatencyCritical: return effectiveDelayMs > 12f;
                case MsrWorkloadArchetype.InteractiveBurst: return effectiveDelayMs > 22f;
                case MsrWorkloadArchetype.StorageArchival: return effectiveDelayMs > 25f;
                default: return false;
            }
        }

        private static string FormatUnitTargetLabel(MsrRackSnapshot rack, MsrUnitSnapshot unit)
        {
            string pos = MsrConsoleFormatters.FormatUnitURange(unit, "-");
            return $"{unit.DisplayName} ({rack.DisplayName} · {pos})";
        }

        private static MsrRackSnapshot FindRackForUnitLinear(MsrNetworkSnapshot snap, long unitRefId, out MsrUnitSnapshot unit)
        {
            unit = null;
            if (snap == null || unitRefId == 0L) return null;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rk = snap.Racks[r];
                MsrUnitSnapshot u = MsrConsoleContext.FindUnit(rk, unitRefId);
                if (u != null)
                {
                    unit = u;
                    return rk;
                }
            }
            return null;
        }
    }
}
