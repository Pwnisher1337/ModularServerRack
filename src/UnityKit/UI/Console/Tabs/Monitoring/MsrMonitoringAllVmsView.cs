using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Monitoring Sub-Tab 2: Virtualized 7-column All VMs Triage Explorer (1,500+ VMs via MsrListClipper)
    /// featuring 1-click triage filter pills, search, Cluster/Archetype/Host filters, zero-GC sorting,
    /// physics Delay &amp; Clock-Cap column, and right-click Host Placement &amp; Pinning.
    /// </summary>
    internal sealed class MsrMonitoringAllVmsView
    {
        private enum SortMode
        {
            WorstTriage = 0,
            DelayDesc = 1,
            CpuMhzDesc = 2,
            GpuMhzDesc = 3,
            RamDesc = 4,
            HostAZ = 5,
            ContractVmName = 6
        }

        private enum ArchetypeFilter
        {
            All = 0,
            LatencyCritical = 1,
            InteractiveBurst = 2,
            ThroughputBatch = 3,
            StorageArchival = 4,
            RdWorkers = 5
        }

        private static readonly Comparison<MsrFlatVmRow> SortWorstTriageCmp = CompareWorstTriage;
        private static readonly Comparison<MsrFlatVmRow> SortDelayDescCmp = (a, b) => b.EffectiveDelayMs.CompareTo(a.EffectiveDelayMs);
        private static readonly Comparison<MsrFlatVmRow> SortCpuDescCmp = (a, b) => b.Vm.LiveCpuMhz.CompareTo(a.Vm.LiveCpuMhz);
        private static readonly Comparison<MsrFlatVmRow> SortGpuDescCmp = (a, b) => b.Vm.LiveGpuMhz.CompareTo(a.Vm.LiveGpuMhz);
        private static readonly Comparison<MsrFlatVmRow> SortRamDescCmp = (a, b) => b.Vm.RamGb.CompareTo(a.Vm.RamGb);
        private static readonly Comparison<MsrFlatVmRow> SortHostAZCmp = CompareHostAZ;
        private static readonly Comparison<MsrFlatVmRow> SortNameCmp = CompareContractVmName;

        private readonly List<MsrFlatVmRow> _allRows = new List<MsrFlatVmRow>(256);
        private readonly List<MsrFlatVmRow> _filteredRows = new List<MsrFlatVmRow>(256);
        private readonly MsrVmViewState _groupedViewState = new MsrVmViewState();

        private bool _groupedByContract;
        private bool _dirty = true;
        private string _searchText = string.Empty;
        private ArchetypeFilter _archFilter = ArchetypeFilter.All;
        private SortMode _sortMode = SortMode.WorstTriage;

        private MsrVmTriageFilter _lastVmFilter = MsrVmTriageFilter.All;
        private string _lastGroupFilter = string.Empty;
        private long _lastHostFilter;

        private int _countAll;
        private int _countIssues;
        private int _countHighDelay;
        private int _countClockCap;
        private int _countPinned;

        public void Reset()
        {
            _allRows.Clear();
            _filteredRows.Clear();
            _groupedViewState.Reset();
            _groupedByContract = false;
            _dirty = true;
            _searchText = string.Empty;
            _archFilter = ArchetypeFilter.All;
            _sortMode = SortMode.WorstTriage;
            _lastVmFilter = MsrVmTriageFilter.All;
            _lastGroupFilter = string.Empty;
            _lastHostFilter = 0L;
            _countAll = _countIssues = _countHighDelay = _countClockCap = _countPinned = 0;
        }

        public void MarkDirty() => _dirty = true;

        public void Draw(
            MsrConsoleContext ctx,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            if (ctx == null || ctx.Snapshot == null) return;

            bool externalCtxChanged =
                ctx.MonitoringVmFilter != _lastVmFilter ||
                ctx.MonitoringHostFilterRefId != _lastHostFilter ||
                !string.Equals(ctx.MonitoringGroupFilter ?? string.Empty, _lastGroupFilter ?? string.Empty, StringComparison.OrdinalIgnoreCase);

            if (_dirty)
                RebuildAllRows(contracts, rdVms);

            if (_dirty || externalCtxChanged)
            {
                _dirty = false;
                ApplyFiltersAndSort(ctx);
            }

            if (_countAll == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "MonNoVmsInfo",
                    "No VMs currently deployed on this network",
                    "Accept a Contract in the Contracts tab or enable R&D workers on an MSR-VE Cluster to spin up live VMs.",
                    MsrImGuiStyle.TextSecondary,
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Open Contract Offers##MonVmsToOffers", MsrImGuiStyle.ToneOrange))
                            ctx.OpenContracts(MsrContractsSubTab.Offers);
                    });
                return;
            }

            DrawToolbarRow1(ctx);
            DrawToolbarRow2(ctx);
            ImGui.Spacing();

            if (_groupedByContract)
            {
                string grpFilter = ctx.MonitoringGroupFilter;
                MsrVmTableView.DrawGroupedOrFlatNetworkVms(ctx, "##MonGroupedVmsTbl", contracts, rdVms, grpFilter, _groupedViewState);
                return;
            }

            DrawVirtualizedTriageTable(ctx);
        }

        private void DrawToolbarRow1(MsrConsoleContext ctx)
        {
            bool changed = false;
            void Pill(string label, MsrVmTriageFilter f, MsrButtonTone activeTone)
            {
                bool active = ctx.MonitoringVmFilter == f;
                if (MsrImGuiWidgets.Button(label, active ? activeTone : MsrImGuiStyle.ToneDark))
                {
                    ctx.MonitoringVmFilter = f;
                    changed = true;
                }
            }

            Pill($"All ({_countAll})##mvt_0", MsrVmTriageFilter.All, MsrImGuiStyle.ToneOrange);
            ImGui.SameLine(0f, 4f);
            Pill($"Issues ({_countIssues})##mvt_1", MsrVmTriageFilter.IssuesOnly, _countIssues > 0 ? MsrImGuiStyle.ToneDanger : MsrImGuiStyle.ToneOrange);
            ImGui.SameLine(0f, 4f);
            Pill($"High Delay ({_countHighDelay})##mvt_2", MsrVmTriageFilter.HighDelay, MsrImGuiStyle.ToneOrange);
            ImGui.SameLine(0f, 4f);
            Pill($"Clock-Capped ({_countClockCap})##mvt_3", MsrVmTriageFilter.ClockCapped, MsrImGuiStyle.ToneOrange);
            ImGui.SameLine(0f, 4f);
            Pill($"Pinned ({_countPinned})##mvt_4", MsrVmTriageFilter.Pinned, MsrImGuiStyle.TonePrimary);

            float sp = ImGui.GetStyle().ItemSpacing.x;
            float toggleW = MsrImGuiWidgets.MeasureButtonWidth("Flat Triage") + MsrImGuiWidgets.MeasureButtonWidth("By Contract") + sp;
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(toggleW, minGap: 8f);
            if (MsrImGuiWidgets.Button("Flat Triage##mv_flat", !_groupedByContract ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                _groupedByContract = false;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("By Contract##mv_grp", _groupedByContract ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                _groupedByContract = true;

            if (changed)
                ApplyFiltersAndSort(ctx);
        }

        private void DrawToolbarRow2(MsrConsoleContext ctx)
        {
            bool changed = false;
            if (MsrImGuiWidgets.SearchInput("##MonVmSearch", ref _searchText, "Filter VM, Contract, Cluster, Host...", width: 200f))
                changed = true;

            ImGui.SameLine();
            string grpFilter = ctx.MonitoringGroupFilter;
            if (MsrGroupPicker.DrawGroupFilterComboInline(ctx.Snapshot, "##MonVmGrp", ref grpFilter))
            {
                if (!string.Equals(grpFilter, ctx.MonitoringGroupFilter, StringComparison.OrdinalIgnoreCase))
                {
                    ctx.MonitoringGroupFilter = grpFilter;
                    changed = true;
                }
                ImGui.SameLine();
            }

            if (!_groupedByContract)
            {
                string archPrev = GetArchetypeFilterLabel(_archFilter);
                if (MsrImGuiWidgets.BeginAutoCombo("##MonVmArch", archPrev, minWidth: 145f, maxWidth: 210f))
                {
                    for (int a = 0; a <= (int)ArchetypeFilter.RdWorkers; a++)
                    {
                        ArchetypeFilter af = (ArchetypeFilter)a;
                        if (ImGui.Selectable($"{GetArchetypeFilterLabel(af)}##ma_{a}", _archFilter == af))
                        {
                            _archFilter = af;
                            changed = true;
                        }
                    }
                    ImGui.EndCombo();
                }

                if (ctx.MonitoringHostFilterRefId != 0L)
                {
                    MsrRackSnapshot hRack = ctx.FindRackContainingUnit(ctx.MonitoringHostFilterRefId);
                    MsrUnitSnapshot hUnit = MsrConsoleContext.FindUnit(hRack, ctx.MonitoringHostFilterRefId);
                    string chipLbl = hUnit != null && hRack != null
                        ? $"Host: {hUnit.DisplayName} ({hRack.DisplayName})  x##clrHostChip"
                        : "Host Filter  x##clrHostChip";
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button(chipLbl, MsrImGuiStyle.TonePrimary))
                    {
                        ctx.MonitoringHostFilterRefId = 0L;
                        changed = true;
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.ShowTooltip("Click to clear active Physical Host filter.");
                }

                string sortLbl = $"Sort: {GetSortModeLabel(_sortMode)}";
                float sortComboW = Mathf.Clamp(ImGui.CalcTextSize(sortLbl).x + 36f, 155f, 220f);
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(sortComboW, minGap: 8f);
                ImGui.SetNextItemWidth(sortComboW);
                if (ImGui.BeginCombo("##MonVmSort", sortLbl))
                {
                    for (int s = 0; s <= (int)SortMode.ContractVmName; s++)
                    {
                        SortMode sm = (SortMode)s;
                        if (ImGui.Selectable($"{GetSortModeLabel(sm)}##ms_{s}", _sortMode == sm))
                        {
                            _sortMode = sm;
                            changed = true;
                        }
                    }
                    ImGui.EndCombo();
                }
            }

            if (changed)
                ApplyFiltersAndSort(ctx);
        }

        private void DrawVirtualizedTriageTable(MsrConsoleContext ctx)
        {
            if (_filteredRows.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No VMs match the active triage filter criteria.");
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float stColW = Mathf.Max(110f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + st.CellPadding.x * 2f + 6f);
            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable("##MonAllVmsTbl", 7, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stColW);
                ImGui.TableSetupColumn("VM & Role", ImGuiTableColumnFlags.WidthStretch, 1.00f);
                ImGui.TableSetupColumn("Archetype & Workload", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Physical Host", ImGuiTableColumnFlags.WidthStretch, 1.20f);
                ImGui.TableSetupColumn("Compute & RAM", ImGuiTableColumnFlags.WidthStretch, 1.20f);
                ImGui.TableSetupColumn("Delay & Clock", ImGuiTableColumnFlags.WidthStretch, 0.88f);
                ImGui.TableSetupColumn("Activity / SLA", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                using (var clipper = MsrListClipper.Begin(_filteredRows.Count, -1f))
                {
                    while (clipper.Step())
                    {
                        for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                            DrawTriageVmRow(ctx, _filteredRows[i], rowH);
                    }
                }

                ImGui.EndTable();
            }
        }

        private static void DrawTriageVmRow(MsrConsoleContext ctx, in MsrFlatVmRow row, float rowH)
        {
            MsrVmInstance vm = row.Vm;
            (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
            ImGui.PushID(MsrVmTableView.ComputeStableVmRowId(vm, row.OwnerContract, row.IsRdWorker));
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

            // Col 0: Status
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.Badge(vst, vcol);

            // Col 1: VM & Role
            ImGui.TableSetColumnIndex(1);
            MsrVmTableView.DrawVmNameWithClassBadge(vm, row.IsRdWorker ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary);

            // Col 2: Archetype & Workload
            ImGui.TableSetColumnIndex(2);
            if (row.IsRdWorker || row.OwnerContract == null)
            {
                MsrImGuiWidgets.Badge("R&D", MsrImGuiStyle.AccentOrange);
                ImGui.SameLine(0f, 4f);
                MsrVmTableView.DrawClickableGroupPrefix(ctx, row.GroupName, $"[{row.GroupName}]");
                ImGui.SameLine(0f, 4f);
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, row.RdProjectTitle);
            }
            else
            {
                string archTag = MsrComputePhysics.GetArchetypeShortTag(row.OwnerContract.Archetype);
                Vector4 archCol = GetArchetypeColor(row.OwnerContract.Archetype);
                MsrImGuiWidgets.Badge(archTag, archCol);
                if (ImGui.IsItemHovered())
                {
                    (_, _, string archTip) = MsrConsoleFormatters.GetArchetypeBadge(row.OwnerContract.Archetype);
                    MsrImGuiWidgets.ShowTooltip(archTip);
                }
                ImGui.SameLine(0f, 4f);
                MsrVmTableView.DrawClickableGroupPrefix(ctx, row.GroupName, $"[{row.GroupName}]");
                ImGui.SameLine(0f, 4f);
                MsrVmTableView.DrawClickableContractTitle(ctx, row.OwnerContract);
            }

            // Col 3: Physical Host (PIN badge, inspect host on left-click, Move & Pin + Locate popup on right-click)
            ImGui.TableSetColumnIndex(3);
            MsrVmTableView.DrawHostServerCell(ctx, vm, "— unplaced —", row.OwnerContract);

            // Col 4: Compute & RAM
            ImGui.TableSetColumnIndex(4);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, MsrConsoleFormatters.FormatVmFootprint(vm));
            if (ImGui.IsItemHovered())
                MsrConsoleFormatters.DrawVmDevicesTooltip(vm);

            // Col 5: Delay & Clock
            ImGui.TableSetColumnIndex(5);
            DrawVmDelayAndClockCell(ctx, vm, row.OwnerContract, row.IsRdWorker);

            // Col 6: Activity / SLA
            ImGui.TableSetColumnIndex(6);
            MsrVmTableView.DrawVmActivityCell(vm, row.OwnerContract, muted: row.IsRdWorker, showDownloadBar: false, includeDelayBadges: false);

            ImGui.PopID();
        }

        private static void DrawVmDelayAndClockCell(
            MsrConsoleContext ctx,
            MsrVmInstance vm,
            MsrActiveContract con,
            bool isRdWorker)
        {
            if (isRdWorker || con == null)
            {
                if (vm == null)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "R&D Lab");
                    return;
                }
                string rdDelayStr = vm.EffectiveDelayMs < 10f ? $"{vm.EffectiveDelayMs:F1} ms" : $"{vm.EffectiveDelayMs:F0} ms";
                Vector4 rdDelayCol = vm.EffectiveDelayMs > 28f ? MsrImGuiStyle.StatusErr
                                   : vm.EffectiveDelayMs >= 15f ? MsrImGuiStyle.StatusWarn
                                   : MsrImGuiStyle.AccentCyan;
                MsrImGuiWidgets.TextColored(rdDelayCol, rdDelayStr);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.ShowTooltip($"{vm.Name} (R&D Lab VM)\nEffective Delay: {vm.EffectiveDelayMs:F1} ms\n{(string.IsNullOrEmpty(vm.StatusNote) ? "Contributed to Lab Research speed & Clean Certification score." : vm.StatusNote)}");

                if (vm.IsCpuClockCapped || vm.IsGpuClockCapped)
                {
                    ImGui.SameLine(0f, 5f);
                    MsrImGuiWidgets.Badge("CAP", MsrImGuiStyle.StatusWarn);
                    if (ImGui.IsItemHovered())
                    {
                        int labTier = MsrResearchWorkerScheduler.ResolveExpectedLabSiliconTierForRdVm(vm.VmId);
                        float refGhz = (vm.IsGpuClockCapped && !vm.IsCpuClockCapped)
                            ? MsrComputePhysics.GetRefGpuClockGhz(labTier)
                            : MsrComputePhysics.GetRefCpuClockGhz(labTier);
                        MsrImGuiWidgets.ShowTooltip(
                            $"Host silicon is below this Lab project's baseline T{labTier} reference clock ({refGhz:F2} GHz) — slows RP/s; upgrade Lab CPUs/GPUs to T{labTier}+.");
                    }
                }
                return;
            }

            bool capped = vm.IsCpuClockCapped || vm.IsGpuClockCapped;
            if (con.Archetype == MsrWorkloadArchetype.ThroughputBatch)
            {
                Vector4 spdCol = con.LiveBatchSpeedRatio >= 0.98f ? MsrImGuiStyle.StatusOk
                               : con.LiveBatchSpeedRatio < 0.85f ? MsrImGuiStyle.StatusErr
                               : con.LiveBatchSpeedRatio < 0.95f ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.TextPrimary;
                MsrImGuiWidgets.TextColored(spdCol, $"{con.LiveBatchSpeedRatio:F2}x");
                if (ImGui.IsItemHovered())
                    DrawDelayAndClockTooltip(ctx, vm, con);
            }
            else
            {
                string dStr = vm.EffectiveDelayMs < 10f ? $"{vm.EffectiveDelayMs:F1} ms" : $"{vm.EffectiveDelayMs:F0} ms";
                Vector4 dCol = MsrConsoleFormatters.GetDelayColor(con.Archetype, vm.EffectiveDelayMs);
                MsrImGuiWidgets.TextColored(dCol, dStr);
                if (ImGui.IsItemHovered())
                    DrawDelayAndClockTooltip(ctx, vm, con);
            }

            if (capped)
            {
                ImGui.SameLine(0f, 5f);
                MsrImGuiWidgets.Badge("CAP", con.StrictZeroThrottle ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn);
                if (ImGui.IsItemHovered())
                    DrawDelayAndClockTooltip(ctx, vm, con);
            }
        }

        private static void DrawDelayAndClockTooltip(MsrConsoleContext ctx, MsrVmInstance vm, MsrActiveContract con)
        {
            if (!MsrUiRuntime.CursorVisible || vm == null || con == null) return;
            (_, _, string archTip) = MsrConsoleFormatters.GetArchetypeBadge(con.Archetype);

            ImGui.BeginTooltip();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, $"{vm.Name}  —  Physics & Clock Breakdown");
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, archTip);
            ImGui.Separator();

            MsrHostVmStats hs = vm.HostComputeRefId != 0L ? MsrConsoleFormatters.GetHostVmStats(vm.HostComputeRefId) : default;
            float clockStretchMs = vm.CpuClockOverrunMs + vm.GpuClockOverrunMs;

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"Effective Delay: {vm.EffectiveDelayMs:F1} ms");
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"  Host CPU Ready Queue: {hs.HostCpuDelayMs:F1} ms");
            if (vm.GpuCores > 0 || hs.HostGpuDelayMs > 0.05f)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"  Host GPU Ready Queue: {hs.HostGpuDelayMs:F1} ms");
            MsrImGuiWidgets.TextColored(clockStretchMs > 0.1f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary,
                $"  Clock Cycle Stretch Overrun: +{clockStretchMs:F1} ms");
            MsrImGuiWidgets.TextColored(con.GroupSanIoDelayMs > 10f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary,
                $"  Cluster SAN I/O Wait: {con.GroupSanIoDelayMs:F1} ms");

            if (vm.HostComputeRefId != 0L && ctx != null)
            {
                MsrRackSnapshot hRack = ctx.FindRackContainingUnit(vm.HostComputeRefId);
                MsrUnitSnapshot hUnit = MsrConsoleContext.FindUnit(hRack, vm.HostComputeRefId);
                if (hUnit != null)
                {
                    float refCpuGhz = MsrComputePhysics.GetRefCpuClockGhz(con.Tier);
                    MsrImGuiWidgets.TextColored(vm.IsCpuClockCapped ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextPrimary,
                        $"Host CPU Clock: {hUnit.Specs.AvgCpuClockGhz:F2} GHz vs T{con.Tier} Ref {refCpuGhz:F2} GHz{(vm.IsCpuClockCapped ? " [CLOCK CAP]" : "")}");
                    if (vm.GpuCores > 0)
                    {
                        float refGpuGhz = MsrComputePhysics.GetRefGpuClockGhz(con.Tier);
                        MsrImGuiWidgets.TextColored(vm.IsGpuClockCapped ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextPrimary,
                            $"Host GPU Clock: {hUnit.Specs.AvgGpuClockGhz:F2} GHz vs T{con.Tier} Ref {refGpuGhz:F2} GHz{(vm.IsGpuClockCapped ? " [CLOCK CAP]" : "")}");
                    }
                }
            }
            ImGui.EndTooltip();
        }

        private void RebuildAllRows(List<MsrActiveContract> contracts, List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            _allRows.Clear();
            _countAll = _countIssues = _countHighDelay = _countClockCap = _countPinned = 0;

            if (contracts != null)
            {
                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract c = contracts[ci];
                    for (int vi = 0; vi < c.Vms.Count; vi++)
                    {
                        var row = new MsrFlatVmRow(c.Vms[vi], c, c.GroupName, null, isRdWorker: false);
                        _allRows.Add(row);
                        _countAll++;
                        if (IsRowIssue(row)) _countIssues++;
                        if (IsRowHighDelay(row)) _countHighDelay++;
                        if (row.IsCpuClockCapped || row.IsGpuClockCapped) _countClockCap++;
                        if (row.IsHostPinned) _countPinned++;
                    }
                }
            }

            if (rdVms != null)
            {
                for (int ri = 0; ri < rdVms.Count; ri++)
                {
                    MsrHypervisorEngine.MsrRdVmEntry entry = rdVms[ri];
                    var rdRow = new MsrFlatVmRow(entry.Vm, null, entry.GroupName, entry.ProjectTitle, isRdWorker: true);
                    _allRows.Add(rdRow);
                    _countAll++;
                    if (IsRowHighDelay(rdRow)) _countHighDelay++;
                    if (rdRow.IsCpuClockCapped || rdRow.IsGpuClockCapped) _countClockCap++;
                }
            }
        }

        private void ApplyFiltersAndSort(MsrConsoleContext ctx)
        {
            _lastVmFilter = ctx.MonitoringVmFilter;
            _lastGroupFilter = ctx.MonitoringGroupFilter ?? string.Empty;
            _lastHostFilter = ctx.MonitoringHostFilterRefId;

            _filteredRows.Clear();
            bool hasSearch = !string.IsNullOrEmpty(_searchText);
            bool hasGrp = !string.IsNullOrEmpty(_lastGroupFilter);
            bool hasHost = _lastHostFilter != 0L;

            for (int i = 0; i < _allRows.Count; i++)
            {
                MsrFlatVmRow r = _allRows[i];
                if (hasGrp && !string.Equals(r.GroupName, _lastGroupFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (hasHost && (r.Vm == null || r.Vm.HostComputeRefId != _lastHostFilter))
                    continue;

                if (!MatchesTriageFilter(r, _lastVmFilter))
                    continue;

                if (!MatchesArchetypeFilter(r, _archFilter))
                    continue;

                if (hasSearch && !MatchesSearch(r, _searchText))
                    continue;

                _filteredRows.Add(r);
            }

            _filteredRows.Sort(GetSortComparison(_sortMode));
        }

        private static bool MatchesTriageFilter(in MsrFlatVmRow r, MsrVmTriageFilter filter)
        {
            switch (filter)
            {
                case MsrVmTriageFilter.IssuesOnly: return IsRowIssue(r);
                case MsrVmTriageFilter.HighDelay: return IsRowHighDelay(r);
                case MsrVmTriageFilter.ClockCapped: return r.IsCpuClockCapped || r.IsGpuClockCapped;
                case MsrVmTriageFilter.Pinned: return r.IsHostPinned;
                default: return true;
            }
        }

        private static bool MatchesArchetypeFilter(in MsrFlatVmRow r, ArchetypeFilter af)
        {
            switch (af)
            {
                case ArchetypeFilter.LatencyCritical:
                    return !r.IsRdWorker && r.OwnerContract != null && r.OwnerContract.Archetype == MsrWorkloadArchetype.LatencyCritical;
                case ArchetypeFilter.InteractiveBurst:
                    return !r.IsRdWorker && r.OwnerContract != null && r.OwnerContract.Archetype == MsrWorkloadArchetype.InteractiveBurst;
                case ArchetypeFilter.ThroughputBatch:
                    return !r.IsRdWorker && r.OwnerContract != null && r.OwnerContract.Archetype == MsrWorkloadArchetype.ThroughputBatch;
                case ArchetypeFilter.StorageArchival:
                    return !r.IsRdWorker && r.OwnerContract != null && r.OwnerContract.Archetype == MsrWorkloadArchetype.StorageArchival;
                case ArchetypeFilter.RdWorkers:
                    return r.IsRdWorker;
                default:
                    return true;
            }
        }

        private static bool MatchesSearch(in MsrFlatVmRow r, string query)
        {
            MsrVmInstance vm = r.Vm;
            if (vm != null)
            {
                if (!string.IsNullOrEmpty(vm.Name) && vm.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (!string.IsNullOrEmpty(vm.HostComputeName) && vm.HostComputeName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (!string.IsNullOrEmpty(vm.HostRackName) && vm.HostRackName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            if (!string.IsNullOrEmpty(r.GroupName) && r.GroupName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (r.OwnerContract != null)
            {
                if (!string.IsNullOrEmpty(r.OwnerContract.Title) && r.OwnerContract.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (!string.IsNullOrEmpty(r.OwnerContract.ClientName) && r.OwnerContract.ClientName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            if (!string.IsNullOrEmpty(r.RdProjectTitle) && r.RdProjectTitle.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static bool IsRowIssue(in MsrFlatVmRow r)
        {
            if (r.IsRdWorker || r.Vm == null || r.OwnerContract == null) return false;
            MsrVmInstance vm = r.Vm;
            if (vm.Status == MsrVmStatus.Offline || vm.Status == MsrVmStatus.Degraded) return true;
            if (vm.HostComputeRefId == 0L && (r.OwnerContract.Phase == MsrContractPhase.Running || r.OwnerContract.Phase == MsrContractPhase.Migrating))
                return true;
            if (r.IsCpuClockCapped || r.IsGpuClockCapped) return true;
            return MsrBottleneckCollector.IsVmDelayBreaching(r.OwnerContract.Archetype, r.EffectiveDelayMs);
        }

        private static bool IsRowHighDelay(in MsrFlatVmRow r)
        {
            if (r.IsRdWorker) return r.EffectiveDelayMs >= 15f;
            if (r.OwnerContract == null) return false;
            return r.EffectiveDelayMs >= 12f || MsrBottleneckCollector.IsVmDelayBreaching(r.OwnerContract.Archetype, r.EffectiveDelayMs);
        }

        private static int CompareWorstTriage(MsrFlatVmRow a, MsrFlatVmRow b)
        {
            int ra = GetTriageRank(a);
            int rb = GetTriageRank(b);
            if (ra != rb) return ra.CompareTo(rb);
            int del = b.EffectiveDelayMs.CompareTo(a.EffectiveDelayMs);
            if (del != 0) return del;
            float loadA = a.Vm != null ? (a.Vm.LiveCpuMhz + a.Vm.LiveGpuMhz) : 0f;
            float loadB = b.Vm != null ? (b.Vm.LiveCpuMhz + b.Vm.LiveGpuMhz) : 0f;
            return loadB.CompareTo(loadA);
        }

        private static int GetTriageRank(in MsrFlatVmRow r)
        {
            if (r.IsRdWorker || r.Vm == null || r.OwnerContract == null) return 4;
            if (r.Vm.Status == MsrVmStatus.Offline || r.Vm.Status == MsrVmStatus.Degraded ||
                (r.Vm.HostComputeRefId == 0L && (r.OwnerContract.Phase == MsrContractPhase.Running || r.OwnerContract.Phase == MsrContractPhase.Migrating)))
                return 0;
            if (r.IsCpuClockCapped || r.IsGpuClockCapped || MsrBottleneckCollector.IsVmDelayBreaching(r.OwnerContract.Archetype, r.EffectiveDelayMs))
                return 1;
            if (r.EffectiveDelayMs >= 12f)
                return 2;
            return 3;
        }

        private static int CompareHostAZ(MsrFlatVmRow a, MsrFlatVmRow b)
        {
            string ha = a.Vm?.HostComputeName ?? string.Empty;
            string hb = b.Vm?.HostComputeName ?? string.Empty;
            if (string.IsNullOrEmpty(ha) != string.IsNullOrEmpty(hb))
                return string.IsNullOrEmpty(ha) ? 1 : -1;
            int cmp = string.Compare(ha, hb, StringComparison.OrdinalIgnoreCase);
            return cmp != 0 ? cmp : string.Compare(a.Vm?.Name, b.Vm?.Name, StringComparison.OrdinalIgnoreCase);
        }

        private static int CompareContractVmName(MsrFlatVmRow a, MsrFlatVmRow b)
        {
            string ca = a.OwnerContract != null ? a.OwnerContract.Title : a.RdProjectTitle;
            string cb = b.OwnerContract != null ? b.OwnerContract.Title : b.RdProjectTitle;
            int cmp = string.Compare(ca, cb, StringComparison.OrdinalIgnoreCase);
            return cmp != 0 ? cmp : string.Compare(a.Vm?.Name, b.Vm?.Name, StringComparison.OrdinalIgnoreCase);
        }

        private static Comparison<MsrFlatVmRow> GetSortComparison(SortMode mode)
        {
            switch (mode)
            {
                case SortMode.DelayDesc: return SortDelayDescCmp;
                case SortMode.CpuMhzDesc: return SortCpuDescCmp;
                case SortMode.GpuMhzDesc: return SortGpuDescCmp;
                case SortMode.RamDesc: return SortRamDescCmp;
                case SortMode.HostAZ: return SortHostAZCmp;
                case SortMode.ContractVmName: return SortNameCmp;
                default: return SortWorstTriageCmp;
            }
        }

        private static string GetArchetypeFilterLabel(ArchetypeFilter af)
        {
            switch (af)
            {
                case ArchetypeFilter.LatencyCritical: return "Arch: Latency-Critical";
                case ArchetypeFilter.InteractiveBurst: return "Arch: Interactive";
                case ArchetypeFilter.ThroughputBatch: return "Arch: Batch / HPC";
                case ArchetypeFilter.StorageArchival: return "Arch: Archival I/O";
                case ArchetypeFilter.RdWorkers: return "Arch: R&D Workers";
                default: return "All Archetypes";
            }
        }

        private static string GetSortModeLabel(SortMode sm)
        {
            switch (sm)
            {
                case SortMode.DelayDesc: return "Delay (ms)";
                case SortMode.CpuMhzDesc: return "CPU MHz";
                case SortMode.GpuMhzDesc: return "GPU MHz";
                case SortMode.RamDesc: return "RAM Footprint";
                case SortMode.HostAZ: return "Physical Host A-Z";
                case SortMode.ContractVmName: return "Contract / Name";
                default: return "Worst Triage";
            }
        }

        private static Vector4 GetArchetypeColor(MsrWorkloadArchetype arch)
        {
            switch (arch)
            {
                case MsrWorkloadArchetype.LatencyCritical: return MsrImGuiStyle.StatusErr;
                case MsrWorkloadArchetype.ThroughputBatch: return MsrImGuiStyle.AccentCyan;
                case MsrWorkloadArchetype.StorageArchival: return MsrImGuiStyle.UnitStorage;
                default: return MsrImGuiStyle.AccentOrange;
            }
        }
    }
}
