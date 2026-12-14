using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 3: Master–Detail Server Groups / Clusters hub.
    /// Left pane provides group creation, live health/load/lease overview cards with bottom utilization
    /// micro-bars, and the Unassigned Servers pool; right pane hosts <see cref="MsrGroupDetailView"/>.
    /// </summary>
    internal sealed class MsrGroupsTab : IMsrConsoleTab
    {
        private string _newGroupNameInput = string.Empty;
        private MsrTimedBanner _feedback;
        private readonly MsrGroupMembersView _membersView = new MsrGroupMembersView();
        private readonly MsrGroupDetailView _detailView;

        public MsrGroupsTab()
        {
            _detailView = new MsrGroupDetailView(_membersView);
        }

        public MsrConsoleTabId Id => MsrConsoleTabId.Groups;

        public string GetTabLabel(MsrConsoleContext ctx)
        {
            return (ctx.Snapshot != null && ctx.Snapshot.Groups.Count > 0)
                ? $"Groups ({ctx.Snapshot.Groups.Count})"
                : "Groups";
        }

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _newGroupNameInput = string.Empty;
            _feedback.Clear();
            _detailView.Reset();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx) { }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx)
        {
            _detailView.OnViewOnlyEnforced();
        }

        public bool TryHandleEscape(MsrConsoleContext ctx)
        {
            return _detailView.TryHandleEscape();
        }

        public void OnClose(MsrConsoleContext ctx)
        {
            _detailView.OnViewOnlyEnforced();
        }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            if (snap.Racks.Count == 0 && snap.Groups.Count == 0)
            {
                ctx.DrawNoRacksNotice();
                return;
            }

            List<MsrActiveContract> netContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            List<MsrHypervisorEngine.MsrRdVmEntry> netRdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(snap);

            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float minLeftW = Mathf.Ceil(ImGui.CalcTextSize("29C · 12S · 8 Con · 1.1 THz").x + 56f);
            float maxLeftW = Mathf.Max(minLeftW + 50f, Mathf.Floor(totalAvailW * 0.28f));
            float leftW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.24f), minLeftW, maxLeftW);
            float hardCapLeftW = Mathf.Max(275f, Mathf.Floor(totalAvailW * 0.34f));
            if (leftW > hardCapLeftW) leftW = hardCapLeftW;

            // --- PANE 1: Server Group List + Create Input + Unassigned Pool ---
            if (ImGui.BeginChild("##GroupListPane", new Vector2(leftW, 0f), true))
            {
                MsrImGuiWidgets.SectionHeader($"SERVER GROUPS ({snap.Groups.Count})", "N+1 Clusters", MsrImGuiStyle.AccentOrange);
                ImGui.Spacing();

                float createBtnW = MsrImGuiWidgets.MeasureButtonWidth("Create");
                float inputW = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - createBtnW - MsrImGuiStyle.ItemSpacing.x);
                bool enterCreate = MsrImGuiWidgets.InputTextWithPlaceholder(
                    "##NewGroupInput",
                    ref _newGroupNameInput,
                    MsrServerGroups.MaxGroupNameLength,
                    "New group name...",
                    inputW,
                    ImGuiInputTextFlags.EnterReturnsTrue);

                ImGui.SameLine();
                if (ctx.ControlButton("Create##CreateGrpBtn", MsrImGuiStyle.ToneOk) || (enterCreate && !ctx.ViewOnly))
                {
                    string clean = MsrServerGroups.SanitizeGroupName(_newGroupNameInput);
                    if (string.IsNullOrEmpty(clean))
                    {
                        _feedback.Show("Enter a group name (1–24 chars).", 4.0f, MsrImGuiStyle.StatusWarn);
                    }
                    else
                    {
                        bool existed = ctx.FindGroup(clean) != null;
                        ctx.Motherboard.SendDefineGroup(clean);
                        ctx.SelectGroupOptimistic(clean);
                        _newGroupNameInput = string.Empty;
                        _detailView.OnGroupSwitched();
                        _feedback.Show(existed ? $"Selected existing group '{clean}'." : $"Created group '{clean}'.", 4.0f, MsrImGuiStyle.StatusOk);
                        ctx.RequestRefresh();
                    }
                }

                _feedback.Draw(ellipsis: true);
                ImGui.Spacing();

                if (snap.Groups.Count == 0)
                {
                    MsrImGuiWidgets.InfoBox(
                        "NoGroupsYetInfo",
                        "No Server Groups defined",
                        "Create a Group above (e.g. 'Cloud-Prod', 'AI-Cluster', 'Archive-SAN') to pool Compute and Storage Servers for multi-contract allocation and N+1 failover.",
                        MsrImGuiStyle.TextSecondary);
                }
                else
                {
                    for (int i = 0; i < snap.Groups.Count; i++)
                    {
                        DrawGroupListCard(ctx, snap, snap.Groups[i], i);
                    }
                }

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                MsrGroupSnapshot un = snap.UnassignedGroup;
                bool unSel = string.IsNullOrEmpty(ctx.SelectedGroupName);
                if (MsrImGuiWidgets.SelectableCard(
                        "grp_unassigned_pool",
                        "Unassigned Servers",
                        $"{un.ComputeCount} Compute · {un.StorageCount} Storage",
                        un.MemberCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOff,
                        selected: unSel,
                        rightTag: $"{un.MemberCount} SRV",
                        rightTagColor: un.MemberCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted))
                {
                    ctx.OpenGroup(string.Empty);
                    _detailView.OnGroupSwitched();
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 2: Selected Group Detail or Unassigned Pool ---
            if (ImGui.BeginChild("##GroupDetailPane", Vector2.zero, true))
            {
                MsrGroupSnapshot selGrp = ctx.FindSelectedOrPendingGroup();
                if (selGrp != null)
                    _detailView.Draw(ctx, selGrp, netContracts, netRdVms, ref _feedback);
                else
                    MsrGroupMembersView.DrawUnassignedPool(ctx, snap.UnassignedGroup);
            }
            ImGui.EndChild();
        }

        private void DrawGroupListCard(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrGroupSnapshot grp, int index)
        {
            bool isSel = !string.IsNullOrEmpty(ctx.SelectedGroupName) &&
                         string.Equals(ctx.SelectedGroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase);

            if (MsrGroupSummaryCard.Draw(snap, grp, $"grp_{index}", selected: isSel, showPeakPercentInSubtitle: false))
            {
                ctx.OpenGroup(grp.GroupName);
                _detailView.OnGroupSwitched();
            }
        }
    }
}
