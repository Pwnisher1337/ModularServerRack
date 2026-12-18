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
        private readonly MsrTableColumn[] _siteCols = new MsrTableColumn[7];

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

            // Secondary action: a quiet button (orange is reserved for selection / primary)
            string tunBtnLbl = ctx.LinkedSites.Count > 0
                ? "Manage site tunnels ->##DcPairTun"
                : "+ Pair a remote site ->##DcPairTun";
            if (MsrImGuiWidgets.Button(tunBtnLbl, MsrImGuiStyle.ToneDark))
                ctx.OpenSiteSecurity(localSnap.ScopeId, focusTunnels: true);

            ImGui.Spacing();
            ImGui.Spacing();
            DrawClusterDirectorySection(ctx, localSnap, totalClusters);
        }

        private void DrawSitesMatrixTable(MsrConsoleContext ctx, MsrNetworkSnapshot localSnap, ref MsrTimedBanner feedback)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            bool hasTunnels = ctx.LinkedSites.Count > 0;
            float roleW = MsrKit.MeasureTag("Tunnel") + st.CellPadding.x * 2f + 4f;
            float secW = MsrKit.MeasureCellStatus("L2 HARDENED") + st.CellPadding.x * 2f + 4f;
            float cntW = Mathf.Max(74f, ImGui.CalcTextSize("99 R / 99 C").x + 6f);
            float actW = (hasTunnels
                ? MsrKit.MeasureRowActionsWidth("SDN", "Confirm?", "Keep")
                : MsrKit.MeasureRowActionsWidth("SDN")) + st.CellPadding.x * 2f + 6f;

            _siteCols[0] = MsrTableColumn.Stretch("Site", 1.15f);
            _siteCols[1] = MsrTableColumn.Fixed("Role", roleW);
            _siteCols[2] = MsrTableColumn.Status(secW, "Security");
            _siteCols[3] = MsrTableColumn.Fixed("Racks / Clst", cntW);
            _siteCols[4] = MsrTableColumn.Stretch("Compute & SAN", 1.1f);
            _siteCols[5] = MsrTableColumn.Stretch("WAN / Tunnel", 1.15f);
            _siteCols[6] = MsrTableColumn.Actions(actW, "##actions");

            if (MsrKit.BeginDataTable("##MsrVeDcSitesTbl", _siteCols))
            {
                DrawSiteRow(ctx, localSnap, localSnap, isLocal: true, linked: null, ref feedback);
                for (int s = 0; s < ctx.LinkedSites.Count; s++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                    if (ls != null)
                        DrawSiteRow(ctx, localSnap, ls.Snapshot, isLocal: false, linked: ls, ref feedback);
                }

                MsrKit.EndDataTable();
            }
        }

        private void DrawSiteRow(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot localSnap,
            MsrNetworkSnapshot snap,
            bool isLocal,
            MsrLinkedSiteSnapshot linked,
            ref MsrTimedBanner feedback)
        {
            long rowId = snap != null ? snap.ScopeId : (linked?.Tunnel?.FirewallBRefId ?? 0L);
            MsrKit.DataRow($"dcsite_{rowId}_{isLocal}");

            string siteName = snap != null
                ? MsrVeExplorerTreeView.FormatSiteDisplayName(snap, isLocal ? "NET-01" : "Remote Net")
                : (linked?.SiteName ?? "Remote Net");
            if (snap != null)
            {
                string defCode = snap.SiteNumber > 0 ? $" · Auto ID: {MsrSiteNetworkConfig.FormatDefaultNetworkCode(snap.SiteNumber)}" : string.Empty;
                if (MsrKit.CellLinkCol(siteName, MsrImGuiStyle.TextPrimary, $"{siteName}: click to inspect · Cable Wire #{snap.CableNetworkId}{defCode}", "SITE"))
                    ctx.MsrVeSelection = new MsrVeTreeSelection { Kind = MsrVeNodeKind.SiteRoot, SiteScopeId = snap.ScopeId, ClusterName = string.Empty };
            }
            else
            {
                MsrKit.CellMuted(siteName);
            }

            MsrKit.CellTagCol(
                isLocal ? "Local" : "Tunnel",
                isLocal ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.AccentCyan,
                isLocal ? "This console's own site (primary control plane)." : "Remote site reached over an encrypted firewall tunnel.");

            if (snap == null)
                MsrKit.CellStatusCol("OFFLINE", MsrTone.Danger);
            else if (snap.SdnDiagnostics.HasBridgedFault)
                MsrKit.CellStatusCol("BRIDGED", MsrTone.Danger, "Two networks are bridged: fix the SDN fault in Network & SDN.");
            else if (snap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox)
                MsrKit.CellStatusCol("L2 HARDENED", MsrImGuiStyle.StatusOk);
            else if (snap.HasPin)
                MsrKit.CellStatusCol("L1 PIN", MsrImGuiStyle.StatusOk);
            else
                MsrKit.CellStatusCol("OPEN", MsrTone.Warn, "No PIN or firewall hardening on this site.");

            if (snap != null)
                MsrKit.CellText($"{snap.OnlineRacks}/{snap.TotalRacks} R · {snap.Groups.Count} C", MsrImGuiStyle.TextSecondary);
            else
                MsrKit.CellMuted("—");

            if (snap != null)
                MsrKit.CellText($"{snap.TotalCpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(snap.TotalRamGb)} · {MsrHardwareSpecs.FormatStorageTb(snap.TotalStorageTb)}", MsrImGuiStyle.TextSecondary);
            else
                MsrKit.CellMuted("Remote site unreachable");

            if (isLocal && snap != null)
            {
                MsrKit.CellText(
                    snap.TotalWanBandwidthGbps > 0.01f
                        ? $"WAN {MsrHardwareSpecs.FormatBandwidthGbps(snap.TotalWanBandwidthGbps)} · control plane"
                        : "No WAN Uplink",
                    MsrImGuiStyle.TextSecondary);
            }
            else if (linked != null)
            {
                Vector4 tunCol = linked.IsUp
                    ? (linked.TunnelStatus == MsrTunnelStatus.UpHardenedL2 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan)
                    : MsrImGuiStyle.StatusErr;
                MsrKit.CellText(linked.TunnelReason, tunCol);
            }
            else
            {
                MsrKit.CellMuted("—");
            }

            bool canUnlink = !isLocal && !ctx.ViewOnly && linked?.Tunnel != null;
            bool confirming = canUnlink && _confirm.IsPending(ConfirmUnlinkId) &&
                              _pendingUnlinkFwA == linked.Tunnel.FirewallARefId &&
                              _pendingUnlinkFwB == linked.Tunnel.FirewallBRefId;

            int act = MsrKit.CellActions(
                "##dcspAct",
                MsrAction.Ghost("##dcsp_sdn", snap != null ? "SDN" : "Tunnels", MsrTone.Info,
                    hint: snap != null ? $"Open Network & SDN for '{siteName}'." : "Open Multi-Site Tunnels."),
                confirming
                    ? MsrAction.Danger("##dcsp_conf", "Confirm?", hint: $"Confirm removing tunnel to '{linked.SiteName}'.", hintTag: "TUNNEL", separatorBefore: false)
                    : MsrAction.Danger("##dcsp_unl", "Unlink", hint: canUnlink ? $"Remove the encrypted WAN tunnel to '{linked.SiteName}'." : null, hintTag: "TUNNEL", hidden: !canUnlink),
                MsrAction.Ghost("##dcsp_keep", "Keep", MsrTone.Neutral, hidden: !confirming));

            if (act == 0)
            {
                if (snap != null)
                    ctx.OpenSiteNetwork(snap.ScopeId, isLocal ? MsrSiteNetworkSubTab.MultiSiteTunnels : MsrSiteNetworkSubTab.VlansAndTraffic);
                else
                    ctx.OpenSiteSecurity(localSnap.ScopeId, focusTunnels: true);
            }
            else if (act == 1 && canUnlink)
            {
                if (confirming)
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
                else
                {
                    _pendingUnlinkFwA = linked.Tunnel.FirewallARefId;
                    _pendingUnlinkFwB = linked.Tunnel.FirewallBRefId;
                    _confirm.Arm(ConfirmUnlinkId, 6f);
                }
            }
            else if (act == 2)
            {
                ClearConfirmations();
            }

            MsrKit.EndDataRow();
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
            float haW = MsrKit.MeasureCellStatus("1-RACK RISK") + st.CellPadding.x * 2f + 4f;
            float nodeW = Mathf.Max(58f, ImGui.CalcTextSize("99/99 · 9M").x + 4f);
            float drsW = Mathf.Max(74f, ImGui.CalcTextSize("Auto-DRS").x + st.CellPadding.x * 2f + 6f);
            // The cluster name is the link (no separate Inspect column): frees ~90px for the data at 720p
            // Multi-site: rows are grouped under a site heading row instead of a Site column (one column less at 720p)
            int finalCols = 7;
            if (ImGui.BeginTable("##MsrVeDcClustersTbl", finalCols, MsrKit.DataTableFlags))
            {
                ImGui.TableSetupColumn("Cluster", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("Health", ImGuiTableColumnFlags.WidthFixed, haW);
                ImGui.TableSetupColumn("Nodes", ImGuiTableColumnFlags.WidthFixed, nodeW);
                ImGui.TableSetupColumn("Compute & RAM", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("SAN", ImGuiTableColumnFlags.WidthStretch, 0.8f);
                ImGui.TableSetupColumn("Policy", ImGuiTableColumnFlags.WidthFixed, drsW);
                ImGui.TableSetupColumn("Workloads", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                MsrKit.TableHeaders();

                float rH = MsrKit.DataRowHeight;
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
            if (multiSite && snap.Groups.Count > 0)
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, siteName);
            }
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
                // The word names whatever drives the colour (an amber "HA QUORUM" read as healthy-but-warned)
                string haTxt = grp.IsSplitQuorumFault ? "SPLIT HA"
                             : grp.HasOverheatMember ? "OVERHEAT"
                             : alloc.IsSanFull ? "SAN FULL"
                             : grp.HasOfflineMember ? "HOST DOWN"
                             : grp.HasSingleRackQuorumRisk ? "1-RACK RISK"
                             : alloc.IsSanHigh ? "SAN HIGH"
                             : grp.HasQuorum ? "HA QUORUM"
                             : grp.TotalRegisteredComputeHosts == 2 ? "2-NODE"
                             : $"{grp.TotalRegisteredComputeHosts} HOST";

                ImGui.PushID($"dccl_{snap.ScopeId}_{grp.GroupName}");
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                int c = 0;

                ImGui.TableSetColumnIndex(c++);
                MsrKit.CellAlignText();
                if (MsrKit.LinkText(grp.GroupName, MsrImGuiStyle.TextPrimary))
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint($"Inspect cluster '{grp.GroupName}': nodes, SAN storage, DRS policy and hosted workloads.", MsrHintTone.Info, "CLUSTER");

                ImGui.TableSetColumnIndex(c++);
                MsrKit.CellAlignToFrame();
                MsrKit.CellStatus(haTxt, haCol,
                    grp.HasSingleRackQuorumRisk && !isFault && !grp.HasOfflineMember
                        ? "All quorum nodes sit in one rack: a single rack fault takes the whole cluster down. Spread hosts across racks."
                        : null);

                ImGui.TableSetColumnIndex(c++);
                MsrKit.CellAlignText();
                string nodeStr = grp.PlannedMaintComputeHosts > 0
                    ? $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts} · {grp.PlannedMaintComputeHosts}M"
                    : $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts}";
                MsrImGuiWidgets.TextColored(grp.PlannedMaintComputeHosts > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextPrimary, nodeStr);

                ImGui.TableSetColumnIndex(c++);
                MsrKit.CellAlignText();
                string gpuPart = grp.OnlineGpuCores > 0 ? $" · {grp.OnlineGpuCores} GPU" : string.Empty;
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                    $"{grp.OnlineCpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}{gpuPart}");

                ImGui.TableSetColumnIndex(c++);
                MsrKit.CellAlignText();
                Vector4 sanCol = alloc.IsSanFull ? MsrImGuiStyle.StatusErr
                               : alloc.IsSanHigh ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.TextSecondary;
                string sanStr = grp.OnlineStorageTb > 0.01f
                    ? $"{alloc.LiveTotalStorageTb:0.#}/{MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}"
                    : "No SAN";
                MsrImGuiWidgets.TextEllipsis(sanCol, sanStr);

                ImGui.TableSetColumnIndex(c++);
                MsrKit.CellAlignText();
                string polStr = grp.Role == MsrClusterRole.ResearchLab ? "R&D Lab"
                              : grp.DrsMode == MsrClusterDrsMode.AutoLatencyAware ? "Auto-DRS"
                              : "Manual";
                MsrImGuiWidgets.TextColored(
                    grp.Role == MsrClusterRole.ResearchLab ? MsrImGuiStyle.AccentViolet : MsrImGuiStyle.TextSecondary,
                    polStr);

                ImGui.TableSetColumnIndex(c);
                MsrKit.CellAlignText();
                bool isLab = grp.Role == MsrClusterRole.ResearchLab;
                int totalVms = alloc.TotalVmCount + alloc.RdVmCount;
                string wkStr = alloc.ActiveContractCount > 0
                    ? $"{alloc.ActiveContractCount} Con · {totalVms} VM"
                    : isLab
                        ? (alloc.RdVmCount > 0 ? $"R&D LAB · {alloc.RdVmCount} VM" : "R&D LAB (Idle)")
                        : "Idle";
                Vector4 wkCol = alloc.ActiveContractCount > 0 ? MsrImGuiStyle.TextPrimary
                              : isLab ? MsrImGuiStyle.AccentViolet
                              : MsrImGuiStyle.TextMuted;
                MsrImGuiWidgets.TextEllipsis(wkCol, wkStr);

                ImGui.PopID();
            }
        }
    }
}
