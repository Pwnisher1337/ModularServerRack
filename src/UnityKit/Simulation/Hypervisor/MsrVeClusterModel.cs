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

    /// <summary>
    /// Authoritative cluster configuration stored per (ScopeId, ClusterName), unifying overcommit,
    /// placement policy, SAN thin provisioning, 3-node HA policy, Auto-DRS mode, and Cluster Role.
    /// </summary>
    public sealed class MsrVeClusterConfig
    {
        public int OvercommitRatio = 2;
        public MsrPlacementPolicy PlacementPolicy = MsrPlacementPolicy.Balanced;
        public float SanThinRatio = 1.0f;
        public MsrClusterHaPolicy HaPolicy = MsrClusterHaPolicy.AutoQuorum;
        public MsrClusterDrsMode DrsMode = MsrClusterDrsMode.Manual;
        public MsrClusterRole Role = MsrClusterRole.Production;
        public float DrsCooldownRemainingSec;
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
