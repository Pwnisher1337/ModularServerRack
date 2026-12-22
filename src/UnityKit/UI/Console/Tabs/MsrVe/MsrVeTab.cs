using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 3 (MSR-VE): Unified Virtual Infrastructure, SDN, Cluster HA/Auto-DRS, VLANs &amp; Multi-Site Tunnels.
    /// Left pane hosts <see cref="MsrVeExplorerTreeView"/>; right pane hosts focused inspectors for
    /// Datacenter, Site Firewall &amp; SDN, Cluster Summary, Compute Nodes, Storage SAN, VLANs, Workloads, and Unassigned.
    /// </summary>
    internal sealed class MsrVeTab : IMsrConsoleTab
    {
        private readonly MsrVeExplorerTreeView _explorerView = new MsrVeExplorerTreeView();
        private readonly MsrVeDatacenterView _datacenterView = new MsrVeDatacenterView();
        private readonly MsrVeSiteSecurityView _siteSecurityView = new MsrVeSiteSecurityView();
        private readonly MsrVeClusterSummaryView _clusterSummaryView = new MsrVeClusterSummaryView();
        private readonly MsrVeClusterPoliciesView _clusterPoliciesView = new MsrVeClusterPoliciesView();
        private readonly MsrVeNodesView _nodesView = new MsrVeNodesView();
        private readonly MsrVeStorageView _storageView = new MsrVeStorageView();
        private readonly MsrHardwareAssignView _siteAssignView = new MsrHardwareAssignView();
        private readonly MsrVmViewState _workloadVmViewState = new MsrVmViewState();
        private readonly List<MsrActiveContract> _clusterContracts = new List<MsrActiveContract>();

        // Inline cross-site / cross-cluster / VLAN re-tag selector state inside ClusterWorkloads
        private int _migContractId;
        private long _migDestScopeId;
        private string _migDestCluster = string.Empty;
        private int _migDestVlanId = 1;

        private MsrTimedBanner _feedback;

        public MsrConsoleTabId Id => MsrConsoleTabId.MsrVe;

        public bool IsVisible(MsrConsoleContext ctx) => true;

        public string GetTabLabel(MsrConsoleContext ctx)
        {
            int issues = CountIssues(ctx);
            if (issues > 0) return $"MSR-VE (!{issues})";
            return (ctx?.Snapshot != null && ctx.Snapshot.Groups.Count > 0)
                ? $"MSR-VE ({ctx.Snapshot.Groups.Count})"
                : "MSR-VE";
        }

        public static int CountIssues(MsrConsoleContext ctx)
        {
            if (ctx?.Snapshot == null) return 0;
            int count = 0;

            MsrNetworkSnapshot local = ctx.Snapshot;
            if (local.SdnDiagnostics.HasBridgedFault) count++;
            for (int i = 0; i < local.Groups.Count; i++)
            {
                if (local.Groups[i].IsSplitQuorumFault) count++;
            }

            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                if (ls == null) continue;
                if (ls.TunnelStatus == MsrTunnelStatus.BlockedSecurityMismatch ||
                    ls.TunnelStatus == MsrTunnelStatus.InvalidatedAuthEpoch)
                {
                    count++;
                }
                if (ls.IsUp && ls.Snapshot != null)
                {
                    if (ls.Snapshot.SdnDiagnostics.HasBridgedFault) count++;
                    for (int g = 0; g < ls.Snapshot.Groups.Count; g++)
                    {
                        if (ls.Snapshot.Groups[g].IsSplitQuorumFault) count++;
                    }
                }
            }
            return count;
        }

        internal void SetPreviewNodesGroupByRack(bool groupByRack) => _nodesView.GroupByRack = groupByRack;
        internal void SetPreviewSelectedStorageServer(long storageRefId, string groupName) => _storageView.SelectServerForPreview(storageRefId, groupName);
        internal void SetPreviewStorageLayout(int groupMode, List<long> checkedRefIds, string openPopup = null) => _storageView.SetPreviewLayout(groupMode, checkedRefIds, openPopup);

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _explorerView.Reset();
            _datacenterView.ClearConfirmations();
            _siteSecurityView.Reset(ctx);
            _clusterSummaryView.Reset();
            _clusterPoliciesView.Reset();
            _nodesView.Reset();
            _storageView.Reset();
            _siteAssignView.Reset();
            _workloadVmViewState.Reset();
            _migContractId = 0;
            _feedback.Clear();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx)
        {
            _siteSecurityView.SyncFirewallEditBuffer(ctx);
        }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx)
        {
            _datacenterView.ClearConfirmations();
            _siteSecurityView.ClearConfirmations();
            _clusterSummaryView.OnViewOnlyEnforced();
            _clusterPoliciesView.OnViewOnlyEnforced();
            _siteAssignView.ClearConfirmations();
        }

        public bool TryHandleEscape(MsrConsoleContext ctx)
        {
            if (_datacenterView.TryHandleEscape()) return true;
            if (_siteAssignView.TryHandleEscape()) return true;
            if (_siteSecurityView.TryHandleEscape()) return true;
            if (_clusterSummaryView.TryHandleEscape()) return true;
            if (_clusterPoliciesView.TryHandleEscape()) return true;
            if (_storageView.TryHandleEscape()) return true;
            if (_migContractId > 0)
            {
                _migContractId = 0;
                return true;
            }
            return false;
        }

        public void OnClose(MsrConsoleContext ctx)
        {
            _datacenterView.ClearConfirmations();
            _siteSecurityView.ClearConfirmations();
            _clusterSummaryView.OnViewOnlyEnforced();
            _clusterPoliciesView.OnViewOnlyEnforced();
        }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot localSnap = ctx.Snapshot;
            if (localSnap == null) return;

            if (localSnap.Racks.Count == 0 && localSnap.Groups.Count == 0 && ctx.LinkedSites.Count == 0)
            {
                ctx.DrawNoRacksNotice();
                return;
            }

            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float leftW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.23f), 300f, 430f);

            // --- LEFT PANE: MSR-VE Hierarchical Explorer Tree ---
            if (ImGui.BeginChild("##MsrVeTreePane", new Vector2(leftW, 0f), true))
            {
                _explorerView.Draw(ctx, ref _feedback);
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- RIGHT PANE: Context-Sensitive Inspector ---
            if (ImGui.BeginChild("##MsrVeDetailPane", Vector2.zero, true))
            {
                DrawSelectedInspector(ctx);
                MsrVeNodeKind selKind = ctx.MsrVeSelection.Kind;
                float toastBottomOffset = (selKind == MsrVeNodeKind.ClusterStorage || selKind == MsrVeNodeKind.SiteUnassigned)
                    ? (MsrImGuiWidgets.FrameHeight + 36f)
                    : 0f;
                _feedback.DrawOverlayToast(toastBottomOffset);
            }
            ImGui.EndChild();
        }

        private void DrawSelectedInspector(MsrConsoleContext ctx)
        {
            MsrVeTreeSelection sel = ctx.MsrVeSelection;
            if (sel.Kind == MsrVeNodeKind.DatacenterRoot)
            {
                _datacenterView.Draw(ctx, ref _feedback);
                return;
            }

            MsrNetworkSnapshot targetSnap = ctx.GetSiteSnapshot(sel.SiteScopeId, allowPaused: true) ?? ctx.Snapshot;
            MsrRack12U anchorRack = ctx.GetAnchorRackForSnapshot(targetSnap);

            if (sel.Kind == MsrVeNodeKind.SiteRoot || sel.Kind == MsrVeNodeKind.SiteFirewallAndTunnels || sel.Kind == MsrVeNodeKind.ClusterVlans)
            {
                if (sel.Kind == MsrVeNodeKind.ClusterVlans)
                    ctx.SiteNetworkSubTab = MsrSiteNetworkSubTab.VlansAndTraffic;
                _siteSecurityView.Draw(ctx, targetSnap, anchorRack, ref _feedback);
                return;
            }

            if (sel.Kind == MsrVeNodeKind.SiteUnassigned)
            {
                MsrImGuiWidgets.BadgedSectionHeader(
                    $"HARDWARE & POOL ASSIGNMENT — {targetSnap.NetworkName}",
                    "Batch-assign unassigned servers or reorganize idle hosts safely across VE pools",
                    targetSnap.UnassignedGroup.MemberCount > 0 ? $"{targetSnap.UnassignedGroup.MemberCount} UNASSIGNED" : "ALL ASSIGNED",
                    targetSnap.UnassignedGroup.MemberCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk,
                    null,
                    MsrImGuiStyle.AccentOrange,
                    helpCtx: ctx,
                    helpTopic: MsrGuideTopicId.ClustersAndRoles);
                ImGui.Spacing();
                _siteAssignView.EnsureEmbeddedTargetValid(targetSnap);
                _siteAssignView.Draw(ctx, targetSnap, isPopup: false, ref _feedback);
                return;
            }

            MsrGroupSnapshot selGrp = MsrConsoleContext.FindGroup(targetSnap, sel.ClusterName)
                                   ?? ctx.FindSelectedOrPendingGroup(targetSnap);
            if (selGrp == null)
            {
                _siteSecurityView.Draw(ctx, targetSnap, anchorRack, ref _feedback);
                return;
            }

            DrawClusterSubSectionBar(ctx, targetSnap, selGrp, sel.Kind);
            ImGui.Spacing();

            switch (sel.Kind)
            {
                case MsrVeNodeKind.ClusterNodes:
                    _nodesView.Draw(ctx, targetSnap, anchorRack, selGrp, ref _feedback);
                    break;
                case MsrVeNodeKind.ClusterStorage:
                    _storageView.Draw(ctx, targetSnap, anchorRack, selGrp, ref _feedback);
                    break;
                case MsrVeNodeKind.ClusterWorkloads:
                    DrawClusterWorkloadsSection(ctx, targetSnap, anchorRack, selGrp);
                    break;
                case MsrVeNodeKind.ClusterPolicies:
                    _clusterPoliciesView.Draw(ctx, targetSnap, anchorRack, selGrp, ref _feedback);
                    break;
                default:
                    _clusterSummaryView.Draw(ctx, targetSnap, anchorRack, selGrp, ref _feedback);
                    break;
            }
        }

        private static void DrawClusterSubSectionBar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            MsrVeNodeKind activeKind)
        {
            long scopeId = snap.ScopeId;
            MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);
            int vmCnt = alloc.TotalVmCount + alloc.RdVmCount;

            string[] labels =
            {
                $"Summary##msrs_{grp.GroupName}",
                $"Nodes ({grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts})##msrn_{grp.GroupName}",
                grp.PlannedMaintStorageCount > 0
                    ? $"Storage ({grp.OnlineActiveStorageCount}/{grp.StorageCount})##msrst_{grp.GroupName}"
                    : $"Storage ({grp.OnlineStorageCount})##msrst_{grp.GroupName}",
                vmCnt > 0 ? $"Workloads ({alloc.ActiveContractCount} · {vmCnt} VM)##msrwk_{grp.GroupName}" : $"Workloads ({alloc.ActiveContractCount})##msrwk_{grp.GroupName}",
                $"Policies##msrpol_{grp.GroupName}"
            };
            MsrVeNodeKind[] kinds =
            {
                MsrVeNodeKind.ClusterRoot,
                MsrVeNodeKind.ClusterNodes,
                MsrVeNodeKind.ClusterStorage,
                MsrVeNodeKind.ClusterWorkloads,
                MsrVeNodeKind.ClusterPolicies
            };

            MsrNav.SubTabsBegin("##msr_cluster_subtabs");
            for (int i = 0; i < kinds.Length; i++)
            {
                if (i > 0) ImGui.SameLine();
                bool isCur = activeKind == kinds[i];
                if (MsrNav.SubTab(labels[i], isCur))
                    ctx.OpenCluster(grp.GroupName, kinds[i], scopeId);
            }
            MsrNav.SubTabsEnd();

            if (!ctx.ViewOnly)
            {
                int unCnt = snap.UnassignedGroup.MemberCount;
                string assLbl = unCnt > 0
                    ? $"+ Assign Hardware ({unCnt})##msrass_{grp.GroupName}"
                    : $"+ Assign Hardware##msrass_{grp.GroupName}";
                float assW = MsrImGuiWidgets.MeasureButtonWidth(assLbl) + 4f;
                ImGui.SameLine();
                if (assW + 8f > ImGui.GetContentRegionAvail().x)
                {
                    assLbl = unCnt > 0 ? $"+ Assign ({unCnt})##msrass_{grp.GroupName}" : $"+ Assign##msrass_{grp.GroupName}";
                    assW = MsrImGuiWidgets.MeasureButtonWidth(assLbl) + 4f;
                }
                MsrImGuiWidgets.AlignRight(assW, minGap: 8f);
                if (MsrImGuiWidgets.Button(assLbl, unCnt > 0 ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark))
                {
                    MsrAssignTypeFilter tf = activeKind == MsrVeNodeKind.ClusterNodes ? MsrAssignTypeFilter.Compute
                                           : activeKind == MsrVeNodeKind.ClusterStorage ? MsrAssignTypeFilter.Storage
                                           : MsrAssignTypeFilter.All;
                    ctx.HardwareAssignPopup.OpenForCluster(snap, grp.GroupName, tf);
                }
            }
        }

        private void DrawClusterWorkloadsSection(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp)
        {
            List<MsrActiveContract> netContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            List<MsrHypervisorEngine.MsrRdVmEntry> netRdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(snap);
            MsrGroupAllocation grpAlloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);

            _clusterContracts.Clear();
            int groupRdVmCount = 0;
            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                bool inGrp = string.Equals(c.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                bool migIn = c.Phase == MsrContractPhase.Migrating &&
                             string.Equals(c.MigratingToGroup, grp.GroupName, StringComparison.OrdinalIgnoreCase) &&
                             (c.MigratingToScopeId == 0L || c.MigratingToScopeId == snap.ScopeId);
                if (inGrp || migIn)
                    _clusterContracts.Add(c);
            }
            for (int i = 0; i < netRdVms.Count; i++)
            {
                if (string.Equals(netRdVms[i].GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase))
                    groupRdVmCount++;
            }

            MsrImGuiWidgets.BadgedSectionHeader(
                $"CONTRACTS ON '{grp.GroupName}' ({_clusterContracts.Count})",
                grpAlloc.IncomingMigrationCount > 0 ? $"+{grpAlloc.IncomingMigrationCount} migrating in" : "Click Inspect or Migrate for cross-cluster / cross-site movement",
                _clusterContracts.Count > 0 ? $"{_clusterContracts.Count} ACTIVE" : "IDLE",
                _clusterContracts.Count > 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted,
                null,
                MsrImGuiStyle.TextPrimary);
            ImGui.Spacing();

            if (!ctx.ViewOnly && grpAlloc.ActiveContractCount > 0 && snap.Groups.Count > 1)
            {
                if (MsrGroupPicker.DrawAnnotatedGroupCombo(
                        snap,
                        "##VeWkEvacCombo",
                        "Evacuate All Contracts to...",
                        selectedGroup: null,
                        evaluateGroup: dst =>
                        {
                            MsrActiveContract ded = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, dst.GroupName);
                            bool ok = ded == null && dst.OnlineComputeCount > 0;
                            string lbl = ded != null
                                ? $"{dst.GroupName}  [Exclusively leased]"
                                : dst.OnlineComputeCount <= 0
                                    ? $"{dst.GroupName}  [No online Compute]"
                                    : $"{dst.GroupName}  ({dst.OnlineComputeCount}C · {MsrHardwareSpecs.FormatCapacityGb(dst.OnlineRamGb)} · {MsrHardwareSpecs.FormatStorageTb(dst.OnlineStorageTb)})";
                            return (ok, lbl);
                        },
                        out string destGroup,
                        excludeGroup: grp.GroupName,
                        disableNonReady: true,
                        minWidth: 220f))
                {
                    if (!ctx.GuardPreviewMutation($"Evacuate {grp.GroupName} -> {destGroup}"))
                    {
                        ctx.Motherboard.SendEvacuateGroup(anchorRack, grp.GroupName, destGroup);
                        _feedback.Show($"Started evacuating '{grp.GroupName}' -> '{destGroup}'.", 4.5f, MsrImGuiStyle.AccentOrange);
                        ctx.RequestRefresh();
                    }
                }
                ImGui.SameLine();
            }

            if (MsrImGuiWidgets.Button("Browse Offers##VeWkOffers", MsrImGuiStyle.TonePrimary))
                ctx.OpenContracts(MsrContractsSubTab.Offers);
            if (grpAlloc.TotalVmCount + groupRdVmCount > 0)
            {
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Open in Monitoring##VeWkMon", MsrImGuiStyle.ToneDark))
                    ctx.OpenMonitoring(MsrMonitoringSubTab.AllVms, grp.GroupName);
            }

            ImGui.Spacing();

            if (_clusterContracts.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeNoContractsInfo",
                    $"No active client contracts on '{grp.GroupName}'",
                    groupRdVmCount > 0
                        ? $"This cluster is running {groupRdVmCount} preemptible R&D worker VM(s) on idle headroom. Accept an Offer in Contracts to start earning Credits."
                        : "Accept an Offer in Contracts targeting this cluster to start hosting VMs and earning Credits.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "IDLE");
            }
            else
            {
                DrawClusterContractsTable(ctx, snap, anchorRack, grp);
            }

            if (_migContractId > 0)
            {
                MsrActiveContract migTarget = null;
                for (int i = 0; i < _clusterContracts.Count; i++)
                {
                    if (_clusterContracts[i].ContractId == _migContractId) { migTarget = _clusterContracts[i]; break; }
                }
                if (migTarget != null)
                {
                    ImGui.Spacing();
                    DrawCrossSiteMigrationBar(ctx, snap, anchorRack, migTarget);
                }
                else
                {
                    _migContractId = 0;
                }
            }

            ImGui.Spacing();

            int totalGroupVms = grpAlloc.TotalVmCount + groupRdVmCount;
            string vmHint = groupRdVmCount > 0
                ? $"{grpAlloc.RunningVmCount}/{grpAlloc.TotalVmCount} contract VMs + {groupRdVmCount} R&D VMs (yield automatically)"
                : $"{grpAlloc.RunningVmCount}/{grpAlloc.TotalVmCount} contract VMs online · Click 'PIN x' to unpin or 'Move' to migrate";
            MsrImGuiWidgets.BadgedSectionHeader(
                $"LIVE VMs IN '{grp.GroupName}' ({totalGroupVms})",
                vmHint,
                grpAlloc.HasCpuContention ? "CPU OVER!" : (totalGroupVms > 0 ? "LIVE" : "NONE"),
                grpAlloc.HasCpuContention ? MsrImGuiStyle.StatusErr : (totalGroupVms > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted),
                null,
                MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            if (totalGroupVms == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No VMs are currently running in this MSR-VE cluster.");
            }
            else
            {
                MsrVmTableView.DrawGroupedOrFlatNetworkVms(
                    ctx,
                    $"##VeLiveVmsTbl_{grp.GroupName}",
                    netContracts,
                    netRdVms,
                    grp.GroupName,
                    _workloadVmViewState);
            }
        }

        private void DrawClusterContractsTable(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float stW = Mathf.Max(110f, MsrImGuiWidgets.MeasureBadgeWidth("FLOOR BREACH") + st.CellPadding.x * 2f + 4f);
            float vlanW = Mathf.Max(82f, MsrImGuiWidgets.MeasureBadgeWidth("VLAN 4094") + st.CellPadding.x * 2f);
            float rateW = Mathf.Max(105f, ImGui.CalcTextSize("+99,999 Cr/hr").x + st.CellPadding.x * 2f + 8f);
            float migW = MsrImGuiWidgets.MeasureButtonWidth("Migrate");
            float inspW = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float actW = migW + st.ItemSpacing.x + inspW + st.CellPadding.x * 2f + 12f;

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##VeContractsTbl_{grp.GroupName}", 7, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("VLAN", ImGuiTableColumnFlags.WidthFixed, vlanW);
                ImGui.TableSetupColumn("Contract & Client", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Payout", ImGuiTableColumnFlags.WidthFixed, rateW);
                ImGui.TableSetupColumn("SLA / Progress", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                ImGui.TableSetupColumn("Footprint", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
                MsrKit.TableHeaders();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < _clusterContracts.Count; i++)
                {
                    MsrActiveContract c = _clusterContracts[i];
                    (string phTxt, Vector4 phCol) = MsrConsoleFormatters.GetContractPhaseBadge(c);
                    int dispPay = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrDifficultyProfile.EffectivePayoutMult));

                    ImGui.PushID(c.ContractId);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(phTxt, phCol);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.Badge($"VLAN {c.VlanId}", c.VlanId > 1 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextSecondary);

                    ImGui.TableSetColumnIndex(2);
                    MsrConsoleFormatters.DrawDiurnalBadge(c.DiurnalProfile);
                    ImGui.SameLine(0f, 5f);
                    if (c.IsDedicatedGroup)
                    {
                        MsrImGuiWidgets.Badge("DED", MsrImGuiStyle.GetTierVec(4));
                        ImGui.SameLine(0f, 5f);
                    }
                    bool migIn = c.Phase == MsrContractPhase.Migrating &&
                                 string.Equals(c.MigratingToGroup, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                    string titleTxt = migIn ? $"[Incoming] {c.Title} ({c.ClientName})" : $"{c.Title} ({c.ClientName})";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, titleTxt);

                    ImGui.TableSetColumnIndex(3);
                    if (c.Mode == MsrWorkloadMode.SlaContinuous)
                    {
                        if (c.Phase == MsrContractPhase.Downloading)
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"Nom +{dispPay:N0}/hr");
                        else if (c.IsSlaPayoutSuspended)
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, "0 Cr/hr");
                        else
                        {
                            int livePay = MsrMeteredBilling.GetDisplayLiveSlaRateInt(c, MsrDifficultyProfile.EffectivePayoutMult, MsrHypervisorEngine.MarketRateMultiplier);
                            MsrImGuiWidgets.TextColored(c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentOrange, $"+{livePay:N0} Cr/hr");
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.UnitCompute, $"{dispPay:N0} Cr");
                    }

                    ImGui.TableSetColumnIndex(4);
                    if (c.Phase == MsrContractPhase.Migrating)
                        MsrImGuiWidgets.UsageBar(c.MigrationFraction, $"MIG {c.MigrationFraction * 100f:F0}%", MsrImGuiStyle.AccentOrange);
                    else if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading)
                        MsrImGuiWidgets.UsageBar(c.TransferFraction, $"{(c.Phase == MsrContractPhase.Downloading ? "DL" : "UP")} {c.TransferFraction * 100f:F0}%", phCol);
                    else if (c.Mode == MsrWorkloadMode.BatchJob)
                        MsrImGuiWidgets.UsageBar(c.BatchFraction, $"Batch {c.BatchFraction * 100f:F0}%", MsrImGuiStyle.UnitCompute);
                    else
                        MsrImGuiWidgets.UsageBar(c.SlaHealth / 100f, $"SLA {c.SlaHealth:F0}%", c.SlaHealth < 50f ? MsrImGuiStyle.StatusErr : c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk);

                    ImGui.TableSetColumnIndex(5);
                    string gpu = c.TotalGpuCores > 0 ? $" · {c.TotalGpuCores} vGPU" : string.Empty;
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, $"{c.RunningVmCount}/{c.Vms.Count} VM · {c.TotalCpuCores}v · {MsrHardwareSpecs.FormatCapacityGb(c.TotalRamGb)}{gpu}");

                    ImGui.TableSetColumnIndex(6);
                    if (c.Phase == MsrContractPhase.Migrating)
                    {
                        if (ctx.ControlButton($"Cancel##vcanc_{c.ContractId}", MsrImGuiStyle.ToneDanger, minWidth: migW))
                        {
                            ctx.Motherboard.SendCancelContractMigration(c.ContractId);
                            _feedback.Show($"Cancelled migration for '{c.Title}'.", 4.0f, MsrImGuiStyle.StatusWarn);
                            ctx.RequestRefresh();
                        }
                    }
                    else if (c.Phase == MsrContractPhase.Running)
                    {
                        if (ctx.ControlButton($"Migrate##vmig_{c.ContractId}", _migContractId == c.ContractId ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: migW))
                        {
                            if (_migContractId == c.ContractId)
                            {
                                _migContractId = 0;
                            }
                            else
                            {
                                _migContractId = c.ContractId;
                                _migDestScopeId = snap.ScopeId;
                                _migDestCluster = grp.GroupName;
                                _migDestVlanId = c.VlanId;
                            }
                        }
                    }
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button($"Inspect##vinsp_{c.ContractId}", MsrImGuiStyle.TonePrimary, minWidth: inspW))
                        ctx.OpenContract(c.ContractId);

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        private void DrawCrossSiteMigrationBar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot srcSnap,
            MsrRack12U srcAnchorRack,
            MsrActiveContract c)
        {
            MsrImGuiWidgets.FramedCard(
                $"VeCrossSiteMigCard_{c.ContractId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.AccentCyan,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("LIVE MIGRATE", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"{c.Title} ({c.ClientName})");
                    ImGui.Spacing();

                    // Destination Site selector
                    if (_migDestScopeId == 0L) _migDestScopeId = srcSnap.ScopeId;
                    MsrNetworkSnapshot dstSnap = ctx.GetSiteSnapshot(_migDestScopeId, allowPaused: false) ?? srcSnap;
                    string sitePrev = dstSnap.ScopeId == srcSnap.ScopeId ? $"Site: {dstSnap.NetworkName} (Local)" : $"Site: {dstSnap.NetworkName} (Tunnel)";

                    if (MsrImGuiWidgets.BeginAutoCombo("##VeMigSiteCombo", sitePrev, minWidth: 205f))
                    {
                        if (ImGui.Selectable($"{srcSnap.NetworkName} (Same Site)##migsite_loc", dstSnap.ScopeId == srcSnap.ScopeId))
                        {
                            _migDestScopeId = srcSnap.ScopeId;
                            _migDestCluster = srcSnap.Groups.Count > 0 ? srcSnap.Groups[0].GroupName : string.Empty;
                            _migDestVlanId = 1;
                        }
                        for (int s = 0; s < ctx.LinkedSites.Count; s++)
                        {
                            MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                            if (ls == null || !ls.IsUp || ls.Snapshot == null || ls.ScopeId == srcSnap.ScopeId) continue;
                            if (ImGui.Selectable($"{ls.SiteName} ({MsrHardwareSpecs.FormatBandwidthGbps(Mathf.Min(srcSnap.TotalWanBandwidthGbps, ls.Snapshot.TotalWanBandwidthGbps))} Tunnel)##migsite_{ls.ScopeId}", dstSnap.ScopeId == ls.ScopeId))
                            {
                                _migDestScopeId = ls.ScopeId;
                                dstSnap = ls.Snapshot;
                                _migDestCluster = dstSnap.Groups.Count > 0 ? dstSnap.Groups[0].GroupName : string.Empty;
                                _migDestVlanId = 1;
                            }
                        }
                        ImGui.EndCombo();
                    }

                    ImGui.SameLine();
                    string clPrev = string.IsNullOrEmpty(_migDestCluster) ? "Select Cluster..." : $"Cluster: {_migDestCluster}";
                    if (MsrImGuiWidgets.BeginAutoCombo("##VeMigClstCombo", clPrev, minWidth: 165f))
                    {
                        for (int g = 0; g < dstSnap.Groups.Count; g++)
                        {
                            string gn = dstSnap.Groups[g].GroupName;
                            if (ImGui.Selectable($"{gn}##migcl_{g}", string.Equals(_migDestCluster, gn, StringComparison.OrdinalIgnoreCase)))
                            {
                                _migDestCluster = gn;
                                _migDestVlanId = 1;
                            }
                        }
                        ImGui.EndCombo();
                    }

                    ImGui.SameLine();
                    MsrSiteNetworkConfig dstSiteCfg = MsrHypervisorEngine.FindSiteNetworkConfig(dstSnap.ScopeId);
                    MsrVlanConfig selVlanCfg = dstSiteCfg != null ? dstSiteCfg.GetVlan(_migDestVlanId) : MsrVlanConfig.CreateDefault();
                    string vlanPrev = $"VLAN {selVlanCfg.VlanId} — {selVlanCfg.Name}";
                    if (MsrImGuiWidgets.BeginAutoCombo("##VeMigVlanCombo", vlanPrev, minWidth: 205f))
                    {
                        if (dstSiteCfg != null && dstSiteCfg.Vlans.Count > 0)
                        {
                            for (int v = 0; v < dstSiteCfg.Vlans.Count; v++)
                            {
                                MsrVlanConfig vc = dstSiteCfg.Vlans[v];
                                string tag = vc.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated ? "Iso" : "Shared";
                                if (ImGui.Selectable($"VLAN {vc.VlanId} — {vc.Name} [{MsrVeVlansView.FormatRoutingCompact(vc.RoutingMode)} · {tag}]##migvl_{vc.VlanId}", _migDestVlanId == vc.VlanId))
                                    _migDestVlanId = vc.VlanId;
                            }
                        }
                        else if (ImGui.Selectable("VLAN 1 — Default [Public · Shared]##migvl_1", _migDestVlanId == 1))
                        {
                            _migDestVlanId = 1;
                        }
                        ImGui.EndCombo();
                    }

                    bool isSameClusterVlanRetag = dstSnap.ScopeId == srcSnap.ScopeId &&
                                                  string.Equals(_migDestCluster, c.GroupName, StringComparison.OrdinalIgnoreCase) &&
                                                  MsrVlanConfig.ClampVlanId(_migDestVlanId) != MsrVlanConfig.ClampVlanId(c.VlanId);
                    string reason = string.Empty;
                    bool canMig = !string.IsNullOrEmpty(_migDestCluster) &&
                                  MsrHypervisorEngine.CanMigrateContractTo(srcSnap, dstSnap, c, _migDestCluster, _migDestVlanId, autoCreateIsolatedVlan: false, out reason);
                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(canMig ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn,
                        canMig
                            ? (isSameClusterVlanRetag
                                ? $"Instant virtual switch re-tag -> VLAN {_migDestVlanId} (zero SAN copy)"
                                : dstSnap.ScopeId != srcSnap.ScopeId
                                    ? $"Tunnel bottleneck estimate: {MsrHardwareSpecs.FormatBandwidthGbps(Mathf.Min(srcSnap.TotalWanBandwidthGbps, dstSnap.TotalWanBandwidthGbps))} WAN link -> ready"
                                    : "Intra-site LAN/SAN vMotion ready")
                            : reason);

                    ImGui.Spacing();
                    if (ctx.ControlButton(isSameClusterVlanRetag ? "Apply VLAN Re-Tag##VeStartMigBtn" : "Start Migration##VeStartMigBtn", MsrImGuiStyle.ToneOrange, disabled: !canMig))
                    {
                        ctx.Motherboard.SendMigrateContract(srcAnchorRack, c.ContractId, dstSnap.ScopeId, _migDestCluster, _migDestVlanId, autoCreateIsolatedVlan: false);
                        _feedback.Show(
                            isSameClusterVlanRetag
                                ? $"Re-tagged '{c.Title}' to Site VLAN {_migDestVlanId}."
                                : $"Started live migration for '{c.Title}' -> '{_migDestCluster}' (VLAN {_migDestVlanId}).",
                            4.5f, MsrImGuiStyle.AccentCyan);
                        _migContractId = 0;
                        ctx.RequestRefresh();
                    }
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Close##VeCloseMigBtn", MsrImGuiStyle.ToneDark))
                        _migContractId = 0;
                });
        }
    }
}
