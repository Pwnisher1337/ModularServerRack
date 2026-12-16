using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Left Explorer Tree pane for Tab 3 (MSR-VE): Datacenter -> Sites -> Firewall &amp; SDN / Clusters -> Nodes / SAN / VLANs / Workloads.
    /// Renders flat fixed-pitch 24 px rows via ImDrawList with zero nested cards or per-frame churn.
    /// </summary>
    internal sealed class MsrVeExplorerTreeView
    {
        private string _newClusterNameInput = string.Empty;
        private string _searchFilter = string.Empty;
        private bool _issuesOnly;
        private readonly HashSet<string> _collapsedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public void Reset()
        {
            _newClusterNameInput = string.Empty;
            _searchFilter = string.Empty;
            _issuesOnly = false;
            _collapsedKeys.Clear();
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot localSnap = ctx.Snapshot;
            if (localSnap == null) return;

            MsrNetworkSnapshot targetSiteSnap = ctx.GetSiteSnapshot(ctx.MsrVeSelection.SiteScopeId, allowPaused: false) ?? localSnap;
            string placeholder = MsrServerGroups.SuggestNextClusterName(targetSiteSnap);

            MsrImGuiWidgets.SectionHeader("MSR-VE EXPLORER",
                ctx.LinkedSites.Count > 0 ? $"{1 + ctx.LinkedSites.Count} Sites" : $"{localSnap.Groups.Count} Clusters",
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            // Quick Cluster Creation Bar
            float createBtnW = MsrImGuiWidgets.MeasureButtonWidth("+ Cluster");
            float inputW = Mathf.Max(110f, ImGui.GetContentRegionAvail().x - createBtnW - MsrImGuiStyle.ItemSpacing.x);
            bool enterCreate = MsrImGuiWidgets.InputTextWithPlaceholder(
                "##NewVeClusterInput",
                ref _newClusterNameInput,
                MsrServerGroups.MaxGroupNameLength,
                placeholder,
                inputW,
                ImGuiInputTextFlags.EnterReturnsTrue);

            ImGui.SameLine();
            if (ctx.ControlButton("+ Cluster##CreateVeClstBtn", MsrImGuiStyle.ToneOk) || (enterCreate && !ctx.ViewOnly))
            {
                string raw = string.IsNullOrWhiteSpace(_newClusterNameInput) ? placeholder : _newClusterNameInput;
                string clean = MsrServerGroups.SanitizeGroupName(raw);
                if (string.IsNullOrEmpty(clean))
                {
                    feedback.Show("Enter a cluster name (1-24 chars).", 4.0f, MsrImGuiStyle.StatusWarn);
                }
                else
                {
                    bool existed = MsrConsoleContext.FindGroup(localSnap, clean) != null;
                    ctx.Motherboard.SendDefineGroup(clean);
                    ctx.SelectGroupOptimistic(clean);
                    ctx.OpenCluster(clean, MsrVeNodeKind.ClusterRoot, localSnap.ScopeId);
                    _newClusterNameInput = string.Empty;
                    feedback.Show(existed ? $"Selected cluster '{clean}'." : $"Created cluster '{clean}'.", 4.0f, MsrImGuiStyle.StatusOk);
                    ctx.RequestRefresh();
                }
            }

            // Show search / issues filter once hierarchy has >= 4 clusters or multiple sites
            int totalClusters = localSnap.Groups.Count;
            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                if (ctx.LinkedSites[s]?.Snapshot != null)
                    totalClusters += ctx.LinkedSites[s].Snapshot.Groups.Count;
            }
            if (totalClusters >= 4 || ctx.LinkedSites.Count > 0)
            {
                ImGui.Spacing();
                float issW = MsrImGuiWidgets.MeasureButtonWidth("Issues Only");
                float srchW = Mathf.Max(100f, ImGui.GetContentRegionAvail().x - issW - MsrImGuiStyle.ItemSpacing.x);
                MsrImGuiWidgets.SearchInput("VeTreeSearch", ref _searchFilter, "Filter...", width: srchW, maxLen: 32);
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Issues Only##VeIssOnly", _issuesOnly ? MsrImGuiStyle.ToneDanger : MsrImGuiStyle.ToneDark, minWidth: issW))
                    _issuesOnly = !_issuesOnly;
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // 1. Datacenter Root
            bool dcSel = ctx.MsrVeSelection.Kind == MsrVeNodeKind.DatacenterRoot;
            int totalIssues = MsrVeTab.CountIssues(ctx);
            Vector4 dcDot = totalIssues > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentCyan;
            string dcPill = ctx.LinkedSites.Count > 0 ? $"{1 + ctx.LinkedSites.Count} SITES" : $"{localSnap.Groups.Count} CLST";
            if (DrawTreeRow(
                    "ve_dc_root",
                    indent: 0,
                    hasChildren: false,
                    isExpanded: false,
                    selected: dcSel,
                    dotColor: dcDot,
                    label: "Datacenter Overview",
                    pillText: dcPill,
                    pillColor: dcDot,
                    out _))
            {
                ctx.MsrVeSelection = new MsrVeTreeSelection
                {
                    Kind = MsrVeNodeKind.DatacenterRoot,
                    SiteScopeId = localSnap.ScopeId,
                    ClusterName = string.Empty
                };
            }

            // 2. Local Site
            DrawSiteSubtree(ctx, localSnap, isLocalSite: true, linkedInfo: null);

            // 3. Linked Remote Sites
            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                if (ls == null) continue;
                if (ls.Snapshot != null)
                {
                    DrawSiteSubtree(ctx, ls.Snapshot, isLocalSite: false, linkedInfo: ls);
                }
                else
                {
                    string offKey = $"ve_site_off_{s}";
                    DrawTreeRow(
                        offKey,
                        indent: 1,
                        hasChildren: false,
                        isExpanded: false,
                        selected: false,
                        dotColor: MsrImGuiStyle.StatusWarn,
                        label: ls.SiteName,
                        pillText: "OFFLINE",
                        pillColor: MsrImGuiStyle.StatusWarn,
                        out _);
                }
            }
        }

        private void DrawSiteSubtree(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot siteSnap,
            bool isLocalSite,
            MsrLinkedSiteSnapshot linkedInfo)
        {
            if (siteSnap == null) return;

            bool siteHasIssue = siteSnap.SdnDiagnostics.HasBridgedFault ||
                                (linkedInfo != null && !linkedInfo.IsUp);
            for (int i = 0; i < siteSnap.Groups.Count; i++)
            {
                if (siteSnap.Groups[i].IsSplitQuorumFault || siteSnap.Groups[i].HasOverheatMember)
                {
                    siteHasIssue = true;
                    break;
                }
            }

            if (_issuesOnly && !siteHasIssue)
                return;

            string siteCollapseKey = $"SITE:{siteSnap.ScopeId}";
            bool siteExpanded = !_collapsedKeys.Contains(siteCollapseKey);
            bool siteSelected = ctx.MsrVeSelection.Kind == MsrVeNodeKind.SiteRoot &&
                                ctx.MsrVeSelection.SiteScopeId == siteSnap.ScopeId;

            Vector4 siteDot = (linkedInfo != null && !linkedInfo.IsUp) ? MsrImGuiStyle.StatusErr
                            : siteSnap.SdnDiagnostics.HasBridgedFault ? MsrImGuiStyle.StatusErr
                            : siteSnap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                            : MsrImGuiStyle.AccentCyan;
            string sitePill = (linkedInfo != null && !linkedInfo.IsUp) ? "TUN DOWN"
                            : siteSnap.SdnDiagnostics.HasBridgedFault ? "!SDN"
                            : siteSnap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? "L2"
                            : siteSnap.HasPin ? "L1"
                            : "OPEN";
            string siteLbl = isLocalSite ? $"{siteSnap.NetworkName} (Local)" : $"{siteSnap.NetworkName} (Tunnel)";

            if (DrawTreeRow(
                    $"ve_site_{siteSnap.ScopeId}",
                    indent: 1,
                    hasChildren: true,
                    isExpanded: siteExpanded,
                    selected: siteSelected,
                    dotColor: siteDot,
                    label: siteLbl,
                    pillText: sitePill,
                    pillColor: siteDot,
                    out bool toggledSite))
            {
                if (toggledSite)
                {
                    if (siteExpanded) _collapsedKeys.Add(siteCollapseKey);
                    else _collapsedKeys.Remove(siteCollapseKey);
                }
                else
                {
                    ctx.MsrVeSelection = new MsrVeTreeSelection
                    {
                        Kind = MsrVeNodeKind.SiteRoot,
                        SiteScopeId = siteSnap.ScopeId,
                        ClusterName = string.Empty
                    };
                }
            }

            if (!siteExpanded) return;

            // Child: Firewall & SDN
            bool fwSel = ctx.MsrVeSelection.Kind == MsrVeNodeKind.SiteFirewallAndTunnels &&
                         ctx.MsrVeSelection.SiteScopeId == siteSnap.ScopeId;
            string fwPill = siteSnap.SdnDiagnostics.HasBridgedFault ? "BRIDGED!"
                          : (isLocalSite && ctx.LinkedSites.Count > 0) ? $"{ctx.LinkedSites.Count} TUN"
                          : siteSnap.HasPin ? "PIN ON"
                          : "OPEN";
            Vector4 fwCol = siteSnap.SdnDiagnostics.HasBridgedFault ? MsrImGuiStyle.StatusErr
                          : siteSnap.HasPin ? MsrImGuiStyle.StatusOk
                          : MsrImGuiStyle.StatusWarn;
            if (!_issuesOnly || siteSnap.SdnDiagnostics.HasBridgedFault)
            {
                if (DrawTreeRow(
                        $"ve_fw_{siteSnap.ScopeId}",
                        indent: 2,
                        hasChildren: false,
                        isExpanded: false,
                        selected: fwSel,
                        dotColor: fwCol,
                        label: "Firewall & SDN",
                        pillText: fwPill,
                        pillColor: fwCol,
                        out _))
                {
                    ctx.OpenSiteSecurity(siteSnap.ScopeId, focusTunnels: false);
                }
            }

            // Children: Clusters
            string filter = (_searchFilter ?? string.Empty).Trim();
            for (int i = 0; i < siteSnap.Groups.Count; i++)
            {
                MsrGroupSnapshot grp = siteSnap.Groups[i];
                if (!string.IsNullOrEmpty(filter) &&
                    grp.GroupName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(siteSnap, grp.GroupName);
                bool clstIssue = grp.IsSplitQuorumFault || grp.HasOverheatMember || grp.HasOfflineMember ||
                                 alloc.IsSanFull || alloc.HasCpuContention || alloc.HasGpuContention;
                if (_issuesOnly && !clstIssue)
                    continue;

                string clstCollapseKey = $"CLST:{siteSnap.ScopeId}:{grp.GroupName}";
                bool clstExpanded = !_collapsedKeys.Contains(clstCollapseKey);
                bool isClusterSelected = ctx.MsrVeSelection.SiteScopeId == siteSnap.ScopeId &&
                                         string.Equals(ctx.MsrVeSelection.ClusterName, grp.GroupName, StringComparison.OrdinalIgnoreCase);

                Vector4 clstCol = (grp.IsSplitQuorumFault || grp.HasOverheatMember || alloc.IsSanFull) ? MsrImGuiStyle.StatusErr
                                : (grp.HasOfflineMember || grp.HasSingleRackQuorumRisk || alloc.IsSanHigh) ? MsrImGuiStyle.StatusWarn
                                : grp.HasQuorum ? MsrImGuiStyle.StatusOk
                                : MsrImGuiStyle.UnitCompute;

                string clstPill = grp.IsSplitQuorumFault ? "!SPLIT"
                                : grp.TotalRegisteredComputeHosts >= 3
                                    ? $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts} HA"
                                    : grp.TotalRegisteredComputeHosts == 2 ? "2-NODE"
                                    : $"{grp.TotalRegisteredComputeHosts} HOST";

                if (DrawTreeRow(
                        $"ve_clst_{siteSnap.ScopeId}_{grp.GroupName}",
                        indent: 2,
                        hasChildren: true,
                        isExpanded: clstExpanded,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterRoot,
                        dotColor: clstCol,
                        label: grp.GroupName,
                        pillText: clstPill,
                        pillColor: clstCol,
                        out bool toggledClst))
                {
                    if (toggledClst)
                    {
                        if (clstExpanded) _collapsedKeys.Add(clstCollapseKey);
                        else _collapsedKeys.Remove(clstCollapseKey);
                    }
                    else
                    {
                        ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterRoot, siteSnap.ScopeId);
                    }
                }

                if (!clstExpanded) continue;

                MsrVeClusterConfig cfg = MsrHypervisorEngine.FindClusterConfig(siteSnap.ScopeId, grp.GroupName);
                int vlanCnt = cfg != null ? cfg.Vlans.Count : 1;
                int contractCnt = alloc.ActiveContractCount + alloc.IncomingMigrationCount;

                // Leaf: Nodes
                if (DrawTreeRow(
                        $"ve_nodes_{siteSnap.ScopeId}_{grp.GroupName}",
                        indent: 3,
                        hasChildren: false,
                        isExpanded: false,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterNodes,
                        dotColor: grp.PlannedMaintComputeHosts > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute,
                        label: "Compute Nodes",
                        pillText: $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts}",
                        pillColor: grp.PlannedMaintComputeHosts > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute,
                        out _))
                {
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterNodes, siteSnap.ScopeId);
                }

                // Leaf: Storage SAN
                if (DrawTreeRow(
                        $"ve_san_{siteSnap.ScopeId}_{grp.GroupName}",
                        indent: 3,
                        hasChildren: false,
                        isExpanded: false,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterStorage,
                        dotColor: alloc.IsSanFull ? MsrImGuiStyle.StatusErr : alloc.IsSanHigh ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitStorage,
                        label: "Storage Pool",
                        pillText: MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb),
                        pillColor: MsrImGuiStyle.UnitStorage,
                        out _))
                {
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterStorage, siteSnap.ScopeId);
                }

                // Leaf: VLANs & SDN
                if (DrawTreeRow(
                        $"ve_vlans_{siteSnap.ScopeId}_{grp.GroupName}",
                        indent: 3,
                        hasChildren: false,
                        isExpanded: false,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterVlans,
                        dotColor: MsrImGuiStyle.AccentCyan,
                        label: "VLANs & SDN",
                        pillText: $"{vlanCnt} VLAN",
                        pillColor: MsrImGuiStyle.AccentCyan,
                        out _))
                {
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterVlans, siteSnap.ScopeId);
                }

                // Leaf: Workloads
                if (DrawTreeRow(
                        $"ve_wk_{siteSnap.ScopeId}_{grp.GroupName}",
                        indent: 3,
                        hasChildren: false,
                        isExpanded: false,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterWorkloads,
                        dotColor: contractCnt > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted,
                        label: "Workloads",
                        pillText: $"{contractCnt} CON",
                        pillColor: contractCnt > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted,
                        out _))
                {
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterWorkloads, siteSnap.ScopeId);
                }
            }

            // Child: Site Unassigned
            MsrGroupSnapshot un = siteSnap.UnassignedGroup;
            if (!_issuesOnly || un.MemberCount > 0)
            {
                bool unSel = ctx.MsrVeSelection.Kind == MsrVeNodeKind.SiteUnassigned &&
                             ctx.MsrVeSelection.SiteScopeId == siteSnap.ScopeId;
                Vector4 unCol = un.MemberCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted;
                if (DrawTreeRow(
                        $"ve_un_{siteSnap.ScopeId}",
                        indent: 2,
                        hasChildren: false,
                        isExpanded: false,
                        selected: unSel,
                        dotColor: unCol,
                        label: "Unassigned Hardware",
                        pillText: $"{un.MemberCount} SRV",
                        pillColor: unCol,
                        out _))
                {
                    ctx.OpenCluster(string.Empty, MsrVeNodeKind.SiteUnassigned, siteSnap.ScopeId);
                }
            }
        }

        private static bool DrawTreeRow(
            string id,
            int indent,
            bool hasChildren,
            bool isExpanded,
            bool selected,
            Vector4 dotColor,
            string label,
            string pillText,
            Vector4 pillColor,
            out bool chevronToggled)
        {
            chevronToggled = false;
            const float rowH = 24f;
            const float indentStep = 14f;

            float availW = Mathf.Max(120f, ImGui.GetContentRegionAvail().x);
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(availW, rowH);

            ImGui.PushID(id);
            bool clicked = ImGui.InvisibleButton("##VeRow", new Vector2(availW, rowH));
            bool hovered = ImGui.IsItemHovered();
            ImGui.PopID();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            if (selected)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.CardSelectedBg), 3f);
                dl.AddRectFilled(pos + new Vector2(0f, 3f), new Vector2(pos.x + 3f, max.y - 3f), MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentOrange), 1f);
            }
            else if (hovered)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.CardHoverBg), 3f);
            }

            // Indent guide lines
            float leftX = pos.x + 6f + indent * indentStep;
            for (int lv = 1; lv <= indent; lv++)
            {
                float gx = pos.x + 6f + (lv - 1) * indentStep + 5f;
                dl.AddLine(new Vector2(gx, pos.y), new Vector2(gx, max.y), MsrImGuiStyle.WithAlpha(MsrImGuiStyle.BorderSubtle, 0.55f), 1f);
            }

            float cy = pos.y + rowH * 0.5f;
            float chevronZoneW = 14f;
            if (hasChildren)
            {
                Vector2 cCenter = new Vector2(leftX + 5f, cy);
                uint chevCol = MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary);
                if (isExpanded)
                {
                    dl.AddTriangleFilled(
                        new Vector2(cCenter.x - 4f, cCenter.y - 2f),
                        new Vector2(cCenter.x + 4f, cCenter.y - 2f),
                        new Vector2(cCenter.x, cCenter.y + 3f),
                        chevCol);
                }
                else
                {
                    dl.AddTriangleFilled(
                        new Vector2(cCenter.x - 2f, cCenter.y - 4f),
                        new Vector2(cCenter.x - 2f, cCenter.y + 4f),
                        new Vector2(cCenter.x + 3f, cCenter.y),
                        chevCol);
                }

                if (clicked && ImGui.GetIO().MousePos.x <= leftX + chevronZoneW + 2f)
                    chevronToggled = true;
            }

            float dotX = leftX + (indent > 0 || hasChildren ? chevronZoneW : 2f) + 3f;
            dl.AddCircleFilled(new Vector2(dotX, cy), 3.2f, MsrImGuiStyle.ToU32(dotColor), 8);

            // Right-aligned compact pill
            float pillW = 0f;
            if (!string.IsNullOrEmpty(pillText))
            {
                Vector2 pTxtSize = ImGui.CalcTextSize(pillText);
                pillW = Mathf.Ceil(pTxtSize.x + 10f);
                float pillH = 16f;
                float py = pos.y + (rowH - pillH) * 0.5f;
                Vector2 pMin = new Vector2(max.x - pillW - 4f, py);
                Vector2 pMax = new Vector2(max.x - 4f, py + pillH);
                dl.AddRectFilled(pMin, pMax, MsrImGuiStyle.WithAlpha(pillColor, 0.16f), 3f);
                dl.AddText(new Vector2(pMin.x + 5f, py + (pillH - MsrImGuiWidgets.LineHeight) * 0.5f),
                    MsrImGuiStyle.ToU32(pillColor), pillText);
            }

            float txtX = dotX + 8f;
            float txtBudget = Mathf.Max(30f, (max.x - pillW - 10f) - txtX);
            float txtY = pos.y + (rowH - MsrImGuiWidgets.LineHeight) * 0.5f;
            dl.AddText(
                new Vector2(txtX, txtY),
                MsrImGuiStyle.ToU32(selected ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary),
                MsrImGuiWidgets.TruncateToWidth(label, txtBudget));

            return clicked;
        }
    }
}
