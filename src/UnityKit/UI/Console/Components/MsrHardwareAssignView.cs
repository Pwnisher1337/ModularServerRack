using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal enum MsrAssignTypeFilter
    {
        All = 0,
        Compute = 1,
        Storage = 2
    }

    internal enum MsrAssignStatusFilter
    {
        Unassigned = 0,
        AllHardware = 1
    }

    /// <summary>
    /// Reusable, accident-proof Hardware-to-MSR-VE-Cluster batch assignment workbench.
    /// Used both embedded inside <c>MSR-VE -&gt; Hardware &amp; Unassigned</c> and inside the
    /// floating <see cref="MsrHardwareAssignPopup"/> launched from Cluster views, Rack headers,
    /// and 4U Blade Enclosures.
    ///
    /// Safety guarantees:
    ///   1. Never bulk-overwrites a Mixed rack on a single click — every host is shown individually.
    ///   2. Pre-checks ONLY Unassigned hardware by default (never already-assigned hosts).
    ///   3. Locks hosts running live Customer VMs and sole active SAN nodes backing live data.
    ///   4. Requires explicit 2-step confirmation whenever reassigning hosts out of another cluster.
    /// </summary>
    internal sealed class MsrHardwareAssignView
    {
        private readonly struct AssignCandidateRow
        {
            public readonly MsrRackSnapshot Rack;
            public readonly MsrUnitSnapshot Unit;
            public readonly string CurrentGroup;
            public readonly bool IsUnassigned;
            public readonly bool AlreadyInTarget;
            public readonly int LiveCustVms;
            public readonly int LiveRdVms;
            public readonly bool IsLockedByWorkload;
            public readonly string LockReason;

            public AssignCandidateRow(
                MsrRackSnapshot rack,
                MsrUnitSnapshot unit,
                string currentGroup,
                bool alreadyInTarget,
                int liveCustVms,
                int liveRdVms,
                bool isLockedByWorkload,
                string lockReason)
            {
                Rack = rack;
                Unit = unit;
                CurrentGroup = currentGroup ?? string.Empty;
                IsUnassigned = string.IsNullOrEmpty(currentGroup);
                AlreadyInTarget = alreadyInTarget;
                LiveCustVms = liveCustVms;
                LiveRdVms = liveRdVms;
                IsLockedByWorkload = isLockedByWorkload;
                LockReason = lockReason ?? string.Empty;
            }
        }

        private readonly HashSet<long> _selectedIds = new HashSet<long>();
        private readonly List<AssignCandidateRow> _allRows = new List<AssignCandidateRow>(64);
        private readonly List<AssignCandidateRow> _filteredRows = new List<AssignCandidateRow>(64);
        private readonly HashSet<string> _reassignSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<MsrUnitSnapshot> _autoNameSelectedScratch = new List<MsrUnitSnapshot>(32);
        private readonly List<MsrUnitSnapshot> _autoNameApplyScratch = new List<MsrUnitSnapshot>(32);
        private readonly HashSet<long> _autoNameExcludeScratch = new HashSet<long>();
        private readonly Dictionary<long, string> _autoNamePreviewMap = new Dictionary<long, string>(32);

        private long _scopeId;
        private long _lockRackId;
        private long _lockEnclosureId;
        private long _filterRackId;
        private string _targetCluster = string.Empty;
        private bool _targetUnassignMode;
        private MsrAssignStatusFilter _statusFilter = MsrAssignStatusFilter.Unassigned;
        private MsrAssignTypeFilter _typeFilter = MsrAssignTypeFilter.All;
        private string _search = string.Empty;
        private MsrInlineConfirmState _confirmReassign;
        private bool _autoNameSelected;
        private bool _autoNameOverwrite;
        private bool _autoNameTagGpu = true;
        private bool _autoNameIncludeTier;
        private bool _autoNameUseClusterPrefix;

        public void Reset()
        {
            _selectedIds.Clear();
            _allRows.Clear();
            _filteredRows.Clear();
            _autoNamePreviewMap.Clear();
            _lockRackId = 0L;
            _lockEnclosureId = 0L;
            _filterRackId = 0L;
            _targetCluster = string.Empty;
            _targetUnassignMode = false;
            _statusFilter = MsrAssignStatusFilter.Unassigned;
            _typeFilter = MsrAssignTypeFilter.All;
            _search = string.Empty;
            _confirmReassign.Clear();
            _autoNameSelected = false;
            _autoNameOverwrite = false;
            _autoNameTagGpu = true;
            _autoNameIncludeTier = false;
            _autoNameUseClusterPrefix = false;
        }

        public void ClearConfirmations() => _confirmReassign.Clear();

        public bool TryHandleEscape()
        {
            if (!_confirmReassign.IsActive) return false;
            _confirmReassign.Clear();
            return true;
        }

        public void ConfigureForCluster(MsrNetworkSnapshot snap, string clusterName, MsrAssignTypeFilter typeFilter = MsrAssignTypeFilter.All)
        {
            Reset();
            if (snap == null) return;
            _scopeId = snap.ScopeId;
            _targetCluster = clusterName ?? string.Empty;
            _targetUnassignMode = false;
            _typeFilter = typeFilter;

            bool hasMatchingUnassigned = CountUnassignedOnSnapshot(snap, typeFilter, 0L, 0L) > 0;
            _statusFilter = hasMatchingUnassigned ? MsrAssignStatusFilter.Unassigned : MsrAssignStatusFilter.AllHardware;
        }

        public void ConfigureForRack(MsrNetworkSnapshot snap, long rackId, long enclosureId = 0L)
        {
            Reset();
            if (snap == null) return;
            _scopeId = snap.ScopeId;
            _lockRackId = rackId;
            _lockEnclosureId = enclosureId;
            _filterRackId = rackId;
            _statusFilter = MsrAssignStatusFilter.AllHardware;
            _typeFilter = enclosureId != 0L ? MsrAssignTypeFilter.Compute : MsrAssignTypeFilter.All;
            _targetUnassignMode = false;
            _targetCluster = snap.Groups.Count > 0 ? snap.Groups[0].GroupName : string.Empty;

            // Safe default: pre-select ONLY Unassigned servers inside this Rack / Enclosure!
            CollectCandidateRows(snap);
            for (int i = 0; i < _allRows.Count; i++)
            {
                AssignCandidateRow r = _allRows[i];
                if (r.IsUnassigned && !r.IsLockedByWorkload)
                    _selectedIds.Add(r.Unit.ReferenceId);
            }
        }

        public void EnsureEmbeddedTargetValid(MsrNetworkSnapshot snap)
        {
            if (snap == null) return;
            if (_scopeId != snap.ScopeId)
            {
                _scopeId = snap.ScopeId;
                _selectedIds.Clear();
                _lockRackId = 0L;
                _lockEnclosureId = 0L;
                _filterRackId = 0L;
                _confirmReassign.Clear();
                _statusFilter = snap.UnassignedGroup.MemberCount > 0
                    ? MsrAssignStatusFilter.Unassigned
                    : MsrAssignStatusFilter.AllHardware;
            }
            if (!_targetUnassignMode)
            {
                if (string.IsNullOrEmpty(_targetCluster) || MsrConsoleContext.FindGroup(snap, _targetCluster) == null)
                    _targetCluster = snap.Groups.Count > 0 ? snap.Groups[0].GroupName : string.Empty;
            }
        }

        /// <summary>
        /// Renders the complete batch assignment workbench. Returns true if an assignment batch
        /// was applied (allowing popup mode to auto-close cleanly).
        /// </summary>
        public bool Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            bool isPopup,
            ref MsrTimedBanner feedback)
        {
            if (ctx == null || snap == null) return false;
            _confirmReassign.TickExpiry();

            // Validate target cluster still exists
            if (!_targetUnassignMode && !string.IsNullOrEmpty(_targetCluster) &&
                MsrConsoleContext.FindGroup(snap, _targetCluster) == null)
            {
                _targetCluster = snap.Groups.Count > 0 ? snap.Groups[0].GroupName : string.Empty;
            }

            CollectCandidateRows(snap);
            PruneStaleSelections();
            BuildFilteredRows();

            // Gather actionable selected units for optional inline Auto-Name bar & live table preview
            _autoNameSelectedScratch.Clear();
            _autoNamePreviewMap.Clear();
            int selectedUnnamed = 0;
            bool allowAutoName = !ctx.ViewOnly && !_targetUnassignMode && !string.IsNullOrEmpty(_targetCluster);
            if (allowAutoName)
            {
                for (int i = 0; i < _allRows.Count; i++)
                {
                    AssignCandidateRow r = _allRows[i];
                    if (!_selectedIds.Contains(r.Unit.ReferenceId)) continue;
                    if (r.IsLockedByWorkload || r.AlreadyInTarget) continue;
                    _autoNameSelectedScratch.Add(r.Unit);
                    if (MsrAutoNamingService.IsUnnamed(r.Unit)) selectedUnnamed++;
                }
            }
            bool showAutoNameBar = allowAutoName && _autoNameSelectedScratch.Count > 0;
            if (showAutoNameBar && _autoNameSelected)
            {
                if (selectedUnnamed == 0)
                    _autoNameOverwrite = true;
                _autoNameExcludeScratch.Clear();
                for (int i = 0; i < _autoNameSelectedScratch.Count; i++)
                {
                    MsrUnitSnapshot u = _autoNameSelectedScratch[i];
                    if (_autoNameOverwrite || MsrAutoNamingService.IsUnnamed(u))
                        _autoNameExcludeScratch.Add(u.ReferenceId);
                }
                HashSet<string> usedNames = MsrAutoNamingService.BuildExistingNameSet(ctx, snap, _autoNameExcludeScratch);
                string prefArg = _autoNameUseClusterPrefix ? MsrAutoNamingService.SanitizePrefix(_targetCluster) : null;
                for (int i = 0; i < _autoNameSelectedScratch.Count; i++)
                {
                    MsrUnitSnapshot u = _autoNameSelectedScratch[i];
                    if (_autoNameOverwrite || MsrAutoNamingService.IsUnnamed(u))
                        _autoNamePreviewMap[u.ReferenceId] = MsrAutoNamingService.SuggestNextName(
                            usedNames, u, prefArg, _autoNameTagGpu, _autoNameIncludeTier);
                }
            }

            // --- 1. SCOPE / DESTINATION BAR ---
            DrawDestinationAndScopeBar(ctx, snap, isPopup);
            ImGui.Spacing();

            // --- 2. FILTER PILLS + SEARCH + SAFE QUICK-SELECT ---
            DrawFilterAndQuickSelectBar(snap);
            ImGui.Spacing();

            // --- 3. CANDIDATE HARDWARE TABLE ---
            bool autoBarWraps = showAutoNameBar && _autoNameSelected && ImGui.GetContentRegionAvail().x < 1040f;
            float autoBarReserve = showAutoNameBar
                ? (autoBarWraps ? (MsrImGuiWidgets.FrameHeight * 2f + 16f) : (MsrImGuiWidgets.FrameHeight + 10f))
                : 0f;
            float footerReserve = (isPopup ? (78f + MsrImGuiWidgets.LineHeight + 14f) : 78f) + autoBarReserve;
            float tableH = Mathf.Max(140f, ImGui.GetContentRegionAvail().y - footerReserve);
            DrawCandidateTable(ctx, snap, tableH);

            if (showAutoNameBar)
            {
                ImGui.Spacing();
                DrawInlineAutoNameBar(selectedUnnamed);
            }

            ImGui.Spacing();

            // --- 4. LIVE IMPACT PREVIEW & SAFE APPLY FOOTER ---
            bool applied = DrawApplyFooter(ctx, snap, isPopup, ref feedback);

            if (isPopup)
            {
                ImGui.Spacing();
                ImGui.Separator();
                float hintW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - 24f);
                if (!MsrImGuiWidgets.DrawHoverHintLine(hintW))
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, "Unassigned hosts are pre-checked · Hosts with live Customer VMs or sole active SANs are locked for safety.", hintW);
            }

            return applied;
        }

        private void DrawDestinationAndScopeBar(MsrConsoleContext ctx, MsrNetworkSnapshot snap, bool isPopup)
        {
            ImGuiStylePtr st = ImGui.GetStyle();

            // Scope chip when focused on a single Rack or 4U Enclosure
            if (_lockRackId != 0L)
            {
                MsrRackSnapshot rk = MsrConsoleContext.FindRack(snap, _lockRackId);
                string scopeTxt = _lockEnclosureId != 0L
                    ? $"4U Enclosure in {(rk != null ? rk.DisplayName : "Rack")}"
                    : $"Rack: {(rk != null ? rk.DisplayName : "Selected")}";
                MsrImGuiWidgets.Badge(scopeTxt, MsrImGuiStyle.AccentCyan);
                ImGui.SameLine(0f, 6f);
                if (MsrImGuiWidgets.Button("Show All Site Racks##AssWiden", MsrImGuiStyle.ToneDark))
                {
                    _lockRackId = 0L;
                    _lockEnclosureId = 0L;
                    _filterRackId = 0L;
                    _confirmReassign.Clear();
                }
                ImGui.SameLine(0f, 12f);
            }

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Target VE Pool:");
            ImGui.SameLine(0f, 6f);

            if (snap.Groups.Count == 0)
            {
                MsrImGuiWidgets.Badge("NO CLUSTERS YET", MsrImGuiStyle.StatusWarn);
                ImGui.SameLine(0f, 8f);
                if (MsrImGuiWidgets.Button("Create Cluster in MSR-VE ->##AssNoClst", MsrImGuiStyle.ToneOrange))
                    ctx.SwitchTab(MsrConsoleTabId.MsrVe);
                return;
            }

            string targetPrev = _targetUnassignMode
                ? "(Unassign — Remove from Cluster)"
                : FormatClusterOption(snap, _targetCluster);
            float comboW = Mathf.Clamp(ImGui.GetContentRegionAvail().x * (isPopup ? 0.52f : 0.36f), 210f, 340f);
            ImGui.SetNextItemWidth(comboW);
            if (ImGui.BeginCombo("##AssTargetPoolCombo", targetPrev))
            {
                for (int g = 0; g < snap.Groups.Count; g++)
                {
                    MsrGroupSnapshot grp = snap.Groups[g];
                    bool sel = !_targetUnassignMode && string.Equals(_targetCluster, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable($"{FormatClusterOption(snap, grp.GroupName)}##asstg_{g}", sel))
                    {
                        _targetCluster = grp.GroupName;
                        _targetUnassignMode = false;
                        _confirmReassign.Clear();
                    }
                }
                ImGui.Separator();
                if (ImGui.Selectable("(Unassign — Remove from Cluster)##asstg_un", _targetUnassignMode))
                {
                    _targetUnassignMode = true;
                    _confirmReassign.Clear();
                }
                ImGui.EndCombo();
            }

            // Show helpful role note beside Target Pool
            if (!_targetUnassignMode && !string.IsNullOrEmpty(_targetCluster))
            {
                MsrGroupSnapshot tg = MsrConsoleContext.FindGroup(snap, _targetCluster);
                if (tg != null)
                {
                    ImGui.SameLine(0f, 8f);
                    if (tg.Role == MsrClusterRole.ResearchLab)
                        MsrImGuiWidgets.Badge("R&D LAB", MsrImGuiStyle.AccentCyan);
                    else if (tg.HasQuorum)
                        MsrImGuiWidgets.Badge($"{tg.OnlineComputeCount}/{tg.ComputeCount} HA", MsrImGuiStyle.AccentOrange);
                    else
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                            $"{tg.ComputeCount}C · {tg.StorageCount}S · {MsrHardwareSpecs.FormatStorageTb(tg.OnlineStorageTb)} SAN");
                }
            }
        }

        private void DrawFilterAndQuickSelectBar(MsrNetworkSnapshot snap)
        {
            int unCount = 0;
            int allCount = _allRows.Count;
            int visibleUnassigned = 0;
            int visibleIdleEligible = 0;

            for (int i = 0; i < _allRows.Count; i++)
                if (_allRows[i].IsUnassigned) unCount++;

            for (int i = 0; i < _filteredRows.Count; i++)
            {
                AssignCandidateRow r = _filteredRows[i];
                if (r.IsLockedByWorkload || r.AlreadyInTarget) continue;
                if (r.IsUnassigned) visibleUnassigned++;
                visibleIdleEligible++;
            }

            // Status filter pills
            if (MsrNav.FilterChip($"Unassigned ({unCount})##AssFUn", _statusFilter == MsrAssignStatusFilter.Unassigned))
                _statusFilter = MsrAssignStatusFilter.Unassigned;
            ImGui.SameLine(0f, 4f);
            if (MsrNav.FilterChip($"All Hardware ({allCount})##AssFAll", _statusFilter == MsrAssignStatusFilter.AllHardware))
                _statusFilter = MsrAssignStatusFilter.AllHardware;

            ImGui.SameLine(0f, 10f);

            // Type filter pills
            if (MsrNav.FilterChip("All##AssT0", _typeFilter == MsrAssignTypeFilter.All))
                _typeFilter = MsrAssignTypeFilter.All;
            ImGui.SameLine(0f, 3f);
            if (MsrNav.FilterChip("Compute##AssT1", _typeFilter == MsrAssignTypeFilter.Compute))
                _typeFilter = MsrAssignTypeFilter.Compute;
            ImGui.SameLine(0f, 3f);
            if (MsrNav.FilterChip("SAN##AssT2", _typeFilter == MsrAssignTypeFilter.Storage))
                _typeFilter = MsrAssignTypeFilter.Storage;

            // Optional Rack dropdown when site has multiple racks and isn't locked to one
            if (_lockRackId == 0L && snap.Racks.Count > 1)
            {
                ImGui.SameLine(0f, 8f);
                MsrRackSnapshot filtRack = _filterRackId != 0L ? MsrConsoleContext.FindRack(snap, _filterRackId) : null;
                string rkPrev = filtRack != null ? $"Rack: {filtRack.DisplayName}" : "Rack: All";
                ImGui.SetNextItemWidth(145f);
                if (ImGui.BeginCombo("##AssRackFilt", rkPrev))
                {
                    if (ImGui.Selectable("All Racks##assrk_all", _filterRackId == 0L))
                        _filterRackId = 0L;
                    for (int r = 0; r < snap.Racks.Count; r++)
                    {
                        MsrRackSnapshot rk = snap.Racks[r];
                        if (ImGui.Selectable($"{rk.DisplayName}##assrk_{r}", _filterRackId == rk.ReferenceId))
                            _filterRackId = rk.ReferenceId;
                    }
                    ImGui.EndCombo();
                }
            }

            // Second compact line if narrow, or inline right-side Search + Safe Select buttons
            ImGui.Spacing();
            float sp = ImGui.GetStyle().ItemSpacing.x;
            string selUnLbl = $"Select Unassigned ({visibleUnassigned})##AssSelUn";
            string selIdleLbl = $"Select All Idle ({visibleIdleEligible})##AssSelIdle";
            string clrLbl = "Clear##AssSelClr";
            float rightW = MsrImGuiWidgets.MeasureButtonWidth(selUnLbl) + sp +
                           MsrImGuiWidgets.MeasureButtonWidth(selIdleLbl) + sp +
                           MsrImGuiWidgets.MeasureButtonWidth(clrLbl) + 4f;
            float searchW = Mathf.Clamp(ImGui.GetContentRegionAvail().x - rightW - 12f, 150f, 280f);

            MsrImGuiWidgets.SearchInput("AssSearch", ref _search, "Search host, rack, blade, specs...", width: searchW);

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);

            if (MsrImGuiWidgets.ControlButton(selUnLbl, MsrImGuiStyle.ToneOk, disabled: visibleUnassigned == 0 || _targetUnassignMode))
            {
                for (int i = 0; i < _filteredRows.Count; i++)
                {
                    AssignCandidateRow r = _filteredRows[i];
                    if (r.IsUnassigned && !r.IsLockedByWorkload && !r.AlreadyInTarget)
                        _selectedIds.Add(r.Unit.ReferenceId);
                }
                _confirmReassign.Clear();
            }

            ImGui.SameLine();
            if (MsrImGuiWidgets.ControlButton(selIdleLbl, MsrImGuiStyle.ToneDark, disabled: visibleIdleEligible == 0))
            {
                for (int i = 0; i < _filteredRows.Count; i++)
                {
                    AssignCandidateRow r = _filteredRows[i];
                    if (!r.IsLockedByWorkload && !r.AlreadyInTarget)
                        _selectedIds.Add(r.Unit.ReferenceId);
                }
                _confirmReassign.Clear();
            }

            ImGui.SameLine();
            if (MsrImGuiWidgets.ControlButton(clrLbl, MsrImGuiStyle.ToneDark, disabled: _selectedIds.Count == 0))
            {
                _selectedIds.Clear();
                _confirmReassign.Clear();
            }
        }

        private void DrawCandidateTable(MsrConsoleContext ctx, MsrNetworkSnapshot snap, float height)
        {
            if (_filteredRows.Count == 0)
            {
                string emptyMsg = _statusFilter == MsrAssignStatusFilter.Unassigned
                    ? "All matching Compute & Storage hardware is already assigned to an MSR-VE cluster. Switch to 'All Hardware' above to view or reorganize idle hosts."
                    : "No Compute or Storage servers match the current filter.";
                MsrImGuiWidgets.InfoBox(
                    "AssEmptyBox",
                    _statusFilter == MsrAssignStatusFilter.Unassigned ? "No Unassigned Hardware" : "No Matching Hardware",
                    emptyMsg,
                    MsrImGuiStyle.StatusOk);
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float chkW = 34f;
            float poolW = Mathf.Max(118f, MsrImGuiWidgets.MeasureBadgeWidth("UNASSIGNED") + st.CellPadding.x * 2f + 12f);
            float workW = Mathf.Max(96f, MsrImGuiWidgets.MeasureBadgeWidth("SAN IN USE") + st.CellPadding.x * 2f + 4f);
            float locW = MsrImGuiWidgets.MeasureButtonWidth("Locate") + st.CellPadding.x * 2f + 4f;

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable("##MsrHwAssignTbl", 7, flags, new Vector2(0f, height)))
            {
                try
                {
                    ImGui.TableSetupScrollFreeze(0, 1);
                    ImGui.TableSetupColumn("Sel", ImGuiTableColumnFlags.WidthFixed, chkW);
                    ImGui.TableSetupColumn("Server", ImGuiTableColumnFlags.WidthStretch, 1.10f);
                    ImGui.TableSetupColumn(_lockRackId != 0L ? "Slot" : "Rack & Slot", ImGuiTableColumnFlags.WidthStretch, _lockRackId != 0L ? 0.80f : 1.05f);
                    ImGui.TableSetupColumn("Specs", ImGuiTableColumnFlags.WidthStretch, 1.45f);
                    ImGui.TableSetupColumn("Current Pool", ImGuiTableColumnFlags.WidthFixed, poolW);
                    ImGui.TableSetupColumn("Workload", ImGuiTableColumnFlags.WidthFixed, workW);
                    ImGui.TableSetupColumn("3D", ImGuiTableColumnFlags.WidthFixed, locW);
                    MsrKit.TableHeaders();

                    float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
                    for (int i = 0; i < _filteredRows.Count; i++)
                    {
                        AssignCandidateRow r = _filteredRows[i];
                        MsrUnitSnapshot u = r.Unit;
                        ImGui.PushID((int)(u.ReferenceId & 0x7FFFFFFF));
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                        bool blocked = r.IsLockedByWorkload || r.AlreadyInTarget || (_targetUnassignMode && r.IsUnassigned);
                        bool isChecked = !blocked && _selectedIds.Contains(u.ReferenceId);

                        // Col 0: Safe Checkbox
                        ImGui.TableSetColumnIndex(0);
                        if (blocked)
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, r.AlreadyInTarget ? " ·" : " ×");
                            if (ImGui.IsItemHovered())
                            {
                                string tip = r.AlreadyInTarget ? $"Already in '{_targetCluster}'."
                                           : (_targetUnassignMode && r.IsUnassigned) ? "Already unassigned."
                                           : r.LockReason;
                                MsrImGuiWidgets.SetHoverHint(tip, r.IsLockedByWorkload ? MsrHintTone.Warn : MsrHintTone.Info, r.IsLockedByWorkload ? "LOCK" : "INFO");
                            }
                        }
                        else
                        {
                            if (ImGui.Checkbox("##asschk", ref isChecked))
                            {
                                if (isChecked) _selectedIds.Add(u.ReferenceId);
                                else _selectedIds.Remove(u.ReferenceId);
                                _confirmReassign.Clear();
                            }
                        }

                        // Col 1: Type pill + Server Name (+ live Auto-Name preview when enabled)
                        ImGui.TableSetColumnIndex(1);
                        MsrHardwareVisuals.DrawUnitKindBadge(u);
                        ImGui.SameLine(0f, 6f);
                        Vector4 nameCol = blocked ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextPrimary;
                        if (_autoNamePreviewMap.TryGetValue(u.ReferenceId, out string previewNext))
                        {
                            float cellAvail = ImGui.GetContentRegionAvail().x;
                            string arrowAndNext = $" -> {previewNext}";
                            float nextW = ImGui.CalcTextSize(arrowAndNext).x;
                            float origBudget = Mathf.Max(40f, cellAvail - nextW - 4f);
                            MsrImGuiWidgets.TextEllipsis(nameCol, u.DisplayName, origBudget);
                            ImGui.SameLine(0f, 0f);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, " -> ");
                            ImGui.SameLine(0f, 0f);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, previewNext);
                        }
                        else
                        {
                            MsrImGuiWidgets.TextEllipsis(nameCol, u.DisplayName);
                        }

                        // Col 2: Rack & U/Bay (omit redundant Rack Name when locked to a single Rack)
                        ImGui.TableSetColumnIndex(2);
                        string pos = FormatUnitLocation(r.Rack, u, omitRackName: _lockRackId != 0L);
                        Vector4 rkCol = !r.Rack.IsOnline || r.Rack.IsHalted ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary;
                        MsrImGuiWidgets.TextEllipsis(rkCol, pos);

                        // Col 3: Compact Specs
                        ImGui.TableSetColumnIndex(3);
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, FormatUnitSpecsCompact(u));

                        // Col 4: Current Pool
                        ImGui.TableSetColumnIndex(4);
                        if (r.IsUnassigned)
                        {
                            MsrImGuiWidgets.Badge("UNASSIGNED", MsrImGuiStyle.StatusWarn);
                        }
                        else if (r.AlreadyInTarget)
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, r.CurrentGroup);
                        }
                        else
                        {
                            MsrGroupSnapshot curGrp = MsrConsoleContext.FindGroup(snap, r.CurrentGroup);
                            Vector4 curCol = (curGrp != null && curGrp.Role == MsrClusterRole.ResearchLab)
                                ? MsrImGuiStyle.AccentCyan
                                : MsrImGuiStyle.TextPrimary;
                            MsrImGuiWidgets.TextEllipsis(curCol, r.CurrentGroup);
                        }

                        // Col 5: Live Workload / Lock status
                        ImGui.TableSetColumnIndex(5);
                        if (r.LiveCustVms > 0)
                        {
                            MsrImGuiWidgets.Badge($"{r.LiveCustVms} VM{(r.LiveCustVms == 1 ? "" : "s")}", MsrImGuiStyle.StatusErr);
                            if (ImGui.IsItemHovered())
                                MsrImGuiWidgets.SetHoverHint(r.LockReason, MsrHintTone.Warn, "LOCK");
                        }
                        else if (r.IsLockedByWorkload)
                        {
                            MsrImGuiWidgets.Badge("SAN IN USE", MsrImGuiStyle.StatusWarn);
                            if (ImGui.IsItemHovered())
                                MsrImGuiWidgets.SetHoverHint(r.LockReason, MsrHintTone.Warn, "LOCK");
                        }
                        else if (r.LiveRdVms > 0)
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, $"R&D ({r.LiveRdVms})");
                            if (ImGui.IsItemHovered())
                                MsrImGuiWidgets.SetHoverHint("Hosting preemptible R&D Lab VM(s) — safe to reassign (Lab VMs relocate automatically).", MsrHintTone.Info, "R&D");
                        }
                        else
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Idle");
                        }

                        // Col 6: 3D Locate
                        ImGui.TableSetColumnIndex(6);
                        MsrLocateButton.DrawUnitButton("AssLoc", r.Rack, u, compactStopLabel: true);

                        ImGui.PopID();
                    }
                }
                finally
                {
                    ImGui.EndTable();
                }
            }
        }

        private bool DrawApplyFooter(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            bool isPopup,
            ref MsrTimedBanner feedback)
        {
            int selTotal = 0;
            int selUnassigned = 0;
            int selReassign = 0;
            int addCompute = 0;
            int addCpu = 0;
            int addRam = 0;
            int addGpu = 0;
            float addSanTb = 0f;
            _reassignSources.Clear();

            for (int i = 0; i < _allRows.Count; i++)
            {
                AssignCandidateRow r = _allRows[i];
                if (!_selectedIds.Contains(r.Unit.ReferenceId)) continue;
                if (r.IsLockedByWorkload || r.AlreadyInTarget) continue;
                if (_targetUnassignMode && r.IsUnassigned) continue;

                selTotal++;
                if (r.IsUnassigned) selUnassigned++;
                else
                {
                    selReassign++;
                    _reassignSources.Add(r.CurrentGroup);
                }

                if (r.Unit.IsCompute) addCompute++;
                addCpu += r.Unit.Specs.CpuCores;
                addRam += r.Unit.Specs.RamGb;
                addGpu += r.Unit.Specs.GpuCores;
                addSanTb += r.Unit.Specs.StorageTb;
            }

            bool hasValidTarget = _targetUnassignMode || !string.IsNullOrEmpty(_targetCluster);
            bool needsConfirm = selReassign > 0 || _targetUnassignMode;
            bool confirming = needsConfirm && _confirmReassign.IsPending(1) && !ctx.ViewOnly;

            // Impact summary line
            Vector4 stripeCol = selTotal == 0 ? MsrImGuiStyle.BorderSubtle
                              : needsConfirm ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.StatusOk;

            bool executed = false;
            MsrTimedBanner localFeedback = feedback;

            MsrImGuiWidgets.FramedCard(
                "AssImpactFooter",
                MsrImGuiStyle.CardBg,
                needsConfirm && selTotal > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.Border,
                stripeCol,
                3.5f,
                padR =>
                {
                    // Left: live delta + explicit warning if moving out of another cluster
                    string deltaText;
                    Vector4 deltaCol;
                    if (selTotal == 0)
                    {
                        deltaText = "Check one or more servers above to assign them safely to the selected VE Pool.";
                        deltaCol = MsrImGuiStyle.TextMuted;
                    }
                    else
                    {
                        var parts = new List<string>(4);
                        if (addCpu > 0) parts.Add($"+{addCpu} pCPU");
                        if (addRam > 0) parts.Add($"+{MsrHardwareSpecs.FormatCapacityGb(addRam)} RAM");
                        if (addGpu > 0) parts.Add($"+{addGpu} pGPU");
                        if (addSanTb > 0.01f) parts.Add($"+{MsrHardwareSpecs.FormatStorageTb(addSanTb)} SAN");
                        string capDelta = parts.Count > 0 ? string.Join(" · ", parts) : $"{selTotal} server(s)";

                        if (_targetUnassignMode)
                        {
                            deltaText = $"Will unassign {selTotal} server(s) from {FormatSourcesList()} ({capDelta.Replace("+", "-")}).";
                            deltaCol = MsrImGuiStyle.StatusWarn;
                        }
                        else if (selReassign > 0)
                        {
                            deltaText = $"Reassigning {selReassign} host(s) out of {FormatSourcesList()}" +
                                        (selUnassigned > 0 ? $" + {selUnassigned} unassigned" : string.Empty) +
                                        $" -> '{_targetCluster}' ({capDelta})";
                            deltaCol = MsrImGuiStyle.StatusWarn;
                        }
                        else
                        {
                            string haNote = string.Empty;
                            MsrGroupSnapshot tg = MsrConsoleContext.FindGroup(snap, _targetCluster);
                            if (tg != null && tg.TotalRegisteredComputeHosts < 3 && tg.TotalRegisteredComputeHosts + addCompute >= 3)
                                haNote = " · Reaches 3-node HA Quorum!";
                            deltaText = $"Adding {selTotal} unassigned server(s) to '{_targetCluster}': {capDelta}{haNote}";
                            deltaCol = MsrImGuiStyle.StatusOk;
                        }
                    }

                    // Measure action buttons on the right
                    string applyLbl;
                    MsrButtonTone applyTone;
                    if (_targetUnassignMode)
                    {
                        applyLbl = confirming ? $"Confirm Unassign ({selTotal})?##AssGo" : $"Unassign ({selTotal})##AssGo";
                        applyTone = MsrImGuiStyle.ToneDanger;
                    }
                    else if (selReassign > 0)
                    {
                        applyLbl = confirming ? $"Confirm Move ({selTotal}) -> {_targetCluster}##AssGo" : $"Move {selTotal} -> {_targetCluster}##AssGo";
                        applyTone = MsrImGuiStyle.ToneOrange;
                    }
                    else
                    {
                        applyLbl = string.IsNullOrEmpty(_targetCluster)
                            ? "Select Target Pool##AssGo"
                            : $"Assign {selTotal} -> {_targetCluster}##AssGo";
                        applyTone = MsrImGuiStyle.ToneOk;
                    }

                    float sp = ImGui.GetStyle().ItemSpacing.x;
                    float btnW = MsrImGuiWidgets.MeasureButtonWidth(applyLbl);
                    float cancelW = confirming ? MsrImGuiWidgets.MeasureButtonWidth("Cancel##AssCan") + sp : 0f;
                    float rightW = btnW + cancelW + padR + 4f;

                    MsrImGuiWidgets.TextEllipsis(deltaCol, deltaText, Mathf.Max(140f, ImGui.GetContentRegionAvail().x - rightW - 12f));

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);

                    bool canClick = selTotal > 0 && hasValidTarget;
                    if (ctx.ControlButton(applyLbl, applyTone, disabled: !canClick) && canClick)
                    {
                        if (needsConfirm && !confirming)
                        {
                            _confirmReassign.Arm(1, 7f);
                        }
                        else
                        {
                            int moved = ExecuteBatchApply(ctx, snap);
                            _selectedIds.Clear();
                            _confirmReassign.Clear();
                            if (moved > 0)
                            {
                                string msg = _targetUnassignMode
                                    ? $"Unassigned {moved} server(s)."
                                    : $"Assigned {moved} server(s) to '{_targetCluster}'.";
                                localFeedback.Show(msg, 4.5f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                                executed = true;
                            }
                        }
                    }

                    if (confirming)
                    {
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Cancel##AssCan", MsrImGuiStyle.ToneDark))
                            _confirmReassign.Clear();
                    }
                });

            feedback = localFeedback;
            return executed;
        }

        private void DrawInlineAutoNameBar(int selectedUnnamed)
        {
            if (ImGui.Checkbox("Auto-name##AssAutoNm", ref _autoNameSelected) && _autoNameSelected && selectedUnnamed == 0)
                _autoNameOverwrite = true;
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(
                    "Assign clean sequential hostnames when applying this batch (updates 3D nameplates too).",
                    MsrHintTone.Info, "COMMISSION");

            if (!_autoNameSelected) return;

            if (selectedUnnamed == 0)
                _autoNameOverwrite = true;

            ImGui.SameLine(0f, 8f);
            bool canUn = selectedUnnamed > 0;
            if (!canUn) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button($"Unnamed ({selectedUnnamed})##AssAnUn",
                    !_autoNameOverwrite && canUn ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark) && canUn)
            {
                _autoNameOverwrite = false;
            }
            if (!canUn) ImGui.EndDisabled();

            ImGui.SameLine(0f, 4f);
            if (MsrImGuiWidgets.Button($"Overwrite all ({_autoNameSelectedScratch.Count})##AssAnAll",
                    _autoNameOverwrite ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
            {
                _autoNameOverwrite = true;
            }

            ImGui.SameLine(0f, 8f);
            ImGui.Checkbox("GPU/BLG##AssAnGpu", ref _autoNameTagGpu);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(
                    "Checked: GPU 1U/2U servers become GPU-01 and G1/GPU blades become BLG-01; CPU-only stay SRV-01 / BL-01.",
                    MsrHintTone.Info, "GPU TAG");

            ImGui.SameLine(0f, 8f);
            ImGui.Checkbox("Tier##AssAnTier", ref _autoNameIncludeTier);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(
                    "Append dominant hardware tier (e.g. SRV-T3-01, GPU-T4-01, SAN-T2-01).",
                    MsrHintTone.Info, "TIER TAG");

            string cleanPrefix = MsrAutoNamingService.SanitizePrefix(_targetCluster);
            if (!string.IsNullOrEmpty(cleanPrefix))
            {
                string prefLbl = $"Prefix '{cleanPrefix}'##AssAnPref";
                float needPrefW = ImGui.CalcTextSize($"Prefix '{cleanPrefix}'").x + ImGui.GetFrameHeight() + 14f;
                if (ImGui.GetContentRegionAvail().x >= needPrefW)
                    ImGui.SameLine(0f, 8f);
                ImGui.Checkbox(prefLbl, ref _autoNameUseClusterPrefix);
            }
        }

        private int ExecuteBatchApply(MsrConsoleContext ctx, MsrNetworkSnapshot snap)
        {
            string dest = _targetUnassignMode ? string.Empty : _targetCluster;
            int count = 0;
            _autoNameApplyScratch.Clear();
            for (int i = 0; i < _allRows.Count; i++)
            {
                AssignCandidateRow r = _allRows[i];
                if (!_selectedIds.Contains(r.Unit.ReferenceId)) continue;
                if (r.IsLockedByWorkload || r.AlreadyInTarget) continue;
                if (_targetUnassignMode && r.IsUnassigned) continue;

                ctx.Motherboard.SendSetUnitGroup(r.Unit.TargetThing, dest);
                _autoNameApplyScratch.Add(r.Unit);
                count++;
            }

            if (count > 0 && !_targetUnassignMode && _autoNameSelected && _autoNameApplyScratch.Count > 0)
            {
                MsrAutoNamingService.AutoNameUnits(
                    ctx, snap, _autoNameApplyScratch,
                    customPrefix: _autoNameUseClusterPrefix ? _targetCluster : null,
                    overwriteExisting: _autoNameOverwrite,
                    tagGpuHosts: _autoNameTagGpu,
                    includeTier: _autoNameIncludeTier);
            }
            return count;
        }

        private void CollectCandidateRows(MsrNetworkSnapshot snap)
        {
            _allRows.Clear();
            if (snap == null) return;

            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                if (_lockRackId != 0L && rack.ReferenceId != _lockRackId) continue;

                for (int u = 0; u < rack.Units.Count; u++)
                {
                    MsrUnitSnapshot unit = rack.Units[u];
                    if (unit.Kind == MsrUnitKind.BladeChassis4U && unit.Blades != null)
                    {
                        if (_lockEnclosureId != 0L && unit.ReferenceId != _lockEnclosureId) continue;
                        for (int b = 0; b < unit.Blades.Length; b++)
                        {
                            MsrUnitSnapshot bl = unit.Blades[b];
                            if (bl != null)
                                AddRowForUnit(snap, rack, bl);
                        }
                        continue;
                    }

                    if (_lockEnclosureId != 0L) continue;
                    if (!unit.IsCompute && unit.Kind != MsrUnitKind.Storage2U) continue;
                    AddRowForUnit(snap, rack, unit);
                }
            }

            // Sort: Unassigned first, then Idle before Locked, then by Rack & Name
            _allRows.Sort((a, b) =>
            {
                if (a.IsUnassigned != b.IsUnassigned) return a.IsUnassigned ? -1 : 1;
                if (a.AlreadyInTarget != b.AlreadyInTarget) return a.AlreadyInTarget ? 1 : -1;
                if (a.IsLockedByWorkload != b.IsLockedByWorkload) return a.IsLockedByWorkload ? 1 : -1;
                int rc = string.Compare(a.Rack.DisplayName, b.Rack.DisplayName, StringComparison.OrdinalIgnoreCase);
                if (rc != 0) return rc;
                return string.Compare(a.Unit.DisplayName, b.Unit.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
        }

        private void AddRowForUnit(MsrNetworkSnapshot snap, MsrRackSnapshot rack, MsrUnitSnapshot unit)
        {
            string grpName = unit.GroupName ?? string.Empty;
            bool alreadyInTarget = !_targetUnassignMode &&
                                   !string.IsNullOrEmpty(_targetCluster) &&
                                   string.Equals(grpName, _targetCluster, StringComparison.OrdinalIgnoreCase);

            int liveCustVms = 0;
            int liveRdVms = 0;
            bool locked = false;
            string lockReason = string.Empty;

            if (unit.IsCompute)
            {
                liveCustVms = Math.Max(unit.HostedLiveCustVms, MsrHypervisorEngine.GetHostedLiveCustVms(unit.ReferenceId));
                List<MsrVmInstance> hvms = MsrHypervisorEngine.GetHostedVms(unit.ReferenceId);
                if (hvms != null && hvms.Count > liveCustVms)
                    liveRdVms = hvms.Count - liveCustVms;

                if (liveCustVms > 0)
                {
                    locked = true;
                    lockReason = $"Hosting {liveCustVms} active Customer VM(s) — drain this host in MSR-VE -> Nodes or evacuate contracts before moving.";
                }
            }
            else if (unit.Kind == MsrUnitKind.Storage2U && !string.IsNullOrEmpty(grpName))
            {
                bool hasAllocatedVolumes = unit.ArrayAllocatedTb > 0.01f || unit.ArrayHostedVolumeCount > 0 ||
                                           MsrHypervisorEngine.HasStorageAllocatedVolumes(unit.ReferenceId);
                if (hasAllocatedVolumes)
                {
                    locked = true;
                    lockReason = unit.ArrayHostedVolumeCount > 0
                        ? $"Hosting {unit.ArrayHostedVolumeCount} SAN volume(s) — evacuate in MSR-VE -> Storage before reassigning."
                        : $"Hosting allocated SAN storage ({MsrHardwareSpecs.FormatStorageTb(unit.ArrayAllocatedTb)}) — evacuate first.";
                }
                else
                {
                    MsrGroupSnapshot curGrp = MsrConsoleContext.FindGroup(snap, grpName);
                    if (curGrp != null && curGrp.OnlineStorageCount <= 1)
                    {
                        MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grpName);
                        if (alloc.ActiveContractCount > 0 || alloc.RdStorageTb > 0.05f)
                        {
                            locked = true;
                            lockReason = $"Sole active SAN backing live data in '{grpName}' — assign a replacement 2U Storage server first.";
                        }
                    }
                }
            }

            _allRows.Add(new AssignCandidateRow(rack, unit, grpName, alreadyInTarget, liveCustVms, liveRdVms, locked, lockReason));
        }

        private void PruneStaleSelections()
        {
            if (_selectedIds.Count == 0) return;
            var present = new HashSet<long>();
            for (int i = 0; i < _allRows.Count; i++)
            {
                AssignCandidateRow r = _allRows[i];
                if (!r.IsLockedByWorkload && !r.AlreadyInTarget)
                    present.Add(r.Unit.ReferenceId);
            }
            _selectedIds.IntersectWith(present);
        }

        private void BuildFilteredRows()
        {
            _filteredRows.Clear();
            string q = string.IsNullOrWhiteSpace(_search) ? null : _search.Trim();

            for (int i = 0; i < _allRows.Count; i++)
            {
                AssignCandidateRow r = _allRows[i];
                if (_statusFilter == MsrAssignStatusFilter.Unassigned && !r.IsUnassigned) continue;
                if (_typeFilter == MsrAssignTypeFilter.Compute && !r.Unit.IsCompute) continue;
                if (_typeFilter == MsrAssignTypeFilter.Storage && r.Unit.Kind != MsrUnitKind.Storage2U) continue;
                if (_filterRackId != 0L && r.Rack.ReferenceId != _filterRackId) continue;

                if (q != null)
                {
                    bool hit = (r.Unit.DisplayName != null && r.Unit.DisplayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (r.Rack.DisplayName != null && r.Rack.DisplayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (!string.IsNullOrEmpty(r.CurrentGroup) && r.CurrentGroup.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               FormatUnitSpecsCompact(r.Unit).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) continue;
                }

                _filteredRows.Add(r);
            }
        }

        private static int CountUnassignedOnSnapshot(MsrNetworkSnapshot snap, MsrAssignTypeFilter typeFilter, long rackId, long encId)
        {
            if (snap == null) return 0;
            int count = 0;
            for (int i = 0; i < snap.UnassignedGroup.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = snap.UnassignedGroup.Members[i];
                if (rackId != 0L && m.Rack.ReferenceId != rackId) continue;
                if (encId != 0L && (m.Unit.ParentEnclosure == null || m.Unit.ParentEnclosure.ReferenceId != encId)) continue;
                if (typeFilter == MsrAssignTypeFilter.Compute && !m.Unit.IsCompute) continue;
                if (typeFilter == MsrAssignTypeFilter.Storage && m.Unit.Kind != MsrUnitKind.Storage2U) continue;
                count++;
            }
            return count;
        }

        private string FormatSourcesList()
        {
            if (_reassignSources.Count == 0) return "another pool";
            var list = new List<string>(_reassignSources);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            if (list.Count == 1) return $"'{list[0]}'";
            if (list.Count == 2) return $"'{list[0]}' & '{list[1]}'";
            return $"'{list[0]}' + {list.Count - 1} other pools";
        }

        private static string FormatClusterOption(MsrNetworkSnapshot snap, string name)
        {
            MsrGroupSnapshot g = MsrConsoleContext.FindGroup(snap, name);
            if (g == null) return name ?? string.Empty;
            string roleTag = g.Role == MsrClusterRole.ResearchLab ? "R&D Lab" : (g.HasQuorum ? $"{g.OnlineComputeCount} HA" : $"{g.ComputeCount}C/{g.StorageCount}S");
            return $"{g.GroupName}  ({roleTag})";
        }

        private static string FormatUnitLocation(MsrRackSnapshot rack, MsrUnitSnapshot u, bool omitRackName = false)
        {
            string slot = MsrConsoleFormatters.FormatUnitURange(u, "-");
            return omitRackName ? slot : $"{rack.DisplayName} · {slot}";
        }

        private static string FormatUnitSpecsCompact(MsrUnitSnapshot u)
        {
            if (u.Kind == MsrUnitKind.Storage2U)
                return $"{MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)} · {u.Specs.StorageThroughputGbps:F0} GB/s ({u.SsdCount}/8 SSD)";
            string gpu = u.Specs.GpuCores > 0 ? $" · {u.Specs.GpuCores}g/{u.Specs.GpuVramGb}G" : string.Empty;
            return $"{u.Specs.CpuCores}C · {MsrHardwareSpecs.FormatCapacityGb(u.Specs.RamGb)}{gpu}";
        }
    }
}
