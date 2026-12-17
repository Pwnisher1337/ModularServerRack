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
        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot localSnap = ctx.Snapshot;
            if (localSnap == null) return;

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
            DrawSitesMatrixTable(ctx, localSnap);
            ImGui.Spacing();

            if (MsrImGuiWidgets.Button("+ Pair Remote Site Tunnel ->##DcPairTun", MsrImGuiStyle.ToneOrange))
                ctx.OpenSiteSecurity(localSnap.ScopeId, focusTunnels: true);

            ImGui.Spacing();
            ImGui.Spacing();
            DrawClusterDirectorySection(ctx, localSnap, totalClusters);
        }

        private static void DrawSitesMatrixTable(MsrConsoleContext ctx, MsrNetworkSnapshot localSnap)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float roleW = Mathf.Max(86f, MsrImGuiWidgets.MeasureBadgeWidth("TUNNEL") + st.CellPadding.x * 2f);
            float secW = Mathf.Max(118f, MsrImGuiWidgets.MeasureBadgeWidth("L2 HARDENED") + st.CellPadding.x * 2f);
            float cntW = Mathf.Max(78f, ImGui.CalcTextSize("99 R / 99 C").x + st.CellPadding.x * 2f + 6f);
            float actW = MsrImGuiWidgets.MeasureButtonWidth("Inspect") + MsrImGuiWidgets.MeasureButtonWidth("SDN") + st.ItemSpacing.x + st.CellPadding.x * 2f + 12f;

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

                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                DrawSiteRow(ctx, localSnap, isLocal: true, linked: null, rH);
                for (int s = 0; s < ctx.LinkedSites.Count; s++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                    if (ls != null)
                        DrawSiteRow(ctx, ls.Snapshot, isLocal: false, linked: ls, rH);
                }

                ImGui.EndTable();
            }
        }

        private static void DrawSiteRow(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            bool isLocal,
            MsrLinkedSiteSnapshot linked,
            float rowH)
        {
            long rowId = snap != null ? snap.ScopeId : (linked?.Tunnel?.FirewallBRefId ?? 0L);
            ImGui.PushID($"dcsite_{rowId}_{isLocal}");
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

            ImGui.TableSetColumnIndex(0);
            string siteName = snap != null
                ? MsrVeExplorerTreeView.FormatSiteDisplayName(snap, isLocal ? "Local Site" : "Remote Site")
                : (linked?.SiteName ?? "Remote Site");
            MsrImGuiWidgets.TextEllipsis(isLocal ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary, siteName);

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
                if (MsrImGuiWidgets.Button("Inspect##dcsp_ins", MsrImGuiStyle.TonePrimary))
                {
                    ctx.MsrVeSelection = new MsrVeTreeSelection
                    {
                        Kind = MsrVeNodeKind.SiteRoot,
                        SiteScopeId = snap.ScopeId,
                        ClusterName = string.Empty
                    };
                }
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("SDN##dcsp_sdn", MsrImGuiStyle.ToneDark))
                    ctx.OpenSiteSecurity(snap.ScopeId, focusTunnels: true);
            }
            else
            {
                if (MsrImGuiWidgets.Button("Tunnels##dcsp_tun", MsrImGuiStyle.ToneDark))
                    ctx.OpenSiteSecurity(ctx.Snapshot.ScopeId, focusTunnels: true);
            }

            ImGui.PopID();
        }

        private static void DrawClusterDirectorySection(MsrConsoleContext ctx, MsrNetworkSnapshot localSnap, int totalClusters)
        {
            MsrImGuiWidgets.BadgedSectionHeader(
                $"MSR-VE CLUSTER DIRECTORY ({totalClusters})",
                "Click any cluster to inspect nodes, SAN storage, VLANs, and hosted workloads",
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
            float vlanW = Mathf.Max(66f, ImGui.CalcTextSize("99 VLAN").x + st.CellPadding.x * 2f + 4f);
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
                ImGui.TableSetupColumn("VLANs", ImGuiTableColumnFlags.WidthFixed, vlanW);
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
                MsrVeClusterConfig cfg = MsrHypervisorEngine.FindClusterConfig(snap.ScopeId, grp.GroupName);
                int vlanCnt = cfg != null ? cfg.Vlans.Count : 1;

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
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{vlanCnt} VLAN");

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
