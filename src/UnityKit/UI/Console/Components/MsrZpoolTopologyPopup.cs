using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Centered floating OpenZFS VDEV Topology modal (<see cref="IMsrPopupWindow"/>) matching the design language
    /// of <see cref="MsrZpoolCreatePopup"/> and <see cref="MsrAutoNamePopup"/>:
    ///   - Pool status header &amp; lock callout (with 1-click Move Data / Create 2nd zpool shortcut when locked)
    ///   - 2x2 selectable VDEV Topology cards (<c>RAIDZ1</c>, <c>RAIDZ2</c>, <c>Mirrors</c>, <c>Stripe</c>)
    ///     showing live projected usable TB, capacity delta, and estimated offline init time
    ///   - Enrolled 2U VDEV Shelves live impact preview table (current vs projected layout per shelf)
    ///   - Docked bottom footer bar with live summary, Cancel, and Apply &amp; Format CTA + hover hint bar
    /// </summary>
    internal sealed class MsrZpoolTopologyPopup : IMsrPopupWindow
    {
        private readonly struct ShelfPreviewRow
        {
            public readonly MsrRackSnapshot Rack;
            public readonly MsrUnitSnapshot Unit;
            public readonly int HealthySsds;
            public readonly float RawTb;
            public readonly float CurUsableTb;
            public readonly float ProjUsableTb;
            public readonly float FormatSeconds;
            public readonly MsrRaidMode EffectiveProjMode;
            public readonly bool IsUnderWidth;

            public ShelfPreviewRow(
                MsrRackSnapshot rack,
                MsrUnitSnapshot unit,
                int healthySsds,
                float rawTb,
                float curUsableTb,
                float projUsableTb,
                float formatSeconds,
                MsrRaidMode effectiveProjMode,
                bool isUnderWidth)
            {
                Rack = rack;
                Unit = unit;
                HealthySsds = healthySsds;
                RawTb = rawTb;
                CurUsableTb = curUsableTb;
                ProjUsableTb = projUsableTb;
                FormatSeconds = formatSeconds;
                EffectiveProjMode = effectiveProjMode;
                IsUnderWidth = isUnderWidth;
            }
        }

        private static readonly MsrRaidMode[] ModesOrder =
        {
            MsrRaidMode.Raid5,
            MsrRaidMode.Raid6,
            MsrRaidMode.Raid10,
            MsrRaidMode.Jbod
        };

        private bool _isOpen;
        private int _focusVersion;
        private long _targetScopeId;
        private string _clusterName = string.Empty;
        private string _poolKey = string.Empty;
        private MsrRaidMode _selectedMode = MsrRaidMode.Raid5;
        private MsrStoragePoolRedundancyMode _selectedRedundancy = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
        private Action _onMoveDataRequested;
        private Action _onCreatePoolRequested;
        private Action<string, Vector4> _onApplied;

        private readonly List<MsrGroupMemberSnapshot> _poolMembers = new List<MsrGroupMemberSnapshot>(24);
        private readonly List<ShelfPreviewRow> _shelfRows = new List<ShelfPreviewRow>(24);
        private readonly List<string> _otherPoolKeys = new List<string>(8);
        private readonly MsrTableColumn[] _shelfCols = new MsrTableColumn[5];
        private readonly byte[] _bayTierScratch = new byte[8];
        private readonly bool[] _bayOccScratch = new bool[8];
        private readonly bool[] _bayHealthyScratch = new bool[8];

        private MsrTimedBanner _feedback;

        public string WindowId => "MsrZpoolTopologyPopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Close()
        {
            _isOpen = false;
            _onMoveDataRequested = null;
            _onCreatePoolRequested = null;
            _onApplied = null;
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
            string poolKey,
            MsrRaidMode currentMode,
            Action onMoveDataRequested = null,
            Action onCreatePoolRequested = null,
            Action<string, Vector4> onApplied = null)
        {
            if (snap == null || string.IsNullOrWhiteSpace(clusterName)) return;

            _targetScopeId = snap.ScopeId;
            _clusterName = clusterName;
            _poolKey = MsrStorageArrayMath.SanitizePoolName(poolKey);
            _selectedMode = currentMode;
            _selectedRedundancy = MsrHypervisorEngine.GetStoragePoolRedundancyMode(_targetScopeId, _clusterName, _poolKey);
            _onMoveDataRequested = onMoveDataRequested;
            _onCreatePoolRequested = onCreatePoolRequested;
            _onApplied = onApplied;
            _feedback.Clear();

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

            string poolDisp = MsrStorageArrayMath.FormatPoolDisplayName(_poolKey);
            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1080f, 720f, sw * 0.88f);
            float h = Mathf.Clamp(790f, 520f, sh * 0.88f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(680f, 460f), new Vector2(sw * 0.94f, sh * 0.92f));

            bool keepOpen = _isOpen;
            string title = $"VDEV Topology — {poolDisp} ({_clusterName})###MsrZpoolTopologyPopup";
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
                DrawBody(ctx, snap, grp, poolDisp);
                _feedback.DrawOverlayToast(MsrImGuiWidgets.FrameHeight + 24f);
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawBody(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrGroupSnapshot grp, string poolDisp)
        {
            MsrStoragePoolRedundancyMode currentRedundancy = MsrHypervisorEngine.GetStoragePoolRedundancyMode(snap.ScopeId, grp.GroupName, _poolKey);
            CollectPoolStats(
                snap, grp, currentRedundancy,
                out MsrRaidMode currentMode,
                out int totalSsds,
                out int populatedCount,
                out int zvolCount,
                out float liveWrittenTb,
                out float curUsableTb,
                out bool hasHostedData,
                out bool canMoveDataOut);

            RebuildShelfPreviewRows(_selectedMode, out float selProjRawTb, out float selFmtSec, out int underWidthCount);
            float selProjTb = ComputeProjectedEffectiveTbForRedundancy(_selectedRedundancy, out float strandedAsymTb);

            float footerReserve = ImGui.GetFrameHeight() + 18f;
            float bodyH = Mathf.Max(180f, ImGui.GetContentRegionAvail().y - footerReserve);
            if (ImGui.BeginChild("##ZpoolTopoBody", new Vector2(0f, bodyH), false))
            {
                DrawPoolStatusCard(ctx, poolDisp, currentMode, totalSsds, curUsableTb, zvolCount, liveWrittenTb, hasHostedData, canMoveDataOut, populatedCount);
                ImGui.Spacing();
                DrawTopologyPickerCard(ctx, poolDisp, currentMode, currentRedundancy, curUsableTb, hasHostedData);
                ImGui.Spacing();
                DrawHostRedundancyPickerCard(ctx, poolDisp, currentRedundancy, selProjTb, strandedAsymTb, hasHostedData);
                ImGui.Spacing();
                DrawEnrolledShelvesCard(currentMode, populatedCount, underWidthCount);
            }
            ImGui.EndChild();

            ImGui.Separator();
            ImGui.Spacing();

            DrawFooterBar(ctx, snap, grp, poolDisp, currentMode, currentRedundancy, curUsableTb, selProjTb, selFmtSec, populatedCount, hasHostedData);
        }

        private void DrawPoolStatusCard(
            MsrConsoleContext ctx,
            string poolDisp,
            MsrRaidMode currentMode,
            int totalSsds,
            float curUsableTb,
            int zvolCount,
            float liveWrittenTb,
            bool hasHostedData,
            bool canMoveDataOut,
            int populatedCount)
        {
            Vector4 modeAccent = GetTopologyAccent(currentMode);
            string curModeShort = MsrStorageArrayMath.FormatRaidModeShort(currentMode);
            Vector4 stripeCol = hasHostedData ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.FramedCard(
                "ZpoolTopoStatusCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                stripeCol,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);
                    string metaTxt = $"{_poolMembers.Count} VDEV{(_poolMembers.Count == 1 ? "" : "s")} · {totalSsds} SSDs · {MsrHardwareSpecs.FormatStorageTb(curUsableTb)} usable" +
                                     (hasHostedData ? $" · {Math.Max(1, zvolCount)} ZVOL{(zvolCount == 1 ? "" : "s")}" : " · 0 ZVOLs");
                    float metaW = ImGui.CalcTextSize(metaTxt).x;

                    MsrKit.EntityTitle(poolDisp, curModeShort.ToUpperInvariant(), modeAccent, Mathf.Max(140f, availW - metaW - 16f));
                    if (availW > metaW + 220f)
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(metaW + padR, minGap: 8f);
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, metaTxt);
                    }

                    ImGui.Spacing();

                    if (hasHostedData)
                    {
                        MsrKit.Callout(
                            "##ZptLockCallout",
                            MsrTone.Warn,
                            "TOPOLOGY LOCKED — ZPOOL HOSTS LIVE ZVOLS",
                            $"Hosting {Math.Max(1, zvolCount)} ZVOL dataset(s) ({MsrHardwareSpecs.FormatStorageTb(liveWrittenTb)} written). Migrate ZVOLs out of '{poolDisp}' first to reformat its VDEV topology — you can still preview geometries below.");

                        if (!ctx.ViewOnly)
                        {
                            ImGui.Spacing();
                            if (canMoveDataOut)
                            {
                                if (MsrImGuiWidgets.Button($"Migrate ZVOLs out of '{poolDisp}'...##ZptGoDrain", MsrImGuiStyle.TonePrimary))
                                {
                                    Action cb = _onMoveDataRequested;
                                    Close();
                                    cb?.Invoke();
                                    return;
                                }
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint($"Open the Migrate ZVOLs menu for '{poolDisp}' (live zfs send/recv with 0 downtime).", MsrHintTone.Info, "ZFS SEND/RECV");
                            }
                            else
                            {
                                if (MsrImGuiWidgets.Button("+ Create a 2nd zpool to migrate ZVOLs into...##ZptGoNewPool", MsrImGuiStyle.ToneOk))
                                {
                                    Action cb = _onCreatePoolRequested;
                                    Close();
                                    cb?.Invoke();
                                    return;
                                }
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint("Open the Create OpenZFS Pool modal to create a destination zpool for migrating your ZVOLs.", MsrHintTone.Info, "NEW ZPOOL");
                            }
                        }
                    }
                    else
                    {
                        string readyBody = populatedCount > 0
                            ? $"0 ZVOL datasets stored. Choose a VDEV topology below and click Apply — all {populatedCount} populated VDEV(s) will initialize offline."
                            : "0 ZVOL datasets and 0 populated VDEVs. Topology updates immediately and applies to every 2U VDEV enrolled later.";
                        MsrKit.Callout("##ZptReadyCallout", MsrTone.Ok, "EMPTY ZPOOL — READY TO REFORMAT", readyBody);
                    }
                });
        }

        private void DrawTopologyPickerCard(
            MsrConsoleContext ctx,
            string poolDisp,
            MsrRaidMode currentMode,
            MsrStoragePoolRedundancyMode currentRedundancy,
            float curUsableTb,
            bool hasHostedData)
        {
            Vector4 selAccent = GetTopologyAccent(_selectedMode);

            MsrImGuiWidgets.FramedCard(
                "ZpoolTopoCardsGrid",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                selAccent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);
                    float helpSz = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 4f);
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextMuted,
                        hasHostedData
                            ? $"COMPARE VDEV TOPOLOGIES  ·  Projected capacity for '{poolDisp}'"
                            : $"SELECT VDEV TOPOLOGY  ·  Inherited by every 2U VDEV in '{poolDisp}'");
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(helpSz + padR, minGap: 8f);
                    MsrKit.HelpButton(ctx, MsrGuideTopicId.ZfsTopologies, "TopoPopup", sizeOverride: helpSz);
                    ImGui.Spacing();

                    const float gap = 8f;
                    float cardW = Mathf.Floor((availW - gap) * 0.5f);
                    float lh = MsrImGuiWidgets.LineHeight;
                    float cardH = Mathf.Ceil(lh * 3f + 26f);

                    for (int i = 0; i < ModesOrder.Length; i++)
                    {
                        MsrRaidMode mode = ModesOrder[i];
                        if (i == 1 || i == 3)
                            ImGui.SameLine(0f, gap);
                        else if (i == 2)
                            ImGui.Spacing();

                        EstimatePoolForMode(mode, _selectedRedundancy, out float projTb, out float estSec);
                        bool isCurMode = mode == currentMode;
                        bool isCurExact = isCurMode && _selectedRedundancy == currentRedundancy;
                        bool isSel = mode == _selectedMode;
                        float cardEstSec = isCurMode ? 0f : estSec;
                        Vector4 accent = GetTopologyAccent(mode);

                        GetModeCardText(mode, out string title, out string specLine);
                        string projLine = BuildProjectionLine(projTb, curUsableTb, cardEstSec, isCurExact, out Vector4 projCol);

                        if (DrawTopologyOptionCard(
                                $"##ZptCard_{i}",
                                title,
                                specLine,
                                projLine,
                                projCol,
                                accent,
                                isCurrent: isCurMode,
                                isSelected: isSel,
                                cardW,
                                cardH))
                        {
                            _selectedMode = mode;
                        }

                        if (ImGui.IsItemHovered())
                        {
                            string tip = isCurExact
                                ? $"{title} is the active VDEV layout for '{poolDisp}' ({MsrHardwareSpecs.FormatStorageTb(projTb)} usable)."
                                : isCurMode
                                    ? $"{title} is already the active VDEV layout — changing Host Redundancy to {MsrStorageHaMirrorMath.FormatRedundancyModeShort(_selectedRedundancy)} applies instantly ({MsrHardwareSpecs.FormatStorageTb(projTb)} usable, no format)."
                                    : hasHostedData
                                        ? $"Preview {title}: {MsrHardwareSpecs.FormatStorageTb(projTb)} usable (~{cardEstSec:F0}s init). Migrate ZVOLs out of '{poolDisp}' first to apply."
                                        : $"Select {title}: {MsrHardwareSpecs.FormatStorageTb(projTb)} usable" + (cardEstSec > 0.5f ? $" (~{cardEstSec:F0}s offline VDEV init)." : ".");
                            MsrImGuiWidgets.SetHoverHint(tip, MsrHintTone.Info, MsrStorageArrayMath.FormatRaidModeShort(mode).ToUpperInvariant());
                        }
                    }
                });
        }

        private float ComputeProjectedEffectiveTbForRedundancy(MsrStoragePoolRedundancyMode redMode, out float strandedTb)
        {
            float sum = 0f, max1 = 0f, max2 = 0f;
            int cnt = 0;
            for (int i = 0; i < _shelfRows.Count; i++)
            {
                float tb = _shelfRows[i].ProjUsableTb;
                if (tb <= 0.001f) continue;
                cnt++;
                sum += tb;
                if (tb >= max1) { max2 = max1; max1 = tb; }
                else if (tb > max2) max2 = tb;
            }
            strandedTb = MsrStorageHaMirrorMath.ComputeStrandedAsymmetryTb(sum, max1, max2, cnt, redMode);
            return MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(sum, max1, max2, cnt, redMode);
        }

        private void DrawHostRedundancyPickerCard(
            MsrConsoleContext ctx,
            string poolDisp,
            MsrStoragePoolRedundancyMode currentRedundancy,
            float selEffectiveTb,
            float strandedAsymTb,
            bool hasHostedData)
        {
            bool haUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.HaDistributedSanT3);
            Vector4 accent = _selectedRedundancy == MsrStoragePoolRedundancyMode.SingleHostOpenZfs
                ? MsrImGuiStyle.Border
                : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.FramedCard(
                "ZpoolTopoRedundancyCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                accent,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextMuted,
                        haUnlocked
                            ? $"HOST REDUNDANCY  ·  Current: {MsrStorageHaMirrorMath.FormatRedundancyModeShort(currentRedundancy)} (requires 0 ZVOLs to change)"
                            : "HOST REDUNDANCY  ·  Research 'HA Storage RF=2/3' (FW T3) to unlock cross-host mirroring");
                    ImGui.SameLine(0f, 6f);
                    MsrKit.HelpButton(ctx, MsrGuideTopicId.HaDistributedStorage, "TopoZpoolHaHelp", sizeOverride: MsrImGuiWidgets.LineHeight + 2f);
                    ImGui.Spacing();

                    if (MsrImGuiWidgets.Button("OpenZFS Single-Host (1x)##ZptRed1", _selectedRedundancy == MsrStoragePoolRedundancyMode.SingleHostOpenZfs ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                        _selectedRedundancy = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;

                    ImGui.SameLine(0f, 8f);
                    if (!haUnlocked) ImGui.BeginDisabled(true);
                    string rf2Lbl = haUnlocked ? "HA Mirror RF=2 (50% cap)##ZptRed2" : "HA Mirror RF=2 (FW T3 Locked)##ZptRed2";
                    if (MsrImGuiWidgets.Button(rf2Lbl, _selectedRedundancy == MsrStoragePoolRedundancyMode.HaMirrorRf2 ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark) && haUnlocked)
                        _selectedRedundancy = MsrStoragePoolRedundancyMode.HaMirrorRf2;

                    ImGui.SameLine(0f, 8f);
                    string rf3Lbl = haUnlocked ? "HA Quorum RF=3 (33% cap)##ZptRed3" : "HA Quorum RF=3 (FW T3 Locked)##ZptRed3";
                    if (MsrImGuiWidgets.Button(rf3Lbl, _selectedRedundancy == MsrStoragePoolRedundancyMode.HaQuorumRf3 ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark) && haUnlocked)
                        _selectedRedundancy = MsrStoragePoolRedundancyMode.HaQuorumRf3;
                    if (!haUnlocked) ImGui.EndDisabled();

                    if (_selectedRedundancy != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                    {
                        int rf = MsrStorageHaMirrorMath.GetReplicationFactor(_selectedRedundancy);
                        string msg = _shelfRows.Count < rf
                            ? $"zpool has {_shelfRows.Count} VDEV(s); {MsrStorageHaMirrorMath.FormatRedundancyModeShort(_selectedRedundancy)} requires {rf}+ VDEVs across {rf}+ Racks/PWR feeds."
                            : strandedAsymTb > 0.5f
                                ? $"Disjoint-host effective usable: {MsrHardwareSpecs.FormatStorageTb(selEffectiveTb)} ({MsrHardwareSpecs.FormatStorageTb(strandedAsymTb)} stranded by asymmetric VDEV sizes) · {rf}x writes."
                                : $"Disjoint-host effective usable: {MsrHardwareSpecs.FormatStorageTb(selEffectiveTb)} · {rf}x synchronous writes + cross-rack East-West LAN.";
                        MsrImGuiWidgets.TextColored(
                            _shelfRows.Count < rf || strandedAsymTb > 0.5f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk,
                            msg);
                    }
                });
        }

        private void DrawEnrolledShelvesCard(MsrRaidMode currentMode, int populatedCount, int underWidthCount)
        {
            bool changing = _selectedMode != currentMode;
            string selShort = MsrStorageArrayMath.FormatRaidModeShort(_selectedMode);
            int minWidth = MsrStorageArrayMath.GetMinLogicalMembers(_selectedMode);

            MsrImGuiWidgets.FramedCard(
                "ZpoolTopoShelvesCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                underWidthCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.Border,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);
                    string hdr = $"ENROLLED 2U VDEVS ({_shelfRows.Count})  ·  {(changing ? $"PREVIEW -> {selShort.ToUpperInvariant()}" : "CURRENT GEOMETRY")}";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, hdr, availW);
                    ImGui.Spacing();

                    if (_shelfRows.Count == 0)
                    {
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextMuted,
                            "No 2U VDEVs enrolled in this zpool yet. Any VDEVs enrolled later will automatically initialize to the selected topology.");
                        return;
                    }

                    float ssdW = Mathf.Max(80f, ImGui.CalcTextSize("8 SSD · SP").x + 10f);
                    float statusW = Mathf.Max(92f, MsrKit.MeasureTag("UNDER-WIDTH") + 10f);

                    _shelfCols[0] = MsrTableColumn.Stretch("2U VDEV", 1.35f);
                    _shelfCols[1] = MsrTableColumn.Fixed("SSDs", ssdW);
                    _shelfCols[2] = MsrTableColumn.Stretch("Current Geometry", 1.05f);
                    _shelfCols[3] = MsrTableColumn.Stretch($"Projected ({selShort})", 1.05f);
                    _shelfCols[4] = MsrTableColumn.Fixed("Init", statusW);

                    float tblH = Mathf.Min(195f, Mathf.Max(92f, (_shelfRows.Count + 1) * (MsrKit.DataRowHeight + 2f) + 8f));
                    if (MsrKit.BeginDataTable("##ZptShelvesTbl", _shelfCols, 5, maxHeight: tblH))
                    {
                        Vector4 selAccent = GetTopologyAccent(_selectedMode);
                        for (int i = 0; i < _shelfRows.Count; i++)
                        {
                            ShelfPreviewRow row = _shelfRows[i];
                            MsrUnitSnapshot u = row.Unit;
                            MsrKit.DataRow((int)(u.ReferenceId & 0x7FFFFFFF), selected: false);

                            // Col 0: Shelf Name + Rack/U (muted)
                            ImGui.TableNextColumn();
                            float nameAvail = ImGui.GetContentRegionAvail().x;
                            float nameW = ImGui.CalcTextSize(u.DisplayName).x;
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.UnitStorage, u.DisplayName, nameAvail);
                            if (row.Rack != null && nameAvail - nameW > 64f)
                            {
                                string loc = $"{row.Rack.DisplayName} {MsrConsoleFormatters.FormatUnitURange(u, "-")}";
                                ImGui.SameLine(0f, 8f);
                                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, loc, nameAvail - nameW - 8f);
                            }

                            // Col 1: SSDs
                            string ssdTxt = u.ArraySpareBayIndex >= 0
                                ? $"{row.HealthySsds} SSD · SP"
                                : $"{row.HealthySsds}/8 SSD";
                            MsrKit.CellText(ssdTxt, row.HealthySsds > 0 ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted);

                            // Col 2: Current Layout
                            int curMem = u.ArrayMemberCount > 0 ? u.ArrayMemberCount : row.HealthySsds;
                            string curDesc = row.HealthySsds == 0
                                ? "Empty (0 TB)"
                                : $"{FormatCompactGeom(u.ArrayMode, curMem)} · {MsrHardwareSpecs.FormatStorageTb(row.CurUsableTb)}";
                            MsrKit.CellText(curDesc, MsrImGuiStyle.TextSecondary);

                            // Col 3: Projected Layout
                            int projMembers = row.HealthySsds;
                            if (u.ArraySpareBayIndex >= 0 && row.EffectiveProjMode != MsrRaidMode.Jbod && projMembers > MsrStorageArrayMath.GetMinLogicalMembers(row.EffectiveProjMode))
                                projMembers--;
                            string projDesc = row.HealthySsds == 0
                                ? "Empty (0 TB)"
                                : $"{FormatCompactGeom(row.EffectiveProjMode, projMembers)} · {MsrHardwareSpecs.FormatStorageTb(row.ProjUsableTb)}";
                            Vector4 projCol = row.HealthySsds == 0 ? MsrImGuiStyle.TextMuted
                                            : row.IsUnderWidth ? MsrImGuiStyle.StatusWarn
                                            : changing ? selAccent
                                            : MsrImGuiStyle.TextPrimary;
                            MsrKit.CellText(projDesc, projCol);

                            // Col 4: Format Status
                            ImGui.TableNextColumn();
                            if (row.HealthySsds == 0)
                            {
                                MsrKit.Tag("EMPTY", MsrImGuiStyle.TextMuted);
                            }
                            else if (!changing)
                            {
                                MsrKit.Tag("CURRENT", MsrImGuiStyle.TextMuted);
                            }
                            else if (row.IsUnderWidth)
                            {
                                MsrKit.Tag(
                                    "UNDER-WIDTH",
                                    MsrImGuiStyle.StatusWarn,
                                    $"Has {row.HealthySsds} healthy SSD(s); {selShort} needs {minWidth}+ SSDs. Runs fallback {MsrStorageArrayMath.FormatRaidModeShort(row.EffectiveProjMode)} until more SSDs are added.");
                            }
                            else
                            {
                                string fmtTag = row.FormatSeconds > 0.5f ? $"~{row.FormatSeconds:F0}s INIT" : "INSTANT";
                                MsrKit.Tag(fmtTag, MsrImGuiStyle.AccentCyan);
                            }

                            MsrKit.EndDataRow();
                        }
                        MsrKit.EndDataTable();
                    }

                    if (underWidthCount > 0 && changing)
                    {
                        ImGui.Spacing();
                        ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + availW);
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.StatusWarn,
                            $"{underWidthCount} VDEV(s) have fewer than {minWidth} healthy SSDs for {selShort} — they will auto-promote once additional SSDs are seated.");
                        ImGui.PopTextWrapPos();
                    }
                    else if (populatedCount > 0 && changing)
                    {
                        ImGui.Spacing();
                        ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + availW);
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextMuted,
                            "VDEVs stay fenced (INIT) until geometry initialization reaches 100%, then come online automatically for ZVOL workloads.");
                        ImGui.PopTextWrapPos();
                    }
                });
        }

        private void DrawFooterBar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string poolDisp,
            MsrRaidMode currentMode,
            MsrStoragePoolRedundancyMode currentRedundancy,
            float curUsableTb,
            float selProjTb,
            float selFmtSec,
            int populatedCount,
            bool hasHostedData)
        {
            bool topoChanged = _selectedMode != currentMode;
            bool redChanged = _selectedRedundancy != currentRedundancy;
            bool changed = topoChanged || redChanged;
            bool canApply = !ctx.ViewOnly && !hasHostedData && changed;
            string curShort = MsrStorageArrayMath.FormatRaidModeShort(currentMode);
            string selShort = MsrStorageArrayMath.FormatRaidModeShort(_selectedMode);
            string curRedShort = MsrStorageHaMirrorMath.FormatRedundancyModeShort(currentRedundancy);
            string selRedShort = MsrStorageHaMirrorMath.FormatRedundancyModeShort(_selectedRedundancy);

            string summary;
            Vector4 summaryCol;
            if (hasHostedData)
            {
                string changeDesc = topoChanged && redChanged
                    ? $"{curShort}/{curRedShort} -> {selShort}/{selRedShort}"
                    : redChanged
                        ? $"{curRedShort} -> {selRedShort}"
                        : $"{curShort} -> {selShort}";
                summary = changed
                    ? $"Locked (live ZVOLs) · Preview {changeDesc} ({MsrHardwareSpecs.FormatStorageTb(selProjTb)} usable)"
                    : $"{curShort} ({MsrHardwareSpecs.FormatStorageTb(curUsableTb)} usable) · Migrate ZVOLs out to unlock";
                summaryCol = MsrImGuiStyle.StatusWarn;
            }
            else if (!changed)
            {
                summary = $"{curShort} ({MsrHardwareSpecs.FormatStorageTb(curUsableTb)} usable) · Pick another layout or redundancy mode";
                summaryCol = MsrImGuiStyle.TextMuted;
            }
            else
            {
                float deltaTb = selProjTb - curUsableTb;
                string deltaStr = Math.Abs(deltaTb) < 0.1f
                    ? "same TB"
                    : (deltaTb > 0f ? $"+{MsrHardwareSpecs.FormatStorageTb(deltaTb)}" : $"-{MsrHardwareSpecs.FormatStorageTb(-deltaTb)}");
                if (topoChanged)
                {
                    string timeStr = selFmtSec > 0.5f ? $" · ~{selFmtSec:F0}s init" : string.Empty;
                    string lbl = redChanged ? $"{curShort}/{curRedShort} -> {selShort}/{selRedShort}" : $"{curShort} -> {selShort}";
                    summary = $"{lbl} · {MsrHardwareSpecs.FormatStorageTb(selProjTb)} usable ({deltaStr}){timeStr}";
                }
                else
                {
                    summary = $"{curRedShort} -> {selRedShort} · {MsrHardwareSpecs.FormatStorageTb(selProjTb)} usable ({deltaStr}) · Instant (no format)";
                }
                summaryCol = MsrImGuiStyle.TextPrimary;
            }

            string applyLbl = hasHostedData
                ? "Locked (Has Data)##ZptApply"
                : !changed
                    ? "Apply Layout##ZptApply"
                    : !topoChanged && redChanged
                        ? $"Apply Redundancy ({MsrStorageHaMirrorMath.FormatRedundancyModeCompact(_selectedRedundancy)})##ZptApply"
                        : populatedCount > 0
                            ? $"Apply & Format ({populatedCount} VDEV{(populatedCount == 1 ? "" : "s")})##ZptApply"
                            : $"Set Layout to {selShort}##ZptApply";
            MsrButtonTone applyTone = !canApply ? MsrImGuiStyle.ToneDark
                                    : (topoChanged && populatedCount > 0) ? MsrImGuiStyle.ToneOrange
                                    : MsrImGuiStyle.ToneOk;

            float cancelW = MsrImGuiWidgets.MeasureButtonWidth("Cancel");
            float applyW = MsrImGuiWidgets.MeasureButtonWidth(applyLbl) + 4f;
            float btnsW = cancelW + 8f + applyW + 6f;
            float availW = ImGui.GetContentRegionAvail().x;

            MsrKit.CellAlignText();
            MsrImGuiWidgets.TextEllipsis(summaryCol, summary, Mathf.Max(80f, availW - btnsW - 12f));

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(btnsW, minGap: 8f);

            if (MsrImGuiWidgets.Button("Cancel##ZptCancel", MsrImGuiStyle.ToneDark))
            {
                Close();
                return;
            }

            ImGui.SameLine(0f, 8f);
            if (!canApply) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button(applyLbl, applyTone) && canApply)
            {
                CommitTopologyChange(ctx, snap, grp, poolDisp, currentMode, currentRedundancy, selProjTb);
            }
            if (!canApply)
            {
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    string disTip = hasHostedData
                        ? $"Move all ZVOL datasets out of '{poolDisp}' first before changing its VDEV topology."
                        : !changed
                            ? "Select a different VDEV topology card above to reformat this zpool."
                            : "Console is in read-only mode.";
                    MsrImGuiWidgets.SetHoverHint(disTip, hasHostedData ? MsrHintTone.Warn : MsrHintTone.Info, "VDEV TOPOLOGY");
                }
            }
        }

        private void CommitTopologyChange(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string poolDisp,
            MsrRaidMode currentMode,
            MsrStoragePoolRedundancyMode currentRedundancy,
            float projPoolTb)
        {
            bool topoChanged = _selectedMode != currentMode;
            bool redChanged = _selectedRedundancy != currentRedundancy;
            string modeLbl = MsrStorageArrayMath.FormatRaidModeShort(_selectedMode);
            string redLbl = MsrStorageHaMirrorMath.FormatRedundancyModeShort(_selectedRedundancy);
            if (ctx.GuardPreviewMutation($"Update '{poolDisp}' to {modeLbl} · {redLbl}"))
                return;

            string msg = topoChanged
                ? $"Initializing '{poolDisp}' VDEV(s) as {modeLbl} · {redLbl} ({MsrHardwareSpecs.FormatStorageTb(projPoolTb)} usable)."
                : $"Updated '{poolDisp}' Host Redundancy to {redLbl} ({MsrHardwareSpecs.FormatStorageTb(projPoolTb)} effective usable).";
            Vector4 msgCol = MsrImGuiStyle.AccentCyan;

            MsrRack12U anchorRack = ctx.GetAnchorRackForSnapshot(snap);
            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
            {
                if (topoChanged)
                {
                    ctx.Motherboard.SendStoragePoolAction(
                        anchorRack,
                        MsrStoragePoolOp.SetPoolTopology,
                        grp.GroupName,
                        _poolKey,
                        MsrPlacementPolicy.Balanced,
                        null,
                        0,
                        _selectedMode);
                }
                if (redChanged)
                {
                    ctx.Motherboard.SendStoragePoolAction(
                        anchorRack,
                        MsrStoragePoolOp.SetPoolRedundancyMode,
                        grp.GroupName,
                        _poolKey,
                        MsrPlacementPolicy.Balanced,
                        null,
                        0,
                        _selectedMode,
                        null,
                        _selectedRedundancy);
                }
            }
            else
            {
                if (topoChanged)
                {
                    if (MsrHypervisorEngine.ExecuteStoragePoolAction(
                            snap.ScopeId,
                            grp.GroupName,
                            MsrStoragePoolOp.SetPoolTopology,
                            _poolKey,
                            MsrPlacementPolicy.Balanced,
                            null,
                            0,
                            out string fb,
                            _selectedMode))
                    {
                        if (!string.IsNullOrEmpty(fb)) msg = fb;
                    }
                    else if (!string.IsNullOrEmpty(fb))
                    {
                        msg = fb;
                        msgCol = MsrImGuiStyle.StatusWarn;
                    }
                }
                if (redChanged)
                {
                    if (MsrHypervisorEngine.ExecuteStoragePoolAction(
                            snap.ScopeId,
                            grp.GroupName,
                            MsrStoragePoolOp.SetPoolRedundancyMode,
                            _poolKey,
                            MsrPlacementPolicy.Balanced,
                            null,
                            0,
                            out string fb2,
                            _selectedMode,
                            null,
                            _selectedRedundancy))
                    {
                        if (!string.IsNullOrEmpty(fb2)) msg = fb2;
                    }
                    else if (!string.IsNullOrEmpty(fb2))
                    {
                        msg = fb2;
                        msgCol = MsrImGuiStyle.StatusWarn;
                    }
                }
            }

            Action<string, Vector4> cb = _onApplied;
            ctx.RequestRefresh();
            Close();
            cb?.Invoke(msg, msgCol);
        }

        private static bool DrawTopologyOptionCard(
            string id,
            string title,
            string specLine,
            string projLine,
            Vector4 projCol,
            Vector4 accent,
            bool isCurrent,
            bool isSelected,
            float w,
            float h)
        {
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(w, h);
            bool clicked = ImGui.InvisibleButton(id, new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bg = isSelected ? MsrImGuiStyle.CardSelectedBg
                       : hovered ? MsrImGuiStyle.CardHoverBg
                       : MsrImGuiStyle.ChildBg;
            uint bdr = isSelected ? MsrImGuiStyle.ToU32(accent)
                     : isCurrent ? MsrImGuiStyle.WithAlpha(accent, 0.55f)
                     : hovered ? MsrImGuiStyle.ToU32(MsrImGuiStyle.Border)
                     : MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle);

            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(bg), 5f);
            dl.AddRect(pos, max, bdr, 5f, 0, isSelected ? 1.8f : 1.0f);
            if (isSelected || isCurrent)
                dl.AddRectFilled(pos + new Vector2(1f, 5f), new Vector2(pos.x + 4.5f, max.y - 5f), MsrImGuiStyle.ToU32(accent), 2f);

            float lh = MsrImGuiWidgets.LineHeight;
            float tx = pos.x + 12f;
            float ty = pos.y + 8f;

            string badge = isCurrent ? "CURRENT" : (isSelected ? "SELECTED" : string.Empty);
            float badgeW = string.IsNullOrEmpty(badge) ? 0f : (ImGui.CalcTextSize(badge).x + 14f);
            Vector4 titleCol = (isSelected || isCurrent) ? accent : MsrImGuiStyle.TextPrimary;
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
                MsrImGuiWidgets.TruncateToWidth(specLine, Mathf.Max(60f, w - 22f)));

            dl.AddText(
                new Vector2(tx, ty + lh * 2f + 8f),
                MsrImGuiStyle.ToU32(projCol),
                MsrImGuiWidgets.TruncateToWidth(projLine, Mathf.Max(60f, w - 22f)));

            return clicked;
        }

        private static void GetModeCardText(MsrRaidMode mode, out string title, out string specLine)
        {
            switch (mode)
            {
                case MsrRaidMode.Raid6:
                    title = "RAIDZ2  ·  High Safety";
                    specLine = "2-SSD tol · 1.50x CoW amp · Min 4 SSDs";
                    break;
                case MsrRaidMode.Raid10:
                    title = "Mirrors  ·  Max IOPS & Fast Resilver";
                    specLine = "1-SSD/pair · 2.00x amp · Max random IOPS";
                    break;
                case MsrRaidMode.Jbod:
                    title = "Stripe  ·  0-Parity Scratch";
                    specLine = "0-SSD tol · 100% raw TB · Scratch only";
                    break;
                default:
                    title = "RAIDZ1  ·  Balanced Default";
                    specLine = "1-SSD tol · 1.30x CoW amp · Min 3 SSDs";
                    break;
            }
        }

        private static string BuildProjectionLine(
            float projTb,
            float curUsableTb,
            float estSec,
            bool isCurrent,
            out Vector4 col)
        {
            string tbTxt = $"{MsrHardwareSpecs.FormatStorageTb(projTb)} usable";
            if (isCurrent)
            {
                col = MsrImGuiStyle.TextSecondary;
                return $"{tbTxt} · Active layout";
            }

            float delta = projTb - curUsableTb;
            string deltaTxt;
            if (Math.Abs(delta) < 0.1f)
            {
                deltaTxt = "same TB";
                col = MsrImGuiStyle.TextSecondary;
            }
            else if (delta > 0f)
            {
                deltaTxt = $"+{MsrHardwareSpecs.FormatStorageTb(delta)}";
                col = MsrImGuiStyle.StatusOk;
            }
            else
            {
                deltaTxt = $"-{MsrHardwareSpecs.FormatStorageTb(-delta)}";
                col = MsrImGuiStyle.StatusWarn;
            }

            string timeTxt = estSec > 0.5f ? $" · ~{estSec:F0}s init" : string.Empty;
            return $"{tbTxt} ({deltaTxt}){timeTxt}";
        }

        private static string FormatCompactGeom(MsrRaidMode mode, int memCnt)
        {
            switch (mode)
            {
                case MsrRaidMode.Raid5:  return $"RZ1 {Math.Max(0, memCnt - 1)}D+1P";
                case MsrRaidMode.Raid6:  return $"RZ2 {Math.Max(0, memCnt - 2)}D+2P";
                case MsrRaidMode.Raid10: return $"MIR {memCnt / 2}x2M";
                default:                 return $"STR {memCnt}D";
            }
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

        private void CollectPoolStats(
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            MsrStoragePoolRedundancyMode currentRedundancy,
            out MsrRaidMode currentMode,
            out int totalSsds,
            out int populatedCount,
            out int zvolCount,
            out float liveWrittenTb,
            out float curUsableTb,
            out bool hasHostedData,
            out bool canMoveDataOut)
        {
            _poolMembers.Clear();
            _otherPoolKeys.Clear();

            currentMode = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, _poolKey);
            totalSsds = 0;
            populatedCount = 0;
            liveWrittenTb = 0f;
            curUsableTb = 0f;
            hasHostedData = false;

            MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(snap.ScopeId, grp.GroupName);
            if (!string.IsNullOrEmpty(_poolKey))
                _otherPoolKeys.Add(string.Empty);
            if (cfg != null)
            {
                for (int i = 0; i < cfg.StoragePools.Count; i++)
                {
                    string pk = MsrStorageArrayMath.SanitizePoolName(cfg.StoragePools[i].PoolName);
                    if (!string.Equals(pk, _poolKey, StringComparison.OrdinalIgnoreCase) && !ContainsIgnoreCase(_otherPoolKeys, pk))
                        _otherPoolKeys.Add(pk);
                }
            }

            bool reconciled = false;
            bool allUniform = true;
            bool hasOfflineVdev = false;
            MsrRaidMode uniformMode = currentMode;
            float sumCurTb = 0f, max1Cur = 0f, max2Cur = 0f;
            int curUsableCnt = 0;
            float rawLiveTb = 0f;

            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                MsrUnitSnapshot u = m?.Unit;
                if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                string pk = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                if (!string.Equals(pk, _poolKey, StringComparison.OrdinalIgnoreCase))
                {
                    if (!ContainsIgnoreCase(_otherPoolKeys, pk))
                        _otherPoolKeys.Add(pk);
                    continue;
                }

                _poolMembers.Add(m);
                totalSsds += u.SsdCount;
                if (u.HealthySsdCount > 0) populatedCount++;
                if ((m.Rack != null && (!m.Rack.IsOnline || m.Rack.IsHalted)) || u.ArrayHealth == MsrArrayHealth.Offline)
                    hasOfflineVdev = true;
                rawLiveTb += u.ArrayLiveUsedTb;
                float uTb = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                if (uTb > 0.001f)
                {
                    curUsableCnt++;
                    sumCurTb += uTb;
                    if (uTb >= max1Cur) { max2Cur = max1Cur; max1Cur = uTb; }
                    else if (uTb > max2Cur) max2Cur = uTb;
                }
                if (u.ArrayLiveUsedTb > 0.01f || u.ArrayAllocatedTb > 0.01f || u.ArrayHostedVolumeCount > 0 ||
                    u.ArrayHasMovingVolume || MsrHypervisorEngine.HasStorageAllocatedVolumes(u.ReferenceId))
                {
                    hasHostedData = true;
                }

                if (u.HealthySsdCount >= 4 && u.ArrayRebuildingBayIndex != MsrStorageArrayState.VdevFormatInitIndex)
                {
                    if (!reconciled) { uniformMode = u.ArrayMode; reconciled = true; }
                    else if (u.ArrayMode != uniformMode) allUniform = false;
                }
            }
            if (reconciled && allUniform)
                currentMode = uniformMode;

            int curRf = MsrStorageHaMirrorMath.GetReplicationFactor(currentRedundancy);
            curUsableTb = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(sumCurTb, max1Cur, max2Cur, curUsableCnt, currentRedundancy);
            liveWrittenTb = rawLiveTb / curRf;

            // Count distinct ZVOLs touching this pool
            zvolCount = 0;
            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            if (contracts != null)
            {
                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract c = contracts[ci];
                    if (c == null || !string.Equals(c.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (c.VolumeExtents == null) continue;
                    for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                    {
                        if (ContainsMemberRefId(_poolMembers, c.VolumeExtents[ei].StorageRefId))
                        {
                            zvolCount++;
                            hasHostedData = true;
                            break;
                        }
                    }
                }
            }
            string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(snap.ScopeId, grp.GroupName);
            if (!string.IsNullOrEmpty(scopedKey) &&
                MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rdExts) &&
                rdExts != null)
            {
                for (int ei = 0; ei < rdExts.Count; ei++)
                {
                    if (ContainsMemberRefId(_poolMembers, rdExts[ei].StorageRefId))
                    {
                        zvolCount++;
                        hasHostedData = true;
                        break;
                    }
                }
            }

            // Can we move data out to another pool that actually has active shelves (HA-aware, matching MsrVeStorageView.canMoveOut)?
            canMoveDataOut = false;
            if (zvolCount > 0 && !hasOfflineVdev && _otherPoolKeys.Count > 0)
            {
                for (int opi = 0; opi < _otherPoolKeys.Count; opi++)
                {
                    string dstKey = _otherPoolKeys[opi];
                    MsrStoragePoolRedundancyMode dstRedMode = MsrHypervisorEngine.GetStoragePoolRedundancyMode(snap.ScopeId, grp.GroupName, dstKey);
                    int dstRf = MsrStorageHaMirrorMath.GetReplicationFactor(dstRedMode);
                    int dstActive = 0;
                    float dstSumTb = 0f, dstMax1 = 0f, dstMax2 = 0f;
                    float dstLiveRaw = 0f;
                    for (int i = 0; i < grp.Members.Count; i++)
                    {
                        MsrGroupMemberSnapshot m = grp.Members[i];
                        MsrUnitSnapshot u = m?.Unit;
                        if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                        if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName), dstKey, StringComparison.OrdinalIgnoreCase)) continue;
                        dstLiveRaw += u.ArrayLiveUsedTb;
                        if (m.Rack != null && (!m.Rack.IsOnline || m.Rack.IsHalted)) continue;
                        if (u.IsDraining || u.IsInMaintenance) continue;
                        if (u.ArrayHealth == MsrArrayHealth.Offline || u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex) continue;
                        float eu = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                        if (eu > 0.05f && u.HealthySsdCount > 0)
                        {
                            dstActive++;
                            dstSumTb += eu;
                            if (eu >= dstMax1) { dstMax2 = dstMax1; dstMax1 = eu; }
                            else if (eu > dstMax2) dstMax2 = eu;
                        }
                    }
                    float dstEffUsable = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(dstSumTb, dstMax1, dstMax2, dstActive, dstRedMode);
                    float dstEffLive = dstLiveRaw / dstRf;
                    float freePhys = Mathf.Max(0f, dstEffUsable - dstEffLive);
                    if (dstActive >= dstRf && dstEffUsable > 0.05f && (liveWrittenTb <= 0.05f || freePhys >= liveWrittenTb - 0.05f))
                    {
                        canMoveDataOut = true;
                        break;
                    }
                }
            }
        }

        private void EstimatePoolForMode(
            MsrRaidMode targetMode,
            MsrStoragePoolRedundancyMode redMode,
            out float sumProjTb,
            out float worstSec)
        {
            float sumRaw = 0f, max1 = 0f, max2 = 0f;
            int cnt = 0;
            worstSec = 0f;
            for (int i = 0; i < _poolMembers.Count; i++)
            {
                MsrUnitSnapshot u = _poolMembers[i].Unit;
                int healthy = ReadHealthyBays(u, out float rawTb, out float sumIo, out float minIo);
                if (healthy <= 0) continue;

                MsrRaidMode effMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(targetMode, healthy);
                float pTb;
                if (MsrStorageTopologyMath.TryPreviewSetArrayMode(
                        u.ArrayMode, effMode, u.ArraySpareBayIndex,
                        0f, 0f, 0, 1.0f,
                        _bayTierScratch, _bayOccScratch, _bayHealthyScratch,
                        out _, out float previewTb, out _, allowPoolOnlineReshape: true))
                {
                    pTb = previewTb;
                }
                else
                {
                    pTb = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                }

                if (pTb > 0.001f)
                {
                    cnt++;
                    sumRaw += pTb;
                    if (pTb >= max1) { max2 = max1; max1 = pTb; }
                    else if (pTb > max2) max2 = pTb;
                }

                if (rawTb > 0.01f && sumIo > 0.01f)
                {
                    float fmtGb = MsrStorageArrayMath.ComputeVdevFormatTotalGb(rawTb, effMode);
                    float rate = Math.Max(0.25f, Math.Min(minIo, Math.Max(minIo * 0.50f, sumIo * 0.50f)));
                    float sec = fmtGb / rate;
                    if (sec > worstSec) worstSec = sec;
                }
            }
            sumProjTb = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(sumRaw, max1, max2, cnt, redMode);
        }

        private void RebuildShelfPreviewRows(
            MsrRaidMode targetMode,
            out float sumProjTb,
            out float worstSec,
            out int underWidthCount)
        {
            _shelfRows.Clear();
            sumProjTb = 0f;
            worstSec = 0f;
            underWidthCount = 0;
            int minWidth = MsrStorageArrayMath.GetMinLogicalMembers(targetMode);

            for (int i = 0; i < _poolMembers.Count; i++)
            {
                MsrGroupMemberSnapshot m = _poolMembers[i];
                MsrUnitSnapshot u = m.Unit;
                int healthy = ReadHealthyBays(u, out float rawTb, out float sumIo, out float minIo);
                float curTb = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                float projTb = 0f;
                float sec = 0f;
                MsrRaidMode effMode = targetMode;
                bool underWidth = healthy > 0 && healthy < minWidth;

                if (healthy > 0)
                {
                    effMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(targetMode, healthy);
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
                        projTb = curTb;
                    }

                    if (rawTb > 0.01f && sumIo > 0.01f)
                    {
                        float fmtGb = MsrStorageArrayMath.ComputeVdevFormatTotalGb(rawTb, effMode);
                        float rate = Math.Max(0.25f, Math.Min(minIo, Math.Max(minIo * 0.50f, sumIo * 0.50f)));
                        sec = fmtGb / rate;
                    }

                    sumProjTb += projTb;
                    if (sec > worstSec) worstSec = sec;
                    if (underWidth) underWidthCount++;
                }

                _shelfRows.Add(new ShelfPreviewRow(m.Rack, u, healthy, rawTb, curTb, projTb, sec, effMode, underWidth));
            }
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

        private static bool ContainsMemberRefId(List<MsrGroupMemberSnapshot> list, long refId)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Unit.ReferenceId == refId)
                    return true;
            }
            return false;
        }

        private static bool ContainsIgnoreCase(List<string> list, string key)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
