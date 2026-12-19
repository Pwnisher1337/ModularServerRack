using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 2: Responsive 3-pane Racks &amp; Servers view (Rack List + 12U Elevation + Hardware/VM Inspector).
    /// </summary>
    internal sealed class MsrRacksTab : IMsrConsoleTab
    {
        private bool _racksListGrouped = true;
        private bool _reorderMode;
        private long _dragRackId;
        private string _rackSearch = string.Empty;
        private bool _faultsOnly;
        private readonly HashSet<string> _collapsedRackGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<long> _orderScratch = new List<long>(16);
        private readonly MsrInlineRenameState _renameState = new MsrInlineRenameState();
        private readonly MsrRackElevationView _elevationView = new MsrRackElevationView();
        private readonly MsrUnitInspectorView _inspectorView = new MsrUnitInspectorView();

        internal void SetPreviewReorderMode(bool enabled)
        {
            _reorderMode = enabled;
            _dragRackId = 0L;
        }

        public MsrConsoleTabId Id => MsrConsoleTabId.Hardware;

        public bool IsVisible(MsrConsoleContext ctx) => true;

        public string GetTabLabel(MsrConsoleContext ctx)
        {
            int faults = 0;
            if (ctx?.Snapshot != null)
            {
                for (int i = 0; i < ctx.Snapshot.Racks.Count; i++)
                    if (MsrConsoleFormatters.IsRackFaulted(ctx.Snapshot.Racks[i])) faults++;
            }
            if (ctx != null)
            {
                for (int s = 0; s < ctx.LinkedSites.Count; s++)
                {
                    MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                    if (ls == null || !ls.IsUp || ls.Snapshot == null) continue;
                    for (int i = 0; i < ls.Snapshot.Racks.Count; i++)
                        if (MsrConsoleFormatters.IsRackFaulted(ls.Snapshot.Racks[i])) faults++;
                }
            }
            return faults > 0 ? $"Hardware (!{faults})" : "Hardware";
        }

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _rackSearch = string.Empty;
            _faultsOnly = false;
            _reorderMode = false;
            _dragRackId = 0L;
            _renameState.Cancel();
            _inspectorView.Reset();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx) { }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx)
        {
            _reorderMode = false;
            _dragRackId = 0L;
            _renameState.Cancel();
            _inspectorView.ClearConfirmations();
        }

        public bool TryHandleEscape(MsrConsoleContext ctx)
        {
            if (_dragRackId != 0L)
            {
                _dragRackId = 0L;
                return true;
            }
            if (_reorderMode)
            {
                _reorderMode = false;
                return true;
            }
            if (_renameState.IsActive)
            {
                _renameState.Cancel();
                return true;
            }
            return _inspectorView.TryHandleEscape();
        }

        public void OnClose(MsrConsoleContext ctx)
        {
            _reorderMode = false;
            _dragRackId = 0L;
            _renameState.Cancel();
            _inspectorView.ClearConfirmations();
        }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot localSnap = ctx.Snapshot;
            if (localSnap == null) return;

            MsrNetworkSnapshot snap = ctx.GetActiveHardwareSnapshot() ?? localSnap;
            if (snap.Racks.Count == 0 && !ctx.HasUpLinkedSites)
            {
                ctx.DrawNoRacksNotice();
                return;
            }

            MsrRackSnapshot selRack = snap.Racks.Count > 0 ? (MsrConsoleContext.FindRack(snap, ctx.SelectedRackId) ?? snap.Racks[0]) : null;
            MsrUnitSnapshot selUnit = selRack != null ? MsrConsoleContext.FindUnit(selRack, ctx.SelectedUnitId) : null;

            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float minRackW = Mathf.Ceil(ImGui.CalcTextSize("CUST-Storage-01  -34°C").x + 68f);
            float minElevW = Mathf.Ceil(ImGui.CalcTextSize("U12  2U Compute Server  14/14").x + 92f);
            float maxCombinedLeft = Mathf.Max(460f, Mathf.Floor(totalAvailW * 0.54f));

            float rackListW  = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.20f), minRackW, Mathf.Max(minRackW + 80f, Mathf.Floor(totalAvailW * 0.24f)));
            float elevationW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.25f), minElevW, Mathf.Max(minElevW + 100f, Mathf.Floor(totalAvailW * 0.30f)));
            if (rackListW + elevationW > maxCombinedLeft)
            {
                float scale = maxCombinedLeft / (rackListW + elevationW);
                rackListW = Mathf.Floor(rackListW * scale);
                elevationW = Mathf.Floor(elevationW * scale);
            }

            // --- PANE 1: Multi-Site Switcher + Rack Selector List ---
            if (ImGui.BeginChild("##RackListPane", new Vector2(rackListW, 0f), true))
            {
                if (ctx.HasUpLinkedSites)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "SITE SCOPE");
                    bool localSel = snap == localSnap;
                    if (MsrNav.FilterChip($"Local: {localSnap.NetworkName}##HwSiteLocal", localSel))
                    {
                        ctx.SelectedHardwareScopeId = localSnap.ScopeId;
                        ctx.EnsureValidSelections();
                        _reorderMode = false;
                        _dragRackId = 0L;
                        _inspectorView.ClearConfirmations();
                        snap = localSnap;
                        selRack = snap.Racks.Count > 0 ? (MsrConsoleContext.FindRack(snap, ctx.SelectedRackId) ?? snap.Racks[0]) : null;
                        selUnit = selRack != null ? MsrConsoleContext.FindUnit(selRack, ctx.SelectedUnitId) : null;
                    }
                    for (int s = 0; s < ctx.LinkedSites.Count; s++)
                    {
                        MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                        if (ls == null || !ls.IsUp || ls.Snapshot == null) continue;
                        bool remoteSel = snap.ScopeId == ls.ScopeId;
                        if (MsrNav.FilterChip($"Tunnel: {ls.SiteName}##HwSite_{ls.ScopeId}", remoteSel))
                        {
                            ctx.SelectedHardwareScopeId = ls.ScopeId;
                            ctx.EnsureValidSelections();
                            _reorderMode = false;
                            _dragRackId = 0L;
                            _inspectorView.ClearConfirmations();
                            snap = ls.Snapshot;
                            selRack = snap.Racks.Count > 0 ? (MsrConsoleContext.FindRack(snap, ctx.SelectedRackId) ?? snap.Racks[0]) : null;
                            selUnit = selRack != null ? MsrConsoleContext.FindUnit(selRack, ctx.SelectedUnitId) : null;
                        }
                    }
                    ImGui.Separator();
                    ImGui.Spacing();
                }

                int faultRacks = 0;
                for (int i = 0; i < snap.Racks.Count; i++)
                    if (MsrConsoleFormatters.IsRackFaulted(snap.Racks[i])) faultRacks++;
                if (faultRacks == 0) _faultsOnly = false;
                bool canReorder = snap.Racks.Count >= 2 && !ctx.ViewOnly;
                if (!canReorder)
                {
                    _reorderMode = false;
                    _dragRackId = 0L;
                }

                float sp = ImGui.GetStyle().ItemSpacing.x;
                if (canReorder)
                {
                    string ordBtnLbl = _reorderMode ? "Done##RackOrdBtn" : "Order##RackOrdBtn";
                    float ordBtnW = MsrImGuiWidgets.MeasureButtonWidth(ordBtnLbl);
                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextColored(
                        _reorderMode ? MsrImGuiStyle.AccentOrange : (faultRacks > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary),
                        $"RACKS ({snap.Racks.Count})");
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(ordBtnW + 2f, minGap: 6f);
                    if (MsrImGuiWidgets.Button(ordBtnLbl, _reorderMode ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark))
                    {
                        _reorderMode = !_reorderMode;
                        _dragRackId = 0L;
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(
                            _reorderMode
                                ? "Finish reordering racks and return to the rack list."
                                : "Arrange racks to match your physical datacenter row layout (applies across Hardware, MSR-VE By Rack, Overview, and Auto-Name).",
                            MsrHintTone.Info, "RACK ORDER");
                    ImGui.Separator();
                }
                else
                {
                    string hdrHint = faultRacks > 0
                        ? $"{faultRacks} Fault{(faultRacks == 1 ? "" : "s")}"
                        : (_racksListGrouped ? "By Cluster" : "All");
                    MsrImGuiWidgets.SectionHeader($"RACKS ({snap.Racks.Count})", hdrHint,
                        faultRacks > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary);
                }
                ImGui.Spacing();

                if (_reorderMode)
                {
                    DrawRackReorderList(ctx, snap, ref selRack, ref selUnit);
                }
                else
                {
                    float btnRowAvail = ImGui.GetContentRegionAvail().x;
                    if (faultRacks > 0)
                    {
                        float thirdW = Mathf.Max(52f, Mathf.Floor((btnRowAvail - sp * 2f) / 3f));
                        if (MsrNav.FilterChip("Grouped##RackViewGrouped", _racksListGrouped && !_faultsOnly, minWidth: thirdW))
                        {
                            _racksListGrouped = true;
                            _faultsOnly = false;
                        }
                        ImGui.SameLine();
                        if (MsrNav.FilterChip("Flat##RackViewFlat", !_racksListGrouped && !_faultsOnly, minWidth: thirdW))
                        {
                            _racksListGrouped = false;
                            _faultsOnly = false;
                        }
                        ImGui.SameLine();
                        if (MsrNav.FilterChip($"Faults (!{faultRacks})##RackViewFaults", _faultsOnly, minWidth: thirdW))
                            _faultsOnly = !_faultsOnly;
                    }
                    else
                    {
                        float halfBtnW = Mathf.Max(60f, Mathf.Floor((btnRowAvail - sp) * 0.5f));
                        if (MsrNav.FilterChip("Grouped##RackViewGrouped", _racksListGrouped, minWidth: halfBtnW))
                            _racksListGrouped = true;
                        ImGui.SameLine();
                        if (MsrNav.FilterChip("Flat##RackViewFlat", !_racksListGrouped, minWidth: halfBtnW))
                            _racksListGrouped = false;
                    }

                    if (snap.Racks.Count >= 5)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.SearchInput("RacksPaneSearch", ref _rackSearch, "Filter rack or cluster...", width: ImGui.GetContentRegionAvail().x);
                    }

                    ImGui.Spacing();

                    if (snap.Racks.Count == 0)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No racks detected on this site.");
                    }
                    else if (!_racksListGrouped || _faultsOnly)
                    {
                        int shown = 0;
                        for (int i = 0; i < snap.Racks.Count; i++)
                        {
                            MsrRackSnapshot r = snap.Racks[i];
                            if (_faultsOnly && !MsrConsoleFormatters.IsRackFaulted(r)) continue;
                            if (!MsrConsoleFormatters.RackMatchesFilter(r, _rackSearch)) continue;
                            shown++;
                            DrawRackListCard(ctx, snap, r, ref selRack, ref selUnit, hideGroupInRow2: false);
                        }
                        if (shown == 0)
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No racks match filter.");
                    }
                    else
                    {
                        DrawGroupedRackList(ctx, snap, ref selRack, ref selUnit);
                    }
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            if (selRack == null)
            {
                if (ImGui.BeginChild("##EmptyHardwarePane", Vector2.zero, true))
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No racks on the selected site.");
                ImGui.EndChild();
                return;
            }

            // --- PANE 2: Interactive Vector 12U Front Rack Elevation Diagram ---
            if (ImGui.BeginChild("##ElevationPane", new Vector2(elevationW, 0f), true))
            {
                _elevationView.Draw(ctx, selRack, ref selUnit);
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 3: Live Rack Controls + Selected Server Hardware Inspector ---
            if (ImGui.BeginChild("##InspectorPane", Vector2.zero, true))
            {
                _inspectorView.Draw(ctx, selRack, selUnit, _renameState);
            }
            ImGui.EndChild();
        }

        private void DrawRackReorderList(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            ref MsrRackSnapshot selRack,
            ref MsrUnitSnapshot selUnit)
        {
            bool hasCustom = MsrHypervisorEngine.HasCustomRackOrder(snap.ScopeId);

            string autoNameLbl = "Auto-Name...##RackOrdAutoNm";
            string resetLbl = "Reset A-Z##RackOrdReset";
            float resetW = MsrImGuiWidgets.MeasureButtonWidth(resetLbl);
            if (MsrImGuiWidgets.Button(autoNameLbl, MsrImGuiStyle.ToneDark))
                ctx.AutoNamePopup.OpenForSiteRacks(snap);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(
                    "Auto-name racks sequentially (RACK-01, RACK-02... or custom prefix) following your exact physical rack order.",
                    MsrHintTone.Info, "AUTO-NAME RACKS");

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(resetW + 2f, minGap: 6f);
            if (!hasCustom) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button(resetLbl, MsrImGuiStyle.ToneDark) && hasCustom)
                CommitRackOrder(ctx, snap, null);
            if (!hasCustom) ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                MsrImGuiWidgets.SetHoverHint(
                    hasCustom
                        ? "Clear custom rack order and restore natural A-Z order (Rack 1, Rack 2, Rack 10...)."
                        : "Already using default natural A-Z order.",
                    MsrHintTone.Info, "RESET");

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Drag rows or use ^ / v");
            ImGui.Spacing();

            int count = snap.Racks.Count;
            float availW = ImGui.GetContentRegionAvail().x;
            float rowH = Mathf.Max(MsrImGuiWidgets.FrameHeight + 4f, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f));
            float btnW = Mathf.Max(28f, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 8f));
            const float btnGap = 3f;
            float handleW = Mathf.Max(80f, availW - btnW * 2f - btnGap * 2f - 2f);
            float lh = MsrImGuiWidgets.LineHeight;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            int dragSrcIdx = -1;
            if (_dragRackId != 0L)
            {
                for (int i = 0; i < count; i++)
                {
                    if (snap.Racks[i].ReferenceId == _dragRackId)
                    {
                        dragSrcIdx = i;
                        break;
                    }
                }
                if (dragSrcIdx < 0)
                    _dragRackId = 0L;
            }

            float mouseY = ImGui.GetMousePos().y;
            int dropGapIdx = -1;
            float dropLineY = 0f;
            float dropLineX0 = 0f;
            float dropLineX1 = 0f;

            int pendingMoveFrom = -1;
            int pendingMoveTo = -1;

            for (int i = 0; i < count; i++)
            {
                MsrRackSnapshot r = snap.Racks[i];
                bool isSel = selRack != null && r.ReferenceId == selRack.ReferenceId;
                bool isDragged = _dragRackId == r.ReferenceId;
                (_, Vector4 dotCol) = MsrConsoleFormatters.GetRackStatus(r);

                Vector2 rowMin = ImGui.GetCursorScreenPos();
                Vector2 rowMax = new Vector2(rowMin.x + handleW, rowMin.y + rowH);

                if (dragSrcIdx >= 0)
                {
                    float midY = (rowMin.y + rowMax.y) * 0.5f;
                    if (dropGapIdx < 0 && mouseY < midY)
                    {
                        dropGapIdx = i;
                        dropLineY = rowMin.y - 2f;
                        dropLineX0 = rowMin.x;
                        dropLineX1 = rowMin.x + availW;
                    }
                    else if (i == count - 1 && dropGapIdx < 0)
                    {
                        dropGapIdx = count;
                        dropLineY = rowMax.y + 2f;
                        dropLineX0 = rowMin.x;
                        dropLineX1 = rowMin.x + availW;
                    }
                }

                bool clicked = ImGui.InvisibleButton($"##RkOrdRow_{r.ReferenceId}", new Vector2(handleW, rowH));
                bool hovered = ImGui.IsItemHovered();
                bool active = ImGui.IsItemActive();

                if (active && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4f))
                    _dragRackId = r.ReferenceId;

                if (clicked && _dragRackId == 0L)
                {
                    ctx.InspectRack(r.ReferenceId);
                    _inspectorView.ClearConfirmations();
                    selRack = MsrConsoleContext.FindRack(snap, ctx.SelectedRackId) ?? r;
                    selUnit = MsrConsoleContext.FindUnit(selRack, ctx.SelectedUnitId);
                }

                Vector4 bg = isDragged ? MsrImGuiStyle.CardSelectedBg
                           : isSel ? MsrImGuiStyle.CardSelectedBg
                           : hovered ? MsrImGuiStyle.CardHoverBg
                           : MsrImGuiStyle.CardBg;
                Vector4 bdr = isDragged ? MsrImGuiStyle.AccentOrange
                            : isSel ? MsrImGuiStyle.AccentCyan
                            : MsrImGuiStyle.BorderSubtle;

                dl.AddRectFilled(rowMin, rowMax, MsrImGuiStyle.ToU32(bg), 4f);
                if (MsrPaintColors.IsCustomPainted(r.PaintColorIndex))
                    MsrPaintColors.DrawTopPaintRail(dl, rowMin, rowMax, r.PaintColorIndex, insetLeft: 8f, insetRight: 8f, height: 2f);
                dl.AddRect(rowMin, rowMax, MsrImGuiStyle.ToU32(bdr), 4f, ImDrawFlags.None, isDragged ? 1.5f : 1f);

                float ty = rowMin.y + Mathf.Floor((rowH - lh) * 0.5f);
                float cx = rowMin.x + 8f;

                // Subtle 2x3 drag-grip dots
                uint gripCol = MsrImGuiStyle.ToU32(isDragged || hovered ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted);
                float gy0 = rowMin.y + Mathf.Floor(rowH * 0.5f) - 5f;
                for (int gy = 0; gy < 3; gy++)
                {
                    dl.AddRectFilled(new Vector2(cx, gy0 + gy * 4f), new Vector2(cx + 2f, gy0 + gy * 4f + 2f), gripCol);
                    dl.AddRectFilled(new Vector2(cx + 4f, gy0 + gy * 4f), new Vector2(cx + 6f, gy0 + gy * 4f + 2f), gripCol);
                }
                cx += 11f;

                string numTxt = $"{i + 1}.";
                dl.AddText(new Vector2(cx, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), numTxt);
                cx += ImGui.CalcTextSize(count >= 10 ? "99." : "9.").x + 6f;

                dl.AddCircleFilled(new Vector2(cx + 3f, rowMin.y + rowH * 0.5f), 3.2f, MsrImGuiStyle.ToU32(dotCol));
                cx += 11f;

                float nameBudget = Mathf.Max(30f, rowMax.x - cx - 6f);
                dl.AddText(new Vector2(cx, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                    MsrImGuiWidgets.TruncateToWidth(r.DisplayName, nameBudget));

                ImGui.SameLine(0f, btnGap);
                bool canUp = i > 0;
                if (!canUp) ImGui.BeginDisabled(true);
                if (MsrImGuiWidgets.Button($"^##RkUp_{r.ReferenceId}", MsrImGuiStyle.ToneDark, minWidth: btnW, fixedHeight: rowH) && canUp)
                {
                    pendingMoveFrom = i;
                    pendingMoveTo = i - 1;
                }
                if (!canUp) ImGui.EndDisabled();

                ImGui.SameLine(0f, btnGap);
                bool canDown = i + 1 < count;
                if (!canDown) ImGui.BeginDisabled(true);
                if (MsrImGuiWidgets.Button($"v##RkDn_{r.ReferenceId}", MsrImGuiStyle.ToneDark, minWidth: btnW, fixedHeight: rowH) && canDown)
                {
                    pendingMoveFrom = i;
                    pendingMoveTo = i + 1;
                }
                if (!canDown) ImGui.EndDisabled();
            }

            // Draw crisp orange drop-target insertion line while dragging, and commit on mouse release
            if (dragSrcIdx >= 0)
            {
                if (dropGapIdx >= 0 && dropGapIdx != dragSrcIdx && dropGapIdx != dragSrcIdx + 1)
                {
                    uint lineCol = MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentOrange);
                    dl.AddRectFilled(new Vector2(dropLineX0, dropLineY - 1.5f), new Vector2(dropLineX1, dropLineY + 1.5f), lineCol, 1f);
                    dl.AddCircleFilled(new Vector2(dropLineX0 + 3f, dropLineY), 3.5f, lineCol);
                    dl.AddCircleFilled(new Vector2(dropLineX1 - 3f, dropLineY), 3.5f, lineCol);
                }

                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    if (dropGapIdx >= 0)
                    {
                        int dst = dropGapIdx > dragSrcIdx ? dropGapIdx - 1 : dropGapIdx;
                        if (dst >= 0 && dst < count && dst != dragSrcIdx)
                        {
                            pendingMoveFrom = dragSrcIdx;
                            pendingMoveTo = dst;
                        }
                    }
                    _dragRackId = 0L;
                }
            }

            if (pendingMoveFrom >= 0 && pendingMoveTo >= 0 && pendingMoveFrom != pendingMoveTo)
            {
                _orderScratch.Clear();
                for (int i = 0; i < count; i++)
                    _orderScratch.Add(snap.Racks[i].ReferenceId);
                long movedId = _orderScratch[pendingMoveFrom];
                _orderScratch.RemoveAt(pendingMoveFrom);
                _orderScratch.Insert(pendingMoveTo, movedId);
                CommitRackOrder(ctx, snap, _orderScratch);
            }
        }

        private static void CommitRackOrder(MsrConsoleContext ctx, MsrNetworkSnapshot snap, IReadOnlyList<long> orderedRackIds)
        {
            if (ctx == null || snap == null) return;
            if (ctx.Motherboard == null)
            {
                MsrHypervisorEngine.SetSiteRackOrder(snap.ScopeId, orderedRackIds);
                MsrNetworkSnapshot.SortSnapshotRacks(snap);
                return;
            }
            if (ctx.GuardPreviewMutation("Reorder Racks"))
                return;

            MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(snap);
            ctx.Motherboard.SendSetSiteRackOrder(anchor, orderedRackIds);
            // Optimistic local update for immediate tactile feedback
            MsrHypervisorEngine.SetSiteRackOrder(snap.ScopeId, orderedRackIds);
            MsrNetworkSnapshot.SortSnapshotRacks(snap);
            ctx.RequestRefresh();
        }

        private void DrawRackListCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRackSnapshot r,
            ref MsrRackSnapshot selRack,
            ref MsrUnitSnapshot selUnit,
            bool hideGroupInRow2)
        {
            bool isSel = selRack != null && r.ReferenceId == selRack.ReferenceId;
            if (MsrRackSummaryCard.Draw(snap, r, selected: isSel, hideGroupInRow2: hideGroupInRow2))
            {
                ctx.InspectRack(r.ReferenceId);
                _inspectorView.ClearConfirmations();
                selRack = MsrConsoleContext.FindRack(snap, ctx.SelectedRackId) ?? r;
                selUnit = MsrConsoleContext.FindUnit(selRack, ctx.SelectedUnitId);
            }
        }

        private void DrawGroupedRackList(MsrConsoleContext ctx, MsrNetworkSnapshot snap, ref MsrRackSnapshot selRack, ref MsrUnitSnapshot selUnit)
        {
            var namedBuckets = new Dictionary<string, List<MsrRackSnapshot>>(StringComparer.OrdinalIgnoreCase);
            var mixedRacks = new List<MsrRackSnapshot>();
            var networkRacks = new List<MsrRackSnapshot>();
            var unassignedRacks = new List<MsrRackSnapshot>();

            for (int i = 0; i < snap.Racks.Count; i++)
            {
                MsrRackSnapshot r = snap.Racks[i];
                if (!MsrConsoleFormatters.RackMatchesFilter(r, _rackSearch)) continue;
                int groupable = MsrConsoleFormatters.CountGroupableServers(r);
                if (groupable == 0)
                {
                    if (r.Specs.NetworkChassisCount > 0) networkRacks.Add(r);
                    else unassignedRacks.Add(r);
                    continue;
                }

                string state = MsrConsoleFormatters.DescribeRackGroupState(r);
                if (state == "UNASSIGNED")
                    unassignedRacks.Add(r);
                else if (state == "MIXED GROUPS")
                    mixedRacks.Add(r);
                else
                {
                    if (!namedBuckets.TryGetValue(state, out List<MsrRackSnapshot> list))
                    {
                        list = new List<MsrRackSnapshot>();
                        namedBuckets[state] = list;
                    }
                    list.Add(r);
                }
            }

            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                string gName = snap.Groups[g].GroupName;
                if (namedBuckets.TryGetValue(gName, out List<MsrRackSnapshot> list) && list.Count > 0)
                {
                    emitted.Add(gName);
                    bool isDed = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, gName) != null;
                    string bTitle = isDed ? $"{gName} [DED]" : gName;
                    int clstColIdx = snap.Groups[g].ClusterColorIndex;
                    Vector4 bCol = MsrPaintColors.IsValid(clstColIdx)
                        ? MsrPaintColors.GetReadableAccent(clstColIdx)
                        : (isDed ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentOrange);
                    DrawRackGroupBucket(ctx, snap, $"GRP:{gName}", bTitle, list, bCol, ref selRack, ref selUnit, hideGroupInRow2: true, swatchColorIndex: clstColIdx);
                }
            }
            foreach (KeyValuePair<string, List<MsrRackSnapshot>> kv in namedBuckets)
            {
                if (!emitted.Contains(kv.Key) && kv.Value.Count > 0)
                {
                    int clstColIdx = MsrHypervisorEngine.GetClusterColorIndex(snap.ScopeId, kv.Key);
                    Vector4 bCol = MsrPaintColors.IsValid(clstColIdx) ? MsrPaintColors.GetReadableAccent(clstColIdx) : MsrImGuiStyle.AccentOrange;
                    DrawRackGroupBucket(ctx, snap, $"GRP:{kv.Key}", kv.Key, kv.Value, bCol, ref selRack, ref selUnit, hideGroupInRow2: true, swatchColorIndex: clstColIdx);
                }
            }

            if (mixedRacks.Count > 0)
                DrawRackGroupBucket(ctx, snap, "__MIXED__", "Mixed Groups", mixedRacks, MsrImGuiStyle.StatusWarn, ref selRack, ref selUnit, hideGroupInRow2: true);

            if (networkRacks.Count > 0)
                DrawRackGroupBucket(ctx, snap, "__NETWORK__", "Network / Shared", networkRacks, MsrImGuiStyle.UnitNetwork, ref selRack, ref selUnit, hideGroupInRow2: true);

            if (unassignedRacks.Count > 0)
                DrawRackGroupBucket(ctx, snap, "__UNASSIGNED__", "Unassigned", unassignedRacks, MsrImGuiStyle.TextSecondary, ref selRack, ref selUnit, hideGroupInRow2: true);
        }

        private void DrawRackGroupBucket(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            string bucketKey,
            string title,
            List<MsrRackSnapshot> racks,
            Vector4 accent,
            ref MsrRackSnapshot selRack,
            ref MsrUnitSnapshot selUnit,
            bool hideGroupInRow2,
            int swatchColorIndex = -1)
        {
            float totalWatts = 0f;
            bool containsSel = false;
            for (int i = 0; i < racks.Count; i++)
            {
                totalWatts += racks[i].Watts;
                if (selRack != null && racks[i].ReferenceId == selRack.ReferenceId)
                    containsSel = true;
            }

            bool isCollapsed = _collapsedRackGroups.Contains(bucketKey);
            bool expanded = MsrImGuiWidgets.CollapsibleGroupHeader(
                $"rkbkt_{bucketKey}",
                title,
                $"{racks.Count} · {MsrHardwareSpecs.FormatPower(totalWatts)}",
                accent,
                ref isCollapsed,
                highlightWhenCollapsed: containsSel,
                swatchColorIndex: swatchColorIndex);

            if (isCollapsed) _collapsedRackGroups.Add(bucketKey);
            else _collapsedRackGroups.Remove(bucketKey);

            if (expanded)
            {
                for (int i = 0; i < racks.Count; i++)
                    DrawRackListCard(ctx, snap, racks[i], ref selRack, ref selUnit, hideGroupInRow2);
                ImGui.Spacing();
            }
        }
    }
}
