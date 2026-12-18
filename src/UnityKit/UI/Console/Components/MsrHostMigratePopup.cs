using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Unified centered modal (<see cref="IMsrPopupWindow"/>) for both:
    /// <list type="number">
    /// <item><b>Host VM Migration</b> (<see cref="Open"/>): 2-pane workbench with per-VM selection on the left,
    /// full-height clock-tier-aware cluster peer table on the right, 1-click Auto-Migrate, and bulk Unpin.</item>
    /// <item><b>Single-VM Move &amp; Pinning</b> (<see cref="OpenForVm"/>): clean centered host picker sorted
    /// best-fit &amp; full-clock first, replacing the cramped corner context popup.</item>
    /// </list>
    /// </summary>
    internal sealed class MsrHostMigratePopup : IMsrPopupWindow
    {
        private enum PopupMode
        {
            HostMigrate = 0,
            SingleVm = 1
        }

        private struct HostedVmEntry
        {
            public MsrVmInstance Vm;
            public MsrActiveContract Owner;
            public int Tier;
            public float Weight;
        }

        private struct PeerTargetRow
        {
            public MsrGroupMemberSnapshot Member;
            public MsrUnitSnapshot Unit;
            public bool RackOnline;
            public bool HostReady;
            public bool IsCurrent;
            public int FreeCpu;
            public int FreeRam;
            public int FreeGpu;
            public int FreeVram;
            public int VmCount;
            public float DelayMs;
            public int FitCount;
            public int ClockCapCount;
            public bool MeetsSingleClock;
            public float SortScore;
        }

        private struct SimPeerPool
        {
            public long HostRefId;
            public int FreeCpu;
            public int FreeRam;
            public int FreeGpu;
            public int FreeVram;
            public bool HasGpu;
            public float AvgCpuClockGhz;
            public float AvgGpuClockGhz;
            public float DelayMs;
            public MsrHostAffinityRole AffinityRole;
        }

        private struct PlannedMove
        {
            public int ContractId;
            public int VmId;
            public long TargetHostRefId;
        }

        private bool _isOpen;
        private int _focusVersion;
        private bool _pendingWindowSize;
        private PopupMode _mode = PopupMode.HostMigrate;

        // Host Migrate state
        private long _scopeId;
        private long _rackRefId;
        private long _hostRefId;
        private bool _initializedHostSelection;
        private readonly HashSet<int> _selectedVmIds = new HashSet<int>();

        // Single-VM Move state
        private int _singleContractId;
        private int _singleVmId;
        private bool _onlyFullClock;

        // Shared controls
        private bool _pinOnTarget;
        private bool _onlyFittingPeers;
        private string _hostFilter = string.Empty;
        private MsrTimedBanner _feedback;

        // Reusable zero-GC scratch buffers
        private readonly List<HostedVmEntry> _hostVmsBuf = new List<HostedVmEntry>(24);
        private readonly List<HostedVmEntry> _selectedVmsBuf = new List<HostedVmEntry>(24);
        private readonly List<PeerTargetRow> _peerRowsBuf = new List<PeerTargetRow>(16);
        private readonly List<SimPeerPool> _simPoolsBuf = new List<SimPeerPool>(16);
        private readonly List<PlannedMove> _autoPlanBuf = new List<PlannedMove>(24);
        private readonly MsrTableColumn[] _hostCols = new MsrTableColumn[6];
        private readonly MsrTableColumn[] _singleCols = new MsrTableColumn[6];

        public string WindowId => "MsrHostMigratePopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Open(MsrNetworkSnapshot snap, MsrRackSnapshot rack, MsrUnitSnapshot hostUnit)
        {
            if (snap == null || hostUnit == null || !hostUnit.IsCompute) return;
            _mode = PopupMode.HostMigrate;
            _scopeId = snap.ScopeId;
            _rackRefId = rack != null ? rack.ReferenceId : 0L;
            _hostRefId = hostUnit.ReferenceId;
            _singleContractId = 0;
            _singleVmId = 0;
            _initializedHostSelection = false;
            _selectedVmIds.Clear();
            _pinOnTarget = false;
            _onlyFittingPeers = false;
            _onlyFullClock = false;
            _hostFilter = string.Empty;
            _feedback.Clear();
            _pendingWindowSize = true;
            _isOpen = true;
            _focusVersion++;
        }

        public void OpenForVm(MsrConsoleContext ctx, MsrVmInstance vm, MsrActiveContract ownerContract = null)
        {
            if (ctx == null || vm == null || vm.VmId <= 0) return;
            MsrActiveContract owner = ownerContract ?? MsrVmTableView.ResolveOwnerContract(ctx, vm);
            if (owner == null) return;

            _mode = PopupMode.SingleVm;
            _singleContractId = owner.ContractId;
            _singleVmId = vm.VmId;
            _hostRefId = vm.HostComputeRefId;
            _rackRefId = 0L;
            _scopeId = ctx.Snapshot != null ? ctx.Snapshot.ScopeId : 0L;
            _pinOnTarget = false;
            _onlyFittingPeers = false;
            _onlyFullClock = false;
            _hostFilter = string.Empty;
            _feedback.Clear();
            _pendingWindowSize = true;
            _isOpen = true;
            _focusVersion++;
        }

        public void Close()
        {
            _isOpen = false;
            _hostRefId = 0L;
            _rackRefId = 0L;
            _scopeId = 0L;
            _singleContractId = 0;
            _singleVmId = 0;
            _initializedHostSelection = false;
            _selectedVmIds.Clear();
            _hostFilter = string.Empty;
            _feedback.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            Close();
            return true;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null || ctx.Snapshot == null) return;

            if (_mode == PopupMode.SingleVm)
                DrawSingleVmWindow(ctx);
            else
                DrawHostMigrateWindow(ctx);
        }

        // =====================================================================
        // MODE 1: SINGLE-VM LIVE MIGRATION & PINNING WORKBENCH
        // =====================================================================
        private void DrawSingleVmWindow(MsrConsoleContext ctx)
        {
            MsrActiveContract owner = FindActiveContractById(ctx, _singleContractId);
            MsrVmInstance vm = FindVmInContract(owner, _singleVmId);
            if (owner == null || vm == null || vm.Status == MsrVmStatus.ShuttingDown)
            {
                Close();
                return;
            }

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1380f, 860f, sw * 0.92f);
            float h = Mathf.Clamp(740f, 480f, sh * 0.88f);

            ImGuiCond cond = _pendingWindowSize ? ImGuiCond.Always : ImGuiCond.Appearing;
            _pendingWindowSize = false;
            ImGui.SetNextWindowSize(new Vector2(w, h), cond);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), cond);
            ImGui.SetNextWindowSizeConstraints(new Vector2(680f, 400f), new Vector2(sw * 0.94f, sh * 0.90f));

            bool keepOpen = _isOpen;
            string title = $"Move VM — {vm.Name}###MsrHostMigratePopup";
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
                    DrawSingleVmBody(ctx, owner, vm);
                }
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawSingleVmBody(MsrConsoleContext ctx, MsrActiveContract owner, MsrVmInstance vm)
        {
            _feedback.Draw();
            if (_feedback.IsActive) ImGui.Spacing();

            bool clockCapped = vm.IsCpuClockCapped || (vm.GpuCores > 0 && vm.IsGpuClockCapped);
            string stTxt = vm.HostComputeRefId == 0L ? "UNPLACED"
                         : clockCapped ? "CLOCK CAP"
                         : vm.IsHostPinned ? "PINNED"
                         : "RUNNING";
            MsrTone stTone = vm.HostComputeRefId == 0L ? MsrTone.Warn
                           : clockCapped ? MsrTone.Warn
                           : vm.IsHostPinned ? MsrTone.Info
                           : MsrTone.Ok;

            // Header: Bold VM title + status pill
            MsrKit.EntityTitle(vm.Name, stTxt, stTone);

            float refCpuGhz = MsrComputePhysics.GetRefCpuClockGhz(owner.Tier);
            float refGpuGhz = MsrComputePhysics.GetRefGpuClockGhz(owner.Tier);
            string gpuPart = vm.GpuCores > 0 ? $" · {vm.GpuCores} vGPU/{vm.GpuVramGb}G" : string.Empty;
            string reqClk = vm.GpuCores > 0
                ? $"Req {refCpuGhz:F1}G CPU / {refGpuGhz:F1}G GPU"
                : $"Req {refCpuGhz:F1} GHz";

            MsrKit.BeginTagRow();
            MsrKit.RowTag($"T{owner.Tier}", MsrImGuiStyle.GetTierVec(owner.Tier));
            MsrKit.RowTag(owner.Title, MsrTone.Neutral);
            MsrKit.RowTag($"{vm.CpuCores}v · {MsrHardwareSpecs.FormatCapacityGb(vm.RamGb)}{gpuPart}", MsrTone.Neutral);
            MsrKit.RowTag(reqClk, clockCapped ? MsrTone.Warn : MsrTone.Info);
            if (vm.HostComputeRefId != 0L)
            {
                string curHostStr = string.IsNullOrEmpty(vm.HostRackName)
                    ? $"On {vm.HostComputeName}"
                    : $"On {vm.HostComputeName} ({vm.HostRackName})";
                MsrKit.RowTag(curHostStr, vm.IsHostPinned ? MsrTone.Info : MsrTone.Neutral);
            }
            MsrKit.EndTagRow();

            ImGui.Spacing();

            // Quick Current-Host Controls + Destination Filter Bar
            if (vm.HostComputeRefId != 0L)
            {
                if (!vm.IsHostPinned)
                {
                    if (ctx.ControlButton("Pin to Current Host##svmPinCur", MsrImGuiStyle.TonePrimary))
                    {
                        ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, vm.HostComputeRefId, pinned: true);
                        _feedback.Show($"Pinned '{vm.Name}' to '{vm.HostComputeName}'.", 3.5f, MsrImGuiStyle.AccentCyan);
                        ctx.RequestRefresh();
                    }
                }
                else
                {
                    if (ctx.ControlButton("Unpin (Allow Auto-DRS)##svmUnpinCur", MsrImGuiStyle.ToneOrange))
                    {
                        ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, 0L, pinned: false);
                        _feedback.Show($"Unpinned '{vm.Name}' — Auto-DRS & Rebalance enabled.", 3.5f, MsrImGuiStyle.AccentCyan);
                        ctx.RequestRefresh();
                    }
                }

                MsrRackSnapshot curHostRack = ctx.FindRackContainingUnit(vm.HostComputeRefId);
                if (curHostRack != null)
                {
                    ImGui.SameLine(0f, 6f);
                    bool locatingHost = MsrLocateBeacon.IsTargetUnit(vm.HostComputeRefId);
                    string locLbl = locatingHost ? "Stop Locate##svmLoc" : "Locate in 3D##svmLoc";
                    if (MsrImGuiWidgets.Button(locLbl, locatingHost ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    {
                        if (locatingHost) MsrLocateBeacon.Stop();
                        else MsrLocateBeacon.StartLocateUnit(curHostRack.ReferenceId, vm.HostComputeRefId, $"{vm.HostComputeName} ({vm.HostRackName})");
                    }
                }

                ImGui.SameLine(0f, 14f);
            }

            ImGui.Checkbox("Pin after moving##svmPinDst", ref _pinOnTarget);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint("When checked, moving pins the VM to the chosen host (excluded from Auto-DRS & Rebalance).", MsrHintTone.Info, "PIN");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            MsrVmTableView.ResolveSiteAndGroupForContract(ctx, owner, out MsrNetworkSnapshot siteSnap, out MsrGroupSnapshot grp);
            if (grp == null)
            {
                MsrKit.EmptyState(
                    $"Cluster '{owner.GroupName}' Not Found",
                    "This VM's cluster is not reachable on the current datacenter network.");
                float padY = ImGui.GetContentRegionAvail().y - (MsrImGuiWidgets.FrameHeight + MsrImGuiWidgets.LineHeight + 28f);
                if (padY > 0f) ImGui.Dummy(new Vector2(0f, padY));
                DrawFooterCloseOnly();
                return;
            }

            int ovc = MsrHypervisorEngine.GetGroupOvercommitRatio(
                MsrHypervisorEngine.GetNetworkScopeId(siteSnap), grp.GroupName);

            // Build & sort all compute hosts in the cluster
            BuildSingleVmPeerRows(grp, owner, vm, ovc, out int fullClockFitCount, out int totalPeers);

            // Search + Filter strip
            MsrImGuiWidgets.SearchInput("##svmHostSearch", ref _hostFilter, "Filter hosts...", 220f);
            ImGui.SameLine(0f, 8f);
            if (MsrNav.FilterChip($"All ({totalPeers})##svmAll", !_onlyFullClock))
                _onlyFullClock = false;
            ImGui.SameLine(0f, 4f);
            if (MsrNav.FilterChip($"Full Clock & Fits ({fullClockFitCount})##svmBest", _onlyFullClock))
                _onlyFullClock = !_onlyFullClock;

            string ovcNote = $"Cluster '{grp.GroupName}' · {ovc}:1 vCPU/vGPU";
            float noteW = ImGui.CalcTextSize(ovcNote).x;
            if (ImGui.GetContentRegionAvail().x > noteW + 24f)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(noteW, minGap: 12f);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, ovcNote);
            }

            ImGui.Spacing();

            // Main scrollable host table (generous height — fits ~10 hosts without cramping!)
            float footerH = MsrImGuiWidgets.FrameHeight + MsrImGuiWidgets.LineHeight + 28f;
            float tableH = Mathf.Max(180f, ImGui.GetContentRegionAvail().y - footerH);

            ImGuiStylePtr st = ImGui.GetStyle();
            float statusW = Mathf.Max(104f, MsrKit.MeasureCellStatus("BEST FIT") + st.CellPadding.x * 2f + 4f);
            float clkW = Mathf.Max(118f, ImGui.CalcTextSize(vm.GpuCores > 0 ? "3.7G / 3.0g" : "3.70 GHz").x + st.CellPadding.x * 2f + 10f);
            float delayW = Mathf.Max(82f, ImGui.CalcTextSize("+99 ms").x + st.CellPadding.x * 2f + 8f);
            string moveBtnSample = _pinOnTarget ? "Move & Pin" : "Move Here";
            float actW = Mathf.Max(122f, MsrImGuiWidgets.MeasureButtonWidth(moveBtnSample) + st.CellPadding.x * 2f + 8f);

            _singleCols[0] = MsrTableColumn.Status(statusW);
            _singleCols[1] = MsrTableColumn.Stretch("Compute Host", 1.35f);
            _singleCols[2] = MsrTableColumn.Fixed("Clock", clkW);
            _singleCols[3] = MsrTableColumn.Fixed("Delay", delayW);
            _singleCols[4] = MsrTableColumn.Stretch("Free Headroom", 1.00f);
            _singleCols[5] = MsrTableColumn.Actions(actW);

            if (MsrKit.BeginDataTable($"##SingleVmMoveTbl_{vm.VmId}", _singleCols, maxHeight: tableH, freezeHeader: true, alignToFrame: true))
            {
                bool anyRow = false;
                bool bestTagged = false;

                for (int i = 0; i < _peerRowsBuf.Count; i++)
                {
                    PeerTargetRow row = _peerRowsBuf[i];
                    MsrUnitSnapshot u = row.Unit;
                    string rkName = row.Member.Rack != null ? row.Member.Rack.DisplayName : "Rack";

                    if (_onlyFullClock && (row.IsCurrent || !row.HostReady || row.FitCount <= 0 || !row.MeetsSingleClock))
                        continue;

                    if (!string.IsNullOrEmpty(_hostFilter))
                    {
                        bool match = (u.DisplayName != null && u.DisplayName.IndexOf(_hostFilter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                     (rkName != null && rkName.IndexOf(_hostFilter, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (!match) continue;
                    }

                    anyRow = true;
                    bool isBest = !bestTagged && !row.IsCurrent && row.HostReady && row.FitCount > 0 && row.MeetsSingleClock;
                    if (isBest) bestTagged = true;

                    MsrKit.DataRow((int)(u.ReferenceId & 0x7FFFFFFF), selected: row.IsCurrent);

                    // Col 0: Status
                    if (row.IsCurrent)
                        MsrKit.CellStatusCol("CURRENT", MsrTone.Info);
                    else if (!row.RackOnline)
                        MsrKit.CellStatusCol("OFFLINE", MsrTone.Danger);
                    else if (u.IsDraining)
                        MsrKit.CellStatusCol("DRAIN", MsrTone.Info);
                    else if (u.IsInMaintenance)
                        MsrKit.CellStatusCol("MAINT", MsrTone.Warn);
                    else if (row.FitCount <= 0)
                        MsrKit.CellStatusCol("FULL", MsrTone.Danger, "Insufficient free vCPU, RAM, or GPU/VRAM headroom.");
                    else if (!row.MeetsSingleClock)
                        MsrKit.CellStatusCol("LOW CLK", MsrTone.Warn,
                            $"Host clock ({u.Specs.AvgCpuClockGhz:F2} GHz) is below Tier {owner.Tier} reference ({refCpuGhz:F2} GHz) — VM will be clock-capped.");
                    else if (isBest)
                        MsrKit.CellStatusCol("BEST FIT", MsrTone.Ok, "Top-ranked peer: meets full tier clock with best headroom & delay.");
                    else
                        MsrKit.CellStatusCol("READY", MsrTone.Ok);

                    // Col 1: Host + Rack + Role
                    ImGui.TableNextColumn();
                    MsrKit.CellAlignText();
                    string roleShort = u.AffinityRole != MsrHostAffinityRole.Any ? MsrHostAffinityHelper.FormatShort(u.AffinityRole) : null;
                    float roleW = roleShort != null ? MsrKit.MeasureTag(roleShort) + 8f : 0f;
                    float nameMaxW = Mathf.Max(60f, ImGui.GetContentRegionAvail().x - roleW);
                    float hostW = ImGui.CalcTextSize(u.DisplayName).x;
                    float rkW = ImGui.CalcTextSize(rkName).x;
                    if (hostW + rkW + 10f <= nameMaxW)
                    {
                        MsrImGuiWidgets.TextColored(row.HostReady ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted, u.DisplayName);
                        ImGui.SameLine(0f, 8f);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, rkName);
                    }
                    else
                    {
                        MsrImGuiWidgets.TextEllipsis(row.HostReady ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted,
                            $"{u.DisplayName} · {rkName}", nameMaxW);
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"{u.DisplayName} in {rkName}{(roleShort != null ? $" · {roleShort} role" : "")}", MsrHintTone.Info, "HOST");
                    if (roleShort != null)
                    {
                        ImGui.SameLine(0f, 8f);
                        MsrKit.Tag(roleShort, MsrTone.Neutral);
                    }

                    // Col 2: Clock
                    string clkStr = vm.GpuCores > 0
                        ? $"{u.Specs.AvgCpuClockGhz:F1}G / {u.Specs.AvgGpuClockGhz:F1}g"
                        : $"{u.Specs.AvgCpuClockGhz:F2} GHz";
                    Vector4 clkCol = !row.HostReady ? MsrImGuiStyle.TextMuted
                                   : row.MeetsSingleClock ? MsrImGuiStyle.StatusOk
                                   : MsrImGuiStyle.StatusWarn;
                    MsrKit.CellText(clkStr, clkCol,
                        row.MeetsSingleClock
                            ? $"Meets Tier {owner.Tier} clock ({refCpuGhz:F1} GHz CPU{(vm.GpuCores > 0 ? $" / {refGpuGhz:F1} GHz GPU" : "")})."
                            : $"Below Tier {owner.Tier} reference ({refCpuGhz:F1} GHz CPU{(vm.GpuCores > 0 ? $" / {refGpuGhz:F1} GHz GPU" : "")}) — VM will suffer clock cap!",
                        "CLOCK");

                    // Col 3: Delay
                    Vector4 dCol = !row.HostReady ? MsrImGuiStyle.TextMuted
                                 : row.DelayMs > 25f ? MsrImGuiStyle.StatusErr
                                 : row.DelayMs > 10f ? MsrImGuiStyle.StatusWarn
                                 : MsrImGuiStyle.TextSecondary;
                    MsrKit.CellRight($"+{row.DelayMs:F0} ms", dCol);

                    // Col 4: Free Headroom (show GPU headroom inline only when this VM uses GPU; full spec in tooltip)
                    string freeSummary = vm.GpuCores > 0
                        ? $"{row.FreeCpu}v · {MsrHardwareSpecs.FormatCapacityGb(row.FreeRam)} · {row.FreeGpu}g/{row.FreeVram}G"
                        : $"{row.FreeCpu}v · {MsrHardwareSpecs.FormatCapacityGb(row.FreeRam)} · {row.VmCount} VM";
                    string freeHint = u.Specs.GpuCores > 0
                        ? $"Free: {row.FreeCpu} vCPU, {MsrHardwareSpecs.FormatCapacityGb(row.FreeRam)} RAM, {row.FreeGpu} vGPU / {row.FreeVram} GB VRAM · {row.VmCount} active VM(s)."
                        : $"Free: {row.FreeCpu} vCPU, {MsrHardwareSpecs.FormatCapacityGb(row.FreeRam)} RAM · {row.VmCount} active VM(s).";
                    MsrKit.CellText(freeSummary,
                        row.FitCount > 0 ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted,
                        freeHint, "HEADROOM");

                    // Col 5: Action
                    ImGui.TableNextColumn();
                    if (row.IsCurrent)
                    {
                        MsrKit.CellAlignToFrame();
                        string curAct = vm.IsHostPinned ? "Unpin##svmCurAct" : "Pin Here##svmCurAct";
                        if (ctx.ControlButton(curAct, vm.IsHostPinned ? MsrImGuiStyle.ToneDark : MsrImGuiStyle.TonePrimary))
                        {
                            ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, vm.IsHostPinned ? 0L : u.ReferenceId, pinned: !vm.IsHostPinned);
                            _feedback.Show(vm.IsHostPinned ? $"Unpinned '{vm.Name}'." : $"Pinned '{vm.Name}' to '{u.DisplayName}'.", 3.5f, MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                    }
                    else if (row.HostReady && row.FitCount > 0)
                    {
                        MsrKit.CellAlignToFrame();
                        string goLbl = vm.HostComputeRefId == 0L
                            ? (_pinOnTarget ? "Assign & Pin##svmGo" : "Assign Here##svmGo")
                            : (_pinOnTarget ? "Move & Pin##svmGo" : "Move Here##svmGo");
                        MsrButtonTone tone = row.MeetsSingleClock
                            ? (isBest ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary)
                            : MsrImGuiStyle.ToneDark;
                        if (ctx.ControlButton(goLbl, tone))
                        {
                            ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, u.ReferenceId, _pinOnTarget);
                            ctx.RequestRefresh();
                            Close();
                        }
                        if (ImGui.IsItemHovered() && !row.MeetsSingleClock)
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                $"Warning: '{u.DisplayName}' ({u.Specs.AvgCpuClockGhz:F2} GHz) is slower than Tier {owner.Tier} ({refCpuGhz:F2} GHz) and will clock-cap this VM.",
                                MsrHintTone.Warn, "CLOCK CAP");
                        }
                    }
                    else
                    {
                        MsrKit.CellAlignText();
                        string why = !row.RackOnline ? "Offline"
                                   : u.IsDraining ? "Draining"
                                   : u.IsInMaintenance ? "Maint"
                                   : "No room";
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, why);
                    }

                    MsrKit.EndDataRow();
                }

                if (!anyRow)
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No compute hosts match the current filter.");
                }

                MsrKit.EndDataTable();
            }

            DrawFooterCloseOnly();
        }

        private void DrawFooterCloseOnly()
        {
            ImGui.Spacing();
            ImGui.Separator();
            float closeW = MsrImGuiWidgets.MeasureButtonWidth("Close");
            float hintW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - closeW - 20f);
            if (!MsrImGuiWidgets.DrawHoverHintLine(hintW))
            {
                MsrImGuiWidgets.TextEllipsis(
                    MsrImGuiStyle.TextMuted,
                    "Full-clock peers sorted first · Moving is live with zero downtime · Esc to close",
                    hintW);
            }
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(closeW, minGap: 8f);
            if (MsrImGuiWidgets.Button("Close##svmClose", MsrImGuiStyle.ToneDark, minWidth: closeW))
                Close();
        }

        private void BuildSingleVmPeerRows(
            MsrGroupSnapshot grp,
            MsrActiveContract owner,
            MsrVmInstance vm,
            int ovc,
            out int fullClockFitCount,
            out int totalPeers)
        {
            _peerRowsBuf.Clear();
            fullClockFitCount = 0;
            totalPeers = 0;

            bool needsGpu = vm.GpuCores > 0;
            MsrHostAffinityRole vmRole = MsrHostAffinityHelper.ClassifyVmAffinity(
                MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores), owner.Archetype);

            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                MsrUnitSnapshot u = m.Unit;
                if (u == null || !u.IsCompute) continue;
                totalPeers++;

                bool rackOnline = m.Rack != null && m.Rack.IsOnline && !m.Rack.IsHalted;
                bool hostReady = rackOnline && !u.IsDraining && !u.IsInMaintenance;
                bool isCurrent = u.ReferenceId == vm.HostComputeRefId;
                MsrHostVmStats phs = MsrConsoleFormatters.GetHostVmStats(u.ReferenceId);
                int freeCpu = Math.Max(0, u.Specs.CpuCores * ovc - phs.AllocVcpu);
                int freeRam = Math.Max(0, u.Specs.RamGb - phs.AllocRamGb);
                int freeGpu = Math.Max(0, u.Specs.GpuCores * ovc - phs.AllocVgpu);
                int freeVram = Math.Max(0, u.Specs.GpuVramGb - phs.AllocGpuVramGb);
                bool canFit = isCurrent || (freeCpu >= vm.CpuCores && freeRam >= vm.RamGb &&
                              (!needsGpu || (freeGpu >= vm.GpuCores && freeVram >= vm.GpuVramGb)));

                MsrVmPlacementScheduler.EvaluateHostClockTier(
                    owner.Tier, needsGpu, u.Specs.AvgCpuClockGhz, u.Specs.AvgGpuClockGhz,
                    out bool meetsClock, out _);

                if (!isCurrent && hostReady && canFit && meetsClock)
                    fullClockFitCount++;

                float delay = Math.Max(phs.HostCpuDelayMs, phs.HostGpuDelayMs);

                // Sort priority: 4=Active+Fits+FullClock, 3=Active+Fits+ClockCap, 2=Current, 1=Active+Full, 0=Unavailable
                int bucket = isCurrent ? 2
                           : !hostReady ? 0
                           : !canFit ? 1
                           : meetsClock ? 4
                           : 3;

                float clockDelta = MsrVmPlacementScheduler.ComputeClockTierScoreDelta(
                    owner.Tier, needsGpu, u.Specs.AvgCpuClockGhz, u.Specs.AvgGpuClockGhz);
                float roleDelta = MsrHostAffinityHelper.ComputeAffinityScoreDelta(u.AffinityRole, vmRole);
                float gpuAvoid = (!needsGpu && u.Specs.GpuCores > 0) ? -250f : 0f;
                float score = bucket * 10_000f + clockDelta + roleDelta + gpuAvoid - delay * 6f + freeRam * 0.5f;

                _peerRowsBuf.Add(new PeerTargetRow
                {
                    Member = m,
                    Unit = u,
                    RackOnline = rackOnline,
                    HostReady = hostReady,
                    IsCurrent = isCurrent,
                    FreeCpu = freeCpu,
                    FreeRam = freeRam,
                    FreeGpu = freeGpu,
                    FreeVram = freeVram,
                    VmCount = phs.VmCount,
                    DelayMs = delay,
                    FitCount = canFit ? 1 : 0,
                    ClockCapCount = meetsClock ? 0 : 1,
                    MeetsSingleClock = meetsClock,
                    SortScore = score
                });
            }

            _peerRowsBuf.Sort((a, b) => b.SortScore.CompareTo(a.SortScore));
        }

        // =====================================================================
        // MODE 2: HOST-LEVEL VM MIGRATION WORKBENCH (2-PANE: VMs + PEER HOSTS)
        // =====================================================================
        private void DrawHostMigrateWindow(MsrConsoleContext ctx)
        {
            if (_hostRefId == 0L) return;

            MsrNetworkSnapshot siteSnap = ctx.GetSiteSnapshot(_scopeId, allowPaused: false) ?? ctx.Snapshot;
            MsrRackSnapshot rack = _rackRefId != 0L
                ? MsrConsoleContext.FindRack(siteSnap, _rackRefId)
                : MsrConsoleContext.FindRackContainingUnit(siteSnap, _hostRefId);
            MsrUnitSnapshot host = MsrConsoleContext.FindUnit(rack, _hostRefId);

            if (host == null || !host.IsCompute)
            {
                Close();
                return;
            }

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1560f, 960f, sw * 0.94f);
            float h = Mathf.Clamp(780f, 520f, sh * 0.90f);

            ImGuiCond cond = _pendingWindowSize ? ImGuiCond.Always : ImGuiCond.Appearing;
            _pendingWindowSize = false;
            ImGui.SetNextWindowSize(new Vector2(w, h), cond);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), cond);
            ImGui.SetNextWindowSizeConstraints(new Vector2(760f, 440f), new Vector2(sw * 0.94f, sh * 0.92f));

            bool keepOpen = _isOpen;
            string rackName = rack != null ? rack.DisplayName : "Rack";
            string title = $"Migrate VMs — {host.DisplayName} ({rackName})###MsrHostMigratePopup";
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
                    DrawHostMigrateBody(ctx, siteSnap, rack, host);
                }
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawHostMigrateBody(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot siteSnap,
            MsrRackSnapshot rack,
            MsrUnitSnapshot host)
        {
            _feedback.Draw();
            if (_feedback.IsActive) ImGui.Spacing();

            MsrGroupSnapshot grp = !string.IsNullOrEmpty(host.GroupName)
                ? MsrConsoleContext.FindGroup(siteSnap, host.GroupName)
                : null;
            MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(host.ReferenceId);

            // Gather live Customer VMs on this host + owner contracts
            _hostVmsBuf.Clear();
            int pinnedCount = 0;
            int rdCount = 0;
            if (hs.HostedVms != null)
            {
                for (int i = 0; i < hs.HostedVms.Count; i++)
                {
                    MsrVmInstance vm = hs.HostedVms[i];
                    if (vm.VmId < 0) { rdCount++; continue; }
                    if (vm.Status == MsrVmStatus.ShuttingDown || vm.IsDownloadingExpansion || vm.IsMaintenanceParked) continue;
                    MsrActiveContract owner = MsrVmTableView.ResolveOwnerContract(ctx, vm);
                    int tier = owner != null ? owner.Tier : 2;
                    if (vm.IsHostPinned) pinnedCount++;
                    float weight = (vm.GpuCores > 0 ? 10_000_000f : 0f) + tier * 500_000f +
                                   vm.GpuCores * 1500f + vm.GpuVramGb * 250f + vm.RamGb * 40f + vm.CpuCores * 8f;
                    _hostVmsBuf.Add(new HostedVmEntry { Vm = vm, Owner = owner, Tier = tier, Weight = weight });
                }
            }
            _hostVmsBuf.Sort((a, b) => b.Weight.CompareTo(a.Weight));
            int custCount = _hostVmsBuf.Count;

            // Default-select all active Customer VMs when first opening this host
            if (!_initializedHostSelection)
            {
                _initializedHostSelection = true;
                _selectedVmIds.Clear();
                for (int i = 0; i < custCount; i++)
                    _selectedVmIds.Add(_hostVmsBuf[i].Vm.VmId);
            }

            // Build current selected subset
            _selectedVmsBuf.Clear();
            bool allSelected = custCount > 0;
            bool allUnpinnedSelected = true;
            bool anyPinnedSelected = false;
            for (int i = 0; i < custCount; i++)
            {
                HostedVmEntry e = _hostVmsBuf[i];
                bool isSel = _selectedVmIds.Contains(e.Vm.VmId);
                if (isSel)
                {
                    _selectedVmsBuf.Add(e);
                    if (e.Vm.IsHostPinned) anyPinnedSelected = true;
                }
                else
                {
                    allSelected = false;
                    if (!e.Vm.IsHostPinned) allUnpinnedSelected = false;
                }
            }
            int selCount = _selectedVmsBuf.Count;

            MsrRack12U anchorRack = rack?.RackRef ?? ctx.GetAnchorRackForSnapshot(siteSnap);
            int ovc = grp != null ? MsrHypervisorEngine.GetGroupOvercommitRatio(siteSnap.ScopeId, grp.GroupName) : 2;
            float worstDelay = Math.Max(hs.HostCpuDelayMs, hs.HostGpuDelayMs);

            // 1. Compact Header (EntityTitle + Tag strip — saves ~150px over old stacked cards!)
            string stateBadge = host.IsDraining ? "DRAINING"
                              : host.IsInMaintenance ? "MAINTENANCE"
                              : custCount > 0 ? $"{custCount} VM{(custCount == 1 ? "" : "s")}"
                              : "IDLE";
            MsrTone stateTone = host.IsInMaintenance ? MsrTone.Warn
                              : host.IsDraining ? MsrTone.Info
                              : custCount > 0 ? MsrTone.Info
                              : MsrTone.Ok;
            MsrKit.EntityTitle(host.DisplayName, stateBadge, stateTone);

            string rackName = rack != null ? rack.DisplayName : "Rack";
            string gpuTag = host.Specs.GpuCores > 0
                ? $"GPU {hs.AllocVgpu}/{host.Specs.GpuCores * ovc}v · {hs.AllocGpuVramGb}/{host.Specs.GpuVramGb}G"
                : null;
            MsrKit.BeginTagRow();
            MsrKit.RowTag(rackName, MsrTone.Neutral);
            MsrKit.RowTag(grp != null ? $"Cluster '{grp.GroupName}' ({ovc}:1)" : "Unassigned", MsrTone.Neutral);
            MsrKit.RowTag($"{host.Specs.AvgCpuClockGhz:F2} GHz", MsrTone.Info);
            MsrKit.RowTag($"{hs.AllocVcpu}/{host.Specs.CpuCores * ovc}v · {MsrHardwareSpecs.FormatCapacityGb(hs.AllocRamGb)}/{MsrHardwareSpecs.FormatCapacityGb(host.Specs.RamGb)}", MsrTone.Neutral);
            if (gpuTag != null) MsrKit.RowTag(gpuTag, MsrTone.Neutral);
            MsrKit.RowTag($"+{worstDelay:F0} ms", worstDelay > 20f ? MsrTone.Warn : MsrTone.Neutral);
            if (pinnedCount > 0) MsrKit.RowTag($"{pinnedCount} PINNED", MsrTone.Info);
            if (rdCount > 0) MsrKit.RowTag($"{rdCount} R&D", MsrTone.Brand);
            MsrKit.EndTagRow();

            ImGui.Spacing();

            float footerReserve = MsrImGuiWidgets.FrameHeight + MsrImGuiWidgets.LineHeight + 30f;

            if (grp == null)
            {
                MsrKit.EmptyState(
                    "Host Not Assigned to a Cluster",
                    "Assign this Compute Host to a multi-host MSR-VE cluster before live-migrating VMs to peer nodes.");
                float padY = ImGui.GetContentRegionAvail().y - footerReserve;
                if (padY > 0f) ImGui.Dummy(new Vector2(0f, padY));
                DrawHostFooter(ctx, anchorRack, host);
                return;
            }

            if (custCount == 0)
            {
                string emptyBody = rdCount > 0
                    ? $"This host only runs {rdCount} preemptible R&D worker VM(s), which automatically redistribute across Lab hosts. Use Maintenance Mode below before pulling hardware."
                    : "Zero active Customer VMs are running on this host. It is already clear.";
                MsrKit.EmptyState("No Customer VMs to Migrate", emptyBody);
                float padY = ImGui.GetContentRegionAvail().y - footerReserve;
                if (padY > 0f) ImGui.Dummy(new Vector2(0f, padY));
                DrawHostFooter(ctx, anchorRack, host);
                return;
            }

            // Build peer rows & auto-spread plan for the currently selected VMs
            BuildHostPeerRowsAndAutoPlan(grp, host, ovc, out int autoFit, out int autoClockCaps, out int peerCount);

            if (peerCount == 0)
            {
                MsrKit.Callout(
                    "HostMigNoPeers",
                    MsrTone.Warn,
                    $"Single-Host Cluster '{grp.GroupName}'",
                    $"Assign another Compute Host to '{grp.GroupName}' to live-migrate VMs with zero downtime, or enter Maintenance Mode below to park VMs safely onto SAN.");
                if (pinnedCount > 0 && !ctx.ViewOnly)
                {
                    ImGui.Spacing();
                    if (ctx.ControlButton($"Unpin All on Host ({pinnedCount})##hmUnpinSolo", MsrImGuiStyle.TonePrimary))
                    {
                        ctx.Motherboard.SendUnpinHostVms(anchorRack, host.ReferenceId);
                        _feedback.Show($"Unpinned all {pinnedCount} VM(s) on '{host.DisplayName}'.", 4.0f, MsrImGuiStyle.AccentCyan);
                        ctx.RequestRefresh();
                    }
                }
                float padY = ImGui.GetContentRegionAvail().y - footerReserve;
                if (padY > 0f) ImGui.Dummy(new Vector2(0f, padY));
                DrawHostFooter(ctx, anchorRack, host);
                return;
            }

            // 2. Slim One-Row Auto-Migrate Action Strip
            string autoLbl = selCount > 0
                ? $"Auto-Migrate {autoFit}/{selCount} Selected##hmAutoBtn"
                : "Select VMs to Migrate##hmAutoBtn";
            bool canAuto = selCount > 0 && autoFit > 0;
            if (ctx.ControlButton(autoLbl, canAuto ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, disabled: !canAuto))
            {
                ExecuteAutoMigrateSelected(ctx, anchorRack, host, allSelected, allUnpinnedSelected, anyPinnedSelected, autoFit);
            }
            if (ImGui.IsItemHovered())
            {
                MsrImGuiWidgets.SetHoverHint(
                    "Clock-tier-aware live vMotion: spreads selected VMs onto the best-fitting full-clock cluster peers with zero downtime.",
                    MsrHintTone.Info, "LIVE vMOTION");
            }

            if (pinnedCount > 0)
            {
                ImGui.SameLine(0f, 6f);
                if (ctx.ControlButton($"Unpin All ({pinnedCount})##hmUnpinAll", MsrImGuiStyle.ToneDark))
                {
                    ctx.Motherboard.SendUnpinHostVms(anchorRack, host.ReferenceId);
                    _feedback.Show($"Unpinned all {pinnedCount} VM(s) on '{host.DisplayName}'.", 4.0f, MsrImGuiStyle.AccentCyan);
                    ctx.RequestRefresh();
                }
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Clears host-pin locks on every VM on this host without moving them right away.", MsrHintTone.Info, "UNPIN");
            }

            ImGui.SameLine(0f, 12f);
            ImGui.Checkbox("Pin on destination##hmPinDst", ref _pinOnTarget);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint("Leave unchecked so Auto-DRS and Rebalance can manage migrated VMs later.", MsrHintTone.Info, "PIN");

            // Right-aligned live verdict status pill
            string verdictTxt = selCount == 0 ? "0 SELECTED"
                              : autoFit == selCount && autoClockCaps == 0 ? $"{autoFit}/{selCount} FIT · FULL CLOCK"
                              : autoFit == selCount ? $"{autoFit}/{selCount} FIT · {autoClockCaps} CAP"
                              : autoFit > 0 ? $"{autoFit}/{selCount} FIT"
                              : "NO PEER ROOM";
            MsrTone verdictTone = selCount == 0 ? MsrTone.Neutral
                                : autoFit == selCount && autoClockCaps == 0 ? MsrTone.Ok
                                : autoFit > 0 ? MsrTone.Warn
                                : MsrTone.Danger;
            float vW = MsrKit.MeasureStatusPill(verdictTxt);
            if (ImGui.GetContentRegionAvail().x > vW + 16f)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(vW, minGap: 10f);
                MsrKit.StatusPill(verdictTxt, verdictTone);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // 3. Roomy 2-Pane Split: Left = Hosted VMs selector (~27%), Right = Peer Hosts table (~73%)
            float bodyH = Mathf.Max(220f, ImGui.GetContentRegionAvail().y - footerReserve);
            float availW = ImGui.GetContentRegionAvail().x;
            float leftW = Mathf.Clamp(Mathf.Floor(availW * 0.27f), 320f, 410f);

            // LEFT PANE: Selectable Hosted VMs
            if (ImGui.BeginChild("##HostMigVmListPane", new Vector2(leftW, bodyH), true))
            {
                DrawVmSelectionPane(custCount, selCount, pinnedCount);
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // RIGHT PANE: Destination Peer Hosts Table
            if (ImGui.BeginChild("##HostMigPeerPane", new Vector2(0f, bodyH), true))
            {
                DrawHostPeerTargetsPane(ctx, anchorRack, host, grp, ovc, selCount, allSelected, allUnpinnedSelected, anyPinnedSelected);
            }
            ImGui.EndChild();

            DrawHostFooter(ctx, anchorRack, host);
        }

        private void DrawVmSelectionPane(int custCount, int selCount, int pinnedCount)
        {
            MsrKit.SectionLabel($"HOSTED VMs ({selCount}/{custCount})");

            // Quick select buttons
            if (MsrKit.RowAction("##hmSelAll", "All", MsrTone.Info, active: selCount == custCount))
            {
                _selectedVmIds.Clear();
                for (int i = 0; i < _hostVmsBuf.Count; i++)
                    _selectedVmIds.Add(_hostVmsBuf[i].Vm.VmId);
            }
            if (pinnedCount > 0)
            {
                ImGui.SameLine(0f, 4f);
                if (MsrKit.RowAction("##hmSelUnp", "Unpinned", MsrTone.Neutral))
                {
                    _selectedVmIds.Clear();
                    for (int i = 0; i < _hostVmsBuf.Count; i++)
                    {
                        if (!_hostVmsBuf[i].Vm.IsHostPinned)
                            _selectedVmIds.Add(_hostVmsBuf[i].Vm.VmId);
                    }
                }
            }
            ImGui.SameLine(0f, 4f);
            if (MsrKit.RowAction("##hmSelNone", "None", MsrTone.Neutral, disabled: selCount == 0))
                _selectedVmIds.Clear();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            float innerH = Mathf.Max(100f, ImGui.GetContentRegionAvail().y);
            if (ImGui.BeginChild("##HostMigVmScroll", new Vector2(0f, innerH), false))
            {
                for (int i = 0; i < _hostVmsBuf.Count; i++)
                {
                    HostedVmEntry e = _hostVmsBuf[i];
                    MsrVmInstance vm = e.Vm;
                    bool isSel = _selectedVmIds.Contains(vm.VmId);
                    bool capped = vm.IsCpuClockCapped || (vm.GpuCores > 0 && vm.IsGpuClockCapped);

                    ImGui.PushID(vm.VmId);
                    if (ImGui.Checkbox("##vmChk", ref isSel))
                    {
                        if (isSel) _selectedVmIds.Add(vm.VmId);
                        else _selectedVmIds.Remove(vm.VmId);
                    }
                    ImGui.SameLine(0f, 6f);

                    float rightW = MsrKit.MeasureTag($"T{e.Tier}") + 4f
                                 + (vm.IsHostPinned ? MsrKit.MeasureTag("PIN") + 4f : 0f)
                                 + (capped ? MsrKit.MeasureTag("CAP") + 4f : 0f);
                    float nameW = Mathf.Max(60f, ImGui.GetContentRegionAvail().x - rightW - 4f);
                    MsrImGuiWidgets.TextEllipsis(isSel ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted, vm.Name, nameW);

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW, minGap: 4f);
                    if (capped)
                    {
                        MsrKit.Tag("CAP", MsrTone.Warn, "Clock-capped on this host — move to higher-tier silicon.");
                        ImGui.SameLine(0f, 4f);
                    }
                    if (vm.IsHostPinned)
                    {
                        MsrKit.Tag("PIN", MsrTone.Info, "Pinned to this host (will be unpinned when migrated unless 'Pin on destination' is checked).");
                        ImGui.SameLine(0f, 4f);
                    }
                    MsrKit.Tag($"T{e.Tier}", MsrImGuiStyle.GetTierVec(e.Tier));

                    // Compact 2nd line: footprint + contract name
                    float indent = MsrImGuiWidgets.FrameHeight + 6f;
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + indent);
                    string gpuPart = vm.GpuCores > 0 ? $" · {vm.GpuCores}g/{vm.GpuVramGb}G" : string.Empty;
                    string ownerName = e.Owner != null ? $" · {e.Owner.Title}" : string.Empty;
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted,
                        $"{vm.CpuCores}v · {MsrHardwareSpecs.FormatCapacityGb(vm.RamGb)}{gpuPart}{ownerName}",
                        Mathf.Max(60f, ImGui.GetContentRegionAvail().x - 4f));
                    if (ImGui.IsItemHovered())
                    {
                        float reqGhz = MsrComputePhysics.GetRefCpuClockGhz(e.Tier);
                        MsrImGuiWidgets.SetHoverHint(
                            $"{vm.Name} (T{e.Tier}, Req {reqGhz:F1} GHz) · {vm.CpuCores} vCPU · {MsrHardwareSpecs.FormatCapacityGb(vm.RamGb)}{gpuPart}{(e.Owner != null ? $" · {e.Owner.Title}" : "")}",
                            capped ? MsrHintTone.Warn : MsrHintTone.Info, "VM");
                    }

                    if (i + 1 < _hostVmsBuf.Count)
                        ImGui.Dummy(new Vector2(0f, 3f));

                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
        }

        private void DrawHostPeerTargetsPane(
            MsrConsoleContext ctx,
            MsrRack12U anchorRack,
            MsrUnitSnapshot sourceHost,
            MsrGroupSnapshot grp,
            int ovc,
            int selCount,
            bool allSelected,
            bool allUnpinnedSelected,
            bool anyPinnedSelected)
        {
            MsrKit.SectionLabel($"PEER HOSTS IN '{grp.GroupName}' ({_peerRowsBuf.Count})", "Strict 1:1 RAM/VRAM · Clock checked");

            MsrImGuiWidgets.SearchInput("##hmPeerSearch", ref _hostFilter, "Filter peers...", 200f);
            ImGui.SameLine(0f, 8f);
            if (MsrNav.FilterChip("Only fitting##hmOnlyFit", _onlyFittingPeers))
                _onlyFittingPeers = !_onlyFittingPeers;

            ImGui.Spacing();

            bool anySelectedGpu = false;
            for (int vi = 0; vi < _selectedVmsBuf.Count; vi++)
            {
                if (_selectedVmsBuf[vi].Vm != null && _selectedVmsBuf[vi].Vm.GpuCores > 0)
                {
                    anySelectedGpu = true;
                    break;
                }
            }

            float tableH = Mathf.Max(150f, ImGui.GetContentRegionAvail().y);
            ImGuiStylePtr st = ImGui.GetStyle();
            float statusW = Mathf.Max(100f, MsrKit.MeasureCellStatus("OFFLINE") + st.CellPadding.x * 2f + 4f);
            float clkW = Mathf.Max(148f, ImGui.CalcTextSize("3.70G · +99ms").x + st.CellPadding.x * 2f + 8f);
            float fitW = Mathf.Max(72f, ImGui.CalcTextSize("99/99").x + st.CellPadding.x * 2f + 8f);
            float actW = Mathf.Max(112f, MsrImGuiWidgets.MeasureButtonWidth("Move Here") + st.CellPadding.x * 2f + 8f);

            _hostCols[0] = MsrTableColumn.Status(statusW);
            _hostCols[1] = MsrTableColumn.Stretch("Peer Host", 1.55f);
            _hostCols[2] = MsrTableColumn.Fixed("Clock", clkW);
            _hostCols[3] = MsrTableColumn.Stretch("Free Headroom", anySelectedGpu ? 1.10f : 0.80f);
            _hostCols[4] = MsrTableColumn.Fixed("Fit", fitW);
            _hostCols[5] = MsrTableColumn.Actions(actW);

            if (MsrKit.BeginDataTable($"##HostMigPeers_{sourceHost.ReferenceId}", _hostCols, maxHeight: tableH, freezeHeader: true, alignToFrame: true))
            {
                bool anyShown = false;
                for (int i = 0; i < _peerRowsBuf.Count; i++)
                {
                    PeerTargetRow row = _peerRowsBuf[i];
                    MsrUnitSnapshot u = row.Unit;
                    string rkLbl = row.Member.Rack != null ? row.Member.Rack.DisplayName : "Rack";

                    if (_onlyFittingPeers && (!row.HostReady || row.FitCount <= 0))
                        continue;

                    if (!string.IsNullOrEmpty(_hostFilter))
                    {
                        bool match = (u.DisplayName != null && u.DisplayName.IndexOf(_hostFilter, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                     (rkLbl != null && rkLbl.IndexOf(_hostFilter, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (!match) continue;
                    }

                    anyShown = true;
                    MsrKit.DataRow((int)(u.ReferenceId & 0x7FFFFFFF));

                    // Col 0: Status
                    if (u.IsDraining)
                        MsrKit.CellStatusCol("DRAIN", MsrTone.Info);
                    else if (u.IsInMaintenance)
                        MsrKit.CellStatusCol("MAINT", MsrTone.Warn);
                    else if (!row.RackOnline)
                        MsrKit.CellStatusCol("OFFLINE", MsrTone.Danger);
                    else if (row.ClockCapCount > 0 && row.FitCount > 0)
                        MsrKit.CellStatusCol("LOW CLK", MsrTone.Warn,
                            $"{row.ClockCapCount} selected VM(s) require faster silicon than {u.Specs.AvgCpuClockGhz:F2} GHz and would be clock-capped here.");
                    else
                        MsrKit.CellStatusCol("ACTIVE", MsrTone.Ok);

                    // Col 1: Peer Host + Rack + Role
                    ImGui.TableNextColumn();
                    MsrKit.CellAlignText();
                    string roleShort = u.AffinityRole != MsrHostAffinityRole.Any ? MsrHostAffinityHelper.FormatShort(u.AffinityRole) : null;
                    float roleW = roleShort != null ? MsrKit.MeasureTag(roleShort) + 8f : 0f;
                    float nameAvail = Mathf.Max(56f, ImGui.GetContentRegionAvail().x - roleW);
                    float hostW = ImGui.CalcTextSize(u.DisplayName).x;
                    float rkW = ImGui.CalcTextSize(rkLbl).x;
                    if (hostW + rkW + 10f <= nameAvail)
                    {
                        MsrImGuiWidgets.TextColored(row.HostReady ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted, u.DisplayName);
                        ImGui.SameLine(0f, 8f);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, rkLbl);
                    }
                    else if (hostW <= nameAvail)
                    {
                        MsrImGuiWidgets.TextColored(row.HostReady ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted, u.DisplayName);
                    }
                    else
                    {
                        MsrImGuiWidgets.TextEllipsis(row.HostReady ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted,
                            u.DisplayName, nameAvail);
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"{u.DisplayName} in {rkLbl}{(roleShort != null ? $" · {roleShort} role" : "")}", MsrHintTone.Info, "PEER");
                    if (roleShort != null)
                    {
                        ImGui.SameLine(0f, 8f);
                        MsrKit.Tag(roleShort, MsrTone.Neutral);
                    }

                    // Col 2: Clock & Delay
                    Vector4 cCol = !row.HostReady ? MsrImGuiStyle.TextMuted
                                 : row.ClockCapCount > 0 ? MsrImGuiStyle.StatusWarn
                                 : row.DelayMs > 25f ? MsrImGuiStyle.StatusErr
                                 : row.DelayMs > 10f ? MsrImGuiStyle.StatusWarn
                                 : MsrImGuiStyle.TextSecondary;
                    MsrKit.CellText($"{u.Specs.AvgCpuClockGhz:F2}G · +{row.DelayMs:F0}ms", cCol,
                        $"{u.Specs.AvgCpuClockGhz:F2} GHz CPU{(u.Specs.GpuCores > 0 ? $" / {u.Specs.AvgGpuClockGhz:F2} GHz GPU" : "")} · +{row.DelayMs:F0} ms scheduling delay.",
                        "CLOCK");

                    // Col 3: Free Headroom (show GPU headroom inline only when selected VMs need GPU; full spec + VM count in tooltip)
                    string freeSummary = anySelectedGpu
                        ? $"{row.FreeCpu}v · {MsrHardwareSpecs.FormatCapacityGb(row.FreeRam)} · {row.FreeGpu}g/{row.FreeVram}G"
                        : $"{row.FreeCpu}v · {MsrHardwareSpecs.FormatCapacityGb(row.FreeRam)}";
                    string freeHint = u.Specs.GpuCores > 0
                        ? $"Free: {row.FreeCpu} vCPU, {MsrHardwareSpecs.FormatCapacityGb(row.FreeRam)} RAM, {row.FreeGpu} vGPU / {row.FreeVram} GB VRAM · {row.VmCount} active VM(s)."
                        : $"Free: {row.FreeCpu} vCPU, {MsrHardwareSpecs.FormatCapacityGb(row.FreeRam)} RAM · {row.VmCount} active VM(s).";
                    MsrKit.CellText(freeSummary, MsrImGuiStyle.TextSecondary, freeHint, "HEADROOM");

                    // Col 4: Fit
                    if (!row.HostReady)
                    {
                        MsrKit.CellMuted("—");
                    }
                    else if (selCount == 0)
                    {
                        MsrKit.CellMuted("0");
                    }
                    else
                    {
                        Vector4 fCol = row.FitCount == selCount ? (row.ClockCapCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk)
                                     : row.FitCount > 0 ? MsrImGuiStyle.StatusWarn
                                     : MsrImGuiStyle.StatusErr;
                        string fitHint = row.ClockCapCount > 0
                            ? $"{row.FitCount} of {selCount} selected VM(s) fit here, but {row.ClockCapCount} would be clock-capped."
                            : $"{row.FitCount} of {selCount} selected VM(s) fit on '{u.DisplayName}' at full tier clock.";
                        MsrKit.CellText($"{row.FitCount}/{selCount}", fCol, fitHint, "FIT");
                    }

                    // Col 5: Action
                    ImGui.TableNextColumn();
                    MsrKit.CellAlignToFrame();
                    bool canMoveHere = row.HostReady && selCount > 0 && row.FitCount > 0;
                    MsrButtonTone btnTone = !canMoveHere ? MsrImGuiStyle.ToneDark
                                          : row.ClockCapCount > 0 ? MsrImGuiStyle.ToneDark
                                          : MsrImGuiStyle.TonePrimary;
                    if (ctx.ControlButton("Move Here##hmPeerGo", btnTone, disabled: !canMoveHere))
                    {
                        ExecuteMoveSelectedToPeer(
                            ctx, anchorRack, sourceHost, row, allSelected, allUnpinnedSelected, anyPinnedSelected);
                    }
                    if (ImGui.IsItemHovered() && canMoveHere && row.ClockCapCount > 0)
                    {
                        MsrImGuiWidgets.SetHoverHint(
                            $"Warning: {row.ClockCapCount} selected VM(s) would be clock-capped on '{u.DisplayName}' ({u.Specs.AvgCpuClockGhz:F2} GHz).",
                            MsrHintTone.Warn, "CLOCK CAP");
                    }

                    MsrKit.EndDataRow();
                }

                if (!anyShown)
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No peer hosts match the current filter.");
                }

                MsrKit.EndDataTable();
            }
        }

        private void DrawHostFooter(MsrConsoleContext ctx, MsrRack12U anchorRack, MsrUnitSnapshot host)
        {
            ImGui.Spacing();
            ImGui.Separator();

            float sp = ImGui.GetStyle().ItemSpacing.x;
            string closeLbl = "Close##hmClose";
            float closeW = MsrImGuiWidgets.MeasureButtonWidth(closeLbl);
            bool showMaintBtn = !host.IsDraining && !host.IsInMaintenance;
            string maintLbl = "Enter Maintenance Mode##hmMaintAlt";
            float maintW = showMaintBtn ? MsrImGuiWidgets.MeasureButtonWidth(maintLbl) + sp : 0f;
            float rightW = closeW + maintW + 4f;
            float leftW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - rightW - 12f);

            if (!MsrImGuiWidgets.DrawHoverHintLine(leftW))
            {
                MsrImGuiWidgets.TextEllipsis(
                    MsrImGuiStyle.TextMuted,
                    "Host stays online · Pulling hardware? Use Maintenance Mode",
                    leftW);
            }

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
            if (showMaintBtn)
            {
                if (ctx.ControlButton(maintLbl, MsrImGuiStyle.ToneDark))
                {
                    ctx.Motherboard.SendSetHostMaintenance(anchorRack, host.ReferenceId, enter: true);
                    ctx.RequestRefresh();
                    Close();
                }
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Drains ALL VMs and locks this host into Maintenance Mode (Amber LED) for safe hardware removal.", MsrHintTone.Info, "MAINT");
                ImGui.SameLine();
            }
            if (MsrImGuiWidgets.Button(closeLbl, MsrImGuiStyle.ToneDark, minWidth: closeW))
                Close();
        }

        private void BuildHostPeerRowsAndAutoPlan(
            MsrGroupSnapshot grp,
            MsrUnitSnapshot sourceHost,
            int ovc,
            out int autoFitCount,
            out int autoClockCapCount,
            out int peerCount)
        {
            _peerRowsBuf.Clear();
            _simPoolsBuf.Clear();
            _autoPlanBuf.Clear();
            autoFitCount = 0;
            autoClockCapCount = 0;

            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                MsrUnitSnapshot u = m.Unit;
                if (u == null || !u.IsCompute || u.ReferenceId == sourceHost.ReferenceId) continue;

                bool rackOnline = m.Rack != null && m.Rack.IsOnline && !m.Rack.IsHalted;
                bool hostReady = rackOnline && !u.IsDraining && !u.IsInMaintenance;
                MsrHostVmStats phs = MsrConsoleFormatters.GetHostVmStats(u.ReferenceId);
                int freeCpu = Math.Max(0, u.Specs.CpuCores * ovc - phs.AllocVcpu);
                int freeRam = Math.Max(0, u.Specs.RamGb - phs.AllocRamGb);
                int freeGpu = Math.Max(0, u.Specs.GpuCores * ovc - phs.AllocVgpu);
                int freeVram = Math.Max(0, u.Specs.GpuVramGb - phs.AllocGpuVramGb);
                float delay = Math.Max(phs.HostCpuDelayMs, phs.HostGpuDelayMs);

                // Simulate greedy fit of currently selected VMs onto this single peer host
                int fit = 0;
                int caps = 0;
                if (hostReady && _selectedVmsBuf.Count > 0)
                {
                    int rCpu = freeCpu, rRam = freeRam, rGpu = freeGpu, rVram = freeVram;
                    for (int vi = 0; vi < _selectedVmsBuf.Count; vi++)
                    {
                        HostedVmEntry ve = _selectedVmsBuf[vi];
                        MsrVmInstance vm = ve.Vm;
                        if (rCpu >= vm.CpuCores && rRam >= vm.RamGb &&
                            (vm.GpuCores <= 0 || (rGpu >= vm.GpuCores && rVram >= vm.GpuVramGb)))
                        {
                            rCpu -= vm.CpuCores;
                            rRam -= vm.RamGb;
                            rGpu -= vm.GpuCores;
                            rVram -= vm.GpuVramGb;
                            fit++;

                            MsrVmPlacementScheduler.EvaluateHostClockTier(
                                ve.Tier, vm.GpuCores > 0, u.Specs.AvgCpuClockGhz, u.Specs.AvgGpuClockGhz,
                                out bool meetsClock, out _);
                            if (!meetsClock) caps++;
                        }
                    }

                    _simPoolsBuf.Add(new SimPeerPool
                    {
                        HostRefId = u.ReferenceId,
                        FreeCpu = freeCpu,
                        FreeRam = freeRam,
                        FreeGpu = freeGpu,
                        FreeVram = freeVram,
                        HasGpu = u.Specs.GpuCores > 0,
                        AvgCpuClockGhz = u.Specs.AvgCpuClockGhz,
                        AvgGpuClockGhz = u.Specs.AvgGpuClockGhz,
                        DelayMs = delay,
                        AffinityRole = u.AffinityRole
                    });
                }

                float sortScore = (hostReady ? 10_000f : 0f) + fit * 500f - caps * 200f - delay * 4f + freeRam * 0.25f;
                _peerRowsBuf.Add(new PeerTargetRow
                {
                    Member = m,
                    Unit = u,
                    RackOnline = rackOnline,
                    HostReady = hostReady,
                    IsCurrent = false,
                    FreeCpu = freeCpu,
                    FreeRam = freeRam,
                    FreeGpu = freeGpu,
                    FreeVram = freeVram,
                    VmCount = phs.VmCount,
                    DelayMs = delay,
                    FitCount = fit,
                    ClockCapCount = caps,
                    MeetsSingleClock = caps == 0,
                    SortScore = sortScore
                });
            }

            peerCount = _peerRowsBuf.Count;
            _peerRowsBuf.Sort((a, b) => b.SortScore.CompareTo(a.SortScore));

            // Simulate clock-tier-aware Auto-Spread across all active peers for the selected VMs
            for (int vi = 0; vi < _selectedVmsBuf.Count; vi++)
            {
                HostedVmEntry ve = _selectedVmsBuf[vi];
                MsrVmInstance vm = ve.Vm;
                if (ve.Owner == null) continue;

                MsrHostAffinityRole vmRole = MsrHostAffinityHelper.ClassifyVmAffinity(
                    MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores), ve.Owner.Archetype);

                int bestIdx = -1;
                float bestScore = float.NegativeInfinity;
                for (int p = 0; p < _simPoolsBuf.Count; p++)
                {
                    SimPeerPool pool = _simPoolsBuf[p];
                    if (pool.FreeCpu < vm.CpuCores || pool.FreeRam < vm.RamGb ||
                        pool.FreeGpu < vm.GpuCores || pool.FreeVram < vm.GpuVramGb)
                        continue;

                    float gpuPen = (vm.GpuCores == 0 && pool.HasGpu) ? -500f : 0f;
                    float affBonus = MsrHostAffinityHelper.ComputeAffinityScoreDelta(pool.AffinityRole, vmRole) * 8f;
                    float clkDelta = MsrVmPlacementScheduler.ComputeClockTierScoreDelta(
                        ve.Tier, vm.GpuCores > 0, pool.AvgCpuClockGhz, pool.AvgGpuClockGhz) * 2f;
                    float sc = pool.FreeRam * 2f + pool.FreeCpu + affBonus + gpuPen + clkDelta - pool.DelayMs * 4f;
                    if (sc > bestScore)
                    {
                        bestScore = sc;
                        bestIdx = p;
                    }
                }

                if (bestIdx >= 0)
                {
                    SimPeerPool chosen = _simPoolsBuf[bestIdx];
                    chosen.FreeCpu -= vm.CpuCores;
                    chosen.FreeRam -= vm.RamGb;
                    chosen.FreeGpu -= vm.GpuCores;
                    chosen.FreeVram -= vm.GpuVramGb;
                    _simPoolsBuf[bestIdx] = chosen;

                    autoFitCount++;
                    MsrVmPlacementScheduler.EvaluateHostClockTier(
                        ve.Tier, vm.GpuCores > 0, chosen.AvgCpuClockGhz, chosen.AvgGpuClockGhz,
                        out bool meetsClock, out _);
                    if (!meetsClock) autoClockCapCount++;

                    _autoPlanBuf.Add(new PlannedMove
                    {
                        ContractId = ve.Owner.ContractId,
                        VmId = vm.VmId,
                        TargetHostRefId = chosen.HostRefId
                    });
                }
            }
        }

        private void ExecuteAutoMigrateSelected(
            MsrConsoleContext ctx,
            MsrRack12U anchorRack,
            MsrUnitSnapshot sourceHost,
            bool allSelected,
            bool allUnpinnedSelected,
            bool anyPinnedSelected,
            int autoFit)
        {
            if (allSelected || (allUnpinnedSelected && !anyPinnedSelected))
            {
                ctx.Motherboard.SendMigrateHostVms(anchorRack, sourceHost.ReferenceId, 0L, allSelected, _pinOnTarget);
                _feedback.Show($"Auto-migrated {autoFit} VM(s) off '{sourceHost.DisplayName}' onto cluster peers.", 4.5f, MsrImGuiStyle.StatusOk);
            }
            else
            {
                int moved = 0;
                for (int i = 0; i < _autoPlanBuf.Count; i++)
                {
                    PlannedMove pm = _autoPlanBuf[i];
                    ctx.Motherboard.SendSetVmHostPin(pm.ContractId, pm.VmId, pm.TargetHostRefId, _pinOnTarget);
                    _selectedVmIds.Remove(pm.VmId);
                    moved++;
                }
                _feedback.Show($"Live-migrated {moved} selected VM(s) off '{sourceHost.DisplayName}' onto cluster peers.", 4.5f, MsrImGuiStyle.StatusOk);
            }
            ctx.RequestRefresh();
        }

        private void ExecuteMoveSelectedToPeer(
            MsrConsoleContext ctx,
            MsrRack12U anchorRack,
            MsrUnitSnapshot sourceHost,
            PeerTargetRow peer,
            bool allSelected,
            bool allUnpinnedSelected,
            bool anyPinnedSelected)
        {
            if (allSelected || (allUnpinnedSelected && !anyPinnedSelected))
            {
                ctx.Motherboard.SendMigrateHostVms(anchorRack, sourceHost.ReferenceId, peer.Unit.ReferenceId, allSelected, _pinOnTarget);
                _feedback.Show($"Live-migrated {peer.FitCount} VM(s) -> '{peer.Unit.DisplayName}'.", 4.5f, MsrImGuiStyle.StatusOk);
            }
            else
            {
                int rCpu = peer.FreeCpu, rRam = peer.FreeRam, rGpu = peer.FreeGpu, rVram = peer.FreeVram;
                int moved = 0;
                for (int vi = 0; vi < _selectedVmsBuf.Count; vi++)
                {
                    HostedVmEntry ve = _selectedVmsBuf[vi];
                    MsrVmInstance vm = ve.Vm;
                    if (ve.Owner == null) continue;
                    if (rCpu >= vm.CpuCores && rRam >= vm.RamGb &&
                        (vm.GpuCores <= 0 || (rGpu >= vm.GpuCores && rVram >= vm.GpuVramGb)))
                    {
                        rCpu -= vm.CpuCores;
                        rRam -= vm.RamGb;
                        rGpu -= vm.GpuCores;
                        rVram -= vm.GpuVramGb;
                        ctx.Motherboard.SendSetVmHostPin(ve.Owner.ContractId, vm.VmId, peer.Unit.ReferenceId, _pinOnTarget);
                        _selectedVmIds.Remove(vm.VmId);
                        moved++;
                    }
                }
                _feedback.Show($"Live-migrated {moved} selected VM(s) -> '{peer.Unit.DisplayName}'.", 4.5f, MsrImGuiStyle.StatusOk);
            }
            ctx.RequestRefresh();
        }

        private static MsrActiveContract FindActiveContractById(MsrConsoleContext ctx, int contractId)
        {
            if (ctx == null || contractId <= 0) return null;
            MsrActiveContract found = FindContractInList(MsrHypervisorEngine.GetContractsForSnapshot(ctx.Snapshot), contractId);
            if (found != null) return found;
            for (int i = 0; i < ctx.LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                if (ls == null || !ls.IsUp || ls.Snapshot == null) continue;
                found = FindContractInList(MsrHypervisorEngine.GetContractsForSnapshot(ls.Snapshot), contractId);
                if (found != null) return found;
            }
            return null;
        }

        private static MsrActiveContract FindContractInList(List<MsrActiveContract> list, int contractId)
        {
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].ContractId == contractId)
                    return list[i];
            }
            return null;
        }

        private static MsrVmInstance FindVmInContract(MsrActiveContract owner, int vmId)
        {
            if (owner?.Vms == null || vmId <= 0) return null;
            for (int i = 0; i < owner.Vms.Count; i++)
            {
                if (owner.Vms[i] != null && owner.Vms[i].VmId == vmId)
                    return owner.Vms[i];
            }
            return null;
        }
    }
}
