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
        BladeCompute = 7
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

        // Quick summary badges for Compute / Storage / Network
        public int CpuCount, RamCount, GpuCount, SsdCount, LanCount, WanCount, FirewallCount;

        // Server Group / Cluster membership (Compute, Seated Blades & Storage Servers only; empty = Unassigned)
        public string GroupName = string.Empty;

        // Live computed hardware specifications for this unit
        public MsrUnitCapacity Specs;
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
        public int StorageCount;
        public int OnlineStorageCount;

        public int OnlineCpuCores;    // Physical cores (pCPU)
        public int TotalCpuCores;
        public float OnlineCpuMhz;    // Online physical clock pool (MHz)
        public float TotalCpuMhz;
        public float MaxCpuClockGhz;

        public int OnlineRamGb;
        public int TotalRamGb;

        public float OnlineGpuTflops;
        public float TotalGpuTflops;
        public int OnlineGpuVramGb;
        public int TotalGpuVramGb;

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
    internal sealed class MsrNetworkSnapshot
    {
        public string NetworkName = "DATACENTER NOC";
        public bool HasDataNetwork;
        public bool IsLocalSingleRack;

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
        public int TotalLanModules;
        public int TotalWanModules;
        public int TotalFirewallModules;

        // Live Aggregated Hardware Specifications (online, non-shutdown racks contribute active pool)
        public int TotalCpuCores;     // Physical cores (pCPU)
        public float TotalCpuMhz;     // Online physical clock pool (MHz)
        public float MaxCpuClockGhz;
        public int TotalRamGb;
        public float TotalGpuTflops;
        public int TotalGpuVramGb;
        public float TotalStorageTb;
        public float TotalStorageThroughputGbps;
        public int TotalLanMaxServers;
        public float TotalLanFabricGbps;
        public float TotalWanBandwidthGbps;
        public int TotalWanUplinks;
        public int BestWanTier;
        public int BestWanLatencyMs;
        public MsrSecurityLevel SecurityLevel;
        public bool IsBridgedAirGapBroken;

        public bool LanCapacityShortfall => ManagedServers > 0 && ManagedServers > TotalLanMaxServers;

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
        public MsrFirewallModuleItem PrimaryFirewall;
        public MsrRack12U PrimaryFirewallRack;
        public bool PrimaryFirewallRackOnline;

        public bool HasFirewall => PrimaryFirewall != null;
        public string SecurityNetworkId => PrimaryFirewall != null ? PrimaryFirewall.MgmtNetworkId : string.Empty;
        public bool HasPin => PrimaryFirewall != null && PrimaryFirewall.HasPin;
        public bool WirelessEnabled => PrimaryFirewall != null && PrimaryFirewall.WirelessEnabled;
        public bool HideNetworkId => PrimaryFirewall != null && PrimaryFirewall.HideNetworkId;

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

        public static MsrNetworkSnapshot Capture(IComputer computer, IEnumerable<string> extraDefinedGroups = null)
        {
            var snap = new MsrNetworkSnapshot();
            if (computer == null)
            {
                FinalizeSnapshot(snap, preferFirewallName: false, extraDefinedGroups);
                return snap;
            }

            Thing compThing = computer.AsThing();
            if (compThing != null && !string.IsNullOrWhiteSpace(compThing.DisplayName))
                snap.NetworkName = compThing.DisplayName;

            snap.HasDataNetwork = computer.DataCableNetwork != null;
            List<ILogicable> devices = computer.DeviceList();
            if (devices != null && devices.Count > 0)
            {
                var seen = new HashSet<long>();
                for (int i = 0; i < devices.Count; i++)
                {
                    if (devices[i] is MsrRack12U rack && rack != null && !rack.IsBeingDestroyed && seen.Add(rack.ReferenceId))
                        AddRackToSnapshot(rack, snap);
                }
            }

            FinalizeSnapshot(snap, preferFirewallName: false, extraDefinedGroups);
            return snap;
        }

        public static MsrNetworkSnapshot CaptureFromCableNetwork(
            CableNetwork net, string fallbackName = "DATACENTER NET", IEnumerable<string> extraDefinedGroups = null)
        {
            var snap = new MsrNetworkSnapshot
            {
                NetworkName = string.IsNullOrWhiteSpace(fallbackName) ? "DATACENTER NET" : fallbackName,
                HasDataNetwork = net != null
            };

            if (net != null)
            {
                List<Device> devices = net.DataDeviceList;
                if (devices != null)
                {
                    var seen = new HashSet<long>();
                    for (int i = 0; i < devices.Count; i++)
                    {
                        if (devices[i] is MsrRack12U rack && rack != null && !rack.IsBeingDestroyed && seen.Add(rack.ReferenceId))
                            AddRackToSnapshot(rack, snap);
                    }
                }
            }

            FinalizeSnapshot(snap, preferFirewallName: true, extraDefinedGroups);
            return snap;
        }

        public static MsrNetworkSnapshot CaptureSingleRack(MsrRack12U rack, IEnumerable<string> extraDefinedGroups = null)
        {
            var snap = new MsrNetworkSnapshot
            {
                HasDataNetwork = false,
                IsLocalSingleRack = true
            };

            if (rack != null && !rack.IsBeingDestroyed)
            {
                snap.NetworkName = string.IsNullOrWhiteSpace(rack.DisplayName) ? "LOCAL RACK" : rack.DisplayName;
                AddRackToSnapshot(rack, snap);
            }

            FinalizeSnapshot(snap, preferFirewallName: true, extraDefinedGroups);
            return snap;
        }

        private static void AddRackToSnapshot(MsrRack12U rack, MsrNetworkSnapshot snap)
        {
            MsrRackSnapshot rs = CaptureRack(rack, snap);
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
                    snap.TotalGpuTflops += rs.Specs.GpuTflops;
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
            snap.Racks.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));

            // Pick deterministic PrimaryFirewall (prefer online seated Firewall with lowest ReferenceId)
            MsrFirewallModuleItem bestOnline = null;
            MsrRack12U bestOnlineRack = null;
            MsrFirewallModuleItem bestAny = null;
            MsrRack12U bestAnyRack = null;
            int onlineFwCount = 0;
            int hardenedOnlineFwCount = 0;

            for (int i = 0; i < snap.InstalledFirewalls.Count; i++)
            {
                MsrFirewallModuleItem fw = snap.InstalledFirewalls[i];
                if (fw == null || fw.IsBeingDestroyed) continue;
                bool online = fw.IsSeatedInOnlineRack(out MsrRack12U fwRack);
                if (online)
                {
                    onlineFwCount++;
                    if (fw.HasPin && !fw.WirelessEnabled)
                        hardenedOnlineFwCount++;
                    if (bestOnline == null || fw.ReferenceId < bestOnline.ReferenceId)
                    {
                        bestOnline = fw;
                        bestOnlineRack = fwRack;
                    }
                }
                if (bestAny == null || fw.ReferenceId < bestAny.ReferenceId)
                {
                    bestAny = fw;
                    bestAnyRack = fwRack;
                }
            }

            if (bestOnline != null)
            {
                snap.PrimaryFirewall = bestOnline;
                snap.PrimaryFirewallRack = bestOnlineRack;
                snap.PrimaryFirewallRackOnline = true;
            }
            else if (bestAny != null)
            {
                snap.PrimaryFirewall = bestAny;
                snap.PrimaryFirewallRack = bestAnyRack;
                snap.PrimaryFirewallRackOnline = false;
            }

            if (preferFirewallName && snap.PrimaryFirewall != null && !string.IsNullOrWhiteSpace(snap.PrimaryFirewall.MgmtNetworkId))
                snap.NetworkName = snap.PrimaryFirewall.MgmtNetworkId;

            snap.SecurityLevel = MsrHardwareSpecs.EvaluateNetworkSecurityLevel(
                snap.PrimaryFirewall,
                snap.PrimaryFirewallRackOnline,
                onlineFwCount,
                hardenedOnlineFwCount,
                out snap.IsBridgedAirGapBroken);
            BuildServerGroupSnapshots(snap, extraDefinedGroups);
            snap.ComputeFingerprint();
        }

        private static void BuildServerGroupSnapshots(MsrNetworkSnapshot snap, IEnumerable<string> extraDefinedGroups)
        {
            var byName = new Dictionary<string, MsrGroupSnapshot>(StringComparer.OrdinalIgnoreCase);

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
                if (rackActive) targetGroup.OnlineComputeCount++;
            }
            else
            {
                targetGroup.StorageCount++;
                if (rackActive) targetGroup.OnlineStorageCount++;
            }

            targetGroup.TotalCpuCores += unit.Specs.CpuCores;
            targetGroup.TotalCpuMhz += unit.Specs.CpuMhz;
            targetGroup.TotalRamGb += unit.Specs.RamGb;
            targetGroup.TotalGpuTflops += unit.Specs.GpuTflops;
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
                targetGroup.OnlineCpuCores += unit.Specs.CpuCores;
                targetGroup.OnlineCpuMhz += unit.Specs.CpuMhz;
                if (unit.Specs.MaxCpuClockGhz > targetGroup.MaxCpuClockGhz)
                    targetGroup.MaxCpuClockGhz = unit.Specs.MaxCpuClockGhz;
                targetGroup.OnlineRamGb += unit.Specs.RamGb;
                targetGroup.OnlineGpuTflops += unit.Specs.GpuTflops;
                targetGroup.OnlineGpuVramGb += unit.Specs.GpuVramGb;
                targetGroup.OnlineStorageTb += unit.Specs.StorageTb;
                targetGroup.OnlineStorageThroughputGbps += unit.Specs.StorageThroughputGbps;
                targetGroup.ActiveWatts += unit.Specs.IdleWatts;
            }
        }

        private void ComputeFingerprint()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (NetworkName != null ? StringComparer.Ordinal.GetHashCode(NetworkName) : 0);
                h = h * 31 + (HasDataNetwork ? 1 : 0);
                h = h * 31 + (IsLocalSingleRack ? 2 : 0);
                h = h * 31 + Racks.Count;
                h = h * 31 + Groups.Count;
                for (int g = 0; g < Groups.Count; g++)
                    h = h * 31 + (Groups[g].GroupName != null ? StringComparer.Ordinal.GetHashCode(Groups[g].GroupName) : 0);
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
                h = h * 31 + (PrimaryFirewall != null ? PrimaryFirewall.ReferenceId.GetHashCode() : 0);
                h = h * 31 + (PrimaryFirewallRackOnline ? 1 : 0);
                h = h * 31 + (int)SecurityLevel * 16;
                h = h * 31 + (IsBridgedAirGapBroken ? 8 : 0);
                for (int i = 0; i < Racks.Count; i++)
                {
                    MsrRackSnapshot r = Racks[i];
                    h = h * 31 + r.ReferenceId.GetHashCode();
                    h = h * 31 + (r.DisplayName != null ? StringComparer.Ordinal.GetHashCode(r.DisplayName) : 0);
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
                        for (int s = 0; s < us.Slots.Count; s++)
                        {
                            MsrSlotSnapshot ss = us.Slots[s];
                            h = h * 31 + ((int)ss.InstalledKind * 8 + ss.InstalledTier);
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
                            }
                        }
                    }
                }
                StateFingerprint = h;
            }
        }

        private static MsrRackSnapshot CaptureRack(MsrRack12U rack, MsrNetworkSnapshot agg)
        {
            rack.Thermal.RecalculatePower(rack);
            bool online = rack.IsStructureCompleted && rack.OnOff && rack.Powered;
            MsrRackCapacity rackCap = MsrHardwareSpecs.ComputeRackCapacity(rack);

            var rs = new MsrRackSnapshot
            {
                ReferenceId = rack.ReferenceId,
                RackRef = rack,
                DisplayName = string.IsNullOrWhiteSpace(rack.DisplayName) ? "12U Server Rack" : rack.DisplayName,
                IsCompleted = rack.IsStructureCompleted,
                IsOn = rack.OnOff,
                IsPowered = rack.Powered,
                Watts = online ? rack.Thermal.CurrentWatts : 0f,
                IdleWatts = rackCap.IdleWatts,
                PeakWatts = rackCap.PeakLoadWatts,
                ChassisTempC = rack.Thermal.ChassisTempC,
                AmbientTempC = rack.Thermal.AmbientTempC,
                AmbientPressureKpa = rack.Thermal.AmbientPressureKpa,
                ConvectionEfficiency = rack.Thermal.ConvectionEfficiency,
                PerformanceScale = rack.Thermal.PerformanceScale,
                ThermalStatus = online ? rack.Thermal.Status : MsrThermalStatus.Offline,
                IsThermalShutdown = rack.Thermal.IsThermalShutdown,
                IsInSealedRoom = rack.Thermal.IsInSealedRoom,
                IsLowPressureShutdown = rack.Thermal.IsLowPressureShutdown,
                Specs = rackCap
            };

            RackRailBoard board = rack.RailBoard;
            if (board == null || board.Structures == null)
                return rs;

            for (int i = 0; i < board.Structures.Count; i++)
            {
                if (!(board.Structures[i] is MsrRackUnit unit) || unit == null || unit.IsBeingDestroyed)
                    continue;

                MsrUnitSnapshot us = CaptureUnit(board, unit, agg);
                rs.Units.Add(us);
                rs.UsedU += us.SpanU;

                for (int dy = 0; dy < us.SpanU; dy++)
                {
                    int uIdx = us.BottomU + dy;
                    if (uIdx >= 0 && uIdx < RackSpecs.TotalUnits)
                        rs.UnitByU[uIdx] = us;
                }
            }

            // Sort top-to-bottom (U11 down to U0)
            rs.Units.Sort((a, b) => b.BottomU.CompareTo(a.BottomU));
            return rs;
        }

        private static MsrUnitSnapshot CaptureUnit(RackRailBoard board, MsrRackUnit unit, MsrNetworkSnapshot agg)
        {
            int bottomU = ResolveBottomU(board, unit);
            int spanU = Mathf.Clamp(unit.SpanUnits, 1, 4);

            var us = new MsrUnitSnapshot
            {
                ReferenceId = unit.ReferenceId,
                UnitRef = unit,
                DisplayName = string.IsNullOrWhiteSpace(unit.DisplayName) ? unit.PrefabName : unit.DisplayName,
                BottomU = bottomU,
                SpanU = spanU,
                GroupName = MsrServerGroups.CanBelongToGroup(unit)
                    ? MsrServerGroups.SanitizeGroupName(unit.GroupName)
                    : string.Empty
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
                CaptureComputeSlots(compute, us, agg);
            }
            else if (unit is MsrBladeChassis4U enclosure)
            {
                us.Kind = MsrUnitKind.BladeChassis4U;
                agg.BladeEnclosures++;
                us.TotalSlots = MsrBladeChassis4U.BayCount;
                us.Blades = new MsrUnitSnapshot[MsrBladeChassis4U.BayCount];
                us.LanPortDemand = enclosure.LanPortDemand;
                agg.ManagedLanPorts += enclosure.LanPortDemand;
                CaptureBladeEnclosure(enclosure, us, agg);
            }
            else if (unit is MsrStorageServer storage)
            {
                us.Kind = MsrUnitKind.Storage2U;
                agg.StorageServers++;
                agg.ManagedLanPorts++;
                us.TotalSlots = MsrStorageServer.DriveBayCount;
                CaptureStorageSlots(storage, us, agg);
            }
            else if (unit is MsrNetworkChassis net)
            {
                us.Kind = MsrUnitKind.Network1U;
                agg.NetworkChassis++;
                us.TotalSlots = MsrNetworkChassis.ModuleBayCount;
                CaptureNetworkSlots(net, us, agg);
            }
            else if (unit is MsrBlankingPlate)
            {
                us.Kind = MsrUnitKind.Blanking1U;
                agg.BlankingPlates++;
            }

            us.Specs = MsrHardwareSpecs.ComputeUnitCapacity(unit);
            return us;
        }

        private static void CaptureBladeEnclosure(MsrBladeChassis4U enclosure, MsrUnitSnapshot encSnap, MsrNetworkSnapshot agg)
        {
            for (int bay = 0; bay < MsrBladeChassis4U.BayCount; bay++)
            {
                MsrComputeBladeItem blade = enclosure.GetBladeInBay(bay);
                if (blade == null || blade.IsBeingDestroyed) continue;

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
                    Specs = MsrHardwareSpecs.ComputeBladeCapacity(blade)
                };

                int[] hashes = blade.NormalizeHashes(blade.InstalledComponentHashes);
                for (int i = 0; i < hashes.Length; i++)
                {
                    MsrComponentKind expected = blade.GetExpectedKindForSlot(i);
                    string label = expected == MsrComponentKind.Cpu
                        ? $"CPU {i + 1}"
                        : expected == MsrComponentKind.Ram
                            ? $"RAM {i - blade.CpuSlotCount + 1}"
                            : $"GPU {i - blade.CpuSlotCount - blade.RamSlotCount + 1}";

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
                        ss.InstalledName = comp.DisplayName;
                        bs.PopulatedSlots++;
                        RecordTier(agg, comp.Tier);
                        if (comp.Kind == MsrComponentKind.Cpu) { bs.CpuCount++; encSnap.CpuCount++; agg.TotalCpus++; }
                        else if (comp.Kind == MsrComponentKind.Ram) { bs.RamCount++; encSnap.RamCount++; agg.TotalRams++; }
                        else if (comp.Kind == MsrComponentKind.Gpu) { bs.GpuCount++; encSnap.GpuCount++; agg.TotalGpus++; }
                    }
                    bs.Slots.Add(ss);
                }

                encSnap.Blades[bay] = bs;
                encSnap.SeatedBladeCount++;
                encSnap.PopulatedSlots++;
                agg.ComputeServers++;
            }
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
                    ? $"CPU {i - compute.CpuSlotStart + 1}"
                    : expected == MsrComponentKind.Ram
                        ? $"RAM {i - compute.RamSlotStart + 1}"
                        : $"GPU {i - compute.GpuSlotStart + 1}";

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
            if (storage.Slots == null) return;
            int count = Math.Min(storage.Slots.Count, MsrStorageServer.DriveBayCount);
            for (int i = 0; i < count; i++)
            {
                var ss = ReadSlot(storage.Slots[i], i, $"SSD BAY {i + 1}", MsrComponentKind.Drive);
                us.Slots.Add(ss);
                if (ss.IsOccupied)
                {
                    us.PopulatedSlots++;
                    us.SsdCount++;
                    agg.TotalSsds++;
                    RecordTier(agg, ss.InstalledTier);
                }
            }
        }

        private static void CaptureNetworkSlots(MsrNetworkChassis net, MsrUnitSnapshot us, MsrNetworkSnapshot agg)
        {
            if (net.Slots == null) return;
            int count = Math.Min(net.Slots.Count, MsrNetworkChassis.ModuleBayCount);
            for (int i = 0; i < count; i++)
            {
                var ss = ReadSlot(net.Slots[i], i, $"MOD BAY {i + 1}", MsrComponentKind.None);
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
                ss.InstalledTier = comp.Kind == MsrComponentKind.FirewallModule ? 0 : Mathf.Clamp(comp.Tier, 1, 4);
                ss.InstalledName = comp.DisplayName;
                ss.FirewallRef = comp as MsrFirewallModuleItem;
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
