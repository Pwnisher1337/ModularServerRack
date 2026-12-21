using System;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Reusable Server Group assignment controls, safe rack-level assignment launcher, and group filters.
    /// </summary>
    internal static class MsrGroupPicker
    {
        public static float MeasureRackAssignControlsWidth(
            MsrRackSnapshot rack,
            string rackGrpState,
            bool canAssign,
            out string badgeText,
            out string buttonLabel,
            out int unassignedInRack)
        {
            unassignedInRack = CountUnassignedInRack(rack);
            badgeText = rackGrpState == "UNASSIGNED" ? "UNASSIGNED"
                      : rackGrpState == "MIXED GROUPS" ? "MIXED POOLS"
                      : rackGrpState;
            buttonLabel = unassignedInRack > 0
                ? $"Assign ({unassignedInRack})...##RkAssBtn"
                : "Assign...##RkAssBtn";

            float w = MsrImGuiWidgets.MeasureBadgeWidth(badgeText);
            if (canAssign)
                w += ImGui.GetStyle().ItemSpacing.x + MsrImGuiWidgets.MeasureButtonWidth(buttonLabel);
            return w;
        }

        public static void DrawRackClusterSelector(
            MsrConsoleContext ctx,
            MsrRackSnapshot rack,
            string rackGrpState,
            string badgeText,
            string buttonLabel,
            int unassignedInRack,
            bool canAssign,
            MsrNetworkSnapshot targetSnap = null)
        {
            MsrNetworkSnapshot snap = targetSnap ?? ctx?.Snapshot;
            if (ctx == null || snap == null || rack == null) return;

            Vector4 col = rackGrpState == "UNASSIGNED" ? MsrImGuiStyle.StatusWarn
                        : rackGrpState == "MIXED GROUPS" ? MsrImGuiStyle.AccentCyan
                        : MsrImGuiStyle.AccentOrange;
            MsrImGuiWidgets.Badge(badgeText, col);

            if (canAssign)
            {
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button(buttonLabel, unassignedInRack > 0 ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark))
                    ctx.HardwareAssignPopup.OpenForRack(snap, rack);
            }
        }

        private static int CountUnassignedInRack(MsrRackSnapshot rack)
        {
            if (rack == null) return 0;
            int count = 0;
            for (int u = 0; u < rack.Units.Count; u++)
            {
                MsrUnitSnapshot unit = rack.Units[u];
                if (unit.Kind == MsrUnitKind.BladeChassis4U && unit.Blades != null)
                {
                    for (int b = 0; b < unit.Blades.Length; b++)
                        if (unit.Blades[b] != null && string.IsNullOrEmpty(unit.Blades[b].GroupName))
                            count++;
                }
                else if ((unit.IsCompute || unit.Kind == MsrUnitKind.Storage2U) && string.IsNullOrEmpty(unit.GroupName))
                {
                    count++;
                }
            }
            return count;
        }

        public static void DrawUnitGroupControls(
            MsrConsoleContext ctx,
            MsrUnitSnapshot unit,
            bool hasGroup,
            string comboPreview,
            float comboOrBadgeW,
            MsrNetworkSnapshot targetSnap = null)
        {
            MsrNetworkSnapshot snap = targetSnap ?? ctx?.Snapshot;
            if (ctx == null || snap == null || unit == null) return;

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Cluster:");
            ImGui.SameLine();

            int liveCustVms = unit.IsCompute
                ? Math.Max(unit.HostedLiveCustVms, MsrHypervisorEngine.GetHostedLiveCustVms(unit.ReferenceId))
                : 0;
            bool storHasVolumes = unit.Kind == MsrUnitKind.Storage2U &&
                                  (unit.ArrayAllocatedTb > 0.01f || unit.ArrayHostedVolumeCount > 0 ||
                                   MsrHypervisorEngine.HasStorageAllocatedVolumes(unit.ReferenceId));
            bool storSoleBacking = false;
            if (unit.Kind == MsrUnitKind.Storage2U && !storHasVolumes && hasGroup)
            {
                MsrGroupSnapshot curGrp = MsrConsoleContext.FindGroup(snap, unit.GroupName);
                if (curGrp != null && curGrp.OnlineStorageCount <= 1)
                {
                    MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, unit.GroupName);
                    if (alloc.ActiveContractCount > 0 || alloc.RdStorageTb > 0.05f)
                        storSoleBacking = true;
                }
            }
            bool storLocked = storHasVolumes || storSoleBacking;

            if (!ctx.ViewOnly && liveCustVms == 0 && !storLocked)
            {
                ImGui.SetNextItemWidth(comboOrBadgeW);
                if (ImGui.BeginCombo("##UnitGroupCombo", comboPreview))
                {
                    if (ImGui.Selectable("(Unassigned)##ugrp_none", !hasGroup) && !ctx.GuardPreviewMutation("Unassign Unit"))
                    {
                        ctx.Motherboard.SendSetUnitGroup(unit.TargetThing, string.Empty);
                        ctx.RequestRefresh();
                    }
                    if (snap.Groups.Count > 0)
                    {
                        ImGui.Separator();
                        for (int g = 0; g < snap.Groups.Count; g++)
                        {
                            string gName = snap.Groups[g].GroupName;
                            bool isCur = string.Equals(unit.GroupName, gName, StringComparison.OrdinalIgnoreCase);
                            if (ImGui.Selectable($"{gName}##ugrp_{g}", isCur) && !ctx.GuardPreviewMutation($"Assign Unit -> {gName}"))
                            {
                                ctx.Motherboard.SendSetUnitGroup(unit.TargetThing, gName);
                                ctx.RequestRefresh();
                            }
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Create a cluster in MSR-VE.");
                    }
                    ImGui.EndCombo();
                }
            }
            else
            {
                // Read-only / locked: the cluster name itself is the link, the lock is a quiet tag
                MsrKit.CellAlignText();
                if (hasGroup)
                {
                    if (MsrKit.LinkText(unit.GroupName, MsrImGuiStyle.TextPrimary))
                        ctx.OpenCluster(unit.GroupName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Open cluster '{unit.GroupName}' in MSR-VE.", MsrHintTone.Info, "CLUSTER");
                }
                else
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Unassigned");
                }
                if (liveCustVms > 0)
                {
                    ImGui.SameLine(0f, 8f);
                    MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                    MsrKit.Tag(liveCustVms == 1 ? "Locked · 1 VM" : $"Locked · {liveCustVms} VM", MsrImGuiStyle.TextSecondary);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Hosting {liveCustVms} live customer VM(s): enter Maintenance Mode (Drain) below before reassigning.", MsrHintTone.Info, "LOCK");
                }
                else if (storLocked)
                {
                    ImGui.SameLine(0f, 8f);
                    MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                    string lockTag = storSoleBacking
                        ? "Locked · Sole VDEV"
                        : (unit.ArrayHostedVolumeCount > 0
                            ? $"Locked · {unit.ArrayHostedVolumeCount} ZVOL"
                            : "Locked · ZFS Used");
                    MsrKit.Tag(lockTag, MsrImGuiStyle.StatusWarn);
                    if (ImGui.IsItemHovered())
                    {
                        string lockHint = storSoleBacking
                            ? $"Sole active VDEV shelf backing live data in '{unit.GroupName}' — assign a replacement 2U Storage Server first."
                            : "Evacuate all hosted ZVOLs from this 2U VDEV Shelf in MSR-VE -> Storage before reassigning.";
                        MsrImGuiWidgets.SetHoverHint(lockHint, MsrHintTone.Warn, "LOCKED");
                    }
                }
                return;
            }

            if (hasGroup)
            {
                ImGui.SameLine(0f, 4f);
                if (MsrNav.GhostButton("Open##JumpUnitGroup", hoverTone: MsrTone.Info))
                    ctx.OpenCluster(unit.GroupName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint($"Open cluster '{unit.GroupName}' in MSR-VE.", MsrHintTone.Info, "CLUSTER");
            }
        }

        public static void DrawQuickAssignUnitCombo(
            MsrConsoleContext ctx,
            string id,
            MsrUnitSnapshot unit,
            float width,
            string preview = "Assign Cluster...",
            MsrNetworkSnapshot targetSnap = null)
        {
            MsrNetworkSnapshot snap = targetSnap ?? ctx?.Snapshot;
            if (ctx == null || snap == null || unit == null || ctx.ViewOnly || snap.Groups.Count == 0)
                return;

            ImGui.SetNextItemWidth(width);
            if (ImGui.BeginCombo(id, preview))
            {
                for (int g = 0; g < snap.Groups.Count; g++)
                {
                    string gName = snap.Groups[g].GroupName;
                    if (ImGui.Selectable($"{gName}##ag_{g}", false) && !ctx.GuardPreviewMutation($"Assign {unit.DisplayName} -> {gName}"))
                    {
                        ctx.Motherboard.SendSetUnitGroup(unit.TargetThing, gName);
                        ctx.RequestRefresh();
                    }
                }
                ImGui.EndCombo();
            }
        }

        public static void DrawGroupFilterCombo(MsrNetworkSnapshot snapshot, string id, ref string groupFilter)
        {
            if (DrawGroupFilterComboInline(snapshot, id, ref groupFilter))
                ImGui.Spacing();
        }

        public static bool DrawGroupFilterComboInline(MsrNetworkSnapshot snapshot, string id, ref string groupFilter)
        {
            if (snapshot == null || (snapshot.Groups.Count <= 1 && string.IsNullOrEmpty(groupFilter))) return false;

            string fPrev = string.IsNullOrEmpty(groupFilter) ? "Filter: All Groups" : $"Group: {groupFilter}";
            if (MsrImGuiWidgets.BeginAutoCombo(id, fPrev, minWidth: 185f, maxWidth: 380f))
            {
                if (ImGui.Selectable("All Groups##grpflt_all", string.IsNullOrEmpty(groupFilter)))
                    groupFilter = string.Empty;
                for (int g = 0; g < snapshot.Groups.Count; g++)
                {
                    string gn = snapshot.Groups[g].GroupName;
                    if (ImGui.Selectable($"{gn}##grpflt_{g}", string.Equals(groupFilter, gn, StringComparison.OrdinalIgnoreCase)))
                        groupFilter = gn;
                }
                ImGui.EndCombo();
            }
            return true;
        }

        /// <summary>
        /// Auto-sized Server Group selector with live per-group eligibility annotations (e.g. "(READY)"
        /// or "[reason]"), used for Offer Target Group selection and Live Migration destination picking.
        /// Returns true if a group was clicked and outputs the chosen group name.
        /// </summary>
        public static bool DrawAnnotatedGroupCombo(
            MsrNetworkSnapshot snapshot,
            string id,
            string previewText,
            string selectedGroup,
            Func<MsrGroupSnapshot, (bool ready, string label)> evaluateGroup,
            out string chosenGroup,
            string excludeGroup = null,
            bool disableNonReady = false,
            float minWidth = 170f,
            float maxWidth = 0f)
        {
            chosenGroup = selectedGroup;
            if (snapshot == null || snapshot.Groups.Count == 0 || evaluateGroup == null) return false;

            bool changed = false;
            if (MsrImGuiWidgets.BeginAutoCombo(id, previewText, minWidth, maxWidth))
            {
                for (int g = 0; g < snapshot.Groups.Count; g++)
                {
                    MsrGroupSnapshot grp = snapshot.Groups[g];
                    if (!string.IsNullOrEmpty(excludeGroup) &&
                        string.Equals(grp.GroupName, excludeGroup, StringComparison.OrdinalIgnoreCase))
                        continue;

                    (bool ready, string itemLabel) = evaluateGroup(grp);
                    bool isCur = !string.IsNullOrEmpty(selectedGroup) &&
                                 string.Equals(selectedGroup, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                    ImGuiSelectableFlags selFlags = (!ready && disableNonReady)
                        ? ImGuiSelectableFlags.Disabled
                        : ImGuiSelectableFlags.None;

                    if (ImGui.Selectable($"{itemLabel}##agp_{g}", isCur, selFlags))
                    {
                        chosenGroup = grp.GroupName;
                        changed = true;
                    }
                }
                ImGui.EndCombo();
            }
            return changed;
        }
    }
}
