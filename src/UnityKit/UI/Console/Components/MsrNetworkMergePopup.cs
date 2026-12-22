using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Centered floating modal (<see cref="IMsrPopupWindow"/>) for reviewing and explicitly merging
    /// 2+ established Data Cable networks held in Non-Destructive Bridge Hold.
    /// Shows surviving name choices, auto-remapped VLAN collisions, cluster collision resolution
    /// (Auto-Rename vs Combine), and duplicate Firewall checks before executing an atomic merge.
    /// </summary>
    internal sealed class MsrNetworkMergePopup : IMsrPopupWindow
    {
        private bool _isOpen;
        private int _focusVersion;
        private long _scopeId;
        private string _chosenName = string.Empty;
        private bool _nameSeeded;
        private bool _autoRenameClusters = true;

        public string WindowId => "MsrNetworkMergePopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Open(MsrNetworkSnapshot snap)
        {
            if (snap == null || !snap.SdnDiagnostics.HasPendingBridgeMerge)
                return;
            _scopeId = snap.ScopeId;
            _chosenName = snap.NetworkName ?? "NET-01";
            _nameSeeded = false;
            _autoRenameClusters = true;
            _isOpen = true;
            _focusVersion++;
        }

        public void Close()
        {
            _isOpen = false;
            _scopeId = 0L;
            _chosenName = string.Empty;
            _nameSeeded = false;
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            Close();
            return true;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null || ctx.Snapshot == null)
                return;

            MsrNetworkSnapshot siteSnap = ctx.GetSiteSnapshot(_scopeId, allowPaused: false) ?? ctx.Snapshot;
            if (siteSnap == null || !siteSnap.SdnDiagnostics.HasPendingBridgeMerge)
            {
                Close();
                return;
            }

            MsrBridgeMergePlan plan = MsrNetworkBridgeMergeService.BuildMergePreview(siteSnap);
            if (plan.Sides.Count < 2)
            {
                Close();
                return;
            }

            if (!_nameSeeded)
            {
                _chosenName = plan.Sides[0].DisplayName;
                _nameSeeded = true;
            }

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(980f, 680f, sw * 0.90f);
            float h = Mathf.Clamp(740f, 460f, sh * 0.88f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(640f, 400f), new Vector2(sw * 0.94f, sh * 0.92f));

            bool keepOpen = _isOpen;
            string title = $"Merge Bridged Networks ({plan.Sides.Count} Networks on One Wire)###MsrNetworkMergePopup";
            bool expanded = ImGui.Begin(title, ref keepOpen, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse);
            try
            {
                if (!keepOpen)
                {
                    Close();
                    return;
                }

                if (expanded)
                {
                    MsrImGuiWidgets.BeginConsoleFrameHints();
                    DrawBody(ctx, siteSnap, plan);
                }
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawBody(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrBridgeMergePlan plan)
        {
            float footerH = MsrImGuiWidgets.FrameHeight + MsrImGuiWidgets.LineHeight + 22f;
            float scrollH = Mathf.Max(180f, ImGui.GetContentRegionAvail().y - footerH);

            if (ImGui.BeginChild("##NetMergeBody", new Vector2(0f, scrollH), false))
            {
                // 1. Accidental-Bridge Reassurance Banner
                MsrImGuiWidgets.FramedCard(
                    "NetMergeReassure",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.StatusWarn,
                    MsrImGuiStyle.StatusWarn,
                    4f,
                    padR =>
                    {
                        float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);
                        MsrImGuiWidgets.Badge("NON-DESTRUCTIVE HOLD", MsrImGuiStyle.StatusWarn);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextPrimary,
                            "Two established networks share this Data Cable — nothing has been overwritten yet.",
                            Mathf.Max(120f, availW - MsrImGuiWidgets.MeasureBadgeWidth("NON-DESTRUCTIVE HOLD") - 12f));
                        ImGui.Spacing();
                        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextSecondary,
                            "If this bridge was accidental, simply close this dialog and snip the bridging cable with Wire Cutters — both networks instantly return to their exact original names, VLANs, cluster policies, and R&D Lab roles.");
                        ImGui.PopTextWrapPos();
                    });

                ImGui.Spacing();

                // 2. Bridged Networks Summary Table
                string wireLbl = snap.CableNetworkId > 0L ? $"WIRE #{snap.CableNetworkId}" : "BRIDGED WIRE";
                MsrImGuiWidgets.BadgedSectionHeader(
                    $"BRIDGED NETWORKS DETECTED ({plan.Sides.Count})",
                    "Each network's original hardware, clusters, VLANs, and active contracts",
                    wireLbl,
                    MsrImGuiStyle.AccentCyan,
                    null,
                    MsrImGuiStyle.AccentOrange,
                    helpCtx: ctx,
                    helpTopic: MsrGuideTopicId.NetLanWanBridge);
                ImGui.Spacing();

                DrawBridgedSidesTable(plan);
                ImGui.Spacing();

                // 3. Step 1: Surviving Network Name
                MsrImGuiWidgets.FramedCard(
                    "NetMergeNameCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.Border,
                    MsrImGuiStyle.AccentCyan,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.Badge("STEP 1 — SURVIVING NETWORK NAME", MsrImGuiStyle.AccentCyan);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextMuted,
                            $"Keeps stable auto ID {plan.WinningDefaultCode} · Pick an existing name or type a combined name");
                        ImGui.Spacing();

                        for (int i = 0; i < plan.Sides.Count; i++)
                        {
                            if (i > 0) ImGui.SameLine();
                            MsrBridgedNetworkSide s = plan.Sides[i];
                            bool sel = string.Equals(_chosenName, s.DisplayName, StringComparison.Ordinal);
                            if (MsrImGuiWidgets.Button($"Use '{s.DisplayName}' ({s.DefaultCode})##NmPick_{i}", sel ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                                _chosenName = s.DisplayName;
                        }

                        ImGui.Spacing();
                        ImGui.AlignTextToFramePadding();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Merged Name:");
                        ImGui.SameLine();
                        ImGui.SetNextItemWidth(260f);
                        ImGui.InputText("##NmCustomName", ref _chosenName, (uint)MsrSiteNetworkConfig.MaxSiteNameLength);
                    });

                ImGui.Spacing();

                // 4. Step 2: Conflict Resolution Preview (VLANs, Clusters, Firewalls)
                DrawVlanResolutionCard(plan);
                ImGui.Spacing();
                DrawClusterResolutionCard(plan);

                if (plan.TotalOnlineFirewalls > 1)
                {
                    ImGui.Spacing();
                    DrawFirewallWarningCard(plan);
                }
            }
            ImGui.EndChild();

            // Sticky Footer
            ImGui.Separator();
            float availW = ImGui.GetContentRegionAvail().x;
            if (!MsrImGuiWidgets.DrawHoverHintLine(availW))
            {
                string cleanFinal = MsrSiteNetworkConfig.SanitizeSiteName(_chosenName);
                string finalDisplay = string.IsNullOrEmpty(cleanFinal) ? plan.WinningDefaultCode : cleanFinal;
                MsrImGuiWidgets.TextColored(
                    MsrImGuiStyle.TextMuted,
                    $"Target: '{finalDisplay}' ({plan.WinningDefaultCode}) · {plan.VlanCollisions.Count} VLAN remap(s) · {plan.ClusterCollisions.Count} cluster collision(s)");
            }

            float sp = ImGui.GetStyle().ItemSpacing.x;
            string cancelLbl = "Cancel (Cut Cable Instead)";
            string confirmLbl = "Confirm Permanent Merge";
            float rightW = MsrImGuiWidgets.MeasureButtonWidth(cancelLbl) + sp + MsrImGuiWidgets.MeasureButtonWidth(confirmLbl) + 4f;
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);

            if (MsrImGuiWidgets.Button($"{cancelLbl}##NmCancel", MsrImGuiStyle.ToneDark))
                Close();
            ImGui.SameLine();
            if (ctx.ControlButton($"{confirmLbl}##NmConfirm", MsrImGuiStyle.ToneOrange))
            {
                if (!ctx.GuardPreviewMutation("Merge bridged networks"))
                {
                    MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(snap);
                    ctx.Motherboard.SendMergeBridgedNetworks(anchor, _chosenName, _autoRenameClusters);
                    ctx.RequestRefresh();
                    Close();
                }
            }
        }

        private static void DrawBridgedSidesTable(MsrBridgeMergePlan plan)
        {
            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##NmSidesTbl", 6, flags))
            {
                ImGui.TableSetupColumn("Network", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                ImGui.TableSetupColumn("Racks", ImGuiTableColumnFlags.WidthFixed, 64f);
                ImGui.TableSetupColumn("Clusters", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Custom VLANs", ImGuiTableColumnFlags.WidthStretch, 0.90f);
                ImGui.TableSetupColumn("Contracts", ImGuiTableColumnFlags.WidthFixed, 76f);
                ImGui.TableSetupColumn("Firewalls", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                MsrKit.TableHeaders();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);
                for (int i = 0; i < plan.Sides.Count; i++)
                {
                    MsrBridgedNetworkSide s = plan.Sides[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    string netTxt = string.Equals(s.DisplayName, s.DefaultCode, StringComparison.OrdinalIgnoreCase)
                        ? s.DefaultCode
                        : $"{s.DisplayName} ({s.DefaultCode})";
                    MsrImGuiWidgets.TextEllipsis(i == 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.AccentCyan, netTxt);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"{s.RackCount} R");

                    ImGui.TableSetColumnIndex(2);
                    string clTxt = s.ClusterNames.Count > 0 ? string.Join(", ", s.ClusterNames) : "None";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, clTxt);

                    ImGui.TableSetColumnIndex(3);
                    string vlTxt = s.CustomVlanIds.Count > 0 ? ("VLAN " + string.Join(", ", s.CustomVlanIds)) : "Default (1)";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, vlTxt);

                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextColored(s.ActiveContractCount > 0 ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted, $"{s.ActiveContractCount} Con");

                    ImGui.TableSetColumnIndex(5);
                    string fwTxt = s.FirewallNames.Count > 0
                        ? string.Join(", ", s.FirewallNames)
                        : (s.FirewallCount > 0 ? $"{s.FirewallCount} FW" : "None");
                    MsrImGuiWidgets.TextEllipsis(s.FirewallCount > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted, fwTxt);
                }

                ImGui.EndTable();
            }
        }

        private static void DrawVlanResolutionCard(MsrBridgeMergePlan plan)
        {
            bool hasCol = plan.VlanCollisions.Count > 0;
            Vector4 accent = hasCol ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.FramedCard(
                "NetMergeVlanCard",
                MsrImGuiStyle.CardBg,
                hasCol ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.Border,
                accent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR);
                    string vBadge = hasCol ? $"SITE VLANs · {plan.VlanCollisions.Count} AUTO-REMAP" : "SITE VLANs · CLEAN";
                    MsrImGuiWidgets.Badge(vBadge, accent);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        hasCol
                            ? "Colliding VLAN IDs auto-remap to free IDs & re-tag running contracts."
                            : "No colliding custom VLAN IDs — all Site VLANs combine directly.",
                        Mathf.Max(100f, availW - MsrImGuiWidgets.MeasureBadgeWidth(vBadge) - 10f));

                    if (!hasCol) return;
                    ImGui.Spacing();

                    ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                            ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
                    if (ImGui.BeginTable("##NmVlanColTbl", 4, flags))
                    {
                        ImGui.TableSetupColumn("Collision", ImGuiTableColumnFlags.WidthFixed, 86f);
                        ImGui.TableSetupColumn("Kept As-Is", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                        ImGui.TableSetupColumn("Auto-Remapped", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                        ImGui.TableSetupColumn("Contracts", ImGuiTableColumnFlags.WidthFixed, 108f);
                        MsrKit.TableHeaders();

                        float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 8f);
                        for (int i = 0; i < plan.VlanCollisions.Count; i++)
                        {
                            MsrBridgeVlanCollision vc = plan.VlanCollisions[i];
                            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                            ImGui.TableSetColumnIndex(0);
                            MsrImGuiWidgets.Badge($"VLAN {vc.VlanId}", MsrImGuiStyle.StatusWarn);

                            ImGui.TableSetColumnIndex(1);
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{vc.PrimarySiteName}: {vc.PrimaryVlanName}");

                            ImGui.TableSetColumnIndex(2);
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.AccentCyan, $"{vc.SecondarySiteName}: {vc.SecondaryVlanName} -> VLAN {vc.RemapToVlanId}");

                            ImGui.TableSetColumnIndex(3);
                            MsrImGuiWidgets.TextColored(
                                vc.AffectedContractCount > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted,
                                vc.AffectedContractCount > 0 ? $"{vc.AffectedContractCount} auto-retagged" : "0 contracts");
                        }

                        ImGui.EndTable();
                    }
                });
        }

        private void DrawClusterResolutionCard(MsrBridgeMergePlan plan)
        {
            bool hasCol = plan.ClusterCollisions.Count > 0;
            Vector4 accent = hasCol ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.FramedCard(
                "NetMergeClusterCard",
                MsrImGuiStyle.CardBg,
                hasCol ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.Border,
                accent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR);
                    string cBadge = hasCol ? $"CLUSTERS · {plan.ClusterCollisions.Count} NAME COLLISION" : "CLUSTERS · CLEAN";
                    MsrImGuiWidgets.Badge(cBadge, accent);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextSecondary,
                        hasCol
                            ? "Both networks share one or more cluster names — pick how to resolve:"
                            : "No colliding cluster names — all clusters and R&D Labs stay independent.",
                        Mathf.Max(100f, availW - MsrImGuiWidgets.MeasureBadgeWidth(cBadge) - 10f));

                    if (!hasCol) return;
                    ImGui.Spacing();

                    if (MsrImGuiWidgets.Button("Auto-Rename Colliding Clusters (Recommended)##NmClRen",
                            _autoRenameClusters ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark))
                        _autoRenameClusters = true;
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Combine Into One Cluster (Stricter Policy)##NmClComb",
                            !_autoRenameClusters ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                        _autoRenameClusters = false;

                    ImGui.Spacing();

                    ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                            ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
                    if (ImGui.BeginTable("##NmClColTbl", 4, flags))
                    {
                        ImGui.TableSetupColumn("Cluster", ImGuiTableColumnFlags.WidthFixed, 120f);
                        ImGui.TableSetupColumn("Primary Side", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                        ImGui.TableSetupColumn("Secondary Side", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                        ImGui.TableSetupColumn("Resolution", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                        MsrKit.TableHeaders();

                        float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 8f);
                        for (int i = 0; i < plan.ClusterCollisions.Count; i++)
                        {
                            MsrBridgeClusterCollision cc = plan.ClusterCollisions[i];
                            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                            ImGui.TableSetColumnIndex(0);
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusWarn, cc.ClusterName);

                            ImGui.TableSetColumnIndex(1);
                            string pRole = cc.PrimaryRole == MsrClusterRole.ResearchLab ? "R&D Lab" : $"Prod {cc.PrimaryOvercommit}:1";
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, $"{cc.PrimarySiteName} ({pRole})");

                            ImGui.TableSetColumnIndex(2);
                            string sRole = cc.SecondaryRole == MsrClusterRole.ResearchLab ? "R&D Lab" : $"Prod {cc.SecondaryOvercommit}:1";
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, $"{cc.SecondarySiteName} ({sRole})");

                            ImGui.TableSetColumnIndex(3);
                            string resTxt = _autoRenameClusters
                                ? $"Rename to '{cc.AutoRenameTarget}' (separate)"
                                : "Combine (strict min overcommit, Prod wins)";
                            MsrImGuiWidgets.TextEllipsis(_autoRenameClusters ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentOrange, resTxt);
                        }

                        ImGui.EndTable();
                    }
                });
        }

        private static void DrawFirewallWarningCard(MsrBridgeMergePlan plan)
        {
            Vector4 col = plan.HasAirGapConflict ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
            MsrImGuiWidgets.FramedCard(
                "NetMergeFwWarn",
                MsrImGuiStyle.CardBg,
                col,
                col,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(200f, ImGui.GetContentRegionAvail().x - padR);
                    MsrImGuiWidgets.Badge(plan.HasAirGapConflict ? "AIR-GAP CONFLICT" : "DUPLICATE FIREWALLS", col);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(
                        col,
                        $"{plan.TotalOnlineFirewalls} online Firewalls share this wire.");
                    ImGui.Spacing();
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextSecondary,
                        plan.HasAirGapConflict
                            ? "Weakest-link L2 Air-Gap security is active: remove the spare Firewall module or set PIN ON + Wireless OFF on all Firewalls after merging."
                            : "After merging, consider removing redundant Firewall modules (only 1 Firewall is needed per Data Cable network).");
                    ImGui.PopTextWrapPos();
                });
        }
    }
}
