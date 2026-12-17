using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ModularServerRack.UI;

namespace ModularServerRack.Simulation
{
    public enum MsrPlacementPolicy
    {
        Balanced     = 0, // Spread VMs evenly across matching hosts (balanced heat & load)
        Consolidated = 1  // Pack VMs onto fewest active matching hosts (leaves empty hosts free)
    }

    public enum MsrHostingPathKind
    {
        CloudVms           = 0,
        ScientificSims     = 1,
        ColdStorage        = 2,
        AiTrainingHosting  = 3,
        FinancialTrading   = 4,
        MediaEntertainment = 5,
        CadRendering       = 6,
        BlackBoxDefense    = 7
    }

    public readonly struct MsrHostingPathReadiness
    {
        public readonly MsrHostingPathKind Kind;
        public readonly string Name;
        public readonly string Mode;
        public readonly bool IsReady;
        public readonly bool IsPolicyOnly;
        public readonly string FocusSummary;
        public readonly string MissingSummary;

        public MsrHostingPathReadiness(
            MsrHostingPathKind kind, string name, string mode, bool isReady, string focusSummary, string missingSummary, bool isPolicyOnly = false)
        {
            Kind = kind;
            Name = name;
            Mode = mode;
            IsReady = isReady;
            IsPolicyOnly = isPolicyOnly;
            FocusSummary = focusSummary;
            MissingSummary = missingSummary;
        }
    }

    /// <summary>
    /// Shared pure-C# helpers for Server Group (Cluster) names and 8-Hosting-Path hardware readiness evaluation.
    /// Used both at the whole-network level and for individual pooled Server Groups (combining a Group's
    /// assigned Compute + Storage pool with the Data Cable network's shared LAN, WAN, and Firewall security).
    /// </summary>
    public static class MsrServerGroups
    {
        public const int MaxGroupNameLength = 24;

        public static bool CanBelongToGroup(MsrRackUnit unit)
        {
            return unit is IMsrComputeHost || unit is IMsrStorageHost;
        }

        public static string SuggestNextClusterName(ICollection<string> existingNames)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (existingNames != null)
            {
                foreach (string raw in existingNames)
                {
                    string clean = SanitizeGroupName(raw);
                    if (!string.IsNullOrEmpty(clean))
                        used.Add(clean);
                }
            }
            for (int n = 1; n <= 999; n++)
            {
                string candidate = "msr-" + n.ToString("D2", CultureInfo.InvariantCulture);
                if (!used.Contains(candidate))
                    return candidate;
            }
            return "msr-cluster";
        }

        internal static string SuggestNextClusterName(MsrNetworkSnapshot snap)
        {
            var names = new List<string>();
            if (snap?.Groups != null)
            {
                for (int i = 0; i < snap.Groups.Count; i++)
                    names.Add(snap.Groups[i].GroupName);
            }
            return SuggestNextClusterName((ICollection<string>)names);
        }

        public static string SanitizeGroupName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            // Zero-allocation fast path: already trimmed, <= MaxGroupNameLength, and free of control/'|' chars
            int len = raw.Length;
            if (len <= MaxGroupNameLength && !char.IsWhiteSpace(raw[0]) && !char.IsWhiteSpace(raw[len - 1]))
            {
                bool clean = true;
                for (int i = 0; i < len; i++)
                {
                    char c = raw[i];
                    if (char.IsControl(c) || c == '|' || c == '\r' || c == '\n')
                    {
                        clean = false;
                        break;
                    }
                }
                if (clean) return raw;
            }

            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(MaxGroupNameLength);
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < MaxGroupNameLength; i++)
            {
                char c = trimmed[i];
                if (!char.IsControl(c) && c != '|' && c != '\r' && c != '\n')
                    sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        public static List<MsrHostingPathReadiness> EvaluateHostingPaths(
            int cpuCores,
            int ramGb,
            int gpuCores,
            int gpuVramGb,
            float storageTb,
            float storageThroughputGbps,
            int lanMaxServers,
            bool lanShortfall,
            float wanBandwidthGbps,
            int bestWanTier,
            bool hasOnlinePinFirewall,
            MsrSecurityLevel securityLevel,
            bool isBridgedAirGapBroken = false)
        {
            bool hasLan = lanMaxServers > 0 && !lanShortfall;
            bool hasWan = wanBandwidthGbps >= 1f;
            bool hasBaseCompute = cpuCores >= 8 && ramGb >= 16;

            bool hasOnlineFirewall = securityLevel >= MsrSecurityLevel.EncryptedPerimeter;
            bool finHwOk = cpuCores >= 16 && bestWanTier >= 2 && hasLan && hasOnlineFirewall;
            string finFwMissing = hasOnlineFirewall
                ? "MSR-VE -> Network & SDN: enable PIN on Firewall"
                : "Firewall Module (then enable PIN in MSR-VE -> Network & SDN)";

            bool bbHwOk = hasBaseCompute && storageTb >= 8f && hasLan && hasWan && hasOnlineFirewall;
            string bbFwMissing = !hasOnlineFirewall
                ? "Firewall Module (then set PIN ON + Wireless OFF in MSR-VE -> Network & SDN)"
                : isBridgedAirGapBroken
                    ? "MSR-VE -> Network & SDN: harden bridged wireless/open Firewall"
                    : hasOnlinePinFirewall
                        ? "MSR-VE -> Network & SDN: turn Wireless OFF on Firewall"
                        : "MSR-VE -> Network & SDN: enable PIN + turn Wireless OFF on Firewall";

            var list = new List<MsrHostingPathReadiness>(8)
            {
                new MsrHostingPathReadiness(
                    MsrHostingPathKind.CloudVms,
                    "1. Cloud Provider (VMs)",
                    "SLA VMs",
                    hasBaseCompute && storageTb >= 4f && hasLan && hasWan,
                    "Balanced CPU + RAM + SAN + LAN/WAN",
                    BuildMissing(hasBaseCompute, "8+ vCPU & 16+ GB RAM", storageTb >= 4f, "4+ TB SSD", hasLan, "LAN", hasWan, "WAN")),

                new MsrHostingPathReadiness(
                    MsrHostingPathKind.ScientificSims,
                    "2. Scientific & Terraforming Sims",
                    "Batch Jobs",
                    cpuCores >= 16 && ramGb >= 32 && storageThroughputGbps >= 2f && hasLan,
                    "Heavy CPU + RAM + Fast SAN scratch I/O",
                    BuildMissing(cpuCores >= 16, "16+ vCPU", ramGb >= 32, "32+ GB RAM", storageThroughputGbps >= 2f, "2+ GB/s SSD", hasLan, "LAN")),

                new MsrHostingPathReadiness(
                    MsrHostingPathKind.ColdStorage,
                    "3. Off-World Archival / Cold Storage",
                    "SLA Storage",
                    storageTb >= 96f && cpuCores >= 8 && hasLan && hasWan,
                    "Massive SSD Capacity (TB/PB) · Cool & Low Wattage",
                    BuildMissing(storageTb >= 96f, "96+ TB SSD", cpuCores >= 8, "8+ vCPU (index)", hasLan, "LAN", hasWan, "WAN")),

                new MsrHostingPathReadiness(
                    MsrHostingPathKind.AiTrainingHosting,
                    "4. AI Training & Hosting",
                    "Batch + SLA",
                    gpuCores >= 16 && gpuVramGb >= 24 && ramGb >= 64 && storageTb >= 64f && storageThroughputGbps >= 4f && hasLan,
                    "Extreme GPU (pGPU + VRAM) + High RAM + Heavy SAN & Cooling",
                    BuildMissing(gpuCores >= 16 && gpuVramGb >= 24, "16+ pGPU & 24+ GB VRAM", ramGb >= 64, "64+ GB RAM", storageTb >= 64f && storageThroughputGbps >= 4f, "64+ TB & 4+ GB/s SAN", hasLan, "LAN")),

                new MsrHostingPathReadiness(
                    MsrHostingPathKind.FinancialTrading,
                    "5. Interplanetary Trading / Financial",
                    "Strict SLA",
                    finHwOk && hasOnlinePinFirewall,
                    "Low-Latency WAN (T2+ <=20ms) + Firewall PIN Policy + Zero Throttle",
                    BuildMissing(cpuCores >= 16, "16+ vCPU", bestWanTier >= 2, "T2+ WAN (<=20ms)", hasOnlinePinFirewall, finFwMissing, hasLan, "LAN"),
                    isPolicyOnly: finHwOk && !hasOnlinePinFirewall),

                new MsrHostingPathReadiness(
                    MsrHostingPathKind.MediaEntertainment,
                    "6. Media / VR / Colony Entertainment",
                    "SLA Stream",
                    wanBandwidthGbps >= 5f && storageTb >= 16f && storageThroughputGbps >= 4f && hasLan,
                    "High WAN Bandwidth (Gbps) + Fast All-Flash Storage",
                    BuildMissing(wanBandwidthGbps >= 5f, "5+ Gbps WAN", storageTb >= 16f, "16+ TB SSD", storageThroughputGbps >= 4f, "4+ GB/s SSD", hasLan, "LAN")),

                new MsrHostingPathReadiness(
                    MsrHostingPathKind.CadRendering,
                    "7. CAD & Blueprint Rendering Farms",
                    "Batch Jobs",
                    gpuCores >= 8 && cpuCores >= 8 && storageTb >= 4f && hasLan,
                    "GPU Cores + CPU Hybrid (T1/T2 GPUs shine here!)",
                    BuildMissing(gpuCores >= 8, "8+ pGPU", cpuCores >= 8, "8+ vCPU", storageTb >= 4f, "4+ TB SSD", hasLan, "LAN")),

                new MsrHostingPathReadiness(
                    MsrHostingPathKind.BlackBoxDefense,
                    "8. Encrypted 'Black Box' Defense",
                    "Hardened SLA",
                    bbHwOk && securityLevel == MsrSecurityLevel.HardenedBlackBox,
                    "Hardened Firewall Policy (PIN ON + Wireless OFF) + Compute/SAN",
                    BuildMissing(securityLevel == MsrSecurityLevel.HardenedBlackBox, bbFwMissing, hasBaseCompute, "8+ vCPU & 16+ GB RAM", storageTb >= 8f, "8+ TB SSD", hasLan && hasWan, "LAN/WAN"),
                    isPolicyOnly: bbHwOk && securityLevel != MsrSecurityLevel.HardenedBlackBox)
            };

            return list;
        }

        private static string BuildMissing(
            bool ok1, string l1, bool ok2, string l2, bool ok3, string l3, bool ok4, string l4)
        {
            var list = new List<string>(4);
            if (!ok1) list.Add(l1);
            if (!ok2) list.Add(l2);
            if (!ok3) list.Add(l3);
            if (!ok4) list.Add(l4);
            return list.Count == 0 ? string.Empty : string.Join(", ", list);
        }
    }
}
