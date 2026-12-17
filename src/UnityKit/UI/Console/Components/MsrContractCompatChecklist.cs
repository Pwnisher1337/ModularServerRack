using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared single-source-of-truth contract admission checklist mirroring <c>CanGroupFit</c> 1:1.
    /// Renders either as the full checklist table on the Available Offers Deal Sheet or as a
    /// compact pre-flight pass/fail strip inside the Contract Onboarding Deploy Popup.
    /// </summary>
    internal static class MsrContractCompatChecklist
    {
        public static void BuildRows(
            MsrNetworkSnapshot snap,
            MsrContractOffer o,
            string targetGroupName,
            int targetVlanId,
            bool autoCreateIsoVlan,
            MsrVmAggregateSpec startAgg,
            bool overallCanAccept,
            string overallRejectReason,
            List<MsrChecklistRow> outRows,
            out int passCount,
            out int failCount)
        {
            outRows.Clear();
            passCount = 0;
            failCount = 0;
            if (snap == null || o == null) return;

            MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(snap, targetGroupName);
            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            int ovcCap = grp != null ? MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName) : MsrHypervisorEngine.DefaultOvercommitRatio;
            MsrGroupAllocation used = grp != null ? MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName) : default;
            float netWanUsed = MsrHypervisorEngine.ComputeNetworkCommittedWanGbps(snap);

            int pCnt = 0;
            int fCnt = 0;
            void AddCheck(bool ok, string badge, string req, string need, string avail)
            {
                if (ok) pCnt++;
                else fCnt++;
                outRows.Add(MsrChecklistRow.Create(ok, badge, req, need, avail));
            }

            if (grp != null)
            {
                // 0. Cluster Role check (Production vs R&D Lab)
                if (grp.Role == MsrClusterRole.ResearchLab)
                {
                    AddCheck(false, "R&D LAB", "Cluster Role", "Production Cluster",
                        $"Cluster '{grp.GroupName}' is dedicated to R&D Lab — switch role in Research or pick a Production cluster.");
                }

                // 1. Cluster Exclusivity check
                MsrActiveContract existingDed = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
                int activeInGroup = CountActiveContractsInGroup(snap, grp.GroupName);
                if (existingDed != null)
                {
                    AddCheck(false, "BLOCKED", "Cluster Access", "Available Cluster", $"Locked by '{existingDed.Title}'");
                }
                else if (o.IsDedicatedGroup)
                {
                    bool exclusiveOk = activeInGroup == 0;
                    AddCheck(exclusiveOk, exclusiveOk ? "OK" : "BUSY", "Exclusive Lease", "Empty Cluster (0 active)",
                        exclusiveOk ? "Empty & ready for exclusive lease" : $"{activeInGroup} active contract(s) in cluster");
                }

                // 1B. VLAN Tenancy & Routing Check
                bool usesWan = o.StartWanGbps > 0.01f || o.InitialDownloadGb > 0.01f || o.UploadResultGb > 0.01f;
                bool vlanOk = MsrGroupAdmissionService.CanContractUseVlan(
                    snap, grp.GroupName, targetVlanId, autoCreateIsoVlan,
                    o.RequiresPinFirewall, o.RequiresBlackBoxL2, o.IsDedicatedGroup,
                    usesWan, 0, out string vlanReason);
                string vlanNeed = (o.IsDedicatedGroup || o.RequiresBlackBoxL2) ? "Single-Client Isolated VLAN" : "Compatible VLAN";
                string vlanHave = autoCreateIsoVlan
                    ? "+ Auto-Create Isolated VLAN"
                    : (vlanOk ? $"VLAN {targetVlanId} OK" : vlanReason);
                AddCheck(vlanOk, vlanOk ? "OK" : "VLAN", "VLAN Segment", vlanNeed, vlanHave);

                // 2. Dedicated Floor Specs vs Shared Offer Headroom Checks
                if (o.IsDedicatedGroup)
                {
                    if (o.MinGroupComputeHosts > 0)
                    {
                        bool ok = grp.OnlineComputeCount >= o.MinGroupComputeHosts;
                        AddCheck(ok, ok ? "OK" : "SHORT", "Floor: Compute Hosts", $"{o.MinGroupComputeHosts} online", $"{grp.OnlineComputeCount} online");
                    }
                    if (o.MinGroupCpuCores > 0)
                    {
                        bool ok = grp.OnlineCpuCores >= o.MinGroupCpuCores;
                        AddCheck(ok, ok ? "OK" : "SHORT", "Floor: Physical CPU", $"{o.MinGroupCpuCores} pCPU", $"{grp.OnlineCpuCores} pCPU online");
                    }
                    if (o.MinGroupRamGb > 0)
                    {
                        bool ok = grp.OnlineRamGb >= o.MinGroupRamGb;
                        AddCheck(ok, ok ? "OK" : "SHORT", "Floor: ECC RAM", MsrHardwareSpecs.FormatCapacityGb(o.MinGroupRamGb), MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb) + " online");
                    }
                    if (o.MinGroupGpuCores > 0 || o.MinGroupGpuVramGb > 0)
                    {
                        bool ok = grp.OnlineGpuCores >= o.MinGroupGpuCores && grp.OnlineGpuVramGb >= o.MinGroupGpuVramGb;
                        AddCheck(ok, ok ? "OK" : "SHORT", "Floor: GPU / VRAM",
                            $"{o.MinGroupGpuCores} pGPU · {o.MinGroupGpuVramGb} GB",
                            $"{grp.OnlineGpuCores} pGPU · {grp.OnlineGpuVramGb} GB online");
                    }
                    if (o.MinGroupStorageTb > 0.01f || o.MinGroupStorageIoGbps > 0.01f || o.StartTotalStorageTb > 0.01f)
                    {
                        float sanThin = MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grp.GroupName);
                        float virtualSanCapTb = grp.OnlineStorageTb * sanThin;
                        bool floorTbOk = grp.OnlineStorageTb >= o.MinGroupStorageTb - 0.05f;
                        bool floorIoOk = grp.OnlineStorageThroughputGbps >= o.MinGroupStorageIoGbps - 0.05f;
                        bool quotaOk = used.CommittedStorageTb + o.StartTotalStorageTb <= virtualSanCapTb + 0.05f &&
                                       used.CommittedStorageIoGbps + startAgg.StorageIoGbps <= grp.OnlineStorageThroughputGbps + 0.05f;
                        bool ok = grp.OnlineStorageCount > 0 && !used.IsSanFull && floorTbOk && floorIoOk && quotaOk;
                        string badge = ok ? "OK" : (used.IsSanFull ? "FULL" : "SHORT");
                        string actualTxt = grp.OnlineStorageCount <= 0
                            ? "No online Storage Server"
                            : used.IsSanFull
                                ? "100% SAN FULL — add SSDs or free space"
                                : (!quotaOk && used.RdStorageTb > 0.01f)
                                    ? $"{MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} ({MsrHardwareSpecs.FormatStorageTb(used.RdStorageTb)} R&D held)"
                                    : $"{MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} · {grp.OnlineStorageThroughputGbps:F1} GB/s";
                        AddCheck(ok, badge, "Floor: SAN & I/O",
                            $"{MsrHardwareSpecs.FormatStorageTb(Math.Max(o.MinGroupStorageTb, o.StartTotalStorageTb))} · {Math.Max(o.MinGroupStorageIoGbps, startAgg.StorageIoGbps):F1} GB/s",
                            actualTxt);
                    }
                    if (o.MaxGroupOvercommitRatio > 0)
                    {
                        bool ok = ovcCap <= o.MaxGroupOvercommitRatio;
                        AddCheck(ok, ok ? "OK" : "CAP", "Floor: Max vCPU Cap", $"<= {o.MaxGroupOvercommitRatio}:1", $"Group set to {ovcCap}:1");
                    }
                }
                else
                {
                    int maxVcpu = grp.OnlineCpuCores * ovcCap;
                    int freeVcpu = Math.Max(0, maxVcpu - used.CommittedCpuCores);
                    bool cpuOk = grp.OnlineComputeCount > 0 && (used.CommittedCpuCores + startAgg.CpuCores <= maxVcpu);
                    AddCheck(cpuOk, cpuOk ? "OK" : "SHORT", "vCPU Headroom",
                        $"{startAgg.CpuCores} vCPU",
                        grp.OnlineComputeCount > 0 ? $"{freeVcpu} free / {maxVcpu} vCPU ({ovcCap}:1)" : "No online Compute Server");

                    int freeRam = Math.Max(0, grp.OnlineRamGb - used.CommittedRamGb);
                    bool ramOk = used.CommittedRamGb + startAgg.RamGb <= grp.OnlineRamGb;
                    AddCheck(ramOk, ramOk ? "OK" : "SHORT", "ECC Memory (1:1)",
                        MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb),
                        $"{MsrHardwareSpecs.FormatCapacityGb(freeRam)} free / {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}");

                    if (startAgg.GpuCores > 0 || startAgg.GpuVramGb > 0)
                    {
                        int maxVgpu = grp.OnlineGpuCores * ovcCap;
                        int freeVgpu = Math.Max(0, maxVgpu - used.CommittedGpuCores);
                        int freeVram = Math.Max(0, grp.OnlineGpuVramGb - used.CommittedGpuVramGb);
                        bool gpuOk = grp.OnlineComputeCount > 0 &&
                                     used.CommittedGpuCores + startAgg.GpuCores <= maxVgpu &&
                                     used.CommittedGpuVramGb + startAgg.GpuVramGb <= grp.OnlineGpuVramGb;
                        AddCheck(gpuOk, gpuOk ? "OK" : "SHORT", "vGPU & VRAM",
                            $"{startAgg.GpuCores} vGPU · {startAgg.GpuVramGb} GB",
                            $"{freeVgpu}/{maxVgpu} vGPU ({ovcCap}:1) · {freeVram} GB free");
                    }

                    float sanThin = MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grp.GroupName);
                    float virtualSanCapTb = grp.OnlineStorageTb * sanThin;
                    float freeTb = Math.Max(0f, virtualSanCapTb - used.CommittedStorageTb);
                    float freeIo = Math.Max(0f, grp.OnlineStorageThroughputGbps - used.CommittedStorageIoGbps);
                    bool sanOk = grp.OnlineStorageCount > 0 &&
                                 !used.IsSanFull &&
                                 used.CommittedStorageTb + o.StartTotalStorageTb <= virtualSanCapTb + 0.05f &&
                                 used.CommittedStorageIoGbps + startAgg.StorageIoGbps <= grp.OnlineStorageThroughputGbps + 0.05f;
                    string thinTag = sanThin > 1.01f ? $" ({MsrHypervisorEngine.FormatSanThinRatioShort(sanThin)})" : string.Empty;
                    string sanAvailTxt = grp.OnlineStorageCount <= 0
                        ? "No online Storage Server"
                        : used.IsSanFull
                            ? "100% SAN FULL — add SSDs or free space"
                            : $"{MsrHardwareSpecs.FormatStorageTb(freeTb)} · {freeIo:F1} GB/s free{thinTag}";
                    AddCheck(sanOk, sanOk ? "OK" : (used.IsSanFull ? "FULL" : "SHORT"), "SAN Capacity & I/O",
                        $"{MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)} · {startAgg.StorageIoGbps:F1} GB/s",
                        sanAvailTxt);
                }
            }

            // 3. Shared Network Fabric Checks
            bool lanOk = snap.TotalLanMaxServers > 0 && !snap.LanCapacityShortfall;
            AddCheck(lanOk, lanOk ? "OK" : "SHORT", "LAN Switch Fabric",
                "Non-oversubscribed LAN",
                snap.TotalLanMaxServers > 0
                    ? $"{snap.ManagedServers} / {snap.TotalLanMaxServers} servers ({MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalLanFabricGbps)})"
                    : "Install a LAN Switch Module");

            float freeWan = Math.Max(0f, snap.TotalWanBandwidthGbps - netWanUsed);
            bool wanTierOk = o.MinWanTier <= 1 || snap.BestWanTier >= o.MinWanTier;
            bool wanBwOk = snap.TotalWanBandwidthGbps > 0.01f && (netWanUsed + startAgg.WanGbps <= snap.TotalWanBandwidthGbps + 0.05f);
            bool wanOk = wanTierOk && wanBwOk;
            string wanNeedStr = o.MinWanTier >= 2
                ? $"{startAgg.WanGbps:F1} Gbps · T{o.MinWanTier}+ (<={MsrHardwareSpecs.GetWan(o.MinWanTier).LatencyMs}ms)"
                : $"{startAgg.WanGbps:F1} Gbps WAN";
            string wanHaveStr = snap.TotalWanBandwidthGbps > 0.01f
                ? $"{freeWan:F1} / {snap.TotalWanBandwidthGbps:F1} Gbps free (T{snap.BestWanTier} · {snap.BestWanLatencyMs}ms)"
                : "No WAN Uplink installed";
            AddCheck(wanOk, wanOk ? "OK" : "SHORT", "WAN Uplink & Latency", wanNeedStr, wanHaveStr);

            // 4. Firewall Security Gate (when required)
            if (o.RequiresBlackBoxL2 || o.RequiresPinFirewall)
            {
                bool secOk = o.RequiresBlackBoxL2
                    ? snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox
                    : (snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline);
                string secNeed = o.RequiresBlackBoxL2 ? "PIN ON + Wireless OFF" : "Firewall PIN ON";
                string secBadge = secOk ? "OK" : "POLICY";
                string secHave;
                if (!snap.HasFirewall || !snap.PrimaryFirewallRackOnline)
                {
                    secHave = "No powered Firewall Module";
                }
                else if (o.RequiresBlackBoxL2 && snap.IsBridgedAirGapBroken)
                {
                    secBadge = "BRIDGED";
                    secHave = "Air-gap broken (bridged wireless/unsecured firewall)";
                }
                else
                {
                    secHave = $"PIN {(snap.HasPin ? "ON" : "OFF")} · Wireless {(snap.WirelessEnabled ? "ON" : "OFF")}";
                }
                AddCheck(secOk, secBadge, "Firewall Security", secNeed, secHave);
            }

            // 5. Final Strict Per-Host Bin-Packing Verification (100% parity with CanAcceptOffer)
            if (grp != null && !overallCanAccept && fCnt == 0 && !string.IsNullOrEmpty(overallRejectReason))
                AddCheck(false, "PACKING", "Single-Host Fit", "Each VM fits 1 server", overallRejectReason);

            passCount = pCnt;
            failCount = fCnt;
        }

        public static void DrawFullTable(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrContractOffer o,
            string targetGroupName,
            int targetVlanId,
            bool autoCreateIsoVlan,
            MsrVmAggregateSpec startAgg,
            bool overallCanAccept,
            string overallRejectReason,
            List<MsrChecklistRow> rowBuffer,
            string tableIdPrefix = "##OfferCompatTbl",
            Action onNavigatedAway = null)
        {
            if (snap == null) snap = ctx?.Snapshot;
            if (snap == null || o == null) return;

            MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(snap, targetGroupName);
            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            int ovcCap = grp != null ? MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName) : MsrHypervisorEngine.DefaultOvercommitRatio;

            string hdrRight = grp != null ? $"vs Cluster '{grp.GroupName}' ({ovcCap}:1)" : "Network Checks Only";
            MsrImGuiWidgets.BadgedSectionHeader(
                "LIVE COMPATIBILITY CHECKLIST",
                hdrRight,
                overallCanAccept ? "ALL PASS" : "BLOCKED",
                overallCanAccept ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn,
                "Live hardware, VLAN, security, exclusivity, and per-host placement checks against the target Cluster.",
                MsrImGuiStyle.TextPrimary);
            ImGui.Spacing();

            BuildRows(snap, o, targetGroupName, targetVlanId, autoCreateIsoVlan, startAgg, overallCanAccept, overallRejectReason, rowBuffer, out _, out _);

            MsrImGuiWidgets.StatusChecklistTable(
                $"{tableIdPrefix}_{o.OfferId}",
                rowBuffer,
                requirementHeader: "Requirement",
                neededHeader: "Needed",
                actualHeader: "Target Cluster / Network",
                widestBadgeHint: "BLOCKED");

            if (!overallCanAccept && grp != null && ctx != null)
            {
                bool secIssue = (o.RequiresBlackBoxL2 && snap.SecurityLevel != MsrSecurityLevel.HardenedBlackBox) ||
                                (o.RequiresPinFirewall && !(snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline));
                ImGui.Spacing();
                if (secIssue)
                {
                    if (MsrImGuiWidgets.Button($"Open Site Security in MSR-VE##JumpSec_{o.OfferId}", MsrImGuiStyle.TonePrimary))
                    {
                        onNavigatedAway?.Invoke();
                        ctx.OpenSiteSecurity(snap.ScopeId);
                    }
                }
                else
                {
                    if (MsrImGuiWidgets.Button($"Inspect Cluster '{grp.GroupName}'##JumpGrp_{o.OfferId}", MsrImGuiStyle.ToneDark))
                    {
                        onNavigatedAway?.Invoke();
                        ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
                    }
                }
            }
        }

        /// <summary>
        /// Compact pre-flight check strip for the Deploy Popup:
        /// renders a single calm pass summary when everything passes, or expands only failing checks
        /// with a 1-click contextual jump button when blocked.
        /// </summary>
        public static void DrawCompactPreflightStrip(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrContractOffer o,
            string targetGroupName,
            int targetVlanId,
            bool autoCreateIsoVlan,
            MsrVmAggregateSpec startAgg,
            bool overallCanAccept,
            string overallRejectReason,
            List<MsrChecklistRow> rowBuffer,
            List<MsrChecklistRow> failBuffer,
            Action onNavigatedAway = null)
        {
            if (snap == null || o == null) return;

            BuildRows(snap, o, targetGroupName, targetVlanId, autoCreateIsoVlan, startAgg, overallCanAccept, overallRejectReason, rowBuffer, out int passCount, out int failCount);

            if (failCount == 0 && overallCanAccept)
            {
                MsrImGuiWidgets.Badge($"PRE-FLIGHT {passCount}/{passCount} PASS", MsrImGuiStyle.StatusOk);
                ImGui.SameLine(0f, 8f);
                var names = new string[rowBuffer.Count];
                for (int i = 0; i < rowBuffer.Count; i++)
                    names[i] = $"{ShortenRequirement(rowBuffer[i].Requirement)} [OK]";
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, string.Join("  ·  ", names));
                return;
            }

            failBuffer.Clear();
            for (int i = 0; i < rowBuffer.Count; i++)
            {
                if (rowBuffer[i].BadgeColor != MsrImGuiStyle.StatusOk)
                    failBuffer.Add(rowBuffer[i]);
            }

            MsrImGuiWidgets.Badge($"PRE-FLIGHT BLOCKED ({failCount} FAIL)", MsrImGuiStyle.StatusErr);
            ImGui.SameLine(0f, 8f);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"{passCount} passed · resolve highlighted requirement(s) or pick another Cluster/Site:");

            MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(snap, targetGroupName);
            if (grp != null && ctx != null)
            {
                bool secIssue = (o.RequiresBlackBoxL2 && snap.SecurityLevel != MsrSecurityLevel.HardenedBlackBox) ||
                                (o.RequiresPinFirewall && !(snap.HasFirewall && snap.HasPin && snap.PrimaryFirewallRackOnline));
                string jumpLbl = secIssue
                    ? $"Open Site Security ->##PopJumpSec_{o.OfferId}"
                    : $"Inspect '{grp.GroupName}' ->##PopJumpGrp_{o.OfferId}";
                float jumpW = MsrImGuiWidgets.MeasureButtonWidth(jumpLbl);
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(jumpW, minGap: 8f);
                if (MsrImGuiWidgets.Button(jumpLbl, secIssue ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                {
                    onNavigatedAway?.Invoke();
                    if (secIssue) ctx.OpenSiteSecurity(snap.ScopeId);
                    else ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
                }
            }

            if (failBuffer.Count > 0)
            {
                ImGui.Spacing();
                MsrImGuiWidgets.StatusChecklistTable(
                    $"##DeployFailTbl_{o.OfferId}",
                    failBuffer,
                    requirementHeader: "Blocking Requirement",
                    neededHeader: "Needed",
                    actualHeader: "Target Cluster / Network",
                    widestBadgeHint: "BLOCKED");
            }
        }

        private static string ShortenRequirement(string req)
        {
            if (string.IsNullOrEmpty(req)) return string.Empty;
            if (req.StartsWith("Floor: ", StringComparison.Ordinal))
                return req.Substring(7);
            if (req == "VLAN Segment") return "VLAN";
            if (req == "vCPU Headroom") return "vCPU";
            if (req == "ECC Memory (1:1)") return "RAM";
            if (req == "vGPU & VRAM") return "GPU";
            if (req == "SAN Capacity & I/O") return "SAN";
            if (req == "LAN Switch Fabric") return "LAN";
            if (req == "WAN Uplink & Latency") return "WAN";
            if (req == "Firewall Security") return "Security";
            return req;
        }

        public static int CountActiveContractsInGroup(MsrNetworkSnapshot snap, string groupName)
        {
            List<MsrActiveContract> list = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            int count = 0;
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                bool inGrp = string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating && string.Equals(c.MigratingToGroup, groupName, StringComparison.OrdinalIgnoreCase);
                if (inGrp || migIn) count++;
            }
            return count;
        }
    }
}
