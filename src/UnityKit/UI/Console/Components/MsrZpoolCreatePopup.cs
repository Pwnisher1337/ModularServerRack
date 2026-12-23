using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Centered floating OpenZFS Pool Creation modal (<see cref="IMsrPopupWindow"/>) matching the design language
    /// of <see cref="MsrClusterCreatePopup"/> and <see cref="MsrAutoNamePopup"/>:
    ///   - Pool Identity card with live validation badge + 2x2 selectable VDEV Topology cards
    ///     (<c>RAIDZ1</c>, <c>RAIDZ2</c>, <c>Mirrors</c>, <c>Stripe</c>)
    ///   - Optional 2U VDEV Shelf enrollment table with live projected usable TB &amp; format-time preview
    ///     (populated shelves are clearly marked locked until drained inside their owning zpool)
    ///   - Docked bottom footer bar with live draft summary, Cancel, and Create zpool CTA
    /// </summary>
    internal sealed class MsrZpoolCreatePopup : IMsrPopupWindow
    {
        private readonly struct ShelfCandidate
        {
            public readonly MsrRackSnapshot Rack;
            public readonly MsrUnitSnapshot Unit;
            public readonly string CurrentPoolKey;
            public readonly string CurrentPoolDisplay;
            public readonly bool HasHostedData;
            public readonly bool CanDrainAndMove;
            public readonly int SiblingCount;
            public readonly float SiblingFreeTb;
            public readonly int HealthySsdCount;
            public readonly float ProjectedUsableTb;
            public readonly float FormatSeconds;
            public readonly bool IsUnderWidth;

            public ShelfCandidate(
                MsrRackSnapshot rack,
                MsrUnitSnapshot unit,
                string currentPoolKey,
                string currentPoolDisplay,
                bool hasHostedData,
                bool canDrainAndMove,
                int siblingCount,
                float siblingFreeTb,
                int healthySsdCount,
                float projectedUsableTb,
                float formatSeconds,
                bool isUnderWidth)
            {
                Rack = rack;
                Unit = unit;
                CurrentPoolKey = currentPoolKey;
                CurrentPoolDisplay = currentPoolDisplay;
                HasHostedData = hasHostedData;
                CanDrainAndMove = canDrainAndMove;
                SiblingCount = siblingCount;
                SiblingFreeTb = siblingFreeTb;
                HealthySsdCount = healthySsdCount;
                ProjectedUsableTb = projectedUsableTb;
                FormatSeconds = formatSeconds;
                IsUnderWidth = isUnderWidth;
            }
        }

        private bool _isOpen;
        private int _focusVersion;
        private long _targetScopeId;
        private string _clusterName = string.Empty;
        private string _nameInput = string.Empty;
        private string _suggestedName = "ZPOOL-01";
        private MsrRaidMode _vdevMode = MsrRaidMode.Raid5;
        private MsrStoragePoolRedundancyMode _redundancyMode = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
        private Action<string, int> _onCreated;

        private readonly HashSet<long> _selectedRefIds = new HashSet<long>();
        private readonly List<string> _existingCustomPools = new List<string>(8);
        private readonly List<ShelfCandidate> _candidates = new List<ShelfCandidate>(24);
        private readonly List<long> _commitRefIds = new List<long>(24);
        private readonly List<MsrStorageServer> _commitServers = new List<MsrStorageServer>(24);
        private readonly List<long> _commitDrainRefIds = new List<long>(24);
        private readonly List<MsrStorageServer> _commitDrainServers = new List<MsrStorageServer>(24);
        private readonly MsrTableColumn[] _shelfCols = new MsrTableColumn[6];
        private readonly byte[] _bayTierScratch = new byte[8];
        private readonly bool[] _bayOccScratch = new bool[8];
        private readonly bool[] _bayHealthyScratch = new bool[8];

        private MsrTimedBanner _feedback;

        public string WindowId => "MsrZpoolCreatePopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Close()
        {
            _isOpen = false;
            _selectedRefIds.Clear();
            _onCreated = null;
            _feedback.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            Close();
            return true;
        }

        public void Open(
            MsrNetworkSnapshot snap,
            string clusterName,
            MsrRaidMode initialTopology = MsrRaidMode.Raid5,
            IReadOnlyCollection<long> preselectRefIds = null,
            Action<string, int> onCreated = null)
        {
            if (snap == null || string.IsNullOrWhiteSpace(clusterName)) return;

            _targetScopeId = snap.ScopeId;
            _clusterName = clusterName;
            _vdevMode = initialTopology;
            _redundancyMode = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
            _onCreated = onCreated;
            _selectedRefIds.Clear();
            _feedback.Clear();

            MsrGroupSnapshot grp = MsrConsoleContext.FindGroup(snap, _clusterName);
            RebuildExistingCustomPools(snap, grp);
            _suggestedName = SuggestNextPoolName();
            _nameInput = _suggestedName;

            if (preselectRefIds != null && grp != null)
            {
                RebuildShelfCandidates(grp);
                foreach (long id in preselectRefIds)
                {
                    for (int i = 0; i < _candidates.Count; i++)
                    {
                        ShelfCandidate c = _candidates[i];
                        if (c.Unit.ReferenceId == id && (!c.HasHostedData || c.CanDrainAndMove))
                        {
                            _selectedRefIds.Add(id);
                            // Always recompute sibling headroom (even when preselecting an empty shelf, since removing it reduces sibling space!)
                            RebuildShelfCandidates(grp);
                            break;
                        }
                    }
                }
            }

            _isOpen = true;
            _focusVersion++;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null) return;
            MsrNetworkSnapshot snap = ctx.GetSiteSnapshot(_targetScopeId, allowPaused: true) ?? ctx.Snapshot;
            MsrGroupSnapshot grp = snap != null ? MsrConsoleContext.FindGroup(snap, _clusterName) : null;
            if (snap == null || grp == null)
            {
                Close();
                return;
            }

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1080f, 720f, sw * 0.88f);
            float h = Mathf.Clamp(740f, 520f, sh * 0.88f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(700f, 480f), new Vector2(sw * 0.94f, sh * 0.92f));

            bool keepOpen = _isOpen;
            string title = $"Create OpenZFS Pool — {_clusterName}###MsrZpoolCreatePopup";
            bool expanded = ImGui.Begin(
                title,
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
                DrawBody(ctx, snap, grp);
                _feedback.DrawOverlayToast();
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawBody(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrGroupSnapshot grp)
        {
            RebuildExistingCustomPools(snap, grp);
            RebuildShelfCandidates(grp);

            string cleanName = MsrStorageArrayMath.SanitizePoolName(_nameInput);
            bool nameEmpty = string.IsNullOrEmpty(cleanName);
            bool nameIsDefault = !string.IsNullOrWhiteSpace(_nameInput) &&
                                 string.Equals(_nameInput.Trim(), "Default", StringComparison.OrdinalIgnoreCase);
            bool nameDuplicate = !nameEmpty && ContainsPoolIgnoreCase(_existingCustomPools, cleanName);
            bool poolLimitReached = _existingCustomPools.Count >= MsrVeClusterConfig.MaxStoragePoolsPerCluster;
            bool nameValid = !nameEmpty && !nameIsDefault && !nameDuplicate && !poolLimitReached;

            int emptyCount = 0;
            int drainableCount = 0;
            int selectedEmptyCount = 0;
            int selectedDrainCount = 0;
            float selectedRawProjTb = 0f;
            float selMax1 = 0f, selMax2 = 0f;
            int selPosCnt = 0;
            float worstFmtSec = 0f;
            for (int i = 0; i < _candidates.Count; i++)
            {
                ShelfCandidate c = _candidates[i];
                bool canEnroll = !c.HasHostedData || c.CanDrainAndMove;
                if (!c.HasHostedData) emptyCount++;
                else if (c.CanDrainAndMove) drainableCount++;
                if (canEnroll && _selectedRefIds.Contains(c.Unit.ReferenceId))
                {
                    if (!c.HasHostedData) selectedEmptyCount++;
                    else selectedDrainCount++;
                    selectedRawProjTb += c.ProjectedUsableTb;
                    if (c.ProjectedUsableTb > 0.001f)
                    {
                        selPosCnt++;
                        if (c.ProjectedUsableTb >= selMax1) { selMax2 = selMax1; selMax1 = c.ProjectedUsableTb; }
                        else if (c.ProjectedUsableTb > selMax2) selMax2 = c.ProjectedUsableTb;
                    }
                    if (c.FormatSeconds > worstFmtSec) worstFmtSec = c.FormatSeconds;
                }
            }
            float selectedProjTb = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(selectedRawProjTb, selMax1, selMax2, selPosCnt, _redundancyMode);
            float strandedTb = MsrStorageHaMirrorMath.ComputeStrandedAsymmetryTb(selectedRawProjTb, selMax1, selMax2, selPosCnt, _redundancyMode);
            int selectedCount = selectedEmptyCount + selectedDrainCount;

            // Main scrollable body (reserving fixed height for docked bottom footer bar)
            float footerH = ImGui.GetFrameHeight() + 18f;
            float bodyH = Mathf.Max(180f, ImGui.GetContentRegionAvail().y - footerH);
            if (ImGui.BeginChild("##CreateZpoolBody", new Vector2(0f, bodyH), false))
            {
                DrawIdentityAndTopologyCard(ctx, cleanName, nameEmpty, nameIsDefault, nameDuplicate, poolLimitReached, selectedCount, selectedProjTb, strandedTb);
                ImGui.Spacing();
                DrawShelfEnrollmentCard(ctx, emptyCount, drainableCount, selectedCount);
            }
            ImGui.EndChild();

            ImGui.Separator();
            ImGui.Spacing();

            DrawFooterBar(ctx, snap, grp, cleanName, nameValid, selectedEmptyCount, selectedDrainCount, selectedProjTb, worstFmtSec);
        }

        private void DrawIdentityAndTopologyCard(
            MsrConsoleContext ctx,
            string cleanName,
            bool nameEmpty,
            bool nameIsDefault,
            bool nameDuplicate,
            bool poolLimitReached,
            int selectedCount,
            float selectedEffectiveTb,
            float strandedAsymTb)
        {
            Vector4 modeAccent = GetTopologyAccent(_vdevMode);
            string modeShort = MsrStorageArrayMath.FormatRaidModeShort(_vdevMode);

            MsrImGuiWidgets.FramedCard(
                "CreateZpoolIdentityCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                modeAccent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);

                    // 1. ZPOOL NAME input + live validation / preview badge
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "ZPOOL NAME");
                    float inputW = Mathf.Min(340f, availW * 0.44f);
                    MsrImGuiWidgets.InputTextWithPlaceholder(
                        "##CreateZpoolNameIn",
                        ref _nameInput,
                        MsrStorageArrayMath.MaxPoolNameLength,
                        _suggestedName,
                        inputW);

                    ImGui.SameLine(0f, 12f);
                    if (poolLimitReached)
                    {
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.StatusErr,
                            $"Limit reached ({MsrVeClusterConfig.MaxStoragePoolsPerCluster} custom zpools max per cluster).");
                    }
                    else if (nameIsDefault)
                    {
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, "'Default' is reserved for the cluster Default zpool.");
                    }
                    else if (nameEmpty)
                    {
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"Enter a zpool name (1–{MsrStorageArrayMath.MaxPoolNameLength} chars).");
                    }
                    else if (nameDuplicate)
                    {
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"ZFS Pool '{cleanName}' already exists in '{_clusterName}'.");
                    }
                    else
                    {
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(modeAccent, cleanName);
                        ImGui.SameLine(0f, 8f);
                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        MsrKit.Tag(modeShort.ToUpperInvariant(), modeAccent);
                        ImGui.SameLine(0f, 8f);
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"in '{_clusterName}'");
                    }

                    ImGui.Spacing();
                    ImGui.Spacing();

                    // 2. VDEV TOPOLOGY 2x2 visual card grid
                    float helpSz = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 4f);
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextMuted,
                        "VDEV TOPOLOGY  ·  Inherited by every 2U VDEV enrolled in this zpool");
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(helpSz + padR, minGap: 8f);
                    MsrKit.HelpButton(ctx, MsrGuideTopicId.ZfsTopologies, "CreateZpoolTopo", sizeOverride: helpSz);
                    ImGui.Spacing();

                    const float gap = 8f;
                    float cardW = Mathf.Floor((availW - gap) * 0.5f);
                    float lh = MsrImGuiWidgets.LineHeight;
                    float cardH = Mathf.Ceil(lh * 2f + 20f);

                    if (DrawTopologyCard(
                            "##ZpoolTopo_R5",
                            "RAIDZ1  ·  Balanced Default",
                            "1-SSD tol · 1.30x CoW amp · Min 3 SSDs",
                            MsrImGuiStyle.AccentCyan,
                            selected: _vdevMode == MsrRaidMode.Raid5,
                            cardW, cardH))
                    {
                        _vdevMode = MsrRaidMode.Raid5;
                    }
                    ImGui.SameLine(0f, gap);
                    if (DrawTopologyCard(
                            "##ZpoolTopo_R6",
                            "RAIDZ2  ·  High Safety",
                            "2-SSD tol · 1.50x CoW amp · Min 4 SSDs",
                            MsrImGuiStyle.StatusOk,
                            selected: _vdevMode == MsrRaidMode.Raid6,
                            cardW, cardH))
                    {
                        _vdevMode = MsrRaidMode.Raid6;
                    }

                    ImGui.Spacing();

                    if (DrawTopologyCard(
                            "##ZpoolTopo_R10",
                            "Mirrors  ·  Max IOPS & Fast Resilver",
                            "1-SSD/pair · 2.00x amp · Max random IOPS",
                            MsrImGuiStyle.UnitCompute,
                            selected: _vdevMode == MsrRaidMode.Raid10,
                            cardW, cardH))
                    {
                        _vdevMode = MsrRaidMode.Raid10;
                    }
                    ImGui.SameLine(0f, gap);
                    if (DrawTopologyCard(
                            "##ZpoolTopo_Jbod",
                            "Stripe  ·  0-Parity Scratch",
                            "0-SSD tol · 100% raw TB · Scratch only",
                            MsrImGuiStyle.StatusWarn,
                            selected: _vdevMode == MsrRaidMode.Jbod,
                            cardW, cardH))
                    {
                        _vdevMode = MsrRaidMode.Jbod;
                    }

                    ImGui.Spacing();
                    ImGui.Spacing();

                    // 3. HOST-LEVEL REDUNDANCY (Stage 3 Multi-Host HA RF=2 / RF=3)
                    bool haUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.HaDistributedSanT3);
                    if (!haUnlocked) _redundancyMode = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextMuted,
                        haUnlocked
                            ? "HOST REDUNDANCY  ·  Survive whole Storage Server or 12U Rack outages (0.0s downtime)"
                            : "HOST REDUNDANCY  ·  Research 'HA Storage RF=2/3' (FW T3) to unlock cross-host mirroring");
                    ImGui.SameLine(0f, 6f);
                    MsrKit.HelpButton(ctx, MsrGuideTopicId.HaDistributedStorage, "CreateZpoolHaHelp", sizeOverride: MsrImGuiWidgets.LineHeight + 2f);
                    ImGui.Spacing();

                    if (MsrImGuiWidgets.Button("Single-Host (1x)##ZpcRed1", _redundancyMode == MsrStoragePoolRedundancyMode.SingleHostOpenZfs ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                        _redundancyMode = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;

                    ImGui.SameLine(0f, 8f);
                    if (!haUnlocked) ImGui.BeginDisabled(true);
                    string rf2Lbl = haUnlocked ? "HA Mirror RF=2 (50% · 2+ VDEVs)##ZpcRed2" : "HA Mirror RF=2 (FW T3 Locked)##ZpcRed2";
                    if (MsrImGuiWidgets.Button(rf2Lbl, _redundancyMode == MsrStoragePoolRedundancyMode.HaMirrorRf2 ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark) && haUnlocked)
                        _redundancyMode = MsrStoragePoolRedundancyMode.HaMirrorRf2;
                    ImGui.SameLine(0f, 8f);
                    string rf3Lbl = haUnlocked ? "HA Quorum RF=3 (33% · 3+ VDEVs)##ZpcRed3" : "HA Quorum RF=3 (FW T3 Locked)##ZpcRed3";
                    if (MsrImGuiWidgets.Button(rf3Lbl, _redundancyMode == MsrStoragePoolRedundancyMode.HaQuorumRf3 ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark) && haUnlocked)
                        _redundancyMode = MsrStoragePoolRedundancyMode.HaQuorumRf3;
                    if (!haUnlocked) ImGui.EndDisabled();

                    if (_redundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                    {
                        int reqRf = MsrStorageHaMirrorMath.GetReplicationFactor(_redundancyMode);
                        string haInfo = selectedCount < reqRf
                            ? $"Requires {reqRf}+ VDEVs for disjoint-host mirroring (currently {selectedCount} selected). Uses {reqRf}x write I/O + cross-rack East-West LAN."
                            : strandedAsymTb > 0.5f
                                ? $"Disjoint-host usable: {MsrHardwareSpecs.FormatStorageTb(selectedEffectiveTb)} ({MsrHardwareSpecs.FormatStorageTb(strandedAsymTb)} stranded by asymmetric VDEV capacities — match VDEV sizes for full {100 / reqRf}% efficiency)."
                                : $"Disjoint-host usable: {MsrHardwareSpecs.FormatStorageTb(selectedEffectiveTb)} · {reqRf}x writes · place VDEVs across {reqRf}+ Racks on separate PWR feeds for full blackout survival!";
                        MsrImGuiWidgets.TextColored(
                            selectedCount < reqRf || strandedAsymTb > 0.5f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk,
                            haInfo);
                    }

                    ImGui.Spacing();
                    ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + availW);
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextMuted,
                        "Empty zpools can change VDEV topology & Host Redundancy anytime; enrolled VDEVs initialize automatically (~12–29s) before hosting ZVOLs.");
                    ImGui.PopTextWrapPos();
                });
        }

        private void DrawShelfEnrollmentCard(MsrConsoleContext ctx, int emptyCount, int drainableCount, int selectedCount)
        {
            string modeShort = MsrStorageArrayMath.FormatRaidModeShort(_vdevMode);

            MsrImGuiWidgets.FramedCard(
                "CreateZpoolShelvesCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);

                    string hdrStats = drainableCount > 0
                        ? $"{emptyCount} empty · {drainableCount} with data"
                        : $"{emptyCount} ready / {_candidates.Count} total";
                    string shelfHdr = $"ENROLL 2U VDEVS (OPTIONAL)  ·  {hdrStats}";
                    string selAllLbl = $"Select All Empty ({emptyCount})##ZpWizSelAll";
                    string clrLbl = "Clear##ZpWizClr";
                    float rightW = MsrImGuiWidgets.MeasureButtonWidth(selAllLbl) + 6f + MsrImGuiWidgets.MeasureButtonWidth(clrLbl);
                    float hdrW = ImGui.CalcTextSize(shelfHdr).x;

                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, shelfHdr, Mathf.Max(140f, availW - rightW - 14f));

                    if (availW >= hdrW + rightW + 16f || availW >= rightW + 180f)
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(rightW + padR, minGap: 8f);
                    }

                    bool allEmptySelected = emptyCount > 0;
                    for (int i = 0; i < _candidates.Count && allEmptySelected; i++)
                    {
                        if (!_candidates[i].HasHostedData && !_selectedRefIds.Contains(_candidates[i].Unit.ReferenceId))
                            allEmptySelected = false;
                    }
                    bool canSelAll = emptyCount > 0 && !allEmptySelected;
                    if (!canSelAll) ImGui.BeginDisabled(true);
                    if (MsrImGuiWidgets.Button(selAllLbl, MsrImGuiStyle.ToneDark) && canSelAll)
                    {
                        for (int i = 0; i < _candidates.Count; i++)
                        {
                            if (!_candidates[i].HasHostedData)
                                _selectedRefIds.Add(_candidates[i].Unit.ReferenceId);
                        }
                    }
                    if (!canSelAll) ImGui.EndDisabled();

                    ImGui.SameLine(0f, 6f);
                    if (selectedCount == 0) ImGui.BeginDisabled(true);
                    if (MsrImGuiWidgets.Button(clrLbl, MsrImGuiStyle.ToneDark) && selectedCount > 0)
                        _selectedRefIds.Clear();
                    if (selectedCount == 0) ImGui.EndDisabled();

                    ImGui.Spacing();

                    if (_candidates.Count == 0)
                    {
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextMuted,
                            "No 2U VDEVs assigned to this cluster yet — you can create the zpool now and enroll VDEVs later.");
                        return;
                    }

                    float chkW = 28f;
                    float drvW = Mathf.Max(82f, ImGui.CalcTextSize("8/8 SSDs").x + 14f);
                    string projHdr = $"Usable ({modeShort})";
                    float projW = Mathf.Max(
                        ImGui.CalcTextSize(projHdr).x + 16f,
                        ImGui.CalcTextSize("560 TB · ~27s").x + 16f);
                    float stW = MsrKit.MeasureCellStatus("EVACUATE FIRST") + 10f;

                    _shelfCols[0] = MsrTableColumn.Fixed("Sel", chkW, ImGuiTableColumnFlags.NoSort);
                    _shelfCols[1] = MsrTableColumn.Stretch("2U VDEV", 1.55f);
                    _shelfCols[2] = MsrTableColumn.Stretch("Current zpool", 0.85f);
                    _shelfCols[3] = MsrTableColumn.Fixed("Drives", drvW);
                    _shelfCols[4] = MsrTableColumn.Fixed(projHdr, projW);
                    _shelfCols[5] = MsrTableColumn.Status(stW);

                    if (MsrKit.BeginDataTable("##CreateZpoolShelfTbl", _shelfCols, 6, alignToFrame: true))
                    {
                        float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 4f);
                        for (int i = 0; i < _candidates.Count; i++)
                        {
                            ShelfCandidate c = _candidates[i];
                            MsrUnitSnapshot u = c.Unit;
                            bool canEnroll = !c.HasHostedData || c.CanDrainAndMove;
                            bool canPick = canEnroll && !ctx.ViewOnly;
                            bool isChecked = canEnroll && _selectedRefIds.Contains(u.ReferenceId);

                            MsrKit.DataRow((int)(u.ReferenceId & 0x7FFFFFFF), selected: isChecked, minHeight: rowH);

                            // Col 0: Checkbox (enabled for empty shelves AND populated shelves with sibling headroom for Drain & Move!)
                            ImGui.TableNextColumn();
                            if (!canPick) ImGui.BeginDisabled(true);
                            bool chk = isChecked;
                            if (ImGui.Checkbox("##zpwchk", ref chk) && canPick)
                            {
                                if (chk) _selectedRefIds.Add(u.ReferenceId);
                                else _selectedRefIds.Remove(u.ReferenceId);
                            }
                            if (!canPick)
                            {
                                ImGui.EndDisabled();
                                if (c.HasHostedData && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                                {
                                    string blkTip = c.SiblingCount == 0
                                        ? $"Locked: '{u.DisplayName}' holds ZVOL data and has no sibling VDEVs in '{c.CurrentPoolDisplay}' — create an empty zpool first, then use 'Migrate ZVOLs...' on '{c.CurrentPoolDisplay}'."
                                        : $"Locked: Sibling VDEVs in '{c.CurrentPoolDisplay}' only have {MsrHardwareSpecs.FormatStorageTb(c.SiblingFreeTb)} free (need {MsrHardwareSpecs.FormatStorageTb(u.ArrayLiveUsedTb)}) to evacuate this VDEV.";
                                    MsrImGuiWidgets.SetHoverHint(blkTip, MsrHintTone.Warn, "NO ROOM");
                                }
                            }
                            else if (c.HasHostedData && c.CanDrainAndMove && ImGui.IsItemHovered())
                            {
                                MsrImGuiWidgets.SetHoverHint(
                                    $"Evacuates {MsrHardwareSpecs.FormatStorageTb(u.ArrayLiveUsedTb)} onto sibling VDEVs in '{c.CurrentPoolDisplay}' first, then attaches this VDEV to the new zpool.",
                                    MsrHintTone.Info, "EVACUATE FIRST");
                            }

                            // Col 1: VDEV Name + Rack/U (cleanly truncated to cell width)
                            ImGui.TableNextColumn();
                            if (MsrPaintColors.IsCustomPainted(u.PaintColorIndex))
                            {
                                MsrPaintColors.DrawInlinePaintChipOnly(u.PaintColorIndex, "VDEV Paint");
                                ImGui.SameLine(0f, 5f);
                            }
                            MsrKit.CellAlignText();
                            float nameCellW = ImGui.GetContentRegionAvail().x;
                            Vector4 nameCol = !canEnroll ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextPrimary;
                            float nameW = ImGui.CalcTextSize(u.DisplayName).x;
                            MsrImGuiWidgets.TextEllipsis(nameCol, u.DisplayName, nameCellW);
                            if (c.Rack != null)
                            {
                                string loc = $"{c.Rack.DisplayName} {MsrConsoleFormatters.FormatUnitURange(u, "-")}";
                                float remW = nameCellW - nameW - 8f;
                                if (remW > 36f)
                                {
                                    ImGui.SameLine(0f, 8f);
                                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, loc, remW);
                                }
                            }

                            // Col 2: Current zpool
                            MsrKit.CellMuted(c.CurrentPoolDisplay);

                            // Col 3: Drives
                            MsrKit.CellText(
                                $"{c.HealthySsdCount}/{u.SsdCount} SSDs",
                                c.HealthySsdCount == 0 ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextSecondary);

                            // Col 4: Projected usable TB + estimated format time under selected topology
                            if (c.HealthySsdCount == 0)
                            {
                                MsrKit.CellMuted("0 TB (empty)");
                            }
                            else
                            {
                                string fmtTag = c.FormatSeconds > 0.5f ? $" · ~{c.FormatSeconds:F0}s" : string.Empty;
                                Vector4 projCol = !canEnroll ? MsrImGuiStyle.TextMuted
                                                : c.IsUnderWidth ? MsrImGuiStyle.StatusWarn
                                                : MsrImGuiStyle.TextPrimary;
                                string projTip = c.IsUnderWidth
                                    ? $"Under-width for {modeShort} (needs {MsrStorageArrayMath.GetMinLogicalMembers(_vdevMode)}+ SSDs — will auto-promote once more SSDs are seated)."
                                    : $"Projected usable capacity in {modeShort}: {MsrHardwareSpecs.FormatStorageTb(c.ProjectedUsableTb)} (~{c.FormatSeconds:F0}s VDEV initialization).";
                                MsrKit.CellText($"{MsrHardwareSpecs.FormatStorageTb(c.ProjectedUsableTb)}{fmtTag}", projCol, projTip);
                            }

                            // Col 5: Status
                            if (c.HasHostedData && c.CanDrainAndMove)
                            {
                                MsrKit.CellStatusCol(
                                    "EVACUATE FIRST",
                                    MsrImGuiStyle.AccentCyan,
                                    $"Evacuates {MsrHardwareSpecs.FormatStorageTb(u.ArrayLiveUsedTb)} onto sibling VDEVs in '{c.CurrentPoolDisplay}' first, then attaches this VDEV to the new zpool.");
                            }
                            else if (c.HasHostedData)
                            {
                                MsrKit.CellStatusCol(
                                    c.SiblingCount == 0 ? "HOLDING DATA" : "NO ROOM",
                                    MsrImGuiStyle.StatusWarn,
                                    c.SiblingCount == 0
                                        ? $"Sole active VDEV in '{c.CurrentPoolDisplay}' — create an empty zpool first, then use 'Migrate ZVOLs...' on '{c.CurrentPoolDisplay}'."
                                        : $"Sibling VDEVs in '{c.CurrentPoolDisplay}' only have {MsrHardwareSpecs.FormatStorageTb(c.SiblingFreeTb)} free (need {MsrHardwareSpecs.FormatStorageTb(u.ArrayLiveUsedTb)}).");
                            }
                            else if (u.IsInMaintenance)
                            {
                                MsrKit.CellStatusCol("READY (MAINT)", MsrImGuiStyle.AccentCyan, "Empty VDEV offline (maint) — ready to attach to this zpool.");
                            }
                            else
                            {
                                MsrKit.CellStatusCol("READY", MsrImGuiStyle.StatusOk, "Empty 2U VDEV — ready to enroll immediately.");
                            }

                            MsrKit.EndDataRow();
                        }

                        MsrKit.EndDataTable();
                    }

                    if (emptyCount == 0 && drainableCount == 0)
                    {
                        ImGui.Spacing();
                        ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + availW);
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextMuted,
                            "All VDEVs hold live extents without sibling headroom — create an empty zpool now, then use 'Migrate ZVOLs...' on an existing zpool.");
                        ImGui.PopTextWrapPos();
                    }
                    else if (drainableCount > 0)
                    {
                        ImGui.Spacing();
                        ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + availW);
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextMuted,
                            "VDEVs marked 'EVACUATE FIRST' drain their blocks onto same-pool siblings before attaching to the new zpool.");
                        ImGui.PopTextWrapPos();
                    }
                });
        }

        private void DrawFooterBar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string cleanName,
            bool nameValid,
            int selectedEmptyCount,
            int selectedDrainCount,
            float selectedProjTb,
            float worstFmtSec)
        {
            int selectedCount = selectedEmptyCount + selectedDrainCount;
            string modeShort = MsrStorageArrayMath.FormatRaidModeShort(_vdevMode);
            string summary;
            if (!nameValid)
            {
                summary = "Enter a valid unique zpool name to continue";
            }
            else if (selectedCount > 0)
            {
                string fmtNote = worstFmtSec > 0.5f ? $" · ~{worstFmtSec:F0}s init" : string.Empty;
                string moveDesc = selectedEmptyCount > 0 && selectedDrainCount > 0
                    ? $"{selectedEmptyCount} empty + {selectedDrainCount} to empty first"
                    : selectedDrainCount > 0
                        ? $"{selectedDrainCount} to empty first"
                        : $"{selectedEmptyCount} VDEV{(selectedEmptyCount == 1 ? "" : "s")}";
                summary = $"{cleanName} · {modeShort} · {moveDesc} ({MsrHardwareSpecs.FormatStorageTb(selectedProjTb)} projected{fmtNote})";
            }
            else
            {
                summary = $"{cleanName} · {modeShort} · Empty zpool (enroll VDEVs later)";
            }

            string createLbl = selectedDrainCount > 0 && selectedEmptyCount == 0
                ? $"Create, empty {selectedDrainCount} shel{(selectedDrainCount == 1 ? "f" : "ves")} first##ZpWizCreate"
                : selectedCount > 0
                    ? $"Create zpool ({selectedCount} VDEV{(selectedCount == 1 ? "" : "s")})##ZpWizCreate"
                    : "Create Empty zpool##ZpWizCreate";

            float cancelW = MsrImGuiWidgets.MeasureButtonWidth("Cancel");
            float createW = MsrImGuiWidgets.MeasureButtonWidth(createLbl) + 4f;
            float btnsW = cancelW + 8f + createW + 6f;
            float availW = ImGui.GetContentRegionAvail().x;

            MsrKit.CellAlignText();
            MsrImGuiWidgets.TextEllipsis(
                nameValid ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.StatusWarn,
                summary,
                Mathf.Max(80f, availW - btnsW - 12f));

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(btnsW, minGap: 8f);

            if (MsrImGuiWidgets.Button("Cancel##ZpWizCancel", MsrImGuiStyle.ToneDark))
            {
                Close();
                return;
            }

            ImGui.SameLine(0f, 8f);
            bool canCreate = nameValid && !ctx.ViewOnly;
            if (!canCreate) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button(createLbl, MsrImGuiStyle.ToneOk) && canCreate)
            {
                CommitCreate(ctx, snap, grp, cleanName);
            }
            if (!canCreate) ImGui.EndDisabled();
        }

        private void CommitCreate(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string cleanName)
        {
            if (ctx.GuardPreviewMutation($"Create ZFS Pool '{cleanName}'"))
                return;

            _commitRefIds.Clear();
            _commitServers.Clear();
            _commitDrainRefIds.Clear();
            _commitDrainServers.Clear();
            for (int i = 0; i < _candidates.Count; i++)
            {
                ShelfCandidate c = _candidates[i];
                if (!_selectedRefIds.Contains(c.Unit.ReferenceId)) continue;
                if (!c.HasHostedData)
                {
                    _commitRefIds.Add(c.Unit.ReferenceId);
                    if (c.Unit.UnitRef is MsrStorageServer srv)
                        _commitServers.Add(srv);
                }
                else if (c.CanDrainAndMove)
                {
                    _commitDrainRefIds.Add(c.Unit.ReferenceId);
                    if (c.Unit.UnitRef is MsrStorageServer srv)
                        _commitDrainServers.Add(srv);
                }
            }

            MsrRack12U anchorRack = ctx.GetAnchorRackForSnapshot(snap);
            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
            {
                ctx.Motherboard.SendStoragePoolAction(
                    anchorRack,
                    MsrStoragePoolOp.UpsertPoolPolicy,
                    grp.GroupName,
                    cleanName,
                    MsrPlacementPolicy.Balanced,
                    _commitRefIds.Count > 0 ? _commitRefIds : null,
                    0,
                    _vdevMode,
                    null,
                    _redundancyMode);
                if (_commitDrainRefIds.Count > 0)
                {
                    ctx.Motherboard.SendStoragePoolAction(
                        anchorRack,
                        MsrStoragePoolOp.DrainAndMoveServersToPool,
                        grp.GroupName,
                        cleanName,
                        MsrPlacementPolicy.Balanced,
                        _commitDrainRefIds,
                        0,
                        _vdevMode);
                }
            }
            else
            {
                MsrHypervisorEngine.ExecuteStoragePoolAction(
                    snap.ScopeId,
                    grp.GroupName,
                    MsrStoragePoolOp.UpsertPoolPolicy,
                    cleanName,
                    MsrPlacementPolicy.Balanced,
                    _commitServers.Count > 0 ? _commitServers : null,
                    0,
                    out _,
                    _vdevMode,
                    null,
                    _redundancyMode);
                if (_commitDrainServers.Count > 0)
                {
                    MsrHypervisorEngine.ExecuteStoragePoolAction(
                        snap.ScopeId,
                        grp.GroupName,
                        MsrStoragePoolOp.DrainAndMoveServersToPool,
                        cleanName,
                        MsrPlacementPolicy.Balanced,
                        _commitDrainServers,
                        0,
                        out _,
                        _vdevMode);
                }
            }

            Action<string, int> cb = _onCreated;
            int totalEnrolled = _commitRefIds.Count + _commitDrainRefIds.Count;
            ctx.RequestRefresh();
            Close();
            cb?.Invoke(cleanName, totalEnrolled);
        }

        private static bool DrawTopologyCard(
            string id,
            string title,
            string subtitle,
            Vector4 accent,
            bool selected,
            float w,
            float h)
        {
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(w, h);
            bool clicked = ImGui.InvisibleButton(id, new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bg = selected ? MsrImGuiStyle.CardSelectedBg
                       : hovered ? MsrImGuiStyle.CardHoverBg
                       : MsrImGuiStyle.ChildBg;
            Vector4 bdr = selected ? accent
                        : hovered ? MsrImGuiStyle.Border
                        : MsrImGuiStyle.BorderSubtle;

            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(bg), 5f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(bdr), 5f, 0, selected ? 1.8f : 1.0f);
            if (selected)
                dl.AddRectFilled(pos + new Vector2(1f, 5f), new Vector2(pos.x + 4.5f, max.y - 5f), MsrImGuiStyle.ToU32(accent), 2f);

            float lh = MsrImGuiWidgets.LineHeight;
            float tx = pos.x + 12f;
            float ty = pos.y + 8f;

            string badge = selected ? "SELECTED" : string.Empty;
            float badgeW = string.IsNullOrEmpty(badge) ? 0f : (ImGui.CalcTextSize(badge).x + 14f);
            Vector4 titleCol = selected ? accent : MsrImGuiStyle.TextPrimary;
            dl.AddText(
                new Vector2(tx, ty),
                MsrImGuiStyle.ToU32(titleCol),
                MsrImGuiWidgets.TruncateToWidth(title, Mathf.Max(60f, w - 22f - badgeW)));

            if (!string.IsNullOrEmpty(badge))
            {
                float bx = max.x - badgeW - 8f;
                dl.AddRectFilled(new Vector2(bx, ty - 1f), new Vector2(max.x - 8f, ty + lh + 1f), MsrImGuiStyle.WithAlpha(accent, 0.16f), 3f);
                dl.AddText(new Vector2(bx + 6f, ty), MsrImGuiStyle.ToU32(accent), badge);
            }

            dl.AddText(
                new Vector2(tx, ty + lh + 4f),
                MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                MsrImGuiWidgets.TruncateToWidth(subtitle, Mathf.Max(60f, w - 22f)));

            return clicked;
        }

        private static Vector4 GetTopologyAccent(MsrRaidMode mode)
        {
            switch (mode)
            {
                case MsrRaidMode.Raid6: return MsrImGuiStyle.StatusOk;
                case MsrRaidMode.Raid10: return MsrImGuiStyle.UnitCompute;
                case MsrRaidMode.Jbod: return MsrImGuiStyle.StatusWarn;
                default: return MsrImGuiStyle.AccentCyan;
            }
        }

        private void RebuildExistingCustomPools(MsrNetworkSnapshot snap, MsrGroupSnapshot grp)
        {
            _existingCustomPools.Clear();
            MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(snap.ScopeId, _clusterName);
            if (cfg != null)
            {
                for (int i = 0; i < cfg.StoragePools.Count; i++)
                {
                    string clean = MsrStorageArrayMath.SanitizePoolName(cfg.StoragePools[i].PoolName);
                    if (!string.IsNullOrEmpty(clean) && !ContainsPoolIgnoreCase(_existingCustomPools, clean))
                        _existingCustomPools.Add(clean);
                }
            }
            if (grp != null)
            {
                for (int i = 0; i < grp.Members.Count; i++)
                {
                    MsrUnitSnapshot u = grp.Members[i].Unit;
                    if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                    string clean = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                    if (!string.IsNullOrEmpty(clean) && !ContainsPoolIgnoreCase(_existingCustomPools, clean))
                        _existingCustomPools.Add(clean);
                }
            }
        }

        private void RebuildShelfCandidates(MsrGroupSnapshot grp)
        {
            _candidates.Clear();
            if (grp == null) return;

            int minWidth = MsrStorageArrayMath.GetMinLogicalMembers(_vdevMode);
            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                MsrUnitSnapshot u = m?.Unit;
                if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;

                string curPoolKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                string curPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(curPoolKey);
                bool hasData = HasVdevHostedData(u);
                int sibCount = 0;
                float sibFreeTb = 0f;
                bool canDrainMove = false;
                if (hasData)
                {
                    if (u.ArrayReplicaReservedTb > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline)
                    {
                        canDrainMove = false;
                    }
                    else if (u.IsDraining)
                    {
                        canDrainMove = true;
                    }
                    else
                    {
                        float otherSelectedLeavingLiveTb = 0f;
                        for (int j = 0; j < grp.Members.Count; j++)
                        {
                            MsrGroupMemberSnapshot sm = grp.Members[j];
                            MsrUnitSnapshot su = sm?.Unit;
                            if (su == null || su.Kind != MsrUnitKind.Storage2U || su.ReferenceId == u.ReferenceId) continue;
                            if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(su.ArrayPoolName), curPoolKey, StringComparison.OrdinalIgnoreCase)) continue;
                            if (_selectedRefIds.Contains(su.ReferenceId))
                            {
                                if (HasVdevHostedData(su))
                                    otherSelectedLeavingLiveTb += su.ArrayLiveUsedTb;
                                continue;
                            }
                            if (sm.Rack != null && (!sm.Rack.IsOnline || sm.Rack.IsHalted)) continue;
                            if (su.IsDraining || su.IsInMaintenance) continue;
                            if (su.ArrayHealth == MsrArrayHealth.Offline ||
                                su.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex) continue;
                            float suUsable = su.ArrayUsableTb > 0.01f ? su.ArrayUsableTb : su.Specs.StorageTb;
                            if (suUsable <= 0.05f) continue;
                            sibCount++;
                            if (!su.ArrayIsSanFull)
                                sibFreeTb += Mathf.Max(0f, suUsable * 0.96f - su.ArrayLiveUsedTb);
                        }
                        sibFreeTb = Mathf.Max(0f, sibFreeTb - otherSelectedLeavingLiveTb);
                        canDrainMove = sibCount > 0 && (u.ArrayLiveUsedTb <= 0.05f || sibFreeTb >= u.ArrayLiveUsedTb - 0.05f);
                    }
                }
                int healthy = ReadHealthyBays(u, out float rawTb, out float sumIo, out float minIo);

                float projTb = 0f;
                float fmtSec = 0f;
                bool underWidth = healthy > 0 && healthy < minWidth;
                if (healthy > 0)
                {
                    MsrRaidMode effMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(_vdevMode, healthy);
                    if (MsrStorageTopologyMath.TryPreviewSetArrayMode(
                            u.ArrayMode, effMode, u.ArraySpareBayIndex,
                            0f, 0f, 0, 1.0f,
                            _bayTierScratch, _bayOccScratch, _bayHealthyScratch,
                            out _, out float pTb, out _, allowPoolOnlineReshape: true))
                    {
                        projTb = pTb;
                    }
                    else
                    {
                        projTb = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                    }

                    if (rawTb > 0.01f && sumIo > 0.01f)
                    {
                        float fmtGb = MsrStorageArrayMath.ComputeVdevFormatTotalGb(rawTb, effMode);
                        float rate = Math.Max(0.25f, Math.Min(minIo, Math.Max(minIo * 0.50f, sumIo * 0.50f)));
                        fmtSec = fmtGb / rate;
                    }
                }

                _candidates.Add(new ShelfCandidate(m.Rack, u, curPoolKey, curPoolDisp, hasData, canDrainMove, sibCount, sibFreeTb, healthy, projTb, fmtSec, underWidth));
            }

            // Sort: empty ready first -> drain & move next -> blocked last, naturally by display name
            _candidates.Sort((a, b) =>
            {
                int rankA = !a.HasHostedData ? 0 : (a.CanDrainAndMove ? 1 : 2);
                int rankB = !b.HasHostedData ? 0 : (b.CanDrainAndMove ? 1 : 2);
                int cmp = rankA.CompareTo(rankB);
                if (cmp != 0) return cmp;
                return MsrSiteNetworkConfig.CompareNaturalNames(a.Unit.DisplayName, b.Unit.DisplayName);
            });
        }

        private int ReadHealthyBays(MsrUnitSnapshot u, out float rawTb, out float sumIo, out float minIo)
        {
            int count = 0;
            rawTb = 0f;
            sumIo = 0f;
            minIo = float.MaxValue;
            for (int b = 0; b < 8; b++)
            {
                MsrSlotSnapshot ss = b < u.Slots.Count ? u.Slots[b] : null;
                bool occ = ss != null && ss.IsOccupied;
                bool ok = occ && ss.SmartHealthPct > 0 && ss.BayRole != MsrBayRole.EvictedFailed && ss.BayRole != MsrBayRole.Failed;
                _bayOccScratch[b] = occ;
                _bayHealthyScratch[b] = ok;
                byte tier = occ ? (byte)ss.InstalledTier : (byte)0;
                _bayTierScratch[b] = tier;
                if (ok)
                {
                    count++;
                    rawTb += MsrStorageArrayMath.GetDriveCapacityTb(tier);
                    float io = MsrStorageArrayMath.GetDriveThroughputGbps(tier);
                    sumIo += io;
                    if (io < minIo) minIo = io;
                }
            }
            if (minIo == float.MaxValue) minIo = 1.0f;
            return count;
        }

        private static bool HasVdevHostedData(MsrUnitSnapshot u)
        {
            if (u == null) return false;
            return u.ArrayLiveUsedTb > 0.01f ||
                   u.ArrayAllocatedTb > 0.01f ||
                   u.ArrayReplicaReservedTb > 0.01f ||
                   u.ArrayHostedVolumeCount > 0 ||
                   u.ArrayHasMovingVolume ||
                   MsrHypervisorEngine.HasStorageAllocatedVolumes(u.ReferenceId);
        }

        private string SuggestNextPoolName()
        {
            for (int n = 1; n <= 32; n++)
            {
                string cand = $"ZPOOL-{n:00}";
                if (!ContainsPoolIgnoreCase(_existingCustomPools, cand))
                    return cand;
            }
            return "ZPOOL";
        }

        private static bool ContainsPoolIgnoreCase(List<string> list, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
