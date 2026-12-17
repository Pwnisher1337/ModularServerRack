using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Datacenter Root inspector inside Tab 3 (MSR-VE): multi-site overview KPIs, federated
    /// Sites &amp; Tunnels matrix, HA Quorum coverage summary, and quick tunnel pairing trigger.
    /// </summary>
    internal sealed class MsrVeDatacenterView
    {
        private const int ConfirmUnlinkId = 1;
        private MsrInlineConfirmState _confirm;
        private long _pendingUnlinkFwA;
        private long _pendingUnlinkFwB;

        public void ClearConfirmations()
        {
            _confirm.Clear();
            _pendingUnlinkFwA = 0L;
            _pendingUnlinkFwB = 0L;
        }

        public bool TryHandleEscape()
        {
            if (!_confirm.IsActive) return false;
            ClearConfirmations();
            return true;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot localSnap = ctx.Snapshot;
            if (localSnap == null) return;
            _confirm.TickExpiry();

            int totalSites = 1 + ctx.LinkedSites.Count;
            int totalClusters = localSnap.Groups.Count;
            int quorumClusters = 0;
            int threePlusClusters = 0;
            for (int g = 0; g < localSnap.Groups.Count; g++)
            {
                if (localSnap.Groups[g].TotalRegisteredComputeHosts >= 3)
                {
                    threePlusClusters++;
                    if (localSnap.Groups[g].HasQuorum) quorumClusters++;
                }
            }

            int upTunnels = 0;
            int l2Tunnels = 0;
            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                if (ls == null) continue;
                if (ls.IsUp)
                {
                    upTunnels++;
                    if (ls.TunnelStatus == MsrTunnelStatus.UpHardenedL2) l2Tunnels++;
                }
                if (ls.IsUp && ls.Snapshot != null)
                {
                    totalClusters += ls.Snapshot.Groups.Count;
                    for (int g = 0; g < ls.Snapshot.Groups.Count; g++)
                    {
                        if (ls.Snapshot.Groups[g].TotalRegisteredComputeHosts >= 3)
                        {
                            threePlusClusters++;
                            if (ls.Snapshot.Groups[g].HasQuorum) quorumClusters++;
                        }
                    }
                }
            }

            MsrImGuiWidgets.BadgedSectionHeader(
                "MSR-VE FEDERATED DATACENTER OVERVIEW",
                "Logically federated sites over Firewall-to-Firewall encrypted WAN tunnels",
                ctx.LinkedSites.Count > 0 ? $"{upTunnels}/{ctx.LinkedSites.Count} TUNNELS UP" : "SINGLE SITE",
                ctx.LinkedSites.Count > 0 ? (upTunnels == ctx.LinkedSites.Count ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn) : MsrImGuiStyle.AccentCyan,
                null,
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            string quorumVal = threePlusClusters > 0 ? $"{quorumClusters} / {threePlusClusters}" : "0 (3+ Hosts)";
            string quorumSub = threePlusClusters > 0 ? "3+ node auto-failover clusters" : "Need 3+ Compute hosts per cluster for HA";
            Vector4 quorumCol = threePlusClusters == 0 ? MsrImGuiStyle.TextMuted
                              : quorumClusters == threePlusClusters ? MsrImGuiStyle.StatusOk
                              : MsrImGuiStyle.StatusWarn;

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("FEDERATED SITES", totalSites.ToString(),
                    ctx.LinkedSites.Count == 0 ? "Local control plane only" : $"1 Local + {ctx.LinkedSites.Count} Tunneled",
                    MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("MSR-VE CLUSTERS", totalClusters.ToString(),
                    totalClusters > 0 ? "Compute + SAN pools" : "Create starter cluster",
                    totalClusters > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.StatusWarn),
                new MsrKpiItem("HA QUORUM COVERAGE", quorumVal, quorumSub, quorumCol),
                new MsrKpiItem("ACTIVE TUNNELS", ctx.LinkedSites.Count > 0 ? $"{upTunnels} / {ctx.LinkedSites.Count}" : "None",
                    l2Tunnels > 0 ? $"{l2Tunnels} L2 Hardened enclave(s)" : "Pair remote wing Firewall in SDN",
                    upTunnels > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted));

            ImGui.Spacing();
            DrawSitesMatrixTable(ctx, localSnap, ref feedback);
            ImGui.Spacing();

            string tunBtnLbl = ctx.LinkedSites.Count > 0
                ? "Manage & Pair Site Tunnels ->##DcPairTun"
                : "+ Pair Remote Site Tunnel ->##DcPairTun";
            if (MsrImGuiWidgets.Button(tunBtnLbl, MsrImGuiStyle.ToneOrange))
                ctx.OpenSiteSecurity(localSnap.ScopeId, focusTunnels: true);

            ImGui.Spacing();
            ImGui.Spacing();
            DrawClusterDirectorySection(ctx, localSnap, totalClusters);
        }

        private void DrawSitesMatrixTable(MsrConsoleContext ctx, MsrNetworkSnapshot localSnap, ref MsrTimedBanner feedback)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            bool hasTunnels = ctx.LinkedSites.Count > 0;
            float roleW = Mathf.Max(78f, MsrImGuiWidgets.MeasureBadgeWidth("TUNNEL") + 4f);
            float secW = Mathf.Max(110f, MsrImGuiWidgets.MeasureBadgeWidth("L2 HARDENED") + 4f);
            float cntW = Mathf.Max(74f, ImGui.CalcTextSize("99 R / 99 C").x + 6f);
            float inspW = MsrImGuiWidgets.MeasureChipButtonWidth("Inspect");
            float sdnW = MsrImGuiWidgets.MeasureChipButtonWidth("SDN");
            float confW = MsrImGuiWidgets.MeasureChipButtonWidth("Confirm?") + MsrImGuiWidgets.MeasureChipButtonWidth("Keep") + 6f;
            float actW = hasTunnels
                ? (inspW + sdnW + confW + 18f)
                : (inspW + sdnW + 12f);

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##MsrVeDcSitesTbl", 7, flags))
            {
                ImGui.TableSetupColumn("Site Name", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                ImGui.TableSetupColumn("Role", ImGuiTableColumnFlags.WidthFixed, roleW);
                ImGui.TableSetupColumn("Security", ImGuiTableColumnFlags.WidthFixed, secW);
                ImGui.TableSetupColumn("Racks / Clst", ImGuiTableColumnFlags.WidthFixed, cntW);
                ImGui.TableSetupColumn("Compute & SAN", ImGuiTableColumnFlags.WidthStretch, 1.1f);
                ImGui.TableSetupColumn("WAN / Tunnel Health", ImGuiTableColumnFlags.WidthStretch, 1.1f);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
                DrawSiteRow(ctx, localSnap, localSnap, isLocal: true, linked: null, rH, ref feedback);
                for (int s = 0; s < ctx.LinkedSites.Count; s++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                    if (ls != null)
                        DrawSiteRow(ctx, localSnap, ls.Snapshot, isLocal: false, linked: ls, rH, ref feedback);
                }

                ImGui.EndTable();
            }
        }

        private void DrawSiteRow(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot localSnap,
            MsrNetworkSnapshot snap,
            bool isLocal,
            MsrLinkedSiteSnapshot linked,
            float rowH,
            ref MsrTimedBanner feedback)
        {
            long rowId = snap != null ? snap.ScopeId : (linked?.Tunnel?.FirewallBRefId ?? 0L);
            ImGui.PushID($"dcsite_{rowId}_{isLocal}");
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

            ImGui.TableSetColumnIndex(0);
            string siteName = snap != null
                ? MsrVeExplorerTreeView.FormatSiteDisplayName(snap, isLocal ? "NET-01" : "Remote Net")
                : (linked?.SiteName ?? "Remote Net");
            MsrImGuiWidgets.TextEllipsis(isLocal ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary, siteName);
            if (snap != null && snap.CableNetworkId > 0L && ImGui.IsItemHovered())
            {
                string defCode = snap.SiteNumber > 0 ? $" · Auto ID: {MsrSiteNetworkConfig.FormatDefaultNetworkCode(snap.SiteNumber)}" : string.Empty;
                MsrImGuiWidgets.SetHoverHint($"Stationeers Cable Wire #{snap.CableNetworkId}{defCode}", MsrHintTone.Info, "NET");
            }

            ImGui.TableSetColumnIndex(1);
            MsrImGuiWidgets.Badge(isLocal ? "LOCAL" : "TUNNEL", isLocal ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.AccentCyan);

            ImGui.TableSetColumnIndex(2);
            if (snap == null)
            {
                MsrImGuiWidgets.Badge("OFFLINE", MsrImGuiStyle.StatusErr);
            }
            else if (snap.SdnDiagnostics.HasBridgedFault)
            {
                MsrImGuiWidgets.Badge("BRIDGED!", MsrImGuiStyle.StatusErr);
            }
            else if (snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox)
            {
                MsrImGuiWidgets.Badge("L2 HARDENED", MsrImGuiStyle.StatusOk);
            }
            else if (snap.HasPin)
            {
                MsrImGuiWidgets.Badge("L1 PIN", MsrImGuiStyle.AccentCyan);
            }
            else
            {
                MsrImGuiWidgets.Badge("OPEN", MsrImGuiStyle.StatusWarn);
            }

            ImGui.TableSetColumnIndex(3);
            if (snap != null)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{snap.OnlineRacks}/{snap.TotalRacks} R · {snap.Groups.Count} C");
            else
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "—");

            ImGui.TableSetColumnIndex(4);
            if (snap != null)
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{snap.TotalCpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(snap.TotalRamGb)} · {MsrHardwareSpecs.FormatStorageTb(snap.TotalStorageTb)}");
            else
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Remote site unreachable");

            ImGui.TableSetColumnIndex(5);
            if (isLocal && snap != null)
            {
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                    snap.TotalWanBandwidthGbps > 0.01f
                        ? $"WAN {MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalWanBandwidthGbps)} · Primary Control Plane"
                        : "No WAN Uplink");
            }
            else if (linked != null)
            {
                Vector4 tunCol = linked.IsUp
                    ? (linked.TunnelStatus == MsrTunnelStatus.UpHardenedL2 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan)
                    : MsrImGuiStyle.StatusErr;
                MsrImGuiWidgets.TextEllipsis(tunCol, linked.TunnelReason);
            }

            ImGui.TableSetColumnIndex(6);
            if (snap != null)
            {
                if (MsrImGuiWidgets.ChipButton("##dcsp_ins", "Inspect", MsrImGuiStyle.AccentCyan))
                {
                    ctx.MsrVeSelection = new MsrVeTreeSelection
                    {
                        Kind = MsrVeNodeKind.SiteRoot,
                        SiteScopeId = snap.ScopeId,
                        ClusterName = string.Empty
                    };
                }
                ImGui.SameLine(0f, 4f);
                if (MsrImGuiWidgets.ChipButton("##dcsp_sdn", "SDN", MsrImGuiStyle.TextSecondary))
                    ctx.OpenSiteNetwork(snap.ScopeId, isLocal ? MsrSiteNetworkSubTab.MultiSiteTunnels : MsrSiteNetworkSubTab.VlansAndTraffic);
            }
            else
            {
                if (MsrImGuiWidgets.ChipButton("##dcsp_tun", "Tunnels", MsrImGuiStyle.TextSecondary))
                    ctx.OpenSiteSecurity(localSnap.ScopeId, focusTunnels: true);
            }

            if (!isLocal && !ctx.ViewOnly && linked?.Tunnel != null)
            {
                ImGui.SameLine(0f, 4f);
                bool confirming = _confirm.IsPending(ConfirmUnlinkId) &&
                                  _pendingUnlinkFwA == linked.Tunnel.FirewallARefId &&
                                  _pendingUnlinkFwB == linked.Tunnel.FirewallBRefId;
                if (confirming)
                {
                    if (MsrImGuiWidgets.ChipButton("##dcsp_conf", "Confirm?", MsrImGuiStyle.StatusErr))
                    {
                        if (!ctx.GuardPreviewMutation($"Unlink tunnel {linked.SiteName}"))
                        {
                            MsrRack12U localAnchor = ctx.GetAnchorRackForSnapshot(localSnap);
                            ctx.Motherboard.SendUnlinkSiteTunnel(localAnchor, linked.Tunnel.FirewallARefId, linked.Tunnel.FirewallBRefId);
                            ClearConfirmations();
                            feedback.Show($"Unlinked tunnel with '{linked.SiteName}'.", 4.0f, MsrImGuiStyle.StatusWarn);
                            ctx.RequestRefresh();
                        }
                        else
                        {
                            ClearConfirmations();
                        }
                    }
                    ImGui.SameLine(0f, 4f);
                    if (MsrImGuiWidgets.ChipButton("##dcsp_keep", "Keep", MsrImGuiStyle.TextSecondary))
                        ClearConfirmations();
                }
                else
                {
                    if (MsrImGuiWidgets.ChipButton("##dcsp_unl", "Unlink", MsrImGuiStyle.StatusErr))
                    {
                        _pendingUnlinkFwA = linked.Tunnel.FirewallARefId;
                        _pendingUnlinkFwB = linked.Tunnel.FirewallBRefId;
                        _confirm.Arm(ConfirmUnlinkId, 6f);
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Remove the encrypted WAN tunnel to '{linked.SiteName}'.", MsrHintTone.Warn, "TUNNEL");
                }
            }

            ImGui.PopID();
        }

        private static void DrawClusterDirectorySection(MsrConsoleContext ctx, MsrNetworkSnapshot localSnap, int totalClusters)
        {
            MsrImGuiWidgets.BadgedSectionHeader(
                $"MSR-VE CLUSTER DIRECTORY ({totalClusters})",
                "Click any cluster to inspect nodes, SAN storage, DRS policy, and hosted workloads",
                totalClusters > 0 ? $"{totalClusters} ACTIVE" : "NONE",
                totalClusters > 0 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                null,
                MsrImGuiStyle.TextPrimary);
            ImGui.Spacing();

            if (totalClusters == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "DcNoClustersInfo",
                    "No MSR-VE Clusters defined yet",
                    "Use the '+ Cluster' bar in the left MSR-VE Explorer to create your first cluster, then assign Compute and Storage servers to it.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "SETUP");
                return;
            }

            bool multiSite = ctx.LinkedSites.Count > 0;
            ImGuiStylePtr st = ImGui.GetStyle();
            float haW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("HA QUORUM") + st.CellPadding.x * 2f + 4f);
            float nodeW = Mathf.Max(78f, ImGui.CalcTextSize("99/99 · 9M").x + st.CellPadding.x * 2f + 4f);
            float drsW = Mathf.Max(74f, ImGui.CalcTextSize("Auto-DRS").x + st.CellPadding.x * 2f + 6f);
            float wkW = Mathf.Max(102f, ImGui.CalcTextSize("99 Con · 99 VM").x + st.CellPadding.x * 2f + 4f);
            float actW = MsrImGuiWidgets.MeasureButtonWidth("Inspect") + st.CellPadding.x * 2f + 10f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            int finalCols = multiSite ? 9 : 8;
            if (ImGui.BeginTable("##MsrVeDcClustersTbl", finalCols, flags))
            {
                if (multiSite)
                    ImGui.TableSetupColumn("Site", ImGuiTableColumnFlags.WidthStretch, 0.78f);
                ImGui.TableSetupColumn("Cluster", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("HA / Mode", ImGuiTableColumnFlags.WidthFixed, haW);
                ImGui.TableSetupColumn("Nodes", ImGuiTableColumnFlags.WidthFixed, nodeW);
                ImGui.TableSetupColumn("Compute & RAM", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                ImGui.TableSetupColumn("SAN Storage", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                ImGui.TableSetupColumn("Policy", ImGuiTableColumnFlags.WidthFixed, drsW);
                ImGui.TableSetupColumn("Workloads", ImGuiTableColumnFlags.WidthFixed, wkW);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                DrawSiteClustersRows(ctx, localSnap, multiSite, rH);
                for (int s = 0; s < ctx.LinkedSites.Count; s++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                    if (ls != null && ls.IsUp && ls.Snapshot != null)
                        DrawSiteClustersRows(ctx, ls.Snapshot, multiSite, rH);
                }

                ImGui.EndTable();
            }
        }

        private static void DrawSiteClustersRows(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            bool multiSite,
            float rowH)
        {
            if (snap == null) return;
            string siteName = MsrVeExplorerTreeView.FormatSiteDisplayName(snap);
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                MsrGroupSnapshot grp = snap.Groups[i];
                MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);

                bool isFault = grp.IsSplitQuorumFault || grp.HasOverheatMember || alloc.IsSanFull;
                bool isWarn = grp.HasOfflineMember || grp.HasSingleRackQuorumRisk || alloc.IsSanHigh;
                Vector4 haCol = isFault ? MsrImGuiStyle.StatusErr
                              : isWarn ? MsrImGuiStyle.StatusWarn
                              : grp.HasQuorum ? MsrImGuiStyle.StatusOk
                              : MsrImGuiStyle.TextSecondary;
                string haTxt = grp.IsSplitQuorumFault ? "SPLIT HA"
                             : grp.HasOverheatMember ? "OVERHEAT"
                             : alloc.IsSanFull ? "SAN FULL"
                             : grp.HasQuorum ? "HA QUORUM"
                             : grp.TotalRegisteredComputeHosts == 2 ? "2-NODE"
                             : $"{grp.TotalRegisteredComputeHosts} HOST";

                ImGui.PushID($"dccl_{snap.ScopeId}_{grp.GroupName}");
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                int c = 0;
                if (multiSite)
                {
                    ImGui.TableSetColumnIndex(c++);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, siteName);
                }

                ImGui.TableSetColumnIndex(c++);
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, grp.GroupName);

                ImGui.TableSetColumnIndex(c++);
                MsrImGuiWidgets.Badge(haTxt, haCol);

                ImGui.TableSetColumnIndex(c++);
                string nodeStr = grp.PlannedMaintComputeHosts > 0
                    ? $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts} · {grp.PlannedMaintComputeHosts}M"
                    : $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts}";
                MsrImGuiWidgets.TextColored(grp.PlannedMaintComputeHosts > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextPrimary, nodeStr);

                ImGui.TableSetColumnIndex(c++);
                string gpuPart = grp.OnlineGpuCores > 0 ? $" · {grp.OnlineGpuCores} GPU" : string.Empty;
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                    $"{grp.OnlineCpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}{gpuPart}");

                ImGui.TableSetColumnIndex(c++);
                Vector4 sanCol = alloc.IsSanFull ? MsrImGuiStyle.StatusErr
                               : alloc.IsSanHigh ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.TextSecondary;
                string sanStr = grp.OnlineStorageTb > 0.01f
                    ? $"{MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}"
                    : "No SAN";
                MsrImGuiWidgets.TextEllipsis(sanCol, sanStr);

                ImGui.TableSetColumnIndex(c++);
                string polStr = grp.Role == MsrClusterRole.ResearchLab ? "R&D Lab"
                              : grp.DrsMode == MsrClusterDrsMode.AutoLatencyAware ? "Auto-DRS"
                              : "Manual";
                MsrImGuiWidgets.TextColored(
                    grp.Role == MsrClusterRole.ResearchLab ? MsrImGuiStyle.AccentCyan
                    : grp.DrsMode == MsrClusterDrsMode.AutoLatencyAware ? MsrImGuiStyle.StatusOk
                    : MsrImGuiStyle.TextSecondary,
                    polStr);

                ImGui.TableSetColumnIndex(c++);
                bool isLab = grp.Role == MsrClusterRole.ResearchLab;
                int totalVms = alloc.TotalVmCount + alloc.RdVmCount;
                string wkStr = alloc.ActiveContractCount > 0
                    ? $"{alloc.ActiveContractCount} Con · {totalVms} VM"
                    : isLab
                        ? (alloc.RdVmCount > 0 ? $"R&D LAB · {alloc.RdVmCount} VM" : "R&D LAB (Idle)")
                        : "Idle";
                Vector4 wkCol = alloc.ActiveContractCount > 0 ? MsrImGuiStyle.AccentOrange
                              : isLab ? MsrImGuiStyle.AccentCyan
                              : MsrImGuiStyle.TextMuted;
                MsrImGuiWidgets.TextColored(wkCol, wkStr);

                ImGui.TableSetColumnIndex(c);
                if (MsrImGuiWidgets.Button($"Inspect##dccl_ins_{i}", MsrImGuiStyle.TonePrimary))
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);

                ImGui.PopID();
            }
        }
    }
}
