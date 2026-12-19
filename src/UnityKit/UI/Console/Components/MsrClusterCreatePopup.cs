using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Guided 3-step floating modal (<see cref="IMsrPopupWindow"/>) for creating a new MSR-VE Cluster:
    ///   1. Identity &amp; Role (Cluster Name, UI Accent Color, Production vs R&amp;D Lab)
    ///   2. Policies &amp; Density (HA Quorum, Auto-DRS, vCPU Overcommit, Packing, SAN Thin via <see cref="MsrClusterPolicyEditor"/>)
    ///   3. Initial Hardware (Optional — pick unassigned Compute/Blade/Storage hosts with optional Auto-Name; never blocks creation when empty!)
    /// </summary>
    internal sealed class MsrClusterCreatePopup : IMsrPopupWindow
    {
        private bool _isOpen;
        private int _focusVersion;
        private long _targetScopeId;
        private int _step; // 0 = Identity, 1 = Policies, 2 = Hardware (Optional)

        private string _nameInput = string.Empty;
        private MsrClusterPolicyDraft _draft;
        private bool _autoNameSelected;
        private bool _autoNameOverwrite;
        private bool _autoNameUseClusterPrefix;
        private bool _autoNameTagGpu = true;
        private bool _autoNameIncludeTier;
        private readonly HashSet<long> _selectedUnitIds = new HashSet<long>();
        private readonly List<(MsrRackSnapshot rack, List<MsrUnitSnapshot> units)> _unassignedByRack =
            new List<(MsrRackSnapshot, List<MsrUnitSnapshot>)>(8);
        private readonly List<MsrUnitSnapshot> _selectedUnitsScratch = new List<MsrUnitSnapshot>(16);
        private readonly Dictionary<long, string> _autoNamePreviewMap = new Dictionary<long, string>(16);
        private readonly HashSet<long> _autoNameExcludeScratch = new HashSet<long>();
        private MsrTimedBanner _feedback;

        public string WindowId => "MsrClusterCreatePopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Close()
        {
            _isOpen = false;
            _selectedUnitIds.Clear();
            _feedback.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            Close();
            return true;
        }

        public void Open(MsrNetworkSnapshot snap, int initialStep = 0)
        {
            if (snap == null) return;
            _targetScopeId = snap.ScopeId;
            _step = Mathf.Clamp(initialStep, 0, 2);
            _nameInput = MsrServerGroups.SuggestNextClusterName(snap);
            _draft = MsrClusterPolicyDraft.CreateDefault(MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs));
            _autoNameSelected = false;
            _autoNameOverwrite = false;
            _autoNameUseClusterPrefix = false;
            _autoNameTagGpu = true;
            _autoNameIncludeTier = false;
            _selectedUnitIds.Clear();
            _feedback.Clear();
            _isOpen = true;
            _focusVersion++;
        }

        internal void PreviewSelectAllWithAutoName(MsrNetworkSnapshot snap, bool useClusterPrefix = true)
        {
            if (snap == null) return;
            CollectUnassignedByRack(snap, out _);
            _selectedUnitIds.Clear();
            for (int r = 0; r < _unassignedByRack.Count; r++)
            {
                List<MsrUnitSnapshot> units = _unassignedByRack[r].units;
                for (int u = 0; u < units.Count; u++)
                    _selectedUnitIds.Add(units[u].ReferenceId);
            }
            if (_selectedUnitIds.Count > 0)
            {
                _autoNameSelected = true;
                _autoNameOverwrite = true;
                _autoNameTagGpu = true;
                _autoNameUseClusterPrefix = useClusterPrefix;
            }
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null) return;
            MsrNetworkSnapshot snap = ctx.GetSiteSnapshot(_targetScopeId, allowPaused: true) ?? ctx.Snapshot;
            if (snap == null) { Close(); return; }

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1100f, 720f, sw * 0.90f);
            float h = Mathf.Clamp(600f, 460f, sh * 0.84f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(680f, 460f), new Vector2(sw * 0.94f, sh * 0.92f));

            bool keepOpen = _isOpen;
            string siteLabel = MsrVeExplorerTreeView.FormatSiteDisplayName(snap, "Local Site");
            string title = $"Create New Cluster — {siteLabel}###MsrClusterCreatePopup";
            bool expanded = ImGui.Begin(title, ref keepOpen, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse);
            try
            {
                if (!keepOpen)
                {
                    Close();
                    return;
                }
                if (!expanded) return;

                MsrImGuiWidgets.BeginConsoleFrameHints();
                DrawBody(ctx, snap);
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawBody(MsrConsoleContext ctx, MsrNetworkSnapshot snap)
        {
            CollectUnassignedByRack(snap, out int totalUnassigned);

            string cleanName = MsrServerGroups.SanitizeGroupName(_nameInput);
            bool nameEmpty = string.IsNullOrEmpty(cleanName);
            bool nameDuplicate = !nameEmpty && MsrConsoleContext.FindGroup(snap, cleanName) != null;
            bool nameValid = !nameEmpty && !nameDuplicate;

            // Prune stale selections if hardware was removed/assigned elsewhere while open
            _selectedUnitsScratch.Clear();
            int selectedCompute = 0, selectedStorage = 0, selectedUnnamed = 0;
            for (int r = 0; r < _unassignedByRack.Count; r++)
            {
                List<MsrUnitSnapshot> units = _unassignedByRack[r].units;
                for (int u = 0; u < units.Count; u++)
                {
                    MsrUnitSnapshot unit = units[u];
                    if (!_selectedUnitIds.Contains(unit.ReferenceId)) continue;
                    _selectedUnitsScratch.Add(unit);
                    if (unit.IsCompute) selectedCompute++;
                    else selectedStorage++;
                    if (MsrAutoNamingService.IsUnnamed(unit)) selectedUnnamed++;
                }
            }

            // 1. Top 3-Step Clickable Stepper Header
            DrawStepperHeader(nameValid, totalUnassigned, _selectedUnitsScratch.Count);
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            _feedback.Draw();
            if (_feedback.IsActive) ImGui.Spacing();

            // 2. Main Step Content Area (reserving fixed height for bottom footer bar)
            float footerH = ImGui.GetFrameHeight() + 18f;
            float bodyH = Mathf.Max(180f, ImGui.GetContentRegionAvail().y - footerH);
            if (ImGui.BeginChild("##CreateClstBody", new Vector2(0f, bodyH), false))
            {
                if (_step == 0)
                    DrawStep1Identity(snap, cleanName, nameEmpty, nameDuplicate);
                else if (_step == 1)
                    DrawStep2Policies(ctx);
                else
                    DrawStep3Hardware(ctx, snap, cleanName, totalUnassigned, selectedUnnamed);
            }
            ImGui.EndChild();

            ImGui.Separator();
            ImGui.Spacing();

            // 3. Docked Footer Bar (Live Draft Summary + Back / Next / Create Cluster)
            DrawFooterBar(ctx, snap, cleanName, nameValid, selectedCompute, selectedStorage);
        }

        private void DrawStepperHeader(bool nameValid, int totalUnassigned, int selectedCount)
        {
            string[] titles =
            {
                "1. Identity & Role",
                "2. Policies & Density",
                selectedCount > 0
                    ? $"3. Hardware ({selectedCount} selected)"
                    : (totalUnassigned > 0 ? $"3. Hardware ({totalUnassigned} free)" : "3. Hardware (Optional)")
            };

            float availW = ImGui.GetContentRegionAvail().x;
            const float gap = 8f;
            float pillW = Mathf.Floor((availW - gap * 2f) / 3f);
            float pillH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) ImGui.SameLine(0f, gap);
                Vector2 pos = ImGui.GetCursorScreenPos();
                Vector2 max = pos + new Vector2(pillW, pillH);

                bool isCur = _step == i;
                bool isDone = i < _step && (i > 0 || nameValid);
                bool canClick = i == 0 || nameValid;

                if (!canClick) ImGui.BeginDisabled(true);
                ImGui.PushID(i);
                bool clicked = ImGui.InvisibleButton("##StepPill", new Vector2(pillW, pillH));
                bool hovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
                ImGui.PopID();
                if (!canClick) ImGui.EndDisabled();

                Vector4 accent = isCur ? MsrImGuiStyle.AccentOrange
                               : isDone ? MsrImGuiStyle.StatusOk
                               : MsrImGuiStyle.TextMuted;
                Vector4 bg = isCur ? MsrImGuiStyle.CardSelectedBg
                           : (hovered && canClick) ? MsrImGuiStyle.CardHoverBg
                           : MsrImGuiStyle.ChildBg;
                uint bdrU32 = isCur ? MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentOrange)
                            : isDone ? MsrImGuiStyle.WithAlpha(MsrImGuiStyle.StatusOk, 0.55f)
                            : MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle);

                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(bg), 4f);
                dl.AddRect(pos, max, bdrU32, 4f, isCur ? 1.6f : 1f);
                if (isCur || isDone)
                    dl.AddRectFilled(pos + new Vector2(1f, 4f), new Vector2(pos.x + 4f, max.y - 4f), MsrImGuiStyle.ToU32(accent), 2f);

                float ty = pos.y + Mathf.Floor((pillH - MsrImGuiWidgets.LineHeight) * 0.5f);
                Vector4 txtCol = isCur ? MsrImGuiStyle.TextPrimary
                               : isDone ? MsrImGuiStyle.StatusOk
                               : MsrImGuiStyle.TextSecondary;
                dl.AddText(new Vector2(pos.x + 12f, ty), MsrImGuiStyle.ToU32(txtCol),
                    MsrImGuiWidgets.TruncateToWidth(titles[i], Mathf.Max(60f, pillW - 20f)));

                if (canClick && clicked)
                    _step = i;
            }
        }

        private void DrawStep1Identity(MsrNetworkSnapshot snap, string cleanName, bool nameEmpty, bool nameDuplicate)
        {
            Vector4 previewAccent = MsrPaintColors.IsValid(_draft.ColorIndex)
                ? MsrPaintColors.GetReadableAccent(_draft.ColorIndex)
                : (_draft.Role == MsrClusterRole.ResearchLab ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.AccentOrange);

            MsrImGuiWidgets.FramedCard(
                "CreateClstStep1Card",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                previewAccent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);

                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "CLUSTER NAME");
                    float inputW = Mathf.Min(360f, availW * 0.50f);
                    MsrImGuiWidgets.InputTextWithPlaceholder(
                        "##CreateClstNameIn",
                        ref _nameInput,
                        MsrServerGroups.MaxGroupNameLength,
                        MsrServerGroups.SuggestNextClusterName(snap),
                        inputW);

                    ImGui.SameLine(0f, 12f);
                    if (nameEmpty)
                    {
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "Enter a cluster name (1–24 chars).");
                    }
                    else if (nameDuplicate)
                    {
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"Cluster '{cleanName}' already exists on this site.");
                    }
                    else
                    {
                        // Crisp live badge preview showing exact cluster name + UI color + role
                        if (MsrPaintColors.IsValid(_draft.ColorIndex))
                        {
                            MsrPaintColors.DrawInlinePaintChipOnly(_draft.ColorIndex, "Cluster UI Color");
                            ImGui.SameLine(0f, 6f);
                        }
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(previewAccent, cleanName);
                        ImGui.SameLine(0f, 8f);
                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        MsrKit.Tag(_draft.Role == MsrClusterRole.ResearchLab ? "R&D LAB" : "PRODUCTION",
                            _draft.Role == MsrClusterRole.ResearchLab ? MsrTone.Info : MsrTone.Neutral);
                    }

                    ImGui.Spacing();
                    ImGui.Spacing();

                    // Inline 16-Color UI Swatch Strip
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                        MsrPaintColors.IsValid(_draft.ColorIndex)
                            ? $"CLUSTER UI COLOR  ·  {MsrPaintColors.GetDisplayName(_draft.ColorIndex)} (UI accent only — does not paint 3D hardware)"
                            : "CLUSTER UI COLOR  ·  Default (Auto) · Optional UI accent matching your painted racks");
                    if (MsrClusterPolicyEditor.DrawInlineColorStrip("wiz_col", _draft.ColorIndex, readOnly: false, out int pickedCol))
                        _draft.ColorIndex = pickedCol;

                    ImGui.Spacing();
                    ImGui.Spacing();

                    // Side-by-side Production vs R&D Lab Role Cards
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "CLUSTER ROLE");
                    if (MsrClusterPolicyEditor.DrawRoleCards(
                            "wiz_role",
                            _draft.Role,
                            rdLocked: false,
                            blockingContracts: 0,
                            readOnly: false,
                            availW,
                            out MsrClusterRole nextRole))
                    {
                        _draft.Role = nextRole;
                    }
                },
                topPaintColorIndex: _draft.ColorIndex);
        }

        private void DrawStep2Policies(MsrConsoleContext ctx)
        {
            bool drsUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.AutoDrs);

            MsrImGuiWidgets.FramedCard(
                "CreateClstStep2Card",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                MsrImGuiStyle.UnitCompute,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);

                    float preRecW = MsrImGuiWidgets.MeasureButtonWidth("Recommended");
                    float preDedW = MsrImGuiWidgets.MeasureButtonWidth("1:1 Dedicated");
                    float preDnsW = MsrImGuiWidgets.MeasureButtonWidth("High-Density");
                    float preW = preRecW + preDedW + preDnsW + 12f;

                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.UnitCompute, "CLUSTER POLICIES & DENSITY", Mathf.Max(120f, availW - preW - 12f));
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(preW + padR, minGap: 8f);
                    if (MsrImGuiWidgets.Button("Recommended##WizPreRec", MsrImGuiStyle.ToneDark))
                        _draft.ApplyRecommended(drsUnlocked);
                    ImGui.SameLine(0f, 4f);
                    if (MsrImGuiWidgets.Button("1:1 Dedicated##WizPreDed", MsrImGuiStyle.ToneDark))
                        _draft.ApplyDedicated(drsUnlocked);
                    ImGui.SameLine(0f, 4f);
                    if (MsrImGuiWidgets.Button("High-Density##WizPreDns", MsrImGuiStyle.ToneDark))
                        _draft.ApplyHighDensity(drsUnlocked);

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    MsrClusterPolicyEditor.DrawPolicyRows(
                        "wiz_pol",
                        ref _draft,
                        readOnly: false,
                        drsUnlocked,
                        availW,
                        haHintOverride: "Auto 3-Node Quorum activates automatically once >= 3 Compute hosts are assigned.",
                        onJumpResearchAutoDrs: null,
                        dedicatedMaxOvercommit: 0);
                });
        }

        private void DrawStep3Hardware(MsrConsoleContext ctx, MsrNetworkSnapshot snap, string cleanName, int totalUnassigned, int selectedUnnamed)
        {
            if (totalUnassigned == 0)
            {
                MsrKit.Callout(
                    "WizNoHwCallout",
                    MsrTone.Info,
                    "No unassigned hardware available on this site",
                    "All mounted Compute & Storage servers are already assigned (or no racks are populated yet). You can still create this cluster empty right now and assign servers anytime later via '+ Assign Hardware'.");
                return;
            }

            // Quick selection toolbar
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                $"UNASSIGNED HARDWARE ({_selectedUnitsScratch.Count}/{totalUnassigned} SELECTED · OPTIONAL)");

            float selAllW = MsrImGuiWidgets.MeasureButtonWidth($"Select All ({totalUnassigned})");
            float clrW = MsrImGuiWidgets.MeasureButtonWidth("Clear");
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(selAllW + clrW + 8f, minGap: 8f);
            if (MsrImGuiWidgets.Button($"Select All ({totalUnassigned})##WizSelAll", MsrImGuiStyle.ToneDark))
            {
                for (int r = 0; r < _unassignedByRack.Count; r++)
                {
                    List<MsrUnitSnapshot> units = _unassignedByRack[r].units;
                    for (int u = 0; u < units.Count; u++)
                        _selectedUnitIds.Add(units[u].ReferenceId);
                }
            }
            ImGui.SameLine(0f, 6f);
            if (MsrImGuiWidgets.Button("Clear##WizSelClr", MsrImGuiStyle.ToneDark))
                _selectedUnitIds.Clear();

            // Optional opt-in Auto-Name bar when any server is checked (supports Unnamed only / Overwrite all + GPU tags + Prefix)
            _autoNamePreviewMap.Clear();
            string cleanPrefix = MsrAutoNamingService.SanitizePrefix(cleanName);
            if (_selectedUnitsScratch.Count > 0)
            {
                if (ImGui.Checkbox("Auto-name##WizAutoNm", ref _autoNameSelected) && _autoNameSelected && selectedUnnamed == 0)
                    _autoNameOverwrite = true;
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint(
                        "Assign clean sequential hostnames when creating this cluster (updates 3D nameplates too).",
                        MsrHintTone.Info, "COMMISSION");

                if (_autoNameSelected)
                {
                    if (selectedUnnamed == 0)
                        _autoNameOverwrite = true;

                    ImGui.SameLine(0f, 8f);
                    bool canUn = selectedUnnamed > 0;
                    if (!canUn) ImGui.BeginDisabled(true);
                    if (MsrImGuiWidgets.Button($"Unnamed ({selectedUnnamed})##WizAnUn",
                            !_autoNameOverwrite && canUn ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark) && canUn)
                    {
                        _autoNameOverwrite = false;
                    }
                    if (!canUn) ImGui.EndDisabled();

                    ImGui.SameLine(0f, 4f);
                    if (MsrImGuiWidgets.Button($"Overwrite all ({_selectedUnitsScratch.Count})##WizAnAll",
                            _autoNameOverwrite ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    {
                        _autoNameOverwrite = true;
                    }

                    ImGui.SameLine(0f, 8f);
                    ImGui.Checkbox("GPU/BLG##WizAnGpu", ref _autoNameTagGpu);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(
                            "Checked: GPU 1U/2U servers become GPU-01 and G1/GPU blades become BLG-01; CPU-only stay SRV-01 / BL-01.",
                            MsrHintTone.Info, "GPU TAG");

                    ImGui.SameLine(0f, 8f);
                    ImGui.Checkbox("Tier##WizAnTier", ref _autoNameIncludeTier);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(
                            "Append dominant hardware tier (e.g. SRV-T3-01, GPU-T4-01, SAN-T2-01).",
                            MsrHintTone.Info, "TIER TAG");

                    if (!string.IsNullOrEmpty(cleanPrefix))
                    {
                        string prefLbl = $"Prefix '{cleanPrefix}'##WizAnPref";
                        float needPrefW = ImGui.CalcTextSize($"Prefix '{cleanPrefix}'").x + ImGui.GetFrameHeight() + 14f;
                        if (ImGui.GetContentRegionAvail().x >= needPrefW)
                            ImGui.SameLine(0f, 8f);
                        ImGui.Checkbox(prefLbl, ref _autoNameUseClusterPrefix);
                    }

                    // Build live inline rename preview for each affected selected unit
                    _autoNameExcludeScratch.Clear();
                    for (int i = 0; i < _selectedUnitsScratch.Count; i++)
                    {
                        MsrUnitSnapshot u = _selectedUnitsScratch[i];
                        if (_autoNameOverwrite || MsrAutoNamingService.IsUnnamed(u))
                            _autoNameExcludeScratch.Add(u.ReferenceId);
                    }
                    HashSet<string> used = MsrAutoNamingService.BuildExistingNameSet(ctx, snap, _autoNameExcludeScratch);
                    string prefArg = _autoNameUseClusterPrefix ? cleanPrefix : null;
                    for (int i = 0; i < _selectedUnitsScratch.Count; i++)
                    {
                        MsrUnitSnapshot u = _selectedUnitsScratch[i];
                        if (_autoNameOverwrite || MsrAutoNamingService.IsUnnamed(u))
                            _autoNamePreviewMap[u.ReferenceId] = MsrAutoNamingService.SuggestNextName(used, u, prefArg, _autoNameTagGpu, _autoNameIncludeTier);
                    }
                }
            }

            ImGui.Spacing();

            // Grouped unassigned hardware list by Rack
            if (ImGui.BeginChild("##WizHwList", Vector2.zero, true))
            {
                for (int r = 0; r < _unassignedByRack.Count; r++)
                {
                    MsrRackSnapshot rack = _unassignedByRack[r].rack;
                    List<MsrUnitSnapshot> units = _unassignedByRack[r].units;

                    // Rack Header with Select Rack toggle
                    int rackSelCnt = 0;
                    for (int u = 0; u < units.Count; u++)
                        if (_selectedUnitIds.Contains(units[u].ReferenceId)) rackSelCnt++;

                    if (MsrPaintColors.IsCustomPainted(rack.PaintColorIndex))
                    {
                        MsrPaintColors.DrawInlinePaintChipOnly(rack.PaintColorIndex, "Rack Paint");
                        ImGui.SameLine(0f, 6f);
                    }
                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"{rack.DisplayName}");
                    ImGui.SameLine(0f, 8f);
                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"{rackSelCnt}/{units.Count} selected");

                    bool allRackSel = rackSelCnt == units.Count;
                    string rBtnLbl = allRackSel ? $"Deselect Rack##WizRk_{r}" : $"Select Rack##WizRk_{r}";
                    float rBtnW = MsrImGuiWidgets.MeasureButtonWidth(rBtnLbl);
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rBtnW + 4f, minGap: 8f);
                    if (MsrImGuiWidgets.Button(rBtnLbl, MsrImGuiStyle.ToneDark))
                    {
                        for (int u = 0; u < units.Count; u++)
                        {
                            if (allRackSel) _selectedUnitIds.Remove(units[u].ReferenceId);
                            else _selectedUnitIds.Add(units[u].ReferenceId);
                        }
                    }

                    for (int u = 0; u < units.Count; u++)
                    {
                        MsrUnitSnapshot unit = units[u];
                        bool isChecked = _selectedUnitIds.Contains(unit.ReferenceId);
                        ImGui.PushID((int)(unit.ReferenceId & 0x7FFFFFFF));

                        if (ImGui.Checkbox("##WizUnitChk", ref isChecked))
                        {
                            if (isChecked) _selectedUnitIds.Add(unit.ReferenceId);
                            else _selectedUnitIds.Remove(unit.ReferenceId);
                        }

                        ImGui.SameLine(0f, 8f);
                        if (MsrPaintColors.IsCustomPainted(unit.PaintColorIndex))
                        {
                            MsrPaintColors.DrawInlinePaintChipOnly(unit.PaintColorIndex, "Unit Paint");
                            ImGui.SameLine(0f, 6f);
                        }

                        Vector4 uCol = unit.Kind == MsrUnitKind.BladeCompute
                            ? MsrImGuiStyle.GetBladeKindVec(unit.BladeKind)
                            : MsrImGuiStyle.GetUnitVec(unit.Kind);
                        string locTag = MsrConsoleFormatters.FormatUnitURange(unit);
                        string kindTag = unit.Kind == MsrUnitKind.Storage2U ? "STORAGE"
                                       : unit.Kind == MsrUnitKind.BladeCompute ? MsrConsoleFormatters.FormatBladeTypeCode(unit.BladeKind)
                                       : unit.Kind == MsrUnitKind.Compute1U ? "1U COMP" : "2U COMP";
                        string specTxt = unit.Kind == MsrUnitKind.Storage2U
                            ? $"{MsrHardwareSpecs.FormatStorageTb(unit.Specs.StorageTb)} · {unit.Specs.StorageThroughputGbps:F0} GB/s"
                            : (unit.Specs.GpuCores > 0
                                ? $"{unit.Specs.CpuCores}c · {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)} · {unit.Specs.GpuCores}pGPU"
                                : $"{unit.Specs.CpuCores}c · {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)}");

                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        MsrKit.Tag(kindTag, uCol);
                        ImGui.SameLine(0f, 6f);
                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        MsrKit.Tag(locTag, MsrTone.Neutral);
                        ImGui.SameLine(0f, 8f);
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(isChecked ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary, unit.DisplayName);

                        if (_autoNamePreviewMap.TryGetValue(unit.ReferenceId, out string previewNext))
                        {
                            ImGui.SameLine(0f, 6f);
                            MsrKit.CellAlignText();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "->");
                            ImGui.SameLine(0f, 6f);
                            MsrKit.CellAlignText();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, previewNext);
                        }

                        float specW = ImGui.CalcTextSize(specTxt).x + 8f;
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(specW, minGap: 8f);
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, specTxt);

                        ImGui.PopID();
                    }

                    if (r + 1 < _unassignedByRack.Count)
                    {
                        ImGui.Spacing();
                        ImGui.Separator();
                        ImGui.Spacing();
                    }
                }
            }
            ImGui.EndChild();
        }

        private void DrawFooterBar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            string cleanName,
            bool nameValid,
            int selectedCompute,
            int selectedStorage)
        {
            string roleStr = _draft.Role == MsrClusterRole.ResearchLab ? "R&D Lab" : "Production";
            string hwStr = (selectedCompute + selectedStorage) > 0
                ? $"{selectedCompute}C · {selectedStorage}S"
                : "Empty (add later)";
            string summary = nameValid
                ? $"{cleanName} · {roleStr} · {_draft.OvercommitRatio}:1 · {hwStr}"
                : "Enter a unique cluster name to continue";

            string createLbl = (_step == 2 && selectedCompute + selectedStorage == 0)
                ? "Create Empty Cluster##WizCreateBtn"
                : "Create Cluster##WizCreateBtn";

            float cancelW = MsrImGuiWidgets.MeasureButtonWidth("Cancel");
            float backW = _step > 0 ? (MsrImGuiWidgets.MeasureButtonWidth("<- Back") + 6f) : 0f;
            float nextW = _step < 2 ? (MsrImGuiWidgets.MeasureButtonWidth("Next ->") + 6f) : 0f;
            float createW = MsrImGuiWidgets.MeasureButtonWidth(createLbl) + 4f;
            float btnsW = cancelW + backW + nextW + createW + 18f;

            float availW = ImGui.GetContentRegionAvail().x;
            MsrKit.CellAlignText();
            MsrImGuiWidgets.TextEllipsis(nameValid ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.StatusWarn,
                summary, Mathf.Max(80f, availW - btnsW - 12f));

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(btnsW, minGap: 8f);

            if (MsrImGuiWidgets.Button("Cancel##WizCancel", MsrImGuiStyle.ToneDark))
            {
                Close();
                return;
            }
            if (_step > 0)
            {
                ImGui.SameLine(0f, 6f);
                if (MsrImGuiWidgets.Button("<- Back##WizBack", MsrImGuiStyle.ToneDark))
                    _step--;
            }
            if (_step < 2)
            {
                ImGui.SameLine(0f, 6f);
                if (!nameValid) ImGui.BeginDisabled(true);
                if (MsrImGuiWidgets.Button("Next ->##WizNext", MsrImGuiStyle.TonePrimary) && nameValid)
                    _step++;
                if (!nameValid) ImGui.EndDisabled();
            }

            ImGui.SameLine(0f, 8f);
            bool canCreate = nameValid && !ctx.ViewOnly;
            if (!canCreate) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button(createLbl, MsrImGuiStyle.ToneOk) && canCreate)
            {
                CommitCreate(ctx, snap, cleanName);
            }
            if (!canCreate) ImGui.EndDisabled();
        }

        private void CommitCreate(MsrConsoleContext ctx, MsrNetworkSnapshot snap, string cleanName)
        {
            MsrRack12U anchorRack = ctx.GetAnchorRackForSnapshot(snap);

            if (ctx.Motherboard == null)
            {
                // Offline UiPreview interactive mode
                MsrHypervisorEngine.SetClusterColorIndex(snap.ScopeId, cleanName, _draft.ColorIndex);
                MsrHypervisorEngine.SetClusterHaPolicy(snap.ScopeId, cleanName, _draft.HaPolicy);
                MsrHypervisorEngine.SetClusterDrsMode(snap.ScopeId, cleanName, _draft.DrsMode);
                MsrHypervisorEngine.SetGroupOvercommitRatio(snap.ScopeId, cleanName, _draft.OvercommitRatio);
                MsrHypervisorEngine.SetGroupPlacementPolicy(snap.ScopeId, cleanName, _draft.PlacementPolicy);
                MsrHypervisorEngine.SetGroupSanThinRatio(snap.ScopeId, cleanName, _draft.SanThinRatio);
                MsrHypervisorEngine.SetClusterRole(snap.ScopeId, cleanName, _draft.Role, out _);

                var createdGrp = new MsrGroupSnapshot
                {
                    GroupName = cleanName,
                    ClusterColorIndex = _draft.ColorIndex,
                    Role = _draft.Role,
                    HaPolicy = _draft.HaPolicy,
                    DrsMode = _draft.DrsMode
                };
                for (int i = 0; i < _selectedUnitsScratch.Count; i++)
                    _selectedUnitsScratch[i].GroupName = cleanName;
                if (_autoNameSelected && _selectedUnitsScratch.Count > 0)
                    MsrAutoNamingService.AutoNameUnits(
                        ctx, snap, _selectedUnitsScratch,
                        customPrefix: _autoNameUseClusterPrefix ? cleanName : null,
                        overwriteExisting: _autoNameOverwrite,
                        tagGpuHosts: _autoNameTagGpu,
                        includeTier: _autoNameIncludeTier);
                if (MsrConsoleContext.FindGroup(snap, cleanName) == null)
                    snap.Groups.Add(createdGrp);
                ctx.OpenCluster(cleanName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
                Close();
                return;
            }

            if (ctx.GuardPreviewMutation($"Create Cluster '{cleanName}'"))
                return;

            ctx.Motherboard.SendCreateClusterConfigured(
                anchorRack,
                cleanName,
                _draft.ColorIndex,
                _draft.Role,
                _draft.HaPolicy,
                _draft.DrsMode,
                _draft.OvercommitRatio,
                _draft.PlacementPolicy,
                _draft.SanThinRatio);

            for (int i = 0; i < _selectedUnitsScratch.Count; i++)
            {
                MsrUnitSnapshot u = _selectedUnitsScratch[i];
                if (u?.TargetThing != null)
                    ctx.Motherboard.SendSetUnitGroup(u.TargetThing, cleanName);
            }

            if (_autoNameSelected && _selectedUnitsScratch.Count > 0)
                MsrAutoNamingService.AutoNameUnits(
                    ctx, snap, _selectedUnitsScratch,
                    customPrefix: _autoNameUseClusterPrefix ? cleanName : null,
                    overwriteExisting: _autoNameOverwrite,
                    tagGpuHosts: _autoNameTagGpu,
                    includeTier: _autoNameIncludeTier);

            if (snap.ScopeId == ctx.Snapshot.ScopeId)
                ctx.SelectGroupOptimistic(cleanName);
            ctx.OpenCluster(cleanName, MsrVeNodeKind.ClusterRoot, snap.ScopeId);
            ctx.RequestRefresh();
            Close();
        }

        private void CollectUnassignedByRack(MsrNetworkSnapshot snap, out int totalCount)
        {
            _unassignedByRack.Clear();
            totalCount = 0;
            if (snap == null) return;

            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                List<MsrUnitSnapshot> list = null;
                for (int u = 0; u < rack.Units.Count; u++)
                {
                    MsrUnitSnapshot unit = rack.Units[u];
                    if (unit.Kind == MsrUnitKind.BladeChassis4U && unit.Blades != null)
                    {
                        for (int b = 0; b < unit.Blades.Length; b++)
                        {
                            MsrUnitSnapshot blade = unit.Blades[b];
                            if (blade == null || !string.IsNullOrEmpty(blade.GroupName)) continue;
                            if (list == null) list = new List<MsrUnitSnapshot>(4);
                            list.Add(blade);
                            totalCount++;
                        }
                        continue;
                    }
                    if (!unit.IsCompute && unit.Kind != MsrUnitKind.Storage2U) continue;
                    if (!string.IsNullOrEmpty(unit.GroupName)) continue;
                    if (list == null) list = new List<MsrUnitSnapshot>(4);
                    list.Add(unit);
                    totalCount++;
                }
                if (list != null && list.Count > 0)
                    _unassignedByRack.Add((rack, list));
            }
        }
    }
}
