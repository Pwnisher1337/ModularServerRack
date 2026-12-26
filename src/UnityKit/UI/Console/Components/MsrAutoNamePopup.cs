using System;
using System.Collections.Generic;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Standard floating UI Kit modal (<see cref="IMsrPopupWindow"/>) for commissioning hostnames
    /// across a Rack, an MSR-VE Cluster, or all Racks on a Site (in physical rack order).
    /// Supports per-row checkbox selection (<c>Unnamed only</c>, <c>Select All</c>, <c>Clear</c>,
    /// or hand-picking individual rows) with live collision-safe sequential preview.
    /// </summary>
    internal sealed class MsrAutoNamePopup : IMsrPopupWindow
    {
        private enum TargetMode
        {
            RackUnits = 0,
            ClusterUnits = 1,
            SiteRacks = 2
        }

        private readonly struct PreviewRow
        {
            public readonly long RefId;
            public readonly int OrderIndex;
            public readonly bool IsSelected;
            public readonly bool IsUnnamed;
            public readonly int PaintColorIndex;
            public readonly MsrUnitSnapshot Unit;
            public readonly string Location;
            public readonly string CurrentName;
            public readonly string NewName;

            public PreviewRow(
                long refId,
                int orderIndex,
                bool isSelected,
                bool isUnnamed,
                int paintColorIndex,
                MsrUnitSnapshot unit,
                string location,
                string currentName,
                string newName)
            {
                RefId = refId;
                OrderIndex = orderIndex;
                IsSelected = isSelected;
                IsUnnamed = isUnnamed;
                PaintColorIndex = paintColorIndex;
                Unit = unit;
                Location = location ?? string.Empty;
                CurrentName = currentName ?? string.Empty;
                NewName = newName ?? string.Empty;
            }
        }

        private bool _isOpen;
        private int _focusVersion;
        private TargetMode _mode;
        private long _targetScopeId;
        private long _targetRackId;
        private string _targetClusterName = string.Empty;

        private string _prefix = string.Empty;
        private bool _tagGpuHosts = true;
        private bool _includeTier;
        private bool _showSelectedOnly;

        private readonly HashSet<long> _selectedIds = new HashSet<long>();
        private readonly List<(MsrRackSnapshot rack, MsrUnitSnapshot unit)> _unitCandidates =
            new List<(MsrRackSnapshot, MsrUnitSnapshot)>(32);
        private readonly List<MsrUnitSnapshot> _applyUnitScratch = new List<MsrUnitSnapshot>(32);
        private readonly HashSet<long> _excludeIds = new HashSet<long>();
        private readonly List<PreviewRow> _previewRows = new List<PreviewRow>(32);
        private readonly MsrTableColumn[] _cols = new MsrTableColumn[6];

        public string WindowId => "MsrAutoNamePopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Close()
        {
            _isOpen = false;
            _selectedIds.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            Close();
            return true;
        }

        public void OpenForRack(MsrNetworkSnapshot snap, MsrRackSnapshot rack)
        {
            if (snap == null || rack == null) return;
            _mode = TargetMode.RackUnits;
            _targetScopeId = snap.ScopeId;
            _targetRackId = rack.ReferenceId;
            _targetClusterName = string.Empty;
            ResetOptions();
            CollectUnitCandidates(rack, null, out _, out int unnamedCount);
            SeedInitialSelection(snap, isRacksMode: false, unnamedOnly: unnamedCount > 0);
            _isOpen = true;
            _focusVersion++;
        }

        public void OpenForCluster(MsrNetworkSnapshot snap, string clusterName)
        {
            if (snap == null || string.IsNullOrEmpty(clusterName)) return;
            MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(snap, clusterName);
            if (grp == null) return;
            _mode = TargetMode.ClusterUnits;
            _targetScopeId = snap.ScopeId;
            _targetRackId = 0L;
            _targetClusterName = grp.GroupName;
            ResetOptions();
            CollectUnitCandidates(null, grp, out _, out int unnamedCount);
            SeedInitialSelection(snap, isRacksMode: false, unnamedOnly: unnamedCount > 0);
            _isOpen = true;
            _focusVersion++;
        }

        public void OpenForSiteRacks(MsrNetworkSnapshot snap)
        {
            if (snap == null || snap.Racks.Count == 0) return;
            _mode = TargetMode.SiteRacks;
            _targetScopeId = snap.ScopeId;
            _targetRackId = 0L;
            _targetClusterName = string.Empty;
            ResetOptions();
            int unnamedCount = MsrAutoNamingService.CountUnnamedRacks(snap);
            SeedInitialSelection(snap, isRacksMode: true, unnamedOnly: unnamedCount > 0);
            _isOpen = true;
            _focusVersion++;
        }

        internal void PreviewSelectRange(MsrNetworkSnapshot snap, int startIdx, int count)
        {
            if (snap == null) return;
            _selectedIds.Clear();
            if (_mode == TargetMode.SiteRacks)
            {
                for (int i = startIdx; i < snap.Racks.Count && i < startIdx + count; i++)
                    _selectedIds.Add(snap.Racks[i].ReferenceId);
            }
            else
            {
                for (int i = startIdx; i < _unitCandidates.Count && i < startIdx + count; i++)
                    _selectedIds.Add(_unitCandidates[i].unit.ReferenceId);
            }
        }

        private void ResetOptions()
        {
            _prefix = string.Empty;
            _tagGpuHosts = true;
            _includeTier = false;
            _showSelectedOnly = false;
            _selectedIds.Clear();
        }

        private void SeedInitialSelection(MsrNetworkSnapshot snap, bool isRacksMode, bool unnamedOnly)
        {
            _selectedIds.Clear();
            if (isRacksMode)
            {
                if (snap == null) return;
                for (int i = 0; i < snap.Racks.Count; i++)
                {
                    MsrRackSnapshot r = snap.Racks[i];
                    if (!unnamedOnly || MsrAutoNamingService.IsUnnamedRack(r))
                        _selectedIds.Add(r.ReferenceId);
                }
                return;
            }

            for (int i = 0; i < _unitCandidates.Count; i++)
            {
                MsrUnitSnapshot u = _unitCandidates[i].unit;
                if (!unnamedOnly || MsrAutoNamingService.IsUnnamed(u))
                    _selectedIds.Add(u.ReferenceId);
            }
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null) return;
            MsrNetworkSnapshot snap = ctx.GetSiteSnapshot(_targetScopeId, allowPaused: true) ?? ctx.Snapshot;
            if (snap == null) { Close(); return; }

            MsrRackSnapshot targetRack = _mode == TargetMode.RackUnits ? MsrConsoleContext.FindRack(snap, _targetRackId) : null;
            MsrGroupSnapshot targetGroup = _mode == TargetMode.ClusterUnits ? MsrConsoleContext.FindGroup(snap, _targetClusterName) : null;
            if ((_mode == TargetMode.RackUnits && targetRack == null) ||
                (_mode == TargetMode.ClusterUnits && targetGroup == null) ||
                (_mode == TargetMode.SiteRacks && snap.Racks.Count == 0))
            {
                Close();
                return;
            }

            string targetName = _mode == TargetMode.RackUnits ? targetRack.DisplayName
                              : _mode == TargetMode.ClusterUnits ? targetGroup.GroupName
                              : snap.NetworkName;
            string winTitle = _mode == TargetMode.SiteRacks
                ? $"Auto-Name Racks — {targetName}###MsrAutoNamePopup"
                : $"Auto-Name Hardware — {targetName}###MsrAutoNamePopup";

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1060f, 700f, sw * 0.88f);
            float h = Mathf.Clamp(780f, 520f, sh * 0.88f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(680f, 480f), new Vector2(sw * 0.94f, sh * 0.92f));

            bool keepOpen = _isOpen;
            bool expanded = ImGui.Begin(
                winTitle,
                ref keepOpen,
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            try
            {
                if (!keepOpen)
                {
                    Close();
                    return;
                }
                if (!expanded) return;

                MsrImGuiWidgets.BeginConsoleFrameHints();
                DrawBody(ctx, snap, targetRack, targetGroup, targetName);
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawBody(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRackSnapshot targetRack,
            MsrGroupSnapshot targetGroup,
            string targetName)
        {
            bool isRacksMode = _mode == TargetMode.SiteRacks;
            int totalCount;
            int unnamedCount;
            string suggestedPrefix;

            if (isRacksMode)
            {
                totalCount = snap.Racks.Count;
                unnamedCount = MsrAutoNamingService.CountUnnamedRacks(snap);
                suggestedPrefix = !string.IsNullOrWhiteSpace(snap.CustomSiteName) ? snap.CustomSiteName : null;
            }
            else
            {
                CollectUnitCandidates(targetRack, targetGroup, out totalCount, out unnamedCount);
                suggestedPrefix = _mode == TargetMode.RackUnits
                    ? (MsrAutoNamingService.IsUnnamedRack(targetRack) ? null : targetRack.DisplayName)
                    : targetGroup.GroupName;
            }

            // Compute live selection statistics against current candidates
            CountSelectionStats(snap, isRacksMode, out int selectedCount, out int selectedUnnamed, out int selectedOverwrite);
            if (selectedCount == 0)
                _showSelectedOnly = false;

            // --- 1. ENTITY HEADER ---
            string kindPill = _mode == TargetMode.SiteRacks ? $"PHYSICAL ORDER · {totalCount} RACKS"
                            : _mode == TargetMode.RackUnits ? $"RACK · {totalCount} UNITS"
                            : $"CLUSTER · {totalCount} UNITS";
            Vector4 accent = _mode == TargetMode.SiteRacks ? MsrImGuiStyle.AccentOrange
                           : _mode == TargetMode.ClusterUnits ? MsrImGuiStyle.UnitCompute
                           : MsrImGuiStyle.AccentCyan;
            MsrKit.EntityTitle(targetName, kindPill, accent, rightReserve: 0f);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted,
                isRacksMode
                    ? "Numbers selected racks 01..N in physical rack order · updates 3D nameplates & console names."
                    : "Updates 3D nameplates & console names · globally unique across linked sites.");
            ImGui.Spacing();

            // --- 2. SETTINGS CARD (Standard 2-column UI Kit rows) ---
            DrawSettingsCard(snap, isRacksMode, totalCount, unnamedCount, selectedCount, selectedUnnamed, suggestedPrefix, accent);
            // Re-count in case the player clicked Unnamed / Select All / Clear this frame
            CountSelectionStats(snap, isRacksMode, out selectedCount, out selectedUnnamed, out selectedOverwrite);
            if (selectedCount == 0)
                _showSelectedOnly = false;
            ImGui.Spacing();

            // --- 3. OVERWRITE CALLOUT (only when 1+ checked rows already have custom names) ---
            if (selectedOverwrite > 0)
            {
                MsrKit.Callout(
                    "AutoNmOverwriteWarn",
                    MsrTone.Warn,
                    $"Overwriting {selectedOverwrite} custom {(isRacksMode ? "rack" : "unit")} name(s)",
                    "Existing Labeller / console names on checked OVERWRITE rows below will be replaced.");
                ImGui.Spacing();
            }

            // --- 4. BUILD LIVE PREVIEW ROWS (unchecked rows stay in collision set as KEEP) ---
            BuildPreviewRows(ctx, snap, isRacksMode);

            // --- 5. PREVIEW HEADER + OPTIONAL 'SELECTED ONLY' FILTER ---
            string singular = isRacksMode ? "RACK" : "UNIT";
            string plural = isRacksMode ? "RACKS" : "UNITS";
            string headerTitle = $"PREVIEW ({selectedCount}/{totalCount} {(totalCount == 1 ? singular : plural)} SELECTED)";
            string filterChipLbl = $"Selected only ({selectedCount})##AutoNmSelFilter";
            float chipW = MsrNav.MeasureFilterChip($"Selected only ({selectedCount})");

            MsrKit.CellAlignText();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, headerTitle);
            if (selectedCount > 0 && selectedCount < totalCount)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(chipW + 2f, minGap: 8f);
                if (MsrNav.FilterChip(filterChipLbl, _showSelectedOnly))
                    _showSelectedOnly = !_showSelectedOnly;
            }
            else if (selectedCount > 0)
            {
                string summaryNote = selectedOverwrite > 0
                    ? $"{selectedOverwrite} overwrite · {selectedUnnamed} new"
                    : $"{selectedUnnamed} new";
                float noteW = ImGui.CalcTextSize(summaryNote).x;
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(noteW + 2f, minGap: 8f);
                MsrKit.CellAlignText();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, summaryNote);
            }
            ImGui.Separator();
            ImGui.Spacing();

            ImGuiStylePtr st = ImGui.GetStyle();
            float footerReserve = ImGui.GetFrameHeight() + MsrImGuiWidgets.LineHeight + st.ItemSpacing.y * 6f + 16f;
            float tableAreaH = Mathf.Max(90f, ImGui.GetContentRegionAvail().y - footerReserve);

            if (ImGui.BeginChild("##AutoNmPrevScroll", new Vector2(0f, tableAreaH), false))
                DrawPreviewTable(isRacksMode);
            ImGui.EndChild();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // --- 6. DOCKED ACTION FOOTER + HOVER HINT LINE ---
            DrawFooter(ctx, snap, isRacksMode, selectedCount, selectedOverwrite);

            ImGui.Spacing();
            ImGui.Separator();
            float hintW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - 8f);
            if (!MsrImGuiWidgets.DrawHoverHintLine(hintW))
            {
                MsrImGuiWidgets.TextEllipsis(
                    MsrImGuiStyle.TextMuted,
                    isRacksMode
                        ? "Tip: Check only the racks you want to rename — unchecked racks keep their names & stay reserved."
                        : "Tip: Check only the units you want to rename — unchecked units keep their names & avoid collisions.",
                    hintW);
            }
        }

        private void DrawSettingsCard(
            MsrNetworkSnapshot snap,
            bool isRacksMode,
            int totalCount,
            int unnamedCount,
            int selectedCount,
            int selectedUnnamed,
            string suggestedPrefix,
            Vector4 accent)
        {
            MsrImGuiWidgets.FramedCard(
                "AutoNmSettingsCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                accent,
                3.5f,
                padR =>
                {
                    float availW = Mathf.Max(260f, ImGui.GetContentRegionAvail().x - padR);
                    string cleanSug = MsrAutoNamingService.SanitizePrefix(suggestedPrefix);
                    string clearLbl = isRacksMode ? "RACK" : "None";
                    string placeholder = isRacksMode ? "RACK (default) or e.g. ROW-A" : "e.g. PROD or R1";

                    // Row 1: Optional Prefix + Quick Chips
                    float clearW = MsrImGuiWidgets.MeasureButtonWidth(clearLbl);
                    float sugW = !string.IsNullOrEmpty(cleanSug) ? (MsrImGuiWidgets.MeasureButtonWidth(cleanSug) + 6f) : 0f;
                    float inputW = Mathf.Clamp(availW * 0.30f, 160f, 260f);
                    float prefCtrlW = inputW + clearW + sugW + 10f;

                    MsrClusterPolicyEditor.DrawSettingRow(
                        "Prefix (Optional)",
                        isRacksMode
                            ? "Replaces RACK stem (<= 12 chars, e.g. ROW-A)."
                            : "Prepended before role code (<= 12 chars).",
                        availW,
                        prefCtrlW,
                        () =>
                        {
                            MsrImGuiWidgets.InputTextWithPlaceholder("##AutoNmPrefIn", ref _prefix, MsrAutoNamingService.MaxPrefixLength, placeholder, inputW);
                            ImGui.SameLine(0f, 6f);
                            if (MsrImGuiWidgets.Button($"{clearLbl}##AutoNmClrPref",
                                    string.IsNullOrEmpty(_prefix) ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                            {
                                _prefix = string.Empty;
                            }
                            if (!string.IsNullOrEmpty(cleanSug))
                            {
                                ImGui.SameLine(0f, 4f);
                                bool isSug = string.Equals(MsrAutoNamingService.SanitizePrefix(_prefix), cleanSug, StringComparison.OrdinalIgnoreCase);
                                if (MsrImGuiWidgets.Button($"{cleanSug}##AutoNmSugPref",
                                        isSug ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                                {
                                    _prefix = cleanSug;
                                }
                            }
                        });

                    // Row 2: Selection Presets (Unnamed only / Select All / Clear)
                    bool isExactlyUnnamed = unnamedCount > 0 && selectedCount == unnamedCount && selectedUnnamed == unnamedCount;
                    bool isAllSelected = totalCount > 0 && selectedCount == totalCount;
                    string unLbl = $"Unnamed ({unnamedCount})";
                    string allLbl = $"Select All ({totalCount})";
                    string clrLbl = "Clear";
                    float scopeCtrlW = MsrImGuiWidgets.MeasureButtonWidth(unLbl)
                                     + MsrImGuiWidgets.MeasureButtonWidth(allLbl)
                                     + MsrImGuiWidgets.MeasureButtonWidth(clrLbl)
                                     + 12f;

                    MsrClusterPolicyEditor.DrawSettingRow(
                        "Selection",
                        "Check individual rows below, or pick a preset.",
                        availW,
                        scopeCtrlW,
                        () =>
                        {
                            bool canUnnamed = unnamedCount > 0;
                            if (!canUnnamed) ImGui.BeginDisabled(true);
                            if (MsrImGuiWidgets.Button($"{unLbl}##AutoNmScUn",
                                    isExactlyUnnamed ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark) && canUnnamed)
                            {
                                SeedInitialSelection(snap, isRacksMode, unnamedOnly: true);
                            }
                            if (!canUnnamed) ImGui.EndDisabled();

                            ImGui.SameLine(0f, 6f);
                            if (MsrImGuiWidgets.Button($"{allLbl}##AutoNmScAll",
                                    isAllSelected ? (totalCount > unnamedCount ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary) : MsrImGuiStyle.ToneDark))
                            {
                                SeedInitialSelection(snap, isRacksMode, unnamedOnly: false);
                            }

                            ImGui.SameLine(0f, 6f);
                            bool canClear = selectedCount > 0;
                            if (!canClear) ImGui.BeginDisabled(true);
                            if (MsrImGuiWidgets.Button($"{clrLbl}##AutoNmScClr", MsrImGuiStyle.ToneDark) && canClear)
                                _selectedIds.Clear();
                            if (!canClear) ImGui.EndDisabled();
                        });

                    // Row 3 (Units only): Host Tag Chips (GPU / BLG + Tier Tag)
                    if (!isRacksMode)
                    {
                        float gpuW = MsrNav.MeasureFilterChip("GPU / BLG Tags");
                        float tierW = MsrNav.MeasureFilterChip("Tier Tag · T1-T4");
                        float tagCtrlW = gpuW + tierW + 8f;

                        MsrClusterPolicyEditor.DrawSettingRow(
                            "Host Tags",
                            "Separate GPU hosts (GPU/BLG) or append Tier.",
                            availW,
                            tagCtrlW,
                            () =>
                            {
                                if (MsrNav.FilterChip("GPU / BLG Tags##AutoNmGpuChip", _tagGpuHosts))
                                    _tagGpuHosts = !_tagGpuHosts;
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint(
                                        "Active: GPU 1U/2U servers become GPU-01 and G1/GPU blades become BLG-01; CPU-only stay SRV-01 / BL-01.",
                                        MsrHintTone.Info, "GPU TAG");

                                ImGui.SameLine(0f, 6f);
                                if (MsrNav.FilterChip("Tier Tag · T1-T4##AutoNmTierChip", _includeTier))
                                    _includeTier = !_includeTier;
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint(
                                        "Appends dominant hardware tier (e.g. SRV-T3-01, GPU-T4-01, SAN-T2-01). Empty units omit tier.",
                                        MsrHintTone.Info, "TIER TAG");
                            });
                    }
                });
        }

        private void DrawPreviewTable(bool isRacksMode)
        {
            int ci = 0;
            float chkW = Mathf.Max(34f, ImGui.GetFrameHeight() + 6f);
            float actW = MsrKit.MeasureTag("OVERWRITE") + 10f;

            if (isRacksMode)
            {
                float idxW = Mathf.Max(38f, ImGui.CalcTextSize("99.").x + 10f);
                _cols[ci++] = MsrTableColumn.Fixed("##sel", chkW);
                _cols[ci++] = MsrTableColumn.Fixed("#", idxW);
                _cols[ci++] = MsrTableColumn.Fixed("Action", actW);
                _cols[ci++] = MsrTableColumn.Stretch("Current Rack Name", 1.0f);
                _cols[ci++] = MsrTableColumn.Stretch("New Rack Name", 1.0f);
            }
            else
            {
                float kindW = Mathf.Max(78f, MsrKit.MeasureTag("2U COMP") + 12f);
                bool showRackInLoc = _mode == TargetMode.ClusterUnits;
                float locW = showRackInLoc
                    ? Mathf.Max(150f, ImGui.CalcTextSize("RACK-A1 · U10-U11").x + 12f)
                    : Mathf.Max(82f, ImGui.CalcTextSize("U10-U11").x + 12f);
                _cols[ci++] = MsrTableColumn.Fixed("##sel", chkW);
                _cols[ci++] = MsrTableColumn.Fixed("Action", actW);
                _cols[ci++] = MsrTableColumn.Fixed("Type", kindW);
                _cols[ci++] = MsrTableColumn.Fixed(showRackInLoc ? "Rack & Slot" : "Slot", locW);
                _cols[ci++] = MsrTableColumn.Stretch("Current Name", 1.0f);
                _cols[ci++] = MsrTableColumn.Stretch("New Name", 1.0f);
            }

            if (MsrKit.BeginDataTable("##MsrAutoNamePreviewTbl", _cols, ci, alignToFrame: true))
            {
                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 6f);
                for (int i = 0; i < _previewRows.Count; i++)
                {
                    PreviewRow row = _previewRows[i];
                    if (_showSelectedOnly && !row.IsSelected) continue;

                    MsrKit.DataRow((int)(row.RefId & 0x7FFFFFFF) ^ (i * 397), minHeight: rowH);

                    // Col 0: Selection Checkbox
                    ImGui.TableNextColumn();
                    bool isChecked = row.IsSelected;
                    if (ImGui.Checkbox("##anChk", ref isChecked))
                    {
                        if (isChecked) _selectedIds.Add(row.RefId);
                        else _selectedIds.Remove(row.RefId);
                    }

                    if (isRacksMode)
                    {
                        MsrKit.CellText($"{row.OrderIndex}.", MsrImGuiStyle.TextMuted);

                        ImGui.TableNextColumn();
                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        DrawActionTag(row.IsSelected, row.IsUnnamed);

                        ImGui.TableNextColumn();
                        if (MsrPaintColors.IsCustomPainted(row.PaintColorIndex))
                        {
                            MsrPaintColors.DrawInlinePaintChipOnly(row.PaintColorIndex, "Rack Paint");
                            ImGui.SameLine(0f, 6f);
                        }
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextEllipsis(row.IsSelected ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted, row.CurrentName);

                        MsrKit.CellText(row.IsSelected ? row.NewName : "—", row.IsSelected ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted);
                    }
                    else
                    {
                        ImGui.TableNextColumn();
                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        DrawActionTag(row.IsSelected, row.IsUnnamed);

                        ImGui.TableNextColumn();
                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        DrawCompactUnitKindTag(row.Unit);

                        MsrKit.CellText(row.Location, MsrImGuiStyle.TextMuted);

                        ImGui.TableNextColumn();
                        if (MsrPaintColors.IsCustomPainted(row.PaintColorIndex))
                        {
                            MsrPaintColors.DrawInlinePaintChipOnly(row.PaintColorIndex, "Unit Paint");
                            ImGui.SameLine(0f, 6f);
                        }
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextEllipsis(row.IsSelected ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted, row.CurrentName);

                        MsrKit.CellText(row.IsSelected ? row.NewName : "—", row.IsSelected ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted);
                    }

                    MsrKit.EndDataRow();
                }

                MsrKit.EndDataTable();
            }
        }

        private static void DrawActionTag(bool isSelected, bool isUnnamed)
        {
            if (!isSelected)
                MsrKit.Tag("KEEP", MsrTone.Neutral);
            else if (isUnnamed)
                MsrKit.Tag("NEW", MsrTone.Info);
            else
                MsrKit.Tag("OVERWRITE", MsrTone.Warn);
        }

        private static void DrawCompactUnitKindTag(MsrUnitSnapshot u)
        {
            if (u == null) return;
            Vector4 col = u.Kind == MsrUnitKind.BladeCompute
                ? MsrImGuiStyle.GetBladeKindVec(u.BladeKind)
                : MsrImGuiStyle.GetUnitVec(u.Kind);
            string tag;
            switch (u.Kind)
            {
                case MsrUnitKind.BladeCompute:
                    tag = MsrConsoleFormatters.FormatBladeTypeCode(u.BladeKind);
                    break;
                case MsrUnitKind.BladeChassis4U:
                    tag = "4U ENC";
                    break;
                case MsrUnitKind.Storage2U:
                    tag = "SAN 2U";
                    break;
                case MsrUnitKind.Network1U:
                    tag = "NET 1U";
                    break;
                case MsrUnitKind.AccessSwitch1U:
                    tag = "ACC 1U";
                    break;
                case MsrUnitKind.CoreSwitch2U:
                    tag = "CORE 2U";
                    break;
                case MsrUnitKind.WanRouter1U:
                    tag = "WAN 1U";
                    break;
                case MsrUnitKind.FirewallAppliance1U:
                    tag = "FW 1U";
                    break;
                case MsrUnitKind.Compute1U:
                    tag = "1U COMP";
                    break;
                default:
                    tag = MsrAutoNamingService.HasGpuHardware(u) ? "2U GPU" : "2U COMP";
                    break;
            }
            MsrKit.Tag(tag, col);
        }

        private void DrawFooter(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            bool isRacksMode,
            int selectedCount,
            int selectedOverwrite)
        {
            string cleanPref = MsrAutoNamingService.SanitizePrefix(_prefix);
            string prefNote = string.IsNullOrEmpty(cleanPref)
                ? (isRacksMode ? "Stem: RACK" : "No prefix")
                : $"Prefix: {cleanPref}";
            string tagsNote = isRacksMode
                ? "Physical order"
                : (_tagGpuHosts
                    ? (_includeTier ? "GPU/BLG · Tier" : "GPU/BLG")
                    : (_includeTier ? "Standard · Tier" : "Standard"));
            string summary = selectedCount > 0
                ? $"{selectedCount} selected · {prefNote} · {tagsNote}"
                : $"Check one or more {(isRacksMode ? "racks" : "units")} above to rename";

            bool hasOverwrites = selectedOverwrite > 0;
            string applyLbl = hasOverwrites
                ? $"Overwrite {selectedCount} Name(s)##AutoNmModalApply"
                : $"Apply {selectedCount} Name(s)##AutoNmModalApply";

            float cancelW = MsrImGuiWidgets.MeasureButtonWidth("Cancel");
            float applyW = MsrImGuiWidgets.MeasureButtonWidth(applyLbl) + 4f;
            float btnsW = cancelW + applyW + 12f;

            float availW = ImGui.GetContentRegionAvail().x;
            MsrKit.CellAlignText();
            MsrImGuiWidgets.TextEllipsis(
                selectedCount > 0 ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted,
                summary,
                Mathf.Max(80f, availW - btnsW - 12f));

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(btnsW, minGap: 8f);

            if (MsrImGuiWidgets.Button("Cancel##AutoNmModalCancel", MsrImGuiStyle.ToneDark))
            {
                Close();
                return;
            }

            ImGui.SameLine(0f, 6f);
            bool canApply = selectedCount > 0 && !ctx.ViewOnly;
            if (!canApply) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button(applyLbl, hasOverwrites ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneOk) && canApply)
            {
                if (isRacksMode)
                {
                    MsrAutoNamingService.AutoNameRacks(
                        ctx, snap, _prefix,
                        overwriteExisting: true,
                        onlyRackIds: _selectedIds);
                }
                else
                {
                    _applyUnitScratch.Clear();
                    for (int i = 0; i < _unitCandidates.Count; i++)
                    {
                        MsrUnitSnapshot u = _unitCandidates[i].unit;
                        if (_selectedIds.Contains(u.ReferenceId))
                            _applyUnitScratch.Add(u);
                    }
                    MsrAutoNamingService.AutoNameUnits(
                        ctx, snap, _applyUnitScratch,
                        _prefix,
                        overwriteExisting: true,
                        tagGpuHosts: _tagGpuHosts,
                        includeTier: _includeTier);
                }
                Close();
            }
            if (!canApply) ImGui.EndDisabled();
        }

        private void CountSelectionStats(
            MsrNetworkSnapshot snap,
            bool isRacksMode,
            out int selectedCount,
            out int selectedUnnamed,
            out int selectedOverwrite)
        {
            selectedCount = 0;
            selectedUnnamed = 0;
            selectedOverwrite = 0;

            if (isRacksMode)
            {
                if (snap == null) return;
                for (int i = 0; i < snap.Racks.Count; i++)
                {
                    MsrRackSnapshot r = snap.Racks[i];
                    if (!_selectedIds.Contains(r.ReferenceId)) continue;
                    selectedCount++;
                    if (MsrAutoNamingService.IsUnnamedRack(r)) selectedUnnamed++;
                    else selectedOverwrite++;
                }
                return;
            }

            for (int i = 0; i < _unitCandidates.Count; i++)
            {
                MsrUnitSnapshot u = _unitCandidates[i].unit;
                if (!_selectedIds.Contains(u.ReferenceId)) continue;
                selectedCount++;
                if (MsrAutoNamingService.IsUnnamed(u)) selectedUnnamed++;
                else selectedOverwrite++;
            }
        }

        private void CollectUnitCandidates(
            MsrRackSnapshot targetRack,
            MsrGroupSnapshot targetGroup,
            out int totalCount,
            out int unnamedCount)
        {
            _unitCandidates.Clear();
            totalCount = 0;
            unnamedCount = 0;

            if (_mode == TargetMode.RackUnits && targetRack != null)
            {
                for (int i = 0; i < targetRack.Units.Count; i++)
                {
                    MsrUnitSnapshot u = targetRack.Units[i];
                    if (MsrAutoNamingService.IsNameableUnit(u))
                    {
                        _unitCandidates.Add((targetRack, u));
                        totalCount++;
                        if (MsrAutoNamingService.IsUnnamed(u)) unnamedCount++;
                    }
                    if (u.Kind == MsrUnitKind.BladeChassis4U && u.Blades != null)
                    {
                        for (int b = 0; b < u.Blades.Length; b++)
                        {
                            MsrUnitSnapshot bl = u.Blades[b];
                            if (!MsrAutoNamingService.IsNameableUnit(bl)) continue;
                            _unitCandidates.Add((targetRack, bl));
                            totalCount++;
                            if (MsrAutoNamingService.IsUnnamed(bl)) unnamedCount++;
                        }
                    }
                }
            }
            else if (_mode == TargetMode.ClusterUnits && targetGroup != null)
            {
                for (int i = 0; i < targetGroup.Members.Count; i++)
                {
                    MsrGroupMemberSnapshot m = targetGroup.Members[i];
                    if (m?.Unit == null || !MsrAutoNamingService.IsNameableUnit(m.Unit)) continue;
                    _unitCandidates.Add((m.Rack, m.Unit));
                    totalCount++;
                    if (MsrAutoNamingService.IsUnnamed(m.Unit)) unnamedCount++;
                }
            }
        }

        private void BuildPreviewRows(MsrConsoleContext ctx, MsrNetworkSnapshot snap, bool isRacksMode)
        {
            _previewRows.Clear();
            _excludeIds.Clear();

            if (isRacksMode)
            {
                for (int i = 0; i < snap.Racks.Count; i++)
                {
                    MsrRackSnapshot r = snap.Racks[i];
                    if (_selectedIds.Contains(r.ReferenceId))
                        _excludeIds.Add(r.ReferenceId);
                }

                HashSet<string> used = MsrAutoNamingService.BuildExistingNameSet(ctx, snap, _excludeIds);
                for (int i = 0; i < snap.Racks.Count; i++)
                {
                    MsrRackSnapshot r = snap.Racks[i];
                    bool isSel = _selectedIds.Contains(r.ReferenceId);
                    bool unnamed = MsrAutoNamingService.IsUnnamedRack(r);
                    string next = isSel ? MsrAutoNamingService.SuggestNextRackName(used, _prefix) : string.Empty;
                    _previewRows.Add(new PreviewRow(
                        r.ReferenceId,
                        i + 1,
                        isSel,
                        unnamed,
                        r.PaintColorIndex,
                        null,
                        string.Empty,
                        r.DisplayName,
                        next));
                }
                return;
            }

            for (int i = 0; i < _unitCandidates.Count; i++)
            {
                MsrUnitSnapshot u = _unitCandidates[i].unit;
                if (_selectedIds.Contains(u.ReferenceId))
                    _excludeIds.Add(u.ReferenceId);
            }

            HashSet<string> usedNames = MsrAutoNamingService.BuildExistingNameSet(ctx, snap, _excludeIds);
            bool showRackInLoc = _mode == TargetMode.ClusterUnits;
            for (int i = 0; i < _unitCandidates.Count; i++)
            {
                MsrRackSnapshot rk = _unitCandidates[i].rack;
                MsrUnitSnapshot u = _unitCandidates[i].unit;
                bool isSel = _selectedIds.Contains(u.ReferenceId);
                bool unnamed = MsrAutoNamingService.IsUnnamed(u);
                string next = isSel
                    ? MsrAutoNamingService.SuggestNextName(usedNames, u, _prefix, _tagGpuHosts, _includeTier)
                    : string.Empty;
                string uRange = MsrConsoleFormatters.FormatUnitURange(u, "-");
                string loc = showRackInLoc && rk != null ? $"{rk.DisplayName} · {uRange}" : uRange;
                _previewRows.Add(new PreviewRow(
                    u.ReferenceId,
                    i + 1,
                    isSel,
                    unnamed,
                    u.PaintColorIndex,
                    u,
                    loc,
                    u.DisplayName,
                    next));
            }
        }
    }
}
