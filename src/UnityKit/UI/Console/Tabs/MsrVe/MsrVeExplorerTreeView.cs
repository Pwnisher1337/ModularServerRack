using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Left Explorer Tree pane for Tab 3 (MSR-VE): Datacenter -> Sites -> Firewall &amp; SDN / Clusters -> Nodes / SAN / VLANs / Workloads.
    /// Uses calm enterprise visual hierarchy (subtle site strips, bordered cluster cards, quiet right-aligned leaf metadata,
    /// and font-metric row heights so labels and badges never clip or turn into neon pill walls).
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

        internal static string FormatSiteDisplayName(MsrNetworkSnapshot snap, string fallback = "Local Site")
        {
            if (snap == null) return fallback;
            if (!string.IsNullOrWhiteSpace(snap.SecurityNetworkId))
                return snap.SecurityNetworkId;
            return string.IsNullOrWhiteSpace(snap.NetworkName) ? fallback : snap.NetworkName;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot localSnap = ctx.Snapshot;
            if (localSnap == null) return;

            MsrNetworkSnapshot targetSiteSnap = ctx.GetSiteSnapshot(ctx.MsrVeSelection.SiteScopeId, allowPaused: false) ?? localSnap;
            string placeholder = MsrServerGroups.SuggestNextClusterName(targetSiteSnap);

            int totalClusters = localSnap.Groups.Count;
            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                if (ctx.LinkedSites[s]?.Snapshot != null)
                    totalClusters += ctx.LinkedSites[s].Snapshot.Groups.Count;
            }

            string rightHint = ctx.LinkedSites.Count > 0
                ? $"{1 + ctx.LinkedSites.Count} Sites · {totalClusters} Clst"
                : $"{totalClusters} {(totalClusters == 1 ? "Cluster" : "Clusters")}";
            MsrImGuiWidgets.SectionHeader("MSR-VE EXPLORER", rightHint, MsrImGuiStyle.AccentOrange);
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
                else if (!ctx.GuardPreviewMutation($"+ Cluster '{clean}'"))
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

            // Compact filter / issues bar when >= 3 clusters or federated sites exist
            if (totalClusters >= 3 || ctx.LinkedSites.Count > 0)
            {
                ImGui.Spacing();
                float issW = MsrImGuiWidgets.MeasureButtonWidth("Issues");
                float srchW = Mathf.Max(100f, ImGui.GetContentRegionAvail().x - issW - MsrImGuiStyle.ItemSpacing.x);
                MsrImGuiWidgets.SearchInput("VeTreeSearch", ref _searchFilter, "Filter clusters...", width: srchW, maxLen: 32);
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Issues##VeIssOnly", _issuesOnly ? MsrImGuiStyle.ToneDanger : MsrImGuiStyle.ToneDark, minWidth: issW))
                    _issuesOnly = !_issuesOnly;
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.ShowTooltip("Show only sites and clusters with active faults or warnings.");
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // Tighter vertical rhythm inside the tree so each cluster reads as one cohesive block
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 2f));
            try
            {
                // 1. Datacenter Root (pinned top overview row)
                bool dcSel = ctx.MsrVeSelection.Kind == MsrVeNodeKind.DatacenterRoot;
                int totalIssues = MsrVeTab.CountIssues(ctx);
                Vector4 dcDot = totalIssues > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentCyan;
                string dcRight = totalIssues > 0
                    ? $"!{totalIssues} ISSUE{(totalIssues == 1 ? string.Empty : "S")}"
                    : ctx.LinkedSites.Count > 0
                        ? $"{1 + ctx.LinkedSites.Count} Sites"
                        : $"{totalClusters} Clst";
                if (DrawNavRow(
                        "ve_dc_root",
                        style: TreeRowStyle.Primary,
                        indent: 0,
                        hasChildren: false,
                        isExpanded: false,
                        selected: dcSel,
                        dotColor: dcDot,
                        label: "Datacenter Overview",
                        rightText: dcRight,
                        rightColor: totalIssues > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextMuted,
                        useBorderedPill: totalIssues > 0,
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
                        ImGui.Dummy(new Vector2(0f, 6f));
                        DrawNavRow(
                            $"ve_site_off_{s}",
                            style: TreeRowStyle.SiteHeader,
                            indent: 0,
                            hasChildren: false,
                            isExpanded: false,
                            selected: false,
                            dotColor: MsrImGuiStyle.StatusWarn,
                            label: string.IsNullOrWhiteSpace(ls.SiteName) ? "Remote Site" : ls.SiteName,
                            rightText: "OFFLINE",
                            rightColor: MsrImGuiStyle.StatusWarn,
                            useBorderedPill: true,
                            out _);
                    }
                }
            }
            finally
            {
                ImGui.PopStyleVar();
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

            ImGui.Dummy(new Vector2(0f, 6f));

            string siteCollapseKey = $"SITE:{siteSnap.ScopeId}";
            bool siteExpanded = !_collapsedKeys.Contains(siteCollapseKey);
            bool siteSelected = ctx.MsrVeSelection.Kind == MsrVeNodeKind.SiteRoot &&
                                ctx.MsrVeSelection.SiteScopeId == siteSnap.ScopeId;

            Vector4 siteDot = (linkedInfo != null && !linkedInfo.IsUp) ? MsrImGuiStyle.StatusErr
                            : siteSnap.SdnDiagnostics.HasBridgedFault ? MsrImGuiStyle.StatusErr
                            : siteSnap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                            : MsrImGuiStyle.AccentCyan;
            string siteBadge = (linkedInfo != null && !linkedInfo.IsUp) ? "TUN DOWN"
                             : siteSnap.SdnDiagnostics.HasBridgedFault ? "!BRIDGED"
                             : siteSnap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? "L2"
                             : siteSnap.HasPin ? "L1 PIN"
                             : "OPEN";
            string baseSiteName = FormatSiteDisplayName(siteSnap, isLocalSite ? "Local Site" : "Remote Site");
            string siteLabel = isLocalSite ? baseSiteName : $"{baseSiteName} · Tunnel";

            if (DrawNavRow(
                    $"ve_site_{siteSnap.ScopeId}",
                    style: TreeRowStyle.SiteHeader,
                    indent: 0,
                    hasChildren: true,
                    isExpanded: siteExpanded,
                    selected: siteSelected,
                    dotColor: siteDot,
                    label: siteLabel,
                    rightText: siteBadge,
                    rightColor: siteDot,
                    useBorderedPill: true,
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

            if (ImGui.IsItemHovered())
            {
                string role = isLocalSite ? "Local Control Plane" : "Encrypted WAN Tunnel";
                MsrImGuiWidgets.ShowTooltip($"{baseSiteName} ({role})\n{siteSnap.OnlineRacks}/{siteSnap.TotalRacks} Racks · {siteSnap.Groups.Count} Clusters · {siteSnap.TotalCpuCores} pCPU");
            }

            if (!siteExpanded) return;

            // Site infrastructure rows (clean muted metadata, no loud pill clutter)
            bool fwSel = ctx.MsrVeSelection.Kind == MsrVeNodeKind.SiteFirewallAndTunnels &&
                         ctx.MsrVeSelection.SiteScopeId == siteSnap.ScopeId;
            bool fwFault = siteSnap.SdnDiagnostics.HasBridgedFault;
            string fwRight = fwFault ? "BRIDGED!"
                           : (isLocalSite && ctx.LinkedSites.Count > 0) ? $"{ctx.LinkedSites.Count} Tunnel{(ctx.LinkedSites.Count == 1 ? string.Empty : "s")}"
                           : siteSnap.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? "Air-Gap L2"
                           : siteSnap.HasPin ? "PIN Active"
                           : "Open";
            Vector4 fwCol = fwFault ? MsrImGuiStyle.StatusErr
                          : siteSnap.HasPin ? MsrImGuiStyle.StatusOk
                          : MsrImGuiStyle.StatusWarn;

            if (!_issuesOnly || fwFault)
            {
                if (DrawNavRow(
                        $"ve_fw_{siteSnap.ScopeId}",
                        style: TreeRowStyle.Leaf,
                        indent: 1,
                        hasChildren: false,
                        isExpanded: false,
                        selected: fwSel,
                        dotColor: fwCol,
                        label: "Firewall & SDN",
                        rightText: fwRight,
                        rightColor: fwFault ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextMuted,
                        useBorderedPill: fwFault,
                        out _))
                {
                    ctx.OpenSiteSecurity(siteSnap.ScopeId, focusTunnels: false);
                }
            }

            // Site Unassigned Hardware (right next to Firewall & SDN so Site infra stays grouped cleanly)
            MsrGroupSnapshot un = siteSnap.UnassignedGroup;
            if (!_issuesOnly || un.MemberCount > 0)
            {
                bool unSel = ctx.MsrVeSelection.Kind == MsrVeNodeKind.SiteUnassigned &&
                             ctx.MsrVeSelection.SiteScopeId == siteSnap.ScopeId;
                bool hasUnassigned = un.MemberCount > 0;
                Vector4 unCol = hasUnassigned ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted;
                if (DrawNavRow(
                        $"ve_un_{siteSnap.ScopeId}",
                        style: TreeRowStyle.Leaf,
                        indent: 1,
                        hasChildren: false,
                        isExpanded: false,
                        selected: unSel,
                        dotColor: unCol,
                        label: "Unassigned Hardware",
                        rightText: hasUnassigned ? $"{un.MemberCount} Unassigned" : "None",
                        rightColor: hasUnassigned ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted,
                        useBorderedPill: hasUnassigned,
                        out _))
                {
                    ctx.OpenCluster(string.Empty, MsrVeNodeKind.SiteUnassigned, siteSnap.ScopeId);
                }
            }

            // Clusters sub-header with quick collapse/expand all toggle when >= 2 clusters
            if (siteSnap.Groups.Count > 0)
            {
                DrawClustersSubheader(siteSnap);
            }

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

                if (i > 0)
                    ImGui.Dummy(new Vector2(0f, 5f));

                string clstCollapseKey = $"CLST:{siteSnap.ScopeId}:{grp.GroupName}";
                bool clstExpanded = !_collapsedKeys.Contains(clstCollapseKey);
                bool isClusterSelected = ctx.MsrVeSelection.SiteScopeId == siteSnap.ScopeId &&
                                         string.Equals(ctx.MsrVeSelection.ClusterName, grp.GroupName, StringComparison.OrdinalIgnoreCase);

                bool isLab = grp.Role == MsrClusterRole.ResearchLab;
                bool isFault = grp.IsSplitQuorumFault || grp.HasOverheatMember || alloc.IsSanFull;
                bool isWarn = grp.HasOfflineMember || grp.HasSingleRackQuorumRisk || alloc.IsSanHigh;
                Vector4 clstCol = isFault ? MsrImGuiStyle.StatusErr
                                : isWarn ? MsrImGuiStyle.StatusWarn
                                : isLab ? MsrImGuiStyle.AccentCyan
                                : grp.HasQuorum ? MsrImGuiStyle.StatusOk
                                : MsrImGuiStyle.UnitCompute;

                string clstTag = grp.IsSplitQuorumFault ? "!SPLIT"
                               : isLab ? $"R&D LAB · {grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts}"
                               : grp.TotalRegisteredComputeHosts >= 3
                                   ? $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts} HA"
                                   : grp.TotalRegisteredComputeHosts == 2 ? "2-Node"
                                   : $"{grp.TotalRegisteredComputeHosts} Host";
                bool showClusterPill = isFault || isWarn || isLab || grp.HasQuorum;

                if (DrawNavRow(
                        $"ve_clst_{siteSnap.ScopeId}_{grp.GroupName}",
                        style: TreeRowStyle.ClusterHeader,
                        indent: 0,
                        hasChildren: true,
                        isExpanded: clstExpanded,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterRoot,
                        dotColor: clstCol,
                        label: grp.GroupName,
                        rightText: clstTag,
                        rightColor: showClusterPill ? clstCol : MsrImGuiStyle.TextMuted,
                        useBorderedPill: showClusterPill,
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

                if (ImGui.IsItemHovered())
                {
                    string roleNote = isLab ? "Dedicated R&D Lab Cluster" : "Production Cluster";
                    MsrImGuiWidgets.ShowTooltip(
                        $"{grp.GroupName} ({roleNote}) · {clstTag}\n{grp.OnlineCpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} RAM · {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} SAN · {(isLab ? $"{alloc.RdVmCount} Lab VM(s)" : $"{alloc.ActiveContractCount} Contract(s)")}");
                }

                if (!clstExpanded) continue;

                MsrVeClusterConfig cfg = MsrHypervisorEngine.FindClusterConfig(siteSnap.ScopeId, grp.GroupName);
                int vlanCnt = cfg != null ? cfg.Vlans.Count : 1;
                int contractCnt = alloc.ActiveContractCount + alloc.IncomingMigrationCount;

                // Leaf: Compute Nodes
                bool maintActive = grp.PlannedMaintComputeHosts > 0;
                Vector4 nodeDot = maintActive ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute;
                string nodeRight = maintActive
                    ? $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts} · {grp.PlannedMaintComputeHosts}M"
                    : $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts}";
                if (DrawNavRow(
                        $"ve_nodes_{siteSnap.ScopeId}_{grp.GroupName}",
                        style: TreeRowStyle.Leaf,
                        indent: 1,
                        hasChildren: false,
                        isExpanded: false,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterNodes,
                        dotColor: nodeDot,
                        label: "Compute Nodes",
                        rightText: nodeRight,
                        rightColor: maintActive ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary,
                        useBorderedPill: false,
                        out _))
                {
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterNodes, siteSnap.ScopeId);
                }

                // Leaf: Storage Pool
                bool sanAlert = alloc.IsSanFull || alloc.IsSanHigh;
                Vector4 sanDot = alloc.IsSanFull ? MsrImGuiStyle.StatusErr
                               : alloc.IsSanHigh ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.UnitStorage;
                string sanRight = alloc.IsSanFull
                    ? $"FULL · {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}"
                    : MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb);
                if (DrawNavRow(
                        $"ve_san_{siteSnap.ScopeId}_{grp.GroupName}",
                        style: TreeRowStyle.Leaf,
                        indent: 1,
                        hasChildren: false,
                        isExpanded: false,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterStorage,
                        dotColor: sanDot,
                        label: "Storage Pool",
                        rightText: sanRight,
                        rightColor: sanAlert ? sanDot : MsrImGuiStyle.TextSecondary,
                        useBorderedPill: alloc.IsSanFull,
                        out _))
                {
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterStorage, siteSnap.ScopeId);
                }

                // Leaf: VLANs & SDN
                if (DrawNavRow(
                        $"ve_vlans_{siteSnap.ScopeId}_{grp.GroupName}",
                        style: TreeRowStyle.Leaf,
                        indent: 1,
                        hasChildren: false,
                        isExpanded: false,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterVlans,
                        dotColor: MsrImGuiStyle.AccentCyan,
                        label: "VLANs & SDN",
                        rightText: vlanCnt == 1 ? "1 VLAN" : $"{vlanCnt} VLANs",
                        rightColor: MsrImGuiStyle.TextSecondary,
                        useBorderedPill: false,
                        out _))
                {
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterVlans, siteSnap.ScopeId);
                }

                // Leaf: Workloads
                bool hasWk = contractCnt > 0 || alloc.RdVmCount > 0;
                string wkRight = contractCnt > 0
                    ? $"{contractCnt} Active"
                    : alloc.RdVmCount > 0 ? $"R&D ({alloc.RdVmCount})" : "Idle";
                Vector4 wkDot = contractCnt > 0 ? MsrImGuiStyle.AccentOrange
                              : alloc.RdVmCount > 0 ? MsrImGuiStyle.AccentCyan
                              : MsrImGuiStyle.TextMuted;
                if (DrawNavRow(
                        $"ve_wk_{siteSnap.ScopeId}_{grp.GroupName}",
                        style: TreeRowStyle.Leaf,
                        indent: 1,
                        hasChildren: false,
                        isExpanded: false,
                        selected: isClusterSelected && ctx.MsrVeSelection.Kind == MsrVeNodeKind.ClusterWorkloads,
                        dotColor: wkDot,
                        label: "Workloads",
                        rightText: wkRight,
                        rightColor: hasWk ? wkDot : MsrImGuiStyle.TextMuted,
                        useBorderedPill: false,
                        out _))
                {
                    ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterWorkloads, siteSnap.ScopeId);
                }
            }
        }

        private void DrawClustersSubheader(MsrNetworkSnapshot siteSnap)
        {
            ImGui.Dummy(new Vector2(0f, 4f));
            float availW = Mathf.Max(120f, ImGui.GetContentRegionAvail().x);
            float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 4f);
            Vector2 pos = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            string hdrText = $"CLUSTERS ({siteSnap.Groups.Count})";
            float txtY = pos.y + (rowH - MsrImGuiWidgets.LineHeight) * 0.5f;
            dl.AddText(new Vector2(pos.x + 10f, txtY), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), hdrText);

            if (siteSnap.Groups.Count >= 2)
            {
                int collapsedCount = 0;
                for (int i = 0; i < siteSnap.Groups.Count; i++)
                {
                    if (_collapsedKeys.Contains($"CLST:{siteSnap.ScopeId}:{siteSnap.Groups[i].GroupName}"))
                        collapsedCount++;
                }
                bool anyExpanded = collapsedCount < siteSnap.Groups.Count;
                string toggleLbl = anyExpanded ? "Collapse" : "Expand";
                float toggleW = ImGui.CalcTextSize(toggleLbl).x + 8f;

                ImGui.SetCursorScreenPos(new Vector2(pos.x + availW - toggleW - 2f, pos.y));
                ImGui.PushID($"ve_clst_tog_{siteSnap.ScopeId}");
                bool clicked = ImGui.InvisibleButton("##VeTogAll", new Vector2(toggleW, rowH));
                bool hovered = ImGui.IsItemHovered();
                ImGui.PopID();

                dl.AddText(
                    new Vector2(pos.x + availW - toggleW + 2f, txtY),
                    MsrImGuiStyle.ToU32(hovered ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted),
                    toggleLbl);

                if (clicked)
                {
                    for (int i = 0; i < siteSnap.Groups.Count; i++)
                    {
                        string k = $"CLST:{siteSnap.ScopeId}:{siteSnap.Groups[i].GroupName}";
                        if (anyExpanded) _collapsedKeys.Add(k);
                        else _collapsedKeys.Remove(k);
                    }
                }
            }
            else
            {
                ImGui.Dummy(new Vector2(availW, rowH));
            }
        }

        private enum TreeRowStyle
        {
            Primary = 0,
            SiteHeader = 1,
            ClusterHeader = 2,
            Leaf = 3
        }

        private static bool DrawNavRow(
            string id,
            TreeRowStyle style,
            int indent,
            bool hasChildren,
            bool isExpanded,
            bool selected,
            Vector4 dotColor,
            string label,
            string rightText,
            Vector4 rightColor,
            bool useBorderedPill,
            out bool chevronToggled)
        {
            chevronToggled = false;
            float lh = MsrImGuiWidgets.LineHeight;
            float rowH = style == TreeRowStyle.Leaf
                ? Mathf.Ceil(lh + 9f)
                : Mathf.Ceil(lh + 13f);
            const float indentStep = 14f;

            float availW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x);
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(availW, rowH);

            ImGui.PushID(id);
            bool clicked = ImGui.InvisibleButton("##VeRow", new Vector2(availW, rowH));
            bool hovered = ImGui.IsItemHovered();
            ImGui.PopID();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            // Row background & crisp framing by hierarchy tier
            if (selected)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.CardSelectedBg), 4f);
                dl.AddRectFilled(
                    new Vector2(pos.x, pos.y + 3f),
                    new Vector2(pos.x + 3f, max.y - 3f),
                    MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentOrange),
                    1.5f);
            }
            else if (hovered)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.CardHoverBg), 4f);
            }
            else if (style == TreeRowStyle.SiteHeader)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.TableHdrBg), 4f);
                dl.AddRect(pos, max, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.55f), 4f, 1f);
            }
            else if (style == TreeRowStyle.ClusterHeader)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.CardBg, 0.78f), 4f);
                dl.AddRect(pos, max, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.BorderSubtle, 0.45f), 4f, 1f);
            }

            // Subtle vertical tree guide line directly beneath the parent chevron
            if (style == TreeRowStyle.Leaf && indent >= 1)
            {
                float gx = pos.x + 12f + (indent - 1) * indentStep;
                dl.AddLine(
                    new Vector2(gx, pos.y),
                    new Vector2(gx, max.y),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.BorderSubtle, 0.50f),
                    1f);
            }

            float leftX = pos.x + 8f + indent * indentStep;
            float cy = pos.y + rowH * 0.5f;
            float chevronZoneW = 14f;

            if (hasChildren)
            {
                Vector2 cCenter = new Vector2(leftX + 4f, cy);
                uint chevCol = MsrImGuiStyle.ToU32(selected || hovered ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary);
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

            float dotRadius = style == TreeRowStyle.Leaf ? 2.4f : 3.4f;
            float dotX = leftX + (hasChildren ? chevronZoneW : 2f) + 3f;
            dl.AddCircleFilled(new Vector2(dotX, cy), dotRadius, MsrImGuiStyle.ToU32(dotColor), 10);

            // Right-aligned metadata: crisp bordered pill ONLY for high-signal badges, calm text everywhere else
            float rightReserveW = 0f;
            if (!string.IsNullOrEmpty(rightText))
            {
                Vector2 rSize = ImGui.CalcTextSize(rightText);
                if (useBorderedPill)
                {
                    float padX = 6f;
                    float pillW = Mathf.Ceil(rSize.x + padX * 2f);
                    float pillH = Mathf.Min(rowH - 4f, Mathf.Ceil(lh + 4f));
                    float py = pos.y + (rowH - pillH) * 0.5f;
                    Vector2 pMin = new Vector2(max.x - pillW - 6f, py);
                    Vector2 pMax = new Vector2(max.x - 6f, py + pillH);
                    dl.AddRectFilled(pMin, pMax, MsrImGuiStyle.WithAlpha(rightColor, 0.12f), 3f);
                    dl.AddRect(pMin, pMax, MsrImGuiStyle.WithAlpha(rightColor, 0.55f), 3f, 1f);
                    dl.AddText(
                        new Vector2(pMin.x + padX, py + (pillH - lh) * 0.5f),
                        MsrImGuiStyle.ToU32(rightColor),
                        rightText);
                    rightReserveW = pillW + 10f;
                }
                else
                {
                    float rx = max.x - rSize.x - 8f;
                    float ry = pos.y + (rowH - lh) * 0.5f;
                    dl.AddText(new Vector2(rx, ry), MsrImGuiStyle.ToU32(rightColor), rightText);
                    rightReserveW = rSize.x + 14f;
                }
            }

            float txtX = dotX + (style == TreeRowStyle.Leaf ? 8f : 9f);
            float txtBudget = Mathf.Max(40f, (max.x - rightReserveW - 6f) - txtX);
            float txtY = pos.y + (rowH - lh) * 0.5f;
            Vector4 labelCol = selected || style == TreeRowStyle.SiteHeader || style == TreeRowStyle.ClusterHeader || style == TreeRowStyle.Primary
                ? MsrImGuiStyle.TextPrimary
                : MsrImGuiStyle.TextSecondary;
            dl.AddText(
                new Vector2(txtX, txtY),
                MsrImGuiStyle.ToU32(labelCol),
                MsrImGuiWidgets.TruncateToWidth(label, txtBudget));

            return clicked;
        }
    }
}
