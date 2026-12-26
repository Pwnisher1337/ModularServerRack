using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    public enum MsrClusterHaPolicy : byte
    {
        Disabled = 0,
        AutoQuorum = 1
    }

    public enum MsrClusterDrsMode : byte
    {
        Manual = 0,
        AutoLatencyAware = 1
    }

    public enum MsrClusterRole : byte
    {
        Production = 0,
        ResearchLab = 1
    }

    public enum MsrVlanRoutingMode : byte
    {
        PublicWan = 0,
        FirewallPin = 1,
        AirGapEnclave = 2,
        InternalSanOnly = 3
    }

    public enum MsrVlanTenancyMode : byte
    {
        SharedMultiTenant = 0,
        SingleClientIsolated = 1
    }

    public enum MsrHostMaintenanceState : byte
    {
        Active = 0,
        Draining = 1,
        InMaintenance = 2
    }

    public enum MsrHostAffinityRole : byte
    {
        Any = 0,
        ControlAndLatency = 1,
        DataAndDb = 2,
        ComputeAndBatch = 3
    }

    internal static class MsrHostAffinityHelper
    {
        public static MsrHostAffinityRole ClassifyVmAffinity(MsrVmClass vmClass, MsrWorkloadArchetype arch)
        {
            if (vmClass == MsrVmClass.Control || vmClass == MsrVmClass.EdgeNet || arch == MsrWorkloadArchetype.LatencyCritical)
                return MsrHostAffinityRole.ControlAndLatency;
            if (vmClass == MsrVmClass.Memory || vmClass == MsrVmClass.Storage || arch == MsrWorkloadArchetype.StorageArchival)
                return MsrHostAffinityRole.DataAndDb;
            if (vmClass == MsrVmClass.Compute || vmClass == MsrVmClass.Accelerator || arch == MsrWorkloadArchetype.ThroughputBatch)
                return MsrHostAffinityRole.ComputeAndBatch;
            return MsrHostAffinityRole.Any;
        }

        public static MsrHostAffinityRole ClassifyLabRoleAffinity(MsrResearchRoleKind role)
        {
            switch (role)
            {
                case MsrResearchRoleKind.Control:
                case MsrResearchRoleKind.LatencyProbe:
                case MsrResearchRoleKind.NetPacket:
                    return MsrHostAffinityRole.ControlAndLatency;
                case MsrResearchRoleKind.Database:
                case MsrResearchRoleKind.SanBench:
                case MsrResearchRoleKind.SanMeta:
                case MsrResearchRoleKind.HeavyMem:
                    return MsrHostAffinityRole.DataAndDb;
                default:
                    return MsrHostAffinityRole.ComputeAndBatch;
            }
        }

        public static float ComputeAffinityScoreDelta(MsrHostAffinityRole hostRole, MsrHostAffinityRole vmRole)
        {
            if (hostRole == MsrHostAffinityRole.Any || vmRole == MsrHostAffinityRole.Any)
                return 0f;
            return hostRole == vmRole ? 140f : -120f;
        }

        public static string FormatShort(MsrHostAffinityRole role)
        {
            switch (role)
            {
                case MsrHostAffinityRole.ControlAndLatency: return "Ctrl/LAT";
                case MsrHostAffinityRole.DataAndDb:         return "Data/DB";
                case MsrHostAffinityRole.ComputeAndBatch:   return "Compute";
                default:                                    return "Any";
            }
        }

        public static string FormatLabel(MsrHostAffinityRole role)
        {
            switch (role)
            {
                case MsrHostAffinityRole.ControlAndLatency: return "Control & Latency";
                case MsrHostAffinityRole.DataAndDb:         return "Data & DB";
                case MsrHostAffinityRole.ComputeAndBatch:   return "Compute & Batch";
                default:                                    return "Any (General)";
            }
        }
    }

    public enum MsrTunnelStatus : byte
    {
        UpEncryptedL1 = 0,
        UpHardenedL2 = 1,
        BlockedSecurityMismatch = 2,
        PausedFirewallOrWanDown = 3,
        InvalidatedAuthEpoch = 4
    }

    /// <summary>
    /// Per-cluster virtual LAN segment controlling security/routing gates, multi-tenant isolation,
    /// and WAN bandwidth QoS throttling. VLAN 1 ("Default") is permanent on every cluster.
    /// </summary>
    public sealed class MsrVlanConfig
    {
        public int VlanId = 1;
        public string Name = "Default";
        public MsrVlanRoutingMode RoutingMode = MsrVlanRoutingMode.PublicWan;
        public MsrVlanTenancyMode TenancyMode = MsrVlanTenancyMode.SharedMultiTenant;
        public int WanQosCapPct = 100;

        public bool IsDefault => VlanId == 1;

        public static int ClampVlanId(int vlanId) => vlanId <= 1 ? 1 : (vlanId > 4094 ? 4094 : vlanId);

        public static int ClampWanQosPct(int pct)
        {
            int c = pct < 10 ? 10 : (pct > 100 ? 100 : pct);
            return ((c + 2) / 5) * 5;
        }

        public static string SanitizeVlanName(string raw, bool isDefault)
        {
            if (isDefault) return "Default";
            if (string.IsNullOrWhiteSpace(raw)) return "VLAN";
            string s = raw.Replace("|", "").Replace("\r", "").Replace("\n", "").Trim();
            if (s.Length > 20) s = s.Substring(0, 20).Trim();
            return s.Length == 0 ? "VLAN" : s;
        }

        public static readonly MsrVlanConfig DefaultReadOnly = CreateDefault();

        public static MsrVlanConfig CreateDefault()
        {
            return new MsrVlanConfig
            {
                VlanId = 1,
                Name = "Default",
                RoutingMode = MsrVlanRoutingMode.PublicWan,
                TenancyMode = MsrVlanTenancyMode.SharedMultiTenant,
                WanQosCapPct = 100
            };
        }
    }

    /// <summary>
    /// Authoritative site-wide network &amp; VLAN configuration stored per Data Cable Network <c>ScopeId</c>.
    /// VLANs live on the Site's switch/WAN fabric and can be used by any Cluster on that Site.
    /// </summary>
    public sealed class MsrSiteNetworkConfig
    {
        public const int MaxVlansPerSite = 16;
        public const int MaxSiteNameLength = 24;

        /// <summary>
        /// Persistent 1-based auto-assigned network number (NET-01, NET-02, ...).
        /// Unique per Data Cable Network ScopeId and stable across saves/reloads.
        /// </summary>
        public int SiteNumber;

        /// <summary>
        /// Optional player-defined cosmetic network name (e.g. "Main Hall", "Black-Box Vault").
        /// Empty string falls back to custom Firewall Network ID (if set) or NET-XX.
        /// </summary>
        public string CustomSiteName = string.Empty;

        public readonly List<MsrVlanConfig> Vlans = new List<MsrVlanConfig>(MaxVlansPerSite)
        {
            MsrVlanConfig.CreateDefault()
        };

        /// <summary>
        /// Optional player-defined physical display order of 12U Racks on this site (by Rack <c>ReferenceId</c>).
        /// Empty means natural name order (<see cref="CompareNaturalNames"/>). Persisted via <c>RORD|</c>.
        /// </summary>
        public readonly List<long> RackOrder = new List<long>();

        /// <summary>
        /// Vanilla Stationeers <c>SatelliteDish</c> ReferenceIds explicitly marked <c>Ignore (Vanilla Trading)</c>
        /// on this site so trading dish slews never trigger false datacenter uplink alarms. Persisted via <c>SATG|</c>.
        /// </summary>
        public readonly List<long> IgnoredSatelliteDishRefIds = new List<long>();

        /// <summary>
        /// World calendar timestamp (<c>MsrGlobalMarketEngine.WorldCalendarSeconds</c>) when this site's cached
        /// 7-day TLE Orbital Almanac expires (<c>&lt;= 0</c> = cold start / unsynced). Refreshed whenever any
        /// claimed dish holds a carrier lock; persisted via <c>SATL|</c>.
        /// </summary>
        public double AlmanacExpiresAtCalendarSec;

        /// <summary>
        /// Optional player-configured server -> Access Switch pin map (<c>serverRefId -&gt; accessSwitchRefId</c>).
        /// Persisted via <c>APIN|</c>.
        /// </summary>
        public readonly Dictionary<long, long> ServerAccessPinByUnitId = new Dictionary<long, long>();

        /// <summary>
        /// Servers with Dual-Homed Access HA enabled (2 ports across 2 distinct Access Switches for 0 s switch failover).
        /// Persisted via <c>ADHA|</c>.
        /// </summary>
        public readonly HashSet<long> DualHomedServerIds = new HashSet<long>();

        public long GetServerAccessPin(long serverRefId)
        {
            return serverRefId != 0L && ServerAccessPinByUnitId.TryGetValue(serverRefId, out long swId) ? swId : 0L;
        }

        public bool SetServerAccessPin(long serverRefId, long accessSwitchRefId)
        {
            if (serverRefId == 0L) return false;
            if (accessSwitchRefId == 0L)
                return ServerAccessPinByUnitId.Remove(serverRefId);
            if (ServerAccessPinByUnitId.TryGetValue(serverRefId, out long prev) && prev == accessSwitchRefId)
                return false;
            ServerAccessPinByUnitId[serverRefId] = accessSwitchRefId;
            return true;
        }

        public bool IsServerDualHomed(long serverRefId)
        {
            return serverRefId != 0L && DualHomedServerIds.Contains(serverRefId);
        }

        public bool SetServerDualHomed(long serverRefId, bool dualHomed)
        {
            if (serverRefId == 0L) return false;
            return dualHomed ? DualHomedServerIds.Add(serverRefId) : DualHomedServerIds.Remove(serverRefId);
        }

        public void MergeAccessTopologyPrefsFrom(MsrSiteNetworkConfig other)
        {
            if (other == null) return;
            foreach (var kv in other.ServerAccessPinByUnitId)
            {
                if (kv.Key != 0L && kv.Value != 0L && !ServerAccessPinByUnitId.ContainsKey(kv.Key))
                    ServerAccessPinByUnitId[kv.Key] = kv.Value;
            }
            foreach (long id in other.DualHomedServerIds)
            {
                if (id != 0L) DualHomedServerIds.Add(id);
            }
        }

        public bool IsSatelliteDishIgnored(long dishRefId)
        {
            if (dishRefId == 0L || IgnoredSatelliteDishRefIds.Count == 0) return false;
            for (int i = 0; i < IgnoredSatelliteDishRefIds.Count; i++)
            {
                if (IgnoredSatelliteDishRefIds[i] == dishRefId) return true;
            }
            return false;
        }

        public bool SetSatelliteDishIgnored(long dishRefId, bool ignored)
        {
            if (dishRefId == 0L) return false;
            int idx = -1;
            for (int i = 0; i < IgnoredSatelliteDishRefIds.Count; i++)
            {
                if (IgnoredSatelliteDishRefIds[i] == dishRefId) { idx = i; break; }
            }
            if (ignored)
            {
                if (idx >= 0) return false;
                IgnoredSatelliteDishRefIds.Add(dishRefId);
                return true;
            }
            if (idx < 0) return false;
            IgnoredSatelliteDishRefIds.RemoveAt(idx);
            return true;
        }

        public void AppendIgnoredSatelliteDishes(IReadOnlyList<long> dishIds)
        {
            if (dishIds == null || dishIds.Count == 0) return;
            for (int i = 0; i < dishIds.Count; i++)
            {
                long id = dishIds[i];
                if (id != 0L && !IsSatelliteDishIgnored(id))
                    IgnoredSatelliteDishRefIds.Add(id);
            }
        }

        public int GetRackOrderIndex(long rackRefId)
        {
            if (rackRefId == 0L || RackOrder.Count == 0) return -1;
            for (int i = 0; i < RackOrder.Count; i++)
            {
                if (RackOrder[i] == rackRefId)
                    return i;
            }
            return -1;
        }

        public bool SetRackOrder(IReadOnlyList<long> orderedRackIds)
        {
            var next = new List<long>(orderedRackIds != null ? orderedRackIds.Count : 0);
            if (orderedRackIds != null)
            {
                for (int i = 0; i < orderedRackIds.Count; i++)
                {
                    long id = orderedRackIds[i];
                    if (id == 0L || next.Contains(id)) continue;
                    next.Add(id);
                }
            }
            if (next.Count == RackOrder.Count)
            {
                bool identical = true;
                for (int i = 0; i < next.Count; i++)
                {
                    if (next[i] != RackOrder[i]) { identical = false; break; }
                }
                if (identical) return false;
            }
            RackOrder.Clear();
            RackOrder.AddRange(next);
            return true;
        }

        public void AppendRackOrder(IReadOnlyList<long> rackIds)
        {
            if (rackIds == null || rackIds.Count == 0) return;
            for (int i = 0; i < rackIds.Count; i++)
            {
                long id = rackIds[i];
                if (id != 0L && !RackOrder.Contains(id))
                    RackOrder.Add(id);
            }
        }

        /// <summary>
        /// Case-insensitive natural numeric string comparator so <c>Rack 2</c> sorts before <c>Rack 10</c>.
        /// </summary>
        public static int CompareNaturalNames(string a, string b)
        {
            a = a ?? string.Empty;
            b = b ?? string.Empty;
            int ia = 0, ib = 0, la = a.Length, lb = b.Length;
            while (ia < la && ib < lb)
            {
                char ca = a[ia];
                char cb = b[ib];
                bool da = ca >= '0' && ca <= '9';
                bool db = cb >= '0' && cb <= '9';
                if (da && db)
                {
                    int sa = ia;
                    while (ia < la && a[ia] >= '0' && a[ia] <= '9') ia++;
                    int sb = ib;
                    while (ib < lb && b[ib] >= '0' && b[ib] <= '9') ib++;

                    int za = sa;
                    while (za < ia && a[za] == '0') za++;
                    int zb = sb;
                    while (zb < ib && b[zb] == '0') zb++;

                    int sigA = ia - za;
                    int sigB = ib - zb;
                    if (sigA != sigB) return sigA.CompareTo(sigB);

                    for (int k = 0; k < sigA; k++)
                    {
                        int cmp = a[za + k].CompareTo(b[zb + k]);
                        if (cmp != 0) return cmp;
                    }

                    // Tie-break identical numeric values by digit length ("01" vs "1")
                    int rawLenCmp = (ia - sa).CompareTo(ib - sb);
                    if (rawLenCmp != 0) return rawLenCmp;
                    continue;
                }

                char ua = char.ToUpperInvariant(ca);
                char ub = char.ToUpperInvariant(cb);
                if (ua != ub) return ua.CompareTo(ub);
                ia++;
                ib++;
            }
            return (la - ia).CompareTo(lb - ib);
        }

        private static readonly string[] _cachedNetCodes = BuildCachedNetCodes(64);

        private static string[] BuildCachedNetCodes(int max)
        {
            var arr = new string[max + 1];
            arr[0] = "NET-01";
            for (int i = 1; i <= max; i++)
                arr[i] = $"NET-{i:D2}";
            return arr;
        }

        public static string FormatDefaultNetworkCode(int siteNumber)
        {
            int n = siteNumber > 0 ? siteNumber : 1;
            if (n < _cachedNetCodes.Length)
                return _cachedNetCodes[n];
            return $"NET-{n:D2}";
        }

        public static string SanitizeSiteName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string cleaned = raw.Trim().Replace("|", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
            if (cleaned.Length > MaxSiteNameLength)
                cleaned = cleaned.Substring(0, MaxSiteNameLength).Trim();
            return cleaned;
        }

        public string GetDisplayName(string customFirewallName = null)
        {
            if (!string.IsNullOrWhiteSpace(CustomSiteName))
                return CustomSiteName;
            if (!string.IsNullOrWhiteSpace(customFirewallName) &&
                !string.Equals(customFirewallName, MsrFirewallModuleItem.DefaultNetworkId, StringComparison.OrdinalIgnoreCase))
            {
                return customFirewallName.Trim();
            }
            return FormatDefaultNetworkCode(SiteNumber);
        }

        public MsrVlanConfig FindVlan(int vlanId)
        {
            for (int i = 0; i < Vlans.Count; i++)
            {
                if (Vlans[i].VlanId == vlanId)
                    return Vlans[i];
            }
            return null;
        }

        public MsrVlanConfig GetVlan(int vlanId)
        {
            MsrVlanConfig found = FindVlan(vlanId);
            if (found != null) return found;
            MsrVlanConfig def = FindVlan(1);
            if (def != null) return def;
            def = MsrVlanConfig.CreateDefault();
            Vlans.Insert(0, def);
            return def;
        }

        public int SuggestNextVlanId()
        {
            for (int vid = 10; vid <= 4090; vid += 10)
            {
                if (FindVlan(vid) == null)
                    return vid;
            }
            for (int vid = 2; vid <= 4094; vid++)
            {
                if (FindVlan(vid) == null)
                    return vid;
            }
            return 10;
        }

        public MsrVlanConfig UpsertVlan(
            int vlanId,
            string name,
            MsrVlanRoutingMode routing,
            MsrVlanTenancyMode tenancy,
            int wanQosPct)
        {
            int cleanId = MsrVlanConfig.ClampVlanId(vlanId);
            MsrVlanConfig existing = FindVlan(cleanId);
            if (existing == null)
            {
                if (Vlans.Count >= MaxVlansPerSite)
                    return null;
                existing = new MsrVlanConfig { VlanId = cleanId };
                Vlans.Add(existing);
                Vlans.Sort((a, b) => a.VlanId.CompareTo(b.VlanId));
            }
            existing.Name = MsrVlanConfig.SanitizeVlanName(name, existing.IsDefault);
            existing.RoutingMode = routing;
            existing.TenancyMode = tenancy;
            existing.WanQosCapPct = MsrVlanConfig.ClampWanQosPct(wanQosPct);
            return existing;
        }

        public bool RemoveVlan(int vlanId)
        {
            if (vlanId <= 1) return false;
            for (int i = 0; i < Vlans.Count; i++)
            {
                if (Vlans[i].VlanId == vlanId)
                {
                    Vlans.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }
    }

    public sealed class MsrStoragePoolConfig
    {
        public string PoolName = string.Empty;
        public MsrPlacementPolicy Policy = MsrPlacementPolicy.Balanced;
        public MsrRaidMode VdevMode = MsrRaidMode.Raid5; // OpenZFS default: RAIDZ1
        public MsrStoragePoolRedundancyMode RedundancyMode = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
        public string ReplicaTargetPoolName = string.Empty; // Stage 2: empty = Off; "Default" = Default zpool; else named zpool
        public int SnapshotRpoSeconds = 60;                 // 30 / 60 / 120 s
        public bool AutoFailoverEnabled;                    // Opt-in auto-promote after Primary fault >= 12 s (while Replica online)
    }

    /// <summary>
    /// Authoritative cluster configuration stored per (ScopeId, ClusterName), unifying overcommit,
    /// placement policy, SAN thin provisioning, 3-node HA policy, Auto-DRS mode, Cluster Role, and OpenZFS Pools (zpools).
    /// </summary>
    public sealed class MsrVeClusterConfig
    {
        public const int MaxStoragePoolsPerCluster = 16;

        public int OvercommitRatio = 2;
        public MsrPlacementPolicy PlacementPolicy = MsrPlacementPolicy.Balanced;
        public MsrPlacementPolicy DefaultStoragePolicy = MsrPlacementPolicy.Balanced;
        public MsrRaidMode DefaultPoolVdevMode = MsrRaidMode.Raid5; // OpenZFS default: RAIDZ1
        public MsrStoragePoolRedundancyMode DefaultPoolRedundancyMode = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
        public string DefaultPoolReplicaTarget = string.Empty; // Empty = Off; else named zpool
        public int DefaultPoolSnapshotRpoSeconds = 60;
        public bool DefaultPoolAutoFailover;
        public string RdPreferredPool = string.Empty; // Empty = Auto zpool; "Default" = Default zpool; else named zpool
        public float SanThinRatio = 1.0f;
        public MsrClusterHaPolicy HaPolicy = MsrClusterHaPolicy.AutoQuorum;
        public MsrClusterDrsMode DrsMode = MsrClusterDrsMode.Manual;
        public MsrClusterRole Role = MsrClusterRole.Production;
        public int ColorIndex = -1; // -1 = Default/Auto; 0..15 = UI accent color (Stationeers 16-color palette)
        public float DrsCooldownRemainingSec;
        public readonly List<MsrStoragePoolConfig> StoragePools = new List<MsrStoragePoolConfig>(4);

        public MsrStoragePoolConfig FindStoragePool(string rawPoolName)
        {
            string clean = MsrStorageArrayMath.SanitizePoolName(rawPoolName);
            if (string.IsNullOrEmpty(clean)) return null;
            for (int i = 0; i < StoragePools.Count; i++)
            {
                if (string.Equals(StoragePools[i].PoolName, clean, StringComparison.OrdinalIgnoreCase))
                    return StoragePools[i];
            }
            return null;
        }

        public MsrPlacementPolicy GetStoragePoolPolicy(string rawPoolName)
        {
            return MsrPlacementPolicy.Balanced; // Pure OpenZFS always stripes dynamically across active VDEVs
        }

        public MsrRaidMode GetStoragePoolVdevMode(string rawPoolName)
        {
            if (MsrStorageArrayMath.IsDefaultPoolName(rawPoolName))
                return DefaultPoolVdevMode;
            MsrStoragePoolConfig found = FindStoragePool(rawPoolName);
            return found != null ? found.VdevMode : DefaultPoolVdevMode;
        }

        public MsrStoragePoolRedundancyMode GetStoragePoolRedundancyMode(string rawPoolName)
        {
            if (MsrStorageArrayMath.IsDefaultPoolName(rawPoolName))
                return DefaultPoolRedundancyMode;
            MsrStoragePoolConfig found = FindStoragePool(rawPoolName);
            return found != null ? found.RedundancyMode : MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
        }

        public bool SetStoragePoolRedundancyMode(string rawPoolName, MsrStoragePoolRedundancyMode mode)
        {
            if (MsrStorageArrayMath.IsDefaultPoolName(rawPoolName))
            {
                DefaultPoolRedundancyMode = mode;
                return true;
            }
            MsrStoragePoolConfig sp = UpsertStoragePool(rawPoolName, MsrPlacementPolicy.Balanced);
            if (sp == null) return false;
            sp.RedundancyMode = mode;
            return true;
        }

        public static int NormalizeSnapshotRpoSeconds(int raw)
        {
            if (raw <= 30) return 30;
            if (raw <= 60) return 60;
            return 120;
        }

        public static string NormalizeReplicaTargetStored(string rawTarget)
        {
            if (string.IsNullOrWhiteSpace(rawTarget)) return string.Empty;
            string t = rawTarget.Trim();
            if (string.Equals(t, "Off", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "None", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            if (MsrStorageArrayMath.IsDefaultPoolName(t))
                return "Default";
            return MsrStorageArrayMath.SanitizePoolName(t);
        }

        public void GetStoragePoolReplicationConfig(
            string rawPoolName,
            out string replicaTargetStored,
            out int snapshotRpoSeconds,
            out bool autoFailover)
        {
            if (MsrStorageArrayMath.IsDefaultPoolName(rawPoolName))
            {
                replicaTargetStored = NormalizeReplicaTargetStored(DefaultPoolReplicaTarget);
                snapshotRpoSeconds = NormalizeSnapshotRpoSeconds(DefaultPoolSnapshotRpoSeconds);
                autoFailover = DefaultPoolAutoFailover;
                return;
            }
            MsrStoragePoolConfig found = FindStoragePool(rawPoolName);
            if (found != null)
            {
                replicaTargetStored = NormalizeReplicaTargetStored(found.ReplicaTargetPoolName);
                snapshotRpoSeconds = NormalizeSnapshotRpoSeconds(found.SnapshotRpoSeconds);
                autoFailover = found.AutoFailoverEnabled;
                return;
            }
            replicaTargetStored = string.Empty;
            snapshotRpoSeconds = 60;
            autoFailover = false;
        }

        public bool SetStoragePoolReplicationConfig(
            string rawPoolName,
            string replicaTargetRaw,
            int snapshotRpoSeconds,
            bool autoFailover)
        {
            string targetStored = NormalizeReplicaTargetStored(replicaTargetRaw);
            int cleanRpo = NormalizeSnapshotRpoSeconds(snapshotRpoSeconds);
            if (MsrStorageArrayMath.IsDefaultPoolName(rawPoolName))
            {
                DefaultPoolReplicaTarget = targetStored;
                DefaultPoolSnapshotRpoSeconds = cleanRpo;
                DefaultPoolAutoFailover = !string.IsNullOrEmpty(targetStored) && autoFailover;
                return true;
            }
            MsrStoragePoolConfig sp = UpsertStoragePool(rawPoolName, MsrPlacementPolicy.Balanced);
            if (sp == null) return false;
            sp.ReplicaTargetPoolName = targetStored;
            sp.SnapshotRpoSeconds = cleanRpo;
            sp.AutoFailoverEnabled = !string.IsNullOrEmpty(targetStored) && autoFailover;
            return true;
        }

        public bool IsPoolReplicaTarget(string rawPoolName)
        {
            string poolKey = MsrStorageArrayMath.SanitizePoolName(rawPoolName);
            if (!string.IsNullOrEmpty(DefaultPoolReplicaTarget))
            {
                string defTgtKey = MsrStorageArrayMath.SanitizePoolName(DefaultPoolReplicaTarget);
                if (string.Equals(defTgtKey, poolKey, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            for (int i = 0; i < StoragePools.Count; i++)
            {
                MsrStoragePoolConfig sp = StoragePools[i];
                if (sp == null || string.IsNullOrEmpty(sp.ReplicaTargetPoolName)) continue;
                string tgtKey = MsrStorageArrayMath.SanitizePoolName(sp.ReplicaTargetPoolName);
                if (string.Equals(tgtKey, poolKey, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool HasOutboundReplication(string rawPoolName)
        {
            GetStoragePoolReplicationConfig(rawPoolName, out string tgt, out _, out _);
            return !string.IsNullOrEmpty(tgt);
        }

        public MsrStoragePoolConfig UpsertStoragePool(string rawPoolName, MsrPlacementPolicy policy, MsrRaidMode? vdevMode = null)
        {
            string clean = MsrStorageArrayMath.SanitizePoolName(rawPoolName);
            if (string.IsNullOrEmpty(clean))
            {
                DefaultStoragePolicy = MsrPlacementPolicy.Balanced;
                if (vdevMode.HasValue)
                    DefaultPoolVdevMode = vdevMode.Value;
                return null;
            }
            MsrStoragePoolConfig existing = FindStoragePool(clean);
            if (existing == null)
            {
                if (StoragePools.Count >= MaxStoragePoolsPerCluster)
                    return null;
                existing = new MsrStoragePoolConfig
                {
                    PoolName = clean,
                    Policy = MsrPlacementPolicy.Balanced,
                    VdevMode = vdevMode ?? DefaultPoolVdevMode
                };
                StoragePools.Add(existing);
                StoragePools.Sort((a, b) => MsrSiteNetworkConfig.CompareNaturalNames(a.PoolName, b.PoolName));
            }
            else
            {
                existing.Policy = MsrPlacementPolicy.Balanced;
                if (vdevMode.HasValue)
                    existing.VdevMode = vdevMode.Value;
            }
            return existing;
        }

        public bool RemoveStoragePool(string rawPoolName)
        {
            string clean = MsrStorageArrayMath.SanitizePoolName(rawPoolName);
            if (string.IsNullOrEmpty(clean)) return false;
            for (int i = 0; i < StoragePools.Count; i++)
            {
                if (string.Equals(StoragePools[i].PoolName, clean, StringComparison.OrdinalIgnoreCase))
                {
                    StoragePools.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }
    }

    public sealed class MsrHostMaintenanceRecord
    {
        public const float DefaultDrainDurationSec = 3.0f;

        public long HostRefId;
        public MsrHostMaintenanceState State = MsrHostMaintenanceState.Active;
        public float DrainElapsedSec;
        public float DrainDurationSec = DefaultDrainDurationSec;

        public float DrainFraction => State == MsrHostMaintenanceState.InMaintenance
            ? 1f
            : (DrainDurationSec > 0.05f ? Math.Min(1f, Math.Max(0f, DrainElapsedSec / DrainDurationSec)) : 1f);
    }

    public sealed class MsrSiteTunnelRecord
    {
        public long FirewallARefId;
        public int EpochA = 1;
        public long FirewallBRefId;
        public int EpochB = 1;
        public int CreatedOrder;

        public bool Involves(long fwRefId) => fwRefId != 0L && (FirewallARefId == fwRefId || FirewallBRefId == fwRefId);

        public long GetPeerRefId(long localFwRefId)
        {
            if (FirewallARefId == localFwRefId) return FirewallBRefId;
            if (FirewallBRefId == localFwRefId) return FirewallARefId;
            return 0L;
        }
    }
}
