using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Overview Right Column (~42% width): Server Groups At-a-Glance (clickable utilization cards),
    /// Active R&amp;D Pipeline summary card, and Network Fabric &amp; Security Posture checklist.
    /// </summary>
    internal sealed class MsrOverviewSidebarView
    {
        private readonly List<MsrChecklistRow> _postureRows = new List<MsrChecklistRow>(4);

        public void Draw(MsrConsoleContext ctx, MsrNetworkLiveSummary live)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            // =================================================================
            // 1. SERVER GROUPS AT-A-GLANCE
            // =================================================================
            DrawGroupsCardSection(ctx, snap);
            ImGui.Spacing();

            // =================================================================
            // 2. ACTIVE RESEARCH PIPELINE
            // =================================================================
            DrawResearchSection(ctx);
            ImGui.Spacing();

            // =================================================================
            // 3. NETWORK FABRIC & SECURITY POSTURE
            // =================================================================
            DrawFabricAndSecuritySection(ctx, snap, live);
        }

        private static void DrawGroupsCardSection(MsrConsoleContext ctx, MsrNetworkSnapshot snap)
        {
            MsrImGuiWidgets.BadgedSectionHeader(
                $"SERVER GROUPS ({snap.Groups.Count})",
                "Click any cluster to inspect",
                snap.Groups.Count > 0 ? $"{snap.Groups.Count} ACTIVE" : "NONE",
                snap.Groups.Count > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted,
                null,
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            if (snap.Groups.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "OvNoGroupsBox",
                    "No MSR-VE Clusters configured",
                    "Pool your Compute and Storage Servers into MSR-VE clusters to host Client Contracts and enable HA failover.",
                    MsrImGuiStyle.TextSecondary,
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Create First Cluster##OvCreateGrp", MsrImGuiStyle.ToneOrange))
                            ctx.SwitchTab(MsrConsoleTabId.MsrVe);
                    });
                return;
            }

            for (int i = 0; i < snap.Groups.Count; i++)
            {
                MsrGroupSnapshot grp = snap.Groups[i];
                if (MsrGroupSummaryCard.Draw(snap, grp, $"ov_grp_{i}", selected: false, showPeakPercentInSubtitle: true))
                    ctx.OpenGroup(grp.GroupName);
            }

            if (snap.UnassignedGroup.MemberCount > 0)
            {
                ImGui.Spacing();
                if (MsrImGuiWidgets.Button($"Assign {snap.UnassignedGroup.MemberCount} Unassigned Server(s) ->##OvUnassignJump", MsrImGuiStyle.ToneDark))
                    ctx.OpenGroup(string.Empty);
            }
        }

        private static void DrawResearchSection(MsrConsoleContext ctx)
        {
            var activeList = MsrResearchEngine.FillActiveNodes();
            MsrResearchNode primary = activeList.Count > 0 ? activeList[0] : null;
            int totalNodes = MsrResearchEngine.Nodes.Length;
            int unlocked = MsrResearchEngine.CountUnlockedNodes();
            int verifying = MsrResearchEngine.CountVerifyingNodes();
            float speedMult = MsrConfig.ResearchSpeedMultiplier;
            float worldRpPerSec = MsrResearchEngine.TotalWorldRpPerSec * speedMult;

            bool anyStalled = MsrResearchEngine.AnyActiveStorageStalled();
            string statusText = primary != null
                ? (anyStalled ? "SAN FULL" : MsrResearchEngine.GetPhaseLabel(primary.Phase))
                : (verifying > 0 ? $"LAB {verifying}" : "IDLE");
            Vector4 statusCol = primary != null
                ? (anyStalled ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange)
                : (verifying > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted);

            MsrImGuiWidgets.BadgedSectionHeader(
                "RESEARCH PIPELINE",
                $"{unlocked} / {totalNodes} Unlocked · {worldRpPerSec:F1} RP/s",
                statusText,
                statusCol,
                null,
                MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            if (activeList.Count > 0)
            {
                Vector4 accent = anyStalled ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange;
                MsrImGuiWidgets.FramedCard(
                    "OvRdActiveCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.Border,
                    accent,
                    4f,
                    padR =>
                    {
                        for (int ai = 0; ai < activeList.Count; ai++)
                        {
                            MsrResearchNode active = activeList[ai];
                            if (ai > 0) ImGui.Spacing();

                            if (ai == 0)
                            {
                                const string btnLbl = "Research ->##OvRdJump";
                                float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f;
                                MsrImGuiWidgets.TextEllipsis(
                                    MsrImGuiStyle.TextPrimary,
                                    activeList.Count > 1 ? $"[Slot {ai + 1}] {active.Title}" : active.Title,
                                    Mathf.Max(100f, ImGui.GetContentRegionAvail().x - btnW - padR - 10f));
                                ImGui.SameLine();
                                MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 6f);
                                if (MsrImGuiWidgets.Button(btnLbl, MsrImGuiStyle.TonePrimary))
                                    ctx.OpenResearch();
                            }
                            else
                            {
                                MsrImGuiWidgets.TextEllipsis(
                                    MsrImGuiStyle.TextPrimary,
                                    $"[Slot {ai + 1}] {active.Title}",
                                    Mathf.Max(100f, ImGui.GetContentRegionAvail().x - padR - 10f));
                            }

                            ImGui.Spacing();
                            float nodeRp = (active.LiveRpPerSec > 0.001f ? active.LiveRpPerSec : MsrResearchEngine.TotalWorldRpPerSec) * speedMult;
                            MsrResearchProgressView.DrawNodePhaseBar(active, nodeRp, speedMult, compact: true);
                        }
                    });
            }
            else
            {
                MsrImGuiWidgets.FramedCard(
                    "OvRdIdleCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.BorderSubtle,
                    verifying > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted,
                    4f,
                    padR =>
                    {
                        string btnLbl = unlocked >= totalNodes ? "View Tree ->##OvRdJump" : "Start Project ->##OvRdJump";
                        float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + 4f;
                        string techStr = $"Sil T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Silicon)} · Chs T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Chassis)} · SAN T{MsrResearchEngine.GetHighestUnlockedStorageTier()} · Net T{MsrResearchEngine.GetHighestUnlockedNetworkTier()}";
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextSecondary,
                            verifying > 0 ? $"{verifying} project(s) verifying at Orbital Lab · {techStr}" : techStr,
                            Mathf.Max(100f, ImGui.GetContentRegionAvail().x - btnW - padR - 10f));
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(btnW + padR, minGap: 6f);
                        if (MsrImGuiWidgets.Button(btnLbl, MsrImGuiStyle.ToneDark))
                            ctx.OpenResearch();
                    });
            }
        }

        private void DrawFabricAndSecuritySection(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrNetworkLiveSummary live)
        {
            MsrImGuiWidgets.BadgedSectionHeader(
                "NETWORK & SECURITY POSTURE",
                "Shared Data Cable fabric",
                MsrHardwareSpecs.FormatSecurityLevelShort(snap.SecurityLevel),
                snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                    : snap.HasFirewall ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusWarn,
                null,
                MsrImGuiStyle.UnitNetwork);
            ImGui.Spacing();

            _postureRows.Clear();

            bool lanOk = snap.TotalLanMaxServers > 0 && !snap.LanCapacityShortfall;
            _postureRows.Add(MsrChecklistRow.Create(
                lanOk,
                lanOk ? "OK" : (snap.LanCapacityShortfall ? "OVER" : "NONE"),
                "LAN Switch",
                $"{snap.ManagedServers} / {snap.TotalLanMaxServers} Srv",
                snap.TotalLanMaxServers > 0
                    ? $"{live.LiveLanGbps:F1} / {MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalLanFabricGbps)}"
                    : "Install LAN Module",
                MsrImGuiStyle.StatusErr));

            bool wanOk = snap.TotalWanBandwidthGbps > 0.01f;
            _postureRows.Add(MsrChecklistRow.Create(
                wanOk,
                wanOk ? $"T{snap.BestWanTier}" : "NONE",
                "WAN Uplink",
                wanOk ? $"{live.LiveWanGbps:F1} / {snap.TotalWanBandwidthGbps:F1} Gbps" : "0 Gbps",
                wanOk ? $"{snap.BestWanLatencyMs}ms · Res {live.UsedWanGbps:F1} Gbps" : "Install WAN Module"));

            bool fwOk = snap.HasFirewall && snap.PrimaryFirewallRackOnline;
            string fwBadge = snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? "BLACKBOX"
                           : snap.IsBridgedAirGapBroken ? "BRIDGED"
                           : (fwOk && snap.HasPin) ? "PIN ON"
                           : fwOk ? "OPEN"
                           : "NONE";
            Vector4 fwCol = snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                          : snap.IsBridgedAirGapBroken ? MsrImGuiStyle.StatusWarn
                          : (fwOk && snap.HasPin) ? MsrImGuiStyle.AccentCyan
                          : MsrImGuiStyle.StatusWarn;
            _postureRows.Add(new MsrChecklistRow(
                fwBadge,
                fwCol,
                "Firewall",
                fwOk ? snap.SecurityNetworkId : "Air-Gapped",
                snap.IsBridgedAirGapBroken
                    ? "Air-gap broken (bridged FW)"
                    : fwOk ? $"PIN {(snap.HasPin ? "ON" : "OFF")} · WiFi {(snap.WirelessEnabled ? "ON" : "OFF")}" : "No Firewall Module",
                fwCol));

            MsrImGuiWidgets.StatusChecklistTable(
                "##OvPostureTbl",
                _postureRows,
                requirementHeader: "Subsystem",
                neededHeader: "State",
                actualHeader: "Details",
                widestBadgeHint: "BLACKBOX");

            ImGui.Spacing();
            if (MsrImGuiWidgets.Button("Security Settings##OvJumpSec", MsrImGuiStyle.ToneDark))
                ctx.OpenSecurity();
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Monitoring##OvJumpWk", MsrImGuiStyle.ToneDark))
                ctx.OpenMonitoring(MsrMonitoringSubTab.AllVms);
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Contracts##OvJumpCon", MsrImGuiStyle.TonePrimary))
                ctx.OpenContracts(MsrContractsSubTab.Active);
        }
    }
}
