using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Dedicated Cluster <c>Policies</c> sub-tab inside Tab 3 (MSR-VE):
    ///   1. Identity, UI Color &amp; Cluster Role (Production vs R&amp;D Lab)
    ///   2. HA Quorum, Auto-DRS, vCPU Overcommit, Host Packing &amp; SAN Provisioning (via <see cref="MsrClusterPolicyEditor"/>)
    ///   3. Cluster Operations &amp; Danger Zone (Auto-Name Unnamed, Rebalance, Evacuate, Unassign All, Delete)
    /// </summary>
    internal sealed class MsrVeClusterPoliciesView
    {
        private const string ClusterRenameKey = "msrve_cluster_pol";

        private readonly MsrInlineRenameState _renameState = new MsrInlineRenameState();
        private MsrInlineConfirmState _confirmDelete;
        private MsrInlineConfirmState _confirmUnassignAll;

        public void Reset()
        {
            _renameState.Cancel();
            _confirmDelete.Clear();
            _confirmUnassignAll.Clear();
        }

        public void OnViewOnlyEnforced()
        {
            _renameState.Cancel();
            _confirmDelete.Clear();
            _confirmUnassignAll.Clear();
        }

        public bool TryHandleEscape()
        {
            if (_renameState.IsActive) { _renameState.Cancel(); return true; }
            if (_confirmDelete.IsActive) { _confirmDelete.Clear(); return true; }
            if (_confirmUnassignAll.IsActive) { _confirmUnassignAll.Clear(); return true; }
            return false;
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            ref MsrTimedBanner feedback)
        {
            if (snap == null || grp == null) return;
            _confirmDelete.TickExpiry();
            _confirmUnassignAll.TickExpiry();

            long scopeId = snap.ScopeId;
            int curColorIdx = MsrHypervisorEngine.GetClusterColorIndex(scopeId, grp.GroupName);
            int curOvc = MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, grp.GroupName);
            MsrPlacementPolicy curPol = MsrHypervisorEngine.GetGroupPlacementPolicy(scopeId, grp.GroupName);
            float curSanThin = MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, grp.GroupName);
            bool rdOn = MsrHypervisorEngine.IsClusterResearchLab(scopeId, grp.GroupName);
            int blockingContracts = MsrHypervisorEngine.CountContractsBlockingResearchRole(scopeId, grp.GroupName);
            bool rdLocked = MsrHypervisorEngine.IsGroupBlackBoxDedicatedLocked(snap, grp.GroupName) || blockingContracts > 0;
            MsrActiveContract dedLease = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
            MsrGroupAllocation grpAlloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);

            DrawIdentityAndRoleCard(ctx, snap, anchorRack, grp, curColorIdx, rdOn, rdLocked, blockingContracts, ref feedback);
            ImGui.Spacing();
            DrawPoliciesCard(ctx, snap, anchorRack, grp, curOvc, curPol, curSanThin, dedLease, ref feedback);
            ImGui.Spacing();
            DrawOperationsAndDangerCard(ctx, snap, anchorRack, grp, grpAlloc, ref feedback);
        }

        private void DrawIdentityAndRoleCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            int curColorIdx,
            bool rdOn,
            bool rdLocked,
            int blockingContracts,
            ref MsrTimedBanner feedback)
        {
            MsrTimedBanner localFeedback = feedback;
            Vector4 accent = MsrPaintColors.IsValid(curColorIdx)
                ? MsrPaintColors.GetReadableAccent(curColorIdx)
                : (rdOn ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.AccentOrange);

            MsrImGuiWidgets.FramedCard(
                $"VePolIdentity_{snap.ScopeId}_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                accent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR);

                    if (_renameState.IsEditing(ClusterRenameKey))
                    {
                        if (_renameState.DrawBar(
                                "RenameVeClusterPol",
                                "Rename Cluster:",
                                accent,
                                MsrServerGroups.MaxGroupNameLength,
                                availW,
                                ctx.ViewOnly,
                                null,
                                out string rawNewName))
                        {
                            string cleanNew = MsrServerGroups.SanitizeGroupName(rawNewName);
                            if (!string.IsNullOrEmpty(cleanNew) && !ctx.GuardPreviewMutation($"Rename Cluster -> {cleanNew}"))
                            {
                                ctx.Motherboard.SendRenameGroup(anchorRack, grp.GroupName, cleanNew);
                                if (string.Equals(ctx.MonitoringGroupFilter, grp.GroupName, StringComparison.OrdinalIgnoreCase))
                                    ctx.MonitoringGroupFilter = cleanNew;
                                if (snap.ScopeId == ctx.Snapshot.ScopeId)
                                    ctx.SelectGroupOptimistic(cleanNew, grp.GroupName);
                                ctx.MsrVeSelection.ClusterName = cleanNew;
                                _confirmDelete.Clear();
                                localFeedback.Show($"Renamed cluster to '{cleanNew}'.", 4.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }
                        ImGui.Spacing();
                    }
                    else
                    {
                        float renW = MsrImGuiWidgets.MeasureButtonWidth("Rename");
                        float resW = rdOn ? (MsrImGuiWidgets.MeasureButtonWidth("Open Research ->") + 8f) : 0f;
                        float rightW = renW + resW + 6f;

                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextEllipsis(accent, $"IDENTITY & ROLE — {grp.GroupName}", Mathf.Max(120f, availW - rightW - 14f));
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                        if (rdOn)
                        {
                            if (MsrImGuiWidgets.Button("Open Research ->##VePolToRes", MsrImGuiStyle.ToneDark))
                                ctx.OpenResearch(MsrResearchSubTab.Clusters);
                            ImGui.SameLine(0f, 8f);
                        }
                        if (ctx.ControlButton("Rename##VePolRename", MsrImGuiStyle.ToneDark))
                        {
                            _confirmDelete.Clear();
                            _renameState.Begin(ClusterRenameKey, grp.GroupName);
                        }
                    }

                    ImGui.Spacing();

                    // Inline UI Accent Color Strip
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                        MsrPaintColors.IsValid(curColorIdx)
                            ? $"CLUSTER UI COLOR  ·  {MsrPaintColors.GetDisplayName(curColorIdx)} (UI accent only)"
                            : "CLUSTER UI COLOR  ·  Default (Auto) · UI accent only");
                    if (MsrClusterPolicyEditor.DrawInlineColorStrip($"pol_col_{snap.ScopeId}_{grp.GroupName}", curColorIdx, ctx.ViewOnly, out int pickedCol))
                    {
                        if (ctx.Motherboard == null)
                        {
                            MsrHypervisorEngine.SetClusterColorIndex(snap.ScopeId, grp.GroupName, pickedCol);
                            grp.ClusterColorIndex = pickedCol;
                            localFeedback.Show(
                                MsrPaintColors.IsValid(pickedCol)
                                    ? $"Cluster color set to {MsrPaintColors.GetDisplayName(pickedCol)}."
                                    : $"Cluster '{grp.GroupName}' reset to Default color.",
                                3.5f, MsrPaintColors.IsValid(pickedCol) ? MsrPaintColors.GetReadableAccent(pickedCol) : MsrImGuiStyle.StatusOk);
                        }
                        else if (!ctx.GuardPreviewMutation($"Cluster Color -> {MsrPaintColors.GetDisplayName(pickedCol)}"))
                        {
                            ctx.Motherboard.SendSetClusterColor(anchorRack, grp.GroupName, pickedCol);
                            grp.ClusterColorIndex = pickedCol;
                            localFeedback.Show(
                                MsrPaintColors.IsValid(pickedCol)
                                    ? $"Cluster color set to {MsrPaintColors.GetDisplayName(pickedCol)}."
                                    : $"Cluster '{grp.GroupName}' reset to Default color.",
                                3.5f, MsrPaintColors.IsValid(pickedCol) ? MsrPaintColors.GetReadableAccent(pickedCol) : MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                    }

                    ImGui.Spacing();

                    // Side-by-side Production vs R&D Lab Role Cards
                    MsrClusterRole curRole = rdOn ? MsrClusterRole.ResearchLab : MsrClusterRole.Production;
                    if (MsrClusterPolicyEditor.DrawRoleCards(
                            $"pol_role_{snap.ScopeId}_{grp.GroupName}",
                            curRole,
                            rdLocked,
                            blockingContracts,
                            ctx.ViewOnly,
                            availW,
                            out MsrClusterRole nextRole))
                    {
                        bool toLab = nextRole == MsrClusterRole.ResearchLab;
                        if (ctx.Motherboard == null)
                        {
                            if (MsrHypervisorEngine.SetClusterRole(snap.ScopeId, grp.GroupName, nextRole, out string err))
                            {
                                grp.Role = nextRole;
                                localFeedback.Show(toLab ? $"Dedicated '{grp.GroupName}' as an R&D Lab cluster." : $"Switched '{grp.GroupName}' to Production Role.",
                                    4.0f, toLab ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusOk);
                            }
                            else if (!string.IsNullOrEmpty(err))
                            {
                                localFeedback.Show(err, 4.0f, MsrImGuiStyle.StatusWarn);
                            }
                        }
                        else if (!ctx.GuardPreviewMutation($"Cluster Role -> {nextRole}"))
                        {
                            ctx.Motherboard.SendSetGroupRd(anchorRack, grp.GroupName, toLab);
                            localFeedback.Show(toLab ? $"Dedicated '{grp.GroupName}' as an R&D Lab cluster." : $"Switched '{grp.GroupName}' to Production Role.",
                                4.0f, toLab ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextSecondary);
                            ctx.RequestRefresh();
                        }
                    }
                },
                topPaintColorIndex: curColorIdx);

            feedback = localFeedback;
        }

        private void DrawPoliciesCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            int curOvc,
            MsrPlacementPolicy curPol,
            float curSanThin,
            MsrActiveContract dedLease,
            ref MsrTimedBanner feedback)
        {
            MsrTimedBanner localFeedback = feedback;
            bool drsUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs);
            int dedMaxOvc = dedLease != null ? dedLease.MaxGroupOvercommitRatio : 0;
            bool ovcOverFloor = dedMaxOvc > 0 && curOvc > dedMaxOvc;

            MsrImGuiWidgets.FramedCard(
                $"VePolSettings_{snap.ScopeId}_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                ovcOverFloor ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.BorderSubtle,
                ovcOverFloor ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitCompute,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(200f, ImGui.GetContentRegionAvail().x - padR);
                    string rebalLbl = "Rebalance Now##VePolRebal";
                    float rebalW = MsrImGuiWidgets.MeasureButtonWidth(rebalLbl);
                    float preRecW = MsrImGuiWidgets.MeasureButtonWidth("Recommended");
                    float preDedW = MsrImGuiWidgets.MeasureButtonWidth("1:1 Ded");
                    float preDnsW = MsrImGuiWidgets.MeasureButtonWidth("Dense");
                    float helpW = MsrKit.HelpButtonWidth + 6f;
                    float rightBtnsW = (ctx.ViewOnly ? 0f : (preRecW + preDedW + preDnsW + rebalW + 24f)) + helpW;

                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.UnitCompute, "HA, SCHEDULING & DENSITY", Mathf.Max(120f, availW - rightBtnsW - 12f));

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightBtnsW + padR, minGap: 8f);
                    if (!ctx.ViewOnly)
                    {
                        if (MsrImGuiWidgets.Button("Recommended##VePreRec", MsrImGuiStyle.ToneDark))
                        {
                            var p = MsrClusterPolicyDraft.CreateDefault(drsUnlocked);
                            p.ApplyRecommended(drsUnlocked);
                            ApplyPolicyChanges(ctx, snap, anchorRack, grp, curOvc, curPol, curSanThin, p, ref localFeedback);
                            localFeedback.Show($"Applied Recommended policy preset to '{grp.GroupName}'.", 3.5f, MsrImGuiStyle.StatusOk);
                        }
                        ImGui.SameLine(0f, 4f);
                        if (MsrImGuiWidgets.Button("1:1 Ded##VePreDed", MsrImGuiStyle.ToneDark))
                        {
                            var p = MsrClusterPolicyDraft.CreateDefault(drsUnlocked);
                            p.ApplyDedicated(drsUnlocked);
                            ApplyPolicyChanges(ctx, snap, anchorRack, grp, curOvc, curPol, curSanThin, p, ref localFeedback);
                            localFeedback.Show($"Applied 1:1 Dedicated preset to '{grp.GroupName}'.", 3.5f, MsrImGuiStyle.StatusOk);
                        }
                        ImGui.SameLine(0f, 4f);
                        if (MsrImGuiWidgets.Button("Dense##VePreDns", MsrImGuiStyle.ToneDark))
                        {
                            var p = MsrClusterPolicyDraft.CreateDefault(drsUnlocked);
                            p.ApplyHighDensity(drsUnlocked);
                            ApplyPolicyChanges(ctx, snap, anchorRack, grp, curOvc, curPol, curSanThin, p, ref localFeedback);
                            localFeedback.Show($"Applied High-Density preset (4:1 / Consolidated / 1.5:1 SAN) to '{grp.GroupName}'.", 3.5f, MsrImGuiStyle.StatusWarn);
                        }
                        ImGui.SameLine(0f, 10f);
                        if (ctx.ControlButton(rebalLbl, MsrImGuiStyle.TonePrimary))
                        {
                            ctx.Motherboard.SendRebalanceGroup(anchorRack, grp.GroupName);
                            localFeedback.Show($"Rebalanced '{grp.GroupName}' using {MsrHypervisorEngine.FormatPlacementPolicyShort(curPol)}.", 4.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                        ImGui.SameLine(0f, 6f);
                    }
                    MsrKit.HelpButton(ctx, MsrGuideTopicId.CpuOvercommitClocks, "PolHdr");

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    var draft = new MsrClusterPolicyDraft
                    {
                        ColorIndex = grp.ClusterColorIndex,
                        Role = grp.Role,
                        HaPolicy = grp.HaPolicy,
                        DrsMode = grp.DrsMode,
                        OvercommitRatio = curOvc,
                        PlacementPolicy = curPol,
                        SanThinRatio = curSanThin
                    };

                    string haDesc = grp.TotalRegisteredComputeHosts >= 3
                        ? $"3-Node Quorum active ({grp.OnlineActiveComputeHosts + grp.PlannedMaintComputeHosts}/{grp.QuorumNeeded} votes online)."
                        : $"Needs >= 3 Compute hosts for unattended failover ({grp.TotalRegisteredComputeHosts} currently assigned).";

                    if (MsrClusterPolicyEditor.DrawPolicyRows(
                            $"live_pol_{snap.ScopeId}_{grp.GroupName}",
                            ref draft,
                            ctx.ViewOnly,
                            drsUnlocked,
                            availW,
                            haHintOverride: haDesc,
                            onJumpResearchAutoDrs: () => ctx.OpenResearch(MsrResearchSubTab.TechTree),
                            dedicatedMaxOvercommit: dedMaxOvc))
                    {
                        ApplyPolicyChanges(ctx, snap, anchorRack, grp, curOvc, curPol, curSanThin, draft, ref localFeedback);
                    }
                });

            feedback = localFeedback;
        }

        private static void ApplyPolicyChanges(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            int prevOvc,
            MsrPlacementPolicy prevPol,
            float prevSanThin,
            MsrClusterPolicyDraft next,
            ref MsrTimedBanner feedback)
        {
            bool haOrDrsChanged = next.HaPolicy != grp.HaPolicy || next.DrsMode != grp.DrsMode;
            bool ovcChanged = next.OvercommitRatio != prevOvc;
            bool packChanged = next.PlacementPolicy != prevPol;
            bool sanChanged = Mathf.Abs(next.SanThinRatio - prevSanThin) > 0.08f;

            if (ctx.Motherboard == null)
            {
                if (haOrDrsChanged)
                {
                    MsrHypervisorEngine.SetClusterHaPolicy(snap.ScopeId, grp.GroupName, next.HaPolicy);
                    MsrHypervisorEngine.SetClusterDrsMode(snap.ScopeId, grp.GroupName, next.DrsMode);
                    grp.HaPolicy = next.HaPolicy;
                    grp.DrsMode = next.DrsMode;
                }
                if (ovcChanged) MsrHypervisorEngine.SetGroupOvercommitRatio(snap.ScopeId, grp.GroupName, next.OvercommitRatio);
                if (packChanged) MsrHypervisorEngine.SetGroupPlacementPolicy(snap.ScopeId, grp.GroupName, next.PlacementPolicy);
                if (sanChanged) MsrHypervisorEngine.SetGroupSanThinRatio(snap.ScopeId, grp.GroupName, next.SanThinRatio);
                feedback.Show($"Updated policies for '{grp.GroupName}'.", 3.5f, MsrImGuiStyle.StatusOk);
                return;
            }

            if (ctx.GuardPreviewMutation($"Update '{grp.GroupName}' policies"))
                return;

            if (haOrDrsChanged)
            {
                ctx.Motherboard.SendSetClusterHaAndDrs(anchorRack, grp.GroupName, next.HaPolicy, next.DrsMode);
                grp.HaPolicy = next.HaPolicy;
                grp.DrsMode = next.DrsMode;
            }
            if (ovcChanged) ctx.Motherboard.SendSetGroupOvercommit(anchorRack, grp.GroupName, next.OvercommitRatio);
            if (packChanged) ctx.Motherboard.SendSetGroupPlacementPolicy(anchorRack, grp.GroupName, next.PlacementPolicy);
            if (sanChanged) ctx.Motherboard.SendSetGroupSanThin(anchorRack, grp.GroupName, next.SanThinRatio);

            feedback.Show($"Saved policy update on '{grp.GroupName}'.", 3.5f, MsrImGuiStyle.StatusOk);
            ctx.RequestRefresh();
        }

        private void DrawOperationsAndDangerCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            MsrGroupAllocation grpAlloc,
            ref MsrTimedBanner feedback)
        {
            MsrTimedBanner localFeedback = feedback;
            int totalMembers = grp.Members.Count;
            int unnamedCount = MsrAutoNamingService.CountUnnamedInGroup(grp);

            MsrImGuiWidgets.FramedCard(
                $"VePolOps_{snap.ScopeId}_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "OPERATIONS & MAINTENANCE");
                    ImGui.Spacing();

                    bool drewAnyLeft = false;

                    // Deliberate Auto-Name... modal (Unnamed only / Overwrite all, optional prefix, GPU/BLG & Tier tagging)
                    if (!ctx.ViewOnly && totalMembers > 0)
                    {
                        string autoLbl = unnamedCount > 0
                            ? $"Auto-Name ({unnamedCount})...##VePolAutoName"
                            : "Auto-Name...##VePolAutoName";
                        if (MsrImGuiWidgets.Button(autoLbl, MsrImGuiStyle.ToneDark))
                            ctx.AutoNamePopup.OpenForCluster(snap, grp.GroupName);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint(
                                unnamedCount > 0
                                    ? $"Commission hostnames for {unnamedCount} unnamed unit(s) or overwrite all {totalMembers} cluster members (optional prefix & GPU/BLG tagging)."
                                    : $"Standardize or overwrite hostnames across all {totalMembers} cluster members (optional prefix & GPU/BLG tagging).",
                                MsrHintTone.Info, "COMMISSION");
                        drewAnyLeft = true;
                    }

                    // Evacuate all active contracts to another ready cluster
                    bool hasEvacuate = !ctx.ViewOnly && grpAlloc.ActiveContractCount > 0 && snap.Groups.Count > 1;
                    if (hasEvacuate)
                    {
                        if (drewAnyLeft) ImGui.SameLine(0f, 8f);
                        if (MsrGroupPicker.DrawAnnotatedGroupCombo(
                                snap, "##VePolEvacCombo", "Evacuate Contracts to...", selectedGroup: null,
                                evaluateGroup: dst =>
                                {
                                    bool ok = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, dst.GroupName) == null && dst.OnlineComputeCount > 0;
                                    return (ok, ok ? $"{dst.GroupName} ({dst.OnlineComputeCount}C · {MsrHardwareSpecs.FormatCapacityGb(dst.OnlineRamGb)})" : $"{dst.GroupName} [Unavailable]");
                                },
                                out string destGroup, excludeGroup: grp.GroupName, disableNonReady: true, minWidth: 230f))
                        {
                            if (!ctx.GuardPreviewMutation($"Evacuate {grp.GroupName} -> {destGroup}"))
                            {
                                ctx.Motherboard.SendEvacuateGroup(anchorRack, grp.GroupName, destGroup);
                                localFeedback.Show($"Started evacuating '{grp.GroupName}' -> '{destGroup}'.", 4.5f, MsrImGuiStyle.AccentOrange);
                                ctx.RequestRefresh();
                            }
                        }
                        drewAnyLeft = true;
                    }

                    // Unassign all servers when no active contracts or allocated LUNs are hosted
                    bool anyStorageHasVolumes = false;
                    for (int i = 0; i < grp.Members.Count; i++)
                    {
                        MsrUnitSnapshot mu = grp.Members[i].Unit;
                        if (mu != null && mu.Kind == MsrUnitKind.Storage2U &&
                            (mu.ArrayAllocatedTb > 0.01f || mu.ArrayHostedVolumeCount > 0 ||
                             MsrHypervisorEngine.HasStorageAllocatedVolumes(mu.ReferenceId)))
                        {
                            anyStorageHasVolumes = true;
                            break;
                        }
                    }
                    bool canUnassignAll = !ctx.ViewOnly && grp.Members.Count > 0 && grpAlloc.ActiveContractCount == 0 && !anyStorageHasVolumes;
                    if (canUnassignAll)
                    {
                        if (drewAnyLeft) ImGui.SameLine(0f, 8f);
                        if (_confirmUnassignAll.IsPending(1))
                        {
                            if (ctx.ControlButton($"Confirm Unassign ({grp.Members.Count})##VePolUnallConf", MsrImGuiStyle.ToneDanger))
                            {
                                _confirmUnassignAll.Clear();
                                for (int i = 0; i < grp.Members.Count; i++)
                                    ctx.Motherboard.SendSetUnitGroup(grp.Members[i].Unit.TargetThing, string.Empty);
                                localFeedback.Show($"Returned {grp.Members.Count} server(s) to Unassigned.", 4.5f);
                                ctx.RequestRefresh();
                            }
                            ImGui.SameLine(0f, 4f);
                            if (MsrImGuiWidgets.Button("Keep##VePolUnallKeep", MsrImGuiStyle.ToneDark))
                                _confirmUnassignAll.Clear();
                        }
                        else if (ctx.ControlButton($"Unassign All ({grp.Members.Count})##VePolUnallBtn", MsrImGuiStyle.ToneDark))
                        {
                            _confirmUnassignAll.Arm(1, 5f);
                        }
                        drewAnyLeft = true;
                    }

                    // Right-aligned Danger Action: Delete Cluster
                    if (!ctx.ViewOnly)
                    {
                        bool confirmDel = _confirmDelete.IsPending(1);
                        float delW = confirmDel
                            ? MsrImGuiWidgets.MeasureButtonWidth("Confirm Delete?") + MsrImGuiWidgets.MeasureButtonWidth("Keep") + 8f
                            : MsrImGuiWidgets.MeasureButtonWidth("Delete Cluster");

                        if (drewAnyLeft)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(delW + padR, minGap: 10f);
                        }

                        if (confirmDel)
                        {
                            if (ctx.ControlButton("Confirm Delete?##VePolDelConf", MsrImGuiStyle.ToneDanger))
                            {
                                _confirmDelete.Clear();
                                string deletedName = grp.GroupName;
                                ctx.Motherboard.SendDeleteGroup(anchorRack, deletedName);
                                ctx.OpenCluster(string.Empty, MsrVeNodeKind.SiteRoot, snap.ScopeId);
                                localFeedback.Show($"Deleted '{deletedName}' — servers returned to Unassigned.", 4.0f);
                                ctx.RequestRefresh();
                                return;
                            }
                            ImGui.SameLine(0f, 4f);
                            if (MsrImGuiWidgets.Button("Keep##VePolDelKeep", MsrImGuiStyle.ToneDark))
                                _confirmDelete.Clear();
                        }
                        else if (ctx.ControlButton("Delete Cluster##VePolDel", MsrImGuiStyle.ToneDanger))
                        {
                            _confirmDelete.Arm(1, 6f);
                        }
                    }
                    else if (!drewAnyLeft)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "View-only mode — cluster operations disabled.");
                    }
                });

            feedback = localFeedback;
        }
    }
}
