using System;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Reusable Server Group assignment dropdowns, rack cluster selectors, and group filters.
    /// </summary>
    internal static class MsrGroupPicker
    {
        public static void DrawRackClusterSelector(
            MsrConsoleContext ctx,
            MsrRackSnapshot rack,
            string rackGrpState,
            string clusterPreview,
            string clusterBadgeTxt,
            bool canPickCluster,
            float width,
            MsrNetworkSnapshot targetSnap = null)
        {
            MsrNetworkSnapshot snap = targetSnap ?? ctx?.Snapshot;
            if (ctx == null || snap == null || rack == null) return;

            if (canPickCluster)
            {
                ImGui.SetNextItemWidth(width);
                if (ImGui.BeginCombo("##RackBulkGroupCombo", clusterPreview))
                {
                    for (int g = 0; g < snap.Groups.Count; g++)
                    {
                        string gName = snap.Groups[g].GroupName;
                        bool isAll = string.Equals(rackGrpState, gName, StringComparison.OrdinalIgnoreCase);
                        if (ImGui.Selectable($"{gName}##rgrp_{g}", isAll) && !ctx.GuardPreviewMutation($"Assign Rack -> {gName}"))
                        {
                            ctx.Motherboard.SendSetRackGroup(rack.RackRef, gName);
                            ctx.RequestRefresh();
                        }
                    }
                    ImGui.Separator();
                    if (ImGui.Selectable("(Unassign All in Rack)##rgrp_clear", rackGrpState == "UNASSIGNED") && !ctx.GuardPreviewMutation("Unassign Rack"))
                    {
                        ctx.Motherboard.SendSetRackGroup(rack.RackRef, string.Empty);
                        ctx.RequestRefresh();
                    }
                    ImGui.EndCombo();
                }
            }
            else
            {
                Vector4 col = rackGrpState == "UNASSIGNED" ? MsrImGuiStyle.StatusOff
                            : rackGrpState == "MIXED GROUPS" ? MsrImGuiStyle.StatusWarn
                            : MsrImGuiStyle.AccentOrange;
                MsrImGuiWidgets.Badge(clusterBadgeTxt, col);
            }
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

            if (!ctx.ViewOnly)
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
                MsrImGuiWidgets.Badge(hasGroup ? unit.GroupName : "UNASSIGNED",
                    hasGroup ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.StatusOff);
            }

            if (hasGroup)
            {
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Open Cluster##JumpUnitGroup", MsrImGuiStyle.TonePrimary))
                    ctx.OpenCluster(unit.GroupName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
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
