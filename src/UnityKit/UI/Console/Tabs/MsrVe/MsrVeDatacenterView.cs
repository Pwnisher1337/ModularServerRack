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
            string siteName = snap != null ? snap.NetworkName : (linked?.SiteName ?? "Remote Site");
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
    }
}
