using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Centered floating Stage 2 ZFS Snapshots &amp; Async Replication modal (<see cref="IMsrPopupWindow"/>).
    /// Lets players pair a Primary zpool -> target Replica zpool in the same Cluster/Site, select RPO schedule
    /// (Off / 120s / 60s / 30s), toggle opt-in Auto-Failover (12s debounce), and execute 1-click Failover to Replica
    /// or local LAN/SAN Restore Primary from Replica.
    /// </summary>
    internal sealed class MsrZpoolReplicationPopup : IMsrPopupWindow
    {
        private readonly struct TargetCandidate
        {
            public readonly string PoolKey;
            public readonly string DisplayName;
            public readonly int ShelfCount;
            public readonly int OnlineCount;
            public readonly float UsableTb;
            public readonly float FreePhysTb;
            public readonly bool Blocked;
            public readonly string BlockReason;

            public TargetCandidate(
                string poolKey, string displayName, int shelfCount, int onlineCount,
                float usableTb, float freePhysTb, bool blocked, string blockReason)
            {
                PoolKey = poolKey;
                DisplayName = displayName;
                ShelfCount = shelfCount;
                OnlineCount = onlineCount;
                UsableTb = usableTb;
                FreePhysTb = freePhysTb;
                Blocked = blocked;
                BlockReason = blockReason;
            }
        }

        private readonly struct IncomingStreamInfo
        {
            public readonly string PrimaryPoolKey;
            public readonly string PrimaryDisplay;
            public readonly int RpoSeconds;
            public readonly bool AutoFailover;
            public readonly MsrZpoolReplicationState State;
            public readonly bool PrimaryFaulted;
            public readonly bool CanPromote;

            public IncomingStreamInfo(
                string primaryPoolKey,
                string primaryDisplay,
                int rpoSeconds,
                bool autoFailover,
                MsrZpoolReplicationState state,
                bool primaryFaulted,
                bool canPromote)
            {
                PrimaryPoolKey = primaryPoolKey;
                PrimaryDisplay = primaryDisplay;
                RpoSeconds = rpoSeconds;
                AutoFailover = autoFailover;
                State = state;
                PrimaryFaulted = primaryFaulted;
                CanPromote = canPromote;
            }
        }

        private bool _isOpen;
        private int _focusVersion;
        private long _targetScopeId;
        private string _clusterName = string.Empty;
        private string _primaryPoolKey = string.Empty;
        private string _selectedTargetStored = string.Empty; // "" = Off, "Default", or custom pool
        private int _selectedRpoSec = 60;
        private bool _selectedAutoFailover;
        private bool _confirmManualFailover;
        private Action<string, Vector4> _onApplied;

        private readonly List<TargetCandidate> _candidates = new List<TargetCandidate>(16);
        private readonly List<IncomingStreamInfo> _incomingStreams = new List<IncomingStreamInfo>(8);
        private readonly List<string> _poolKeysScratch = new List<string>(16);
        private MsrTimedBanner _feedback;

        public string WindowId => "MsrZpoolReplicationPopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Close()
        {
            _isOpen = false;
            _confirmManualFailover = false;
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
            string primaryPoolKey,
            Action<string, Vector4> onApplied = null)
        {
            if (snap == null || string.IsNullOrWhiteSpace(clusterName)) return;

            _targetScopeId = snap.ScopeId;
            _clusterName = clusterName;
            _primaryPoolKey = MsrStorageArrayMath.SanitizePoolName(primaryPoolKey);
            _confirmManualFailover = false;
            _onApplied = onApplied;
            _feedback.Clear();

            MsrHypervisorEngine.GetStoragePoolReplicationConfig(
                _targetScopeId, _clusterName, _primaryPoolKey,
                out _selectedTargetStored, out _selectedRpoSec, out _selectedAutoFailover);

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

            string primaryDisp = MsrStorageArrayMath.FormatPoolDisplayName(_primaryPoolKey);
            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1060f, 720f, sw * 0.88f);
            float h = Mathf.Clamp(680f, 480f, sh * 0.86f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(620f, 440f), new Vector2(sw * 0.92f, sh * 0.90f));

            bool keepOpen = _isOpen;
            string title = $"ZFS Replication — {primaryDisp} ({_clusterName})###MsrZpoolReplicationPopup";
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
                DrawBody(ctx, snap, grp, primaryDisp);
                _feedback.DrawOverlayToast(MsrImGuiWidgets.FrameHeight + 24f);
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawBody(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrGroupSnapshot grp, string primaryDisp)
        {
            bool unlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.ZfsReplicationT2);
            MsrHypervisorEngine.GetStoragePoolReplicationConfig(
                snap.ScopeId, grp.GroupName, _primaryPoolKey,
                out string curTargetStored, out int curRpoSec, out bool curAutoFo);
            MsrZpoolReplicationState liveState = MsrHypervisorEngine.FindReplicationState(snap.ScopeId, grp.GroupName, _primaryPoolKey);
            bool isTargetOfAnother = MsrHypervisorEngine.IsPoolReplicaTarget(snap.ScopeId, grp.GroupName, _primaryPoolKey);

            RebuildCandidates(snap, grp);

            float footerH = ImGui.GetFrameHeight() + 18f;
            float bodyH = Mathf.Max(180f, ImGui.GetContentRegionAvail().y - footerH);
            if (ImGui.BeginChild("##ZpoolRepBody", new Vector2(0f, bodyH), false))
            {
                // 1. Live Replication Status & Recovery Actions Card
                DrawStatusAndDrCard(ctx, snap, grp, primaryDisp, unlocked, curTargetStored, curRpoSec, curAutoFo, liveState, isTargetOfAnother);
                if (!isTargetOfAnother)
                {
                    ImGui.Spacing();

                    // 2. Target Replica Pool Picker Card
                    DrawTargetPickerCard(ctx, primaryDisp, unlocked, isTargetOfAnother);
                    ImGui.Spacing();

                    // 3. Snapshot Schedule & Auto-Failover Card
                    DrawScheduleCard(ctx, unlocked, isTargetOfAnother);
                }
            }
            ImGui.EndChild();

            ImGui.Separator();
            ImGui.Spacing();
            DrawFooterBar(ctx, snap, grp, primaryDisp, unlocked, curTargetStored, curRpoSec, curAutoFo, isTargetOfAnother);
        }

        private void DrawStatusAndDrCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string primaryDisp,
            bool unlocked,
            string curTargetStored,
            int curRpoSec,
            bool curAutoFo,
            MsrZpoolReplicationState liveState,
            bool isTargetOfAnother)
        {
            bool activePair = !string.IsNullOrEmpty(curTargetStored);
            Vector4 accent = !unlocked ? MsrImGuiStyle.TextMuted
                           : (liveState != null && liveState.IsPausedStale) ? MsrImGuiStyle.StatusWarn
                           : activePair ? MsrImGuiStyle.AccentCyan
                           : MsrImGuiStyle.Border;

            MsrImGuiWidgets.FramedCard(
                "ZpoolRepStatusCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                accent,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);
                    string badgeTxt = !unlocked ? "FW T2 LOCKED"
                                    : isTargetOfAnother ? "BACKUP TARGET"
                                    : !activePair ? "OFF"
                                    : liveState != null && liveState.IsSeeding ? $"SEEDING {liveState.SeedFraction * 100f:F0}%"
                                    : liveState != null && liveState.IsPausedStale ? "REPLICA STALE"
                                    : liveState != null && liveState.HasValidSnapshot ? "SYNCED"
                                    : "ARMED";

                    float helpSz = MsrImGuiWidgets.LineHeight + 4f;
                    MsrKit.EntityTitle(primaryDisp, badgeTxt, accent, helpSz + 10f);
                    ImGui.SameLine(0f, 6f);
                    MsrKit.HelpButton(ctx, MsrGuideTopicId.ZfsReplicationAndFailover, "ZrepPopupHelp", sizeOverride: helpSz);
                    ImGui.Spacing();

                    if (!unlocked)
                    {
                        MsrKit.Callout(
                            "##ZrepLockedCallout",
                            MsrTone.Info,
                            "REQUIRES R&D: ZFS SNAPSHOTS & ASYNC REPLICATION (FW T2)",
                            "Research 'ZFS Snapshots & Async Replication' on Track 4B in your R&D Lab to pair a Primary zpool with a Replica backup zpool.");
                        return;
                    }

                    if (isTargetOfAnother)
                    {
                        MsrKit.Callout(
                            "##ZrepTargetCallout",
                            MsrTone.Info,
                            "BACKUP TARGET ZPOOL (MANY-TO-1 SUPPORTED)",
                            $"'{primaryDisp}' is receiving asynchronous ZFS snapshots from {_incomingStreams.Count} Primary zpool(s) (1.08x capacity reservation). Outbound replication chains are blocked; manage incoming streams or execute Failover below.");

                        if (_incomingStreams.Count > 0)
                        {
                            ImGui.Spacing();
                            for (int i = 0; i < _incomingStreams.Count; i++)
                            {
                                IncomingStreamInfo inc = _incomingStreams[i];
                                MsrZpoolReplicationState rs = inc.State;
                                bool incSyncing = rs != null && rs.IsSendingIncremental;
                                bool incLagging = rs != null && rs.HasValidSnapshot && !incSyncing && rs.SecondsSinceLastSnapshot > inc.RpoSeconds + 15f;
                                string statusStr = inc.CanPromote
                                    ? $"PRIMARY FAULTED · SNAP {rs.SecondsSinceLastSnapshot:F0}s OLD"
                                    : (rs != null && rs.IsSeeding)
                                        ? $"SEEDING {rs.SeedFraction * 100f:F0}% ({rs.LastReplRateGBps:F1} GB/s)"
                                        : (rs != null && rs.IsPausedStale)
                                            ? $"STALE ({Math.Max(1, Mathf.RoundToInt(rs.SecondsSinceLastSnapshot / 60f))}m ago)"
                                            : incSyncing
                                                ? (rs.SnapshotSendTotalGb > 0.01f
                                                    ? $"SYNCING SNAP {rs.SnapshotSendFraction * 100f:F0}% ({rs.LastReplRateGBps:F1} GB/s)"
                                                    : $"SYNCING SNAP ({rs.LastReplRateGBps:F1} GB/s)")
                                                : incLagging
                                                    ? $"LAGGING · {rs.SecondsSinceLastSnapshot:F0}s / {inc.RpoSeconds}s"
                                                    : (rs != null && rs.HasValidSnapshot)
                                                        ? $"SYNCED · {rs.SecondsSinceLastSnapshot:F0}s ago (RPO {inc.RpoSeconds}s)"
                                                        : $"ARMED (RPO {inc.RpoSeconds}s)";
                                Vector4 stCol = inc.CanPromote ? MsrImGuiStyle.StatusErr
                                              : (rs != null && rs.IsPausedStale) || incLagging ? MsrImGuiStyle.StatusWarn
                                              : (rs != null && rs.IsSeeding) || incSyncing ? MsrImGuiStyle.AccentCyan
                                              : (rs != null && rs.HasValidSnapshot) ? MsrImGuiStyle.StatusOk
                                              : MsrImGuiStyle.TextMuted;
                                float rsvTb = rs != null ? rs.ReservedReplicaTb : 0f;
                                string foPolicy = inc.AutoFailover ? "Auto-FO (12s)" : "Manual (~4s)";

                                ImGui.PushID(1000 + i);
                                string foLbl = $"Failover Here (~4s)##ZrepInFo_{i}";
                                string cfgLbl = $"Configure Primary...##ZrepInCfg_{i}";
                                float rowBtnsW = ctx.ViewOnly ? 0f
                                    : (inc.CanPromote ? MsrImGuiWidgets.MeasureButtonWidth(foLbl) + 6f : 0f) +
                                      MsrImGuiWidgets.MeasureButtonWidth(cfgLbl);

                                // Line 1: Primary pool label + right-aligned action buttons (never clips even at 620px width!)
                                MsrKit.CellAlignText();
                                MsrImGuiWidgets.TextEllipsis(
                                    inc.CanPromote ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentViolet,
                                    $"{inc.PrimaryDisplay}  ->",
                                    Mathf.Max(90f, availW - rowBtnsW - 14f));

                                if (!ctx.ViewOnly)
                                {
                                    ImGui.SameLine();
                                    MsrImGuiWidgets.AlignRight(rowBtnsW + padR, minGap: 8f);
                                    if (inc.CanPromote)
                                    {
                                        if (MsrImGuiWidgets.Button(foLbl, MsrImGuiStyle.ToneOrange))
                                        {
                                            DispatchPoolOpForPool(ctx, snap, grp, inc.PrimaryPoolKey, MsrStoragePoolOp.FailoverToReplica, string.Empty, 60, false,
                                                $"Failover initiated: promoting '{primaryDisp}' for '{inc.PrimaryDisplay}' (~4s RTO).");
                                            ImGui.PopID();
                                            return;
                                        }
                                        ImGui.SameLine(0f, 6f);
                                    }
                                    if (MsrImGuiWidgets.Button(cfgLbl, MsrImGuiStyle.ToneDark))
                                    {
                                        Action<string, Vector4> savedCb = _onApplied;
                                        Open(snap, grp.GroupName, inc.PrimaryPoolKey, savedCb);
                                        ImGui.PopID();
                                        return;
                                    }
                                }

                                // Line 2: Status, reserved TB & policy wrapped cleanly inside card width
                                ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + availW);
                                MsrImGuiWidgets.TextColored(stCol, $"   {statusStr}");
                                ImGui.SameLine(0f, 8f);
                                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"· {MsrHardwareSpecs.FormatStorageTb(rsvTb)} rsv · {foPolicy}");
                                ImGui.PopTextWrapPos();
                                if (i + 1 < _incomingStreams.Count)
                                    ImGui.Spacing();
                                ImGui.PopID();
                            }
                        }
                        return;
                    }

                    if (activePair && liveState != null)
                    {
                        string tgtDisp = MsrStorageArrayMath.FormatPoolDisplayName(curTargetStored);
                        bool isSyncingInc = liveState.IsSendingIncremental;
                        bool isLaggingInc = liveState.HasValidSnapshot && !isSyncingInc && liveState.SecondsSinceLastSnapshot > curRpoSec + 15f;
                        string snapAge = isSyncingInc
                            ? (liveState.SnapshotSendTotalGb > 0.01f
                                ? $"Syncing snapshot {liveState.SnapshotSendFraction * 100f:F0}% ({liveState.SnapshotSendRemainingGb:F0} GB left)"
                                : "Syncing incremental snapshot")
                            : liveState.HasValidSnapshot
                                ? (isLaggingInc
                                    ? $"Lagging ({liveState.SecondsSinceLastSnapshot:F0}s / {curRpoSec}s RPO)"
                                    : $"Last snap {liveState.SecondsSinceLastSnapshot:F0}s ago")
                                : $"Seeding {liveState.SeedDoneGb:F0}/{liveState.SeedTotalGb:F0} GB ({liveState.SeedFraction * 100f:F0}%)";
                        string rateTxt = liveState.LastReplRateGBps > 0.01f ? $" · {liveState.LastReplRateGBps:F1} GB/s" : string.Empty;
                        string rsvTxt = liveState.ReservedReplicaTb > 0.01f
                            ? $" · Reserved {MsrHardwareSpecs.FormatStorageTb(liveState.ReservedReplicaTb)} on '{tgtDisp}'"
                            : string.Empty;

                        ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + availW);
                        MsrImGuiWidgets.TextColored(
                            (liveState.IsPausedStale || isLaggingInc) ? MsrImGuiStyle.StatusWarn
                            : isSyncingInc ? MsrImGuiStyle.AccentCyan
                            : MsrImGuiStyle.TextPrimary,
                            $"Primary '{primaryDisp}'  ->  Replica '{tgtDisp}'  ·  RPO {curRpoSec}s  ·  {snapAge}{rateTxt}{rsvTxt}");
                        if (curAutoFo)
                        {
                            string afSub = liveState.PrimaryOfflineSeconds > 0.1f
                                ? $"Auto-Failover armed — Primary fault countdown {liveState.PrimaryOfflineSeconds:F1}s / 12.0s"
                                : "Auto-Failover armed — promotes automatically after 12s Primary outage while Replica is online.";
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, afSub);
                        }
                        ImGui.PopTextWrapPos();

                        // Emergency Disaster Recovery actions when valid snapshot exists
                        bool canSalvage = MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(liveState);
                        if (canSalvage && !ctx.ViewOnly)
                        {
                            InspectPoolDrReadiness(snap, grp, _primaryPoolKey, out bool hasFaultedContract, out bool hasOnlineShelf, out bool hasOfflineShelf);
                            bool primaryEmergency = hasFaultedContract || hasOfflineShelf;
                            bool canLanRestore = hasFaultedContract && hasOnlineShelf;

                            ImGui.Spacing();
                            if (primaryEmergency)
                            {
                                _confirmManualFailover = false;
                                if (MsrImGuiWidgets.Button($"Failover to '{tgtDisp}' (~4s RTO)##ZrepFailoverBtn", MsrImGuiStyle.ToneOrange))
                                {
                                    DispatchPoolOp(ctx, snap, grp, MsrStoragePoolOp.FailoverToReplica, string.Empty, 60, false,
                                        $"Failover initiated: promoting '{tgtDisp}' (~4s RTO).");
                                    return;
                                }
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint($"Immediately promote Replica '{tgtDisp}' to live Primary (~4.0s RTO + RPO rollback) and unlink faulted Primary.", MsrHintTone.Warn, "FAILOVER");
                            }
                            else if (!_confirmManualFailover)
                            {
                                if (MsrImGuiWidgets.Button($"Manual Failover to '{tgtDisp}'...##ZrepManFoArm", MsrImGuiStyle.ToneDark))
                                    _confirmManualFailover = true;
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint($"Primary '{primaryDisp}' is healthy. Click to arm a planned/manual Failover cutover (~4.0s RTO + up to RPO rollback) and unlink Primary.", MsrHintTone.Warn, "MANUAL FAILOVER");
                            }
                            else
                            {
                                if (MsrImGuiWidgets.Button($"Confirm Failover to '{tgtDisp}' (~4s)##ZrepManFoGo", MsrImGuiStyle.ToneOrange))
                                {
                                    _confirmManualFailover = false;
                                    DispatchPoolOp(ctx, snap, grp, MsrStoragePoolOp.FailoverToReplica, string.Empty, 60, false,
                                        $"Manual failover initiated: promoting '{tgtDisp}' (~4s RTO).");
                                    return;
                                }
                                ImGui.SameLine(0f, 6f);
                                if (MsrImGuiWidgets.Button("Cancel##ZrepManFoCancel", MsrImGuiStyle.ToneDark))
                                    _confirmManualFailover = false;
                            }

                            ImGui.SameLine(0f, 8f);
                            if (!canLanRestore) ImGui.BeginDisabled(true);
                            if (MsrImGuiWidgets.Button("Restore Primary from Replica (LAN)##ZrepRestoreBtn", MsrImGuiStyle.TonePrimary) && canLanRestore)
                            {
                                DispatchPoolOp(ctx, snap, grp, MsrStoragePoolOp.RestoreFromReplica, string.Empty, 60, false,
                                    $"Started local LAN/SAN restore of '{primaryDisp}' from '{tgtDisp}'.");
                                return;
                            }
                            if (!canLanRestore) ImGui.EndDisabled();
                            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                            {
                                string restTip = canLanRestore
                                    ? "Restore faulted ZVOLs back onto repaired Primary locally at LAN/SAN speed (5-40 GB/s) instead of slow WAN Resync."
                                    : !hasFaultedContract
                                        ? $"Primary '{primaryDisp}' has no faulted ZVOLs awaiting restore."
                                        : $"Primary '{primaryDisp}' has no online healthy VDEV yet — replace failed SSDs / power on Primary first.";
                                MsrImGuiWidgets.SetHoverHint(restTip, MsrHintTone.Info, "LAN RESTORE");
                            }
                        }
                    }
                    else
                    {
                        ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + availW);
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.TextMuted,
                            "Async replication is Off (0 overhead). Pair with a separate zpool (ideally in a 2nd 12U Rack) to intercept whole-host data-loss breaches and recover in ~4s.");
                        ImGui.PopTextWrapPos();
                    }
                });
        }

        private void DrawTargetPickerCard(MsrConsoleContext ctx, string primaryDisp, bool unlocked, bool isTargetOfAnother)
        {
            bool canEdit = unlocked && !isTargetOfAnother && !ctx.ViewOnly;
            MsrImGuiWidgets.FramedCard(
                "ZpoolRepTargetCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                MsrImGuiStyle.Border,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "REPLICA TARGET ZPOOL (SAME CLUSTER · RESERVES 1.08x PRIMARY LIVE TB)");
                    ImGui.Spacing();

                    if (!canEdit) ImGui.BeginDisabled(true);

                    // "Off" option
                    bool isOff = string.IsNullOrEmpty(_selectedTargetStored);
                    if (ImGui.RadioButton("Off — No asynchronous replication (0 background I/O or reservation)##ZrepTgtOff", isOff) && canEdit)
                    {
                        _selectedTargetStored = string.Empty;
                        _selectedAutoFailover = false;
                    }

                    if (_candidates.Count == 0)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.StatusWarn,
                            "No other zpool exists in this cluster yet — create a 2nd zpool (e.g. BACKUP-POOL) first.");
                    }
                    else
                    {
                        for (int i = 0; i < _candidates.Count; i++)
                        {
                            TargetCandidate c = _candidates[i];
                            string storedVal = string.IsNullOrEmpty(c.PoolKey) ? "Default" : c.PoolKey;
                            bool sel = !isOff && string.Equals(
                                MsrStorageArrayMath.SanitizePoolName(_selectedTargetStored), c.PoolKey, StringComparison.OrdinalIgnoreCase);

                            if (c.Blocked) ImGui.BeginDisabled(true);
                            string lbl = $"{c.DisplayName}  ({c.OnlineCount}/{c.ShelfCount} VDEVs online · {MsrHardwareSpecs.FormatStorageTb(c.FreePhysTb)} free / {MsrHardwareSpecs.FormatStorageTb(c.UsableTb)} usable)##ZrepTgt_{i}";
                            if (ImGui.RadioButton(lbl, sel) && !c.Blocked && canEdit)
                            {
                                _selectedTargetStored = storedVal;
                            }
                            if (c.Blocked)
                            {
                                ImGui.EndDisabled();
                                ImGui.SameLine(0f, 8f);
                                float reasonBudget = Mathf.Max(40f, ImGui.GetContentRegionAvail().x - padR);
                                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusWarn, c.BlockReason, reasonBudget);
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint(
                                        "This zpool already replicates outbound to another pool. Replication chains (A -> B -> C) are not allowed.",
                                        MsrHintTone.Warn, "NO CHAINS");
                            }
                        }
                    }

                    if (!canEdit) ImGui.EndDisabled();
                });
        }

        private void DrawScheduleCard(MsrConsoleContext ctx, bool unlocked, bool isTargetOfAnother)
        {
            bool activeTarget = !string.IsNullOrEmpty(_selectedTargetStored);
            bool canEdit = unlocked && !isTargetOfAnother && activeTarget && !ctx.ViewOnly;

            MsrImGuiWidgets.FramedCard(
                "ZpoolRepSchedCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                activeTarget ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.BorderSubtle,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "SNAPSHOT SCHEDULE (RPO) & FAILOVER POLICY");
                    ImGui.Spacing();

                    if (!canEdit) ImGui.BeginDisabled(true);

                    DrawRpoButton("Standard (RPO 120s)##ZrepRpo120", 120, canEdit);
                    ImGui.SameLine(0f, 8f);
                    DrawRpoButton("Tight (RPO 60s)##ZrepRpo60", 60, canEdit);
                    ImGui.SameLine(0f, 8f);
                    DrawRpoButton("Aggressive (RPO 30s)##ZrepRpo30", 30, canEdit);

                    ImGui.Spacing();
                    bool af = _selectedAutoFailover;
                    if (ImGui.Checkbox("Enable Auto-Failover (auto-promotes Replica after 12s Primary outage while Replica is online)##ZrepAutoFo", ref af) && canEdit)
                    {
                        _selectedAutoFailover = af;
                    }
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    {
                        MsrImGuiWidgets.SetHoverHint(
                            "Opt-in (default Off). Debounces 12s (+ 3s rack PSU hold-up on blackout) and ONLY fires while Replica zpool itself is online with sufficient free room.",
                            MsrHintTone.Info, "AUTO-FAILOVER");
                    }

                    if (!canEdit) ImGui.EndDisabled();
                });
        }

        private void DrawRpoButton(string label, int rpoSec, bool enabled)
        {
            bool sel = _selectedRpoSec == rpoSec;
            MsrButtonTone tone = sel ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark;
            if (MsrImGuiWidgets.Button(label, tone) && enabled)
                _selectedRpoSec = rpoSec;
        }

        private void DrawFooterBar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string primaryDisp,
            bool unlocked,
            string curTargetStored,
            int curRpoSec,
            bool curAutoFo,
            bool isTargetOfAnother)
        {
            if (isTargetOfAnother)
            {
                float closeW = MsrImGuiWidgets.MeasureButtonWidth("Close");
                MsrKit.CellAlignText();
                MsrImGuiWidgets.TextEllipsis(
                    MsrImGuiStyle.TextMuted,
                    $"Backup Target receiving {_incomingStreams.Count} stream(s) — select 'Configure Primary...' above to change schedules.",
                    Mathf.Max(80f, ImGui.GetContentRegionAvail().x - closeW - 18f));
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(closeW + 6f, minGap: 8f);
                if (MsrImGuiWidgets.Button("Close##ZrepCloseBkp", MsrImGuiStyle.ToneDark))
                    Close();
                return;
            }

            bool changed = !string.Equals(
                               MsrStorageArrayMath.SanitizePoolName(_selectedTargetStored),
                               MsrStorageArrayMath.SanitizePoolName(curTargetStored), StringComparison.OrdinalIgnoreCase) ||
                           (string.IsNullOrEmpty(_selectedTargetStored) != string.IsNullOrEmpty(curTargetStored)) ||
                           (!string.IsNullOrEmpty(_selectedTargetStored) && (_selectedRpoSec != curRpoSec || _selectedAutoFailover != curAutoFo));

            bool canApply = !ctx.ViewOnly && !isTargetOfAnother && changed &&
                            (unlocked || string.IsNullOrEmpty(_selectedTargetStored));

            string summary = string.IsNullOrEmpty(_selectedTargetStored)
                ? $"Disable replication on '{primaryDisp}'"
                : $"'{primaryDisp}' -> '{MsrStorageArrayMath.FormatPoolDisplayName(_selectedTargetStored)}' · RPO {_selectedRpoSec}s" + (_selectedAutoFailover ? " · Auto-Failover" : " · Manual Failover");

            float cancelW = MsrImGuiWidgets.MeasureButtonWidth("Cancel");
            float applyW = MsrImGuiWidgets.MeasureButtonWidth("Apply Replication##ZrepApply") + 4f;
            float btnsW = cancelW + 8f + applyW + 6f;
            float availW = ImGui.GetContentRegionAvail().x;

            MsrKit.CellAlignText();
            MsrImGuiWidgets.TextEllipsis(changed ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted, summary, Mathf.Max(80f, availW - btnsW - 12f));
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(btnsW, minGap: 8f);

            if (MsrImGuiWidgets.Button("Cancel##ZrepCancel", MsrImGuiStyle.ToneDark))
            {
                Close();
                return;
            }
            ImGui.SameLine(0f, 8f);
            if (!canApply) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button("Apply Replication##ZrepApply", MsrImGuiStyle.ToneOk) && canApply)
            {
                DispatchPoolOp(ctx, snap, grp, MsrStoragePoolOp.ConfigureReplication, _selectedTargetStored, _selectedRpoSec, _selectedAutoFailover, summary);
            }
            if (!canApply) ImGui.EndDisabled();
        }

        private void DispatchPoolOp(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            MsrStoragePoolOp op,
            string destPool,
            int rpoSec,
            bool autoFo,
            string defaultMsg)
        {
            DispatchPoolOpForPool(ctx, snap, grp, _primaryPoolKey, op, destPool, rpoSec, autoFo, defaultMsg);
        }

        private void DispatchPoolOpForPool(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string sourcePoolKey,
            MsrStoragePoolOp op,
            string destPool,
            int rpoSec,
            bool autoFo,
            string defaultMsg)
        {
            if (ctx.GuardPreviewMutation(defaultMsg)) return;

            string msg = defaultMsg;
            Vector4 col = MsrImGuiStyle.StatusOk;
            MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(snap);
            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
            {
                ctx.Motherboard.SendStoragePoolAction(
                    anchor, op, grp.GroupName, sourcePoolKey,
                    MsrPlacementPolicy.Balanced, null, 0, MsrRaidMode.Raid5,
                    destPool, MsrStoragePoolRedundancyMode.SingleHostOpenZfs, rpoSec, autoFo);
            }
            else
            {
                if (MsrHypervisorEngine.ExecuteStoragePoolAction(
                        snap.ScopeId, grp.GroupName, op, sourcePoolKey,
                        MsrPlacementPolicy.Balanced, null, 0, out string fb,
                        MsrRaidMode.Raid5, destPool, MsrStoragePoolRedundancyMode.SingleHostOpenZfs, rpoSec, autoFo))
                {
                    if (!string.IsNullOrEmpty(fb)) msg = fb;
                }
                else if (!string.IsNullOrEmpty(fb))
                {
                    msg = fb;
                    col = MsrImGuiStyle.StatusWarn;
                }
            }

            Action<string, Vector4> cb = _onApplied;
            ctx.RequestRefresh();
            Close();
            cb?.Invoke(msg, col);
        }

        private static void InspectPoolDrReadiness(
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string poolKey,
            out bool hasFaultedContract,
            out bool hasOnlineShelf,
            out bool hasOfflineShelf)
        {
            hasFaultedContract = false;
            hasOnlineShelf = false;
            hasOfflineShelf = false;
            string cleanPool = MsrStorageArrayMath.SanitizePoolName(poolKey);

            for (int m = 0; m < grp.Members.Count; m++)
            {
                MsrGroupMemberSnapshot mem = grp.Members[m];
                MsrUnitSnapshot u = mem?.Unit;
                if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName), cleanPool, StringComparison.OrdinalIgnoreCase))
                    continue;
                bool rackOff = mem.Rack != null && (!mem.Rack.IsOnline || mem.Rack.IsHalted);
                if (rackOff || u.ArrayHealth == MsrArrayHealth.Offline)
                {
                    hasOfflineShelf = true;
                    continue;
                }
                if (u.IsDraining || u.IsInMaintenance) continue;
                if (u.ArrayHealth == MsrArrayHealth.Empty || u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex) continue;
                float effTb = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                if (effTb > 0.05f)
                    hasOnlineShelf = true;
            }

            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            if (contracts == null) return;
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                if (c == null || !string.Equals(c.GroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!c.AwaitingReplicaFailover && !c.HasAnyVolumeNeedingResync) continue;

                bool touchesPool = false;
                if (!string.IsNullOrEmpty(c.PreferredStoragePool) &&
                    string.Equals(MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool), cleanPool, StringComparison.OrdinalIgnoreCase))
                {
                    touchesPool = true;
                }
                else if (c.VolumeExtents != null)
                {
                    for (int ei = 0; ei < c.VolumeExtents.Count && !touchesPool; ei++)
                    {
                        long sid = c.VolumeExtents[ei].StorageRefId;
                        for (int m = 0; m < grp.Members.Count; m++)
                        {
                            MsrUnitSnapshot u = grp.Members[m]?.Unit;
                            if (u != null && u.ReferenceId == sid &&
                                string.Equals(MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName), cleanPool, StringComparison.OrdinalIgnoreCase))
                            {
                                touchesPool = true;
                                break;
                            }
                        }
                    }
                }
                if (touchesPool)
                {
                    hasFaultedContract = true;
                    break;
                }
            }
        }

        private void RebuildCandidates(MsrNetworkSnapshot snap, MsrGroupSnapshot grp)
        {
            _candidates.Clear();
            _incomingStreams.Clear();
            _poolKeysScratch.Clear();
            MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(snap.ScopeId, grp.GroupName);

            _poolKeysScratch.Add(string.Empty);
            if (cfg != null)
            {
                for (int i = 0; i < cfg.StoragePools.Count; i++)
                {
                    string pk = MsrStorageArrayMath.SanitizePoolName(cfg.StoragePools[i].PoolName);
                    if (!string.IsNullOrEmpty(pk) && !ContainsIgnoreCase(_poolKeysScratch, pk))
                        _poolKeysScratch.Add(pk);
                }
            }
            for (int m = 0; m < grp.Members.Count; m++)
            {
                MsrUnitSnapshot u = grp.Members[m]?.Unit;
                if (u == null || u.Kind != MsrUnitKind.Storage2U) continue;
                string pk = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                if (!ContainsIgnoreCase(_poolKeysScratch, pk))
                    _poolKeysScratch.Add(pk);
            }

            string selectedKey = string.IsNullOrEmpty(_selectedTargetStored)
                ? null
                : MsrStorageArrayMath.SanitizePoolName(_selectedTargetStored);

            for (int pi = 0; pi < _poolKeysScratch.Count; pi++)
            {
                string pk = _poolKeysScratch[pi];
                if (string.Equals(pk, _primaryPoolKey, StringComparison.OrdinalIgnoreCase))
                    continue;

                MsrStoragePoolRedundancyMode candRedMode = MsrHypervisorEngine.GetStoragePoolRedundancyMode(snap.ScopeId, grp.GroupName, pk);
                int total = 0, online = 0;
                float sumTb = 0f, max1 = 0f, max2 = 0f;
                float liveRawTb = 0f;
                for (int m = 0; m < grp.Members.Count; m++)
                {
                    MsrGroupMemberSnapshot mem = grp.Members[m];
                    if (mem?.Unit == null || mem.Unit.Kind != MsrUnitKind.Storage2U) continue;
                    if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(mem.Unit.ArrayPoolName), pk, StringComparison.OrdinalIgnoreCase))
                        continue;
                    total++;
                    liveRawTb += mem.Unit.ArrayLiveUsedTb;
                    bool isOn = (mem.Rack == null || (mem.Rack.IsOnline && !mem.Rack.IsHalted)) &&
                                mem.Unit.ArrayHealth != MsrArrayHealth.Offline &&
                                mem.Unit.ArrayHealth != MsrArrayHealth.Empty &&
                                mem.Unit.ArrayRebuildingBayIndex != MsrStorageArrayState.VdevFormatInitIndex;
                    if (isOn)
                    {
                        online++;
                        float u = mem.Unit.ArrayUsableTb > 0.01f ? mem.Unit.ArrayUsableTb : mem.Unit.Specs.StorageTb;
                        sumTb += u;
                        if (u >= max1) { max2 = max1; max1 = u; }
                        else if (u > max2) max2 = u;
                    }
                }

                // Always collect incoming Primary streams BEFORE skipping 0-shelf Default as an outbound target,
                // so wiping out Default zpool's last shelf never hides its Failover Here (~4s) button on the Backup Target!
                MsrHypervisorEngine.GetStoragePoolReplicationConfig(
                    snap.ScopeId, grp.GroupName, pk,
                    out string candTgtStored, out int candRpo, out bool candAutoFo);
                if (!string.IsNullOrEmpty(candTgtStored) &&
                    string.Equals(MsrStorageArrayMath.SanitizePoolName(candTgtStored), _primaryPoolKey, StringComparison.OrdinalIgnoreCase))
                {
                    MsrZpoolReplicationState st = MsrHypervisorEngine.FindReplicationState(snap.ScopeId, grp.GroupName, pk);
                    InspectPoolDrReadiness(snap, grp, pk, out bool pFault, out _, out bool pOff);
                    bool canProm = (pFault || pOff || total == 0) && MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(st);
                    _incomingStreams.Add(new IncomingStreamInfo(
                        pk,
                        MsrStorageArrayMath.FormatPoolDisplayName(pk),
                        candRpo,
                        candAutoFo,
                        st,
                        pFault || pOff || total == 0,
                        canProm));
                }

                bool isSelected = selectedKey != null && string.Equals(pk, selectedKey, StringComparison.OrdinalIgnoreCase);
                if (string.IsNullOrEmpty(pk) && total == 0 && !isSelected)
                    continue;

                int rf = MsrStorageHaMirrorMath.GetReplicationFactor(candRedMode);
                float usableTb = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(sumTb, max1, max2, online, candRedMode);
                float effLiveTb = liveRawTb / rf;
                float freePhysTb = Mathf.Max(0f, usableTb - effLiveTb);

                bool hasOutbound = cfg != null && cfg.HasOutboundReplication(pk);
                bool blocked = hasOutbound;
                string blockReason = hasOutbound ? "(Replicating outbound)" : string.Empty;

                _candidates.Add(new TargetCandidate(
                    pk,
                    MsrStorageArrayMath.FormatPoolDisplayName(pk),
                    total, online, usableTb, freePhysTb, blocked, blockReason));
            }
        }

        private static bool ContainsIgnoreCase(List<string> list, string key)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
