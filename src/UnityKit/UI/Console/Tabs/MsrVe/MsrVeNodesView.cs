using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Cluster -> Compute Nodes Inspector inside Tab 3 (MSR-VE), plus Site -> Unassigned Hardware pool.
    /// Features live CPU/RAM/GPU telemetry, delay ms, 1-click [Drain]/[Cancel]/[Resume] Maintenance Mode,
    /// [Hardware] &amp; [Locate] jumps, and Unassigned server assignment.
    /// </summary>
    internal sealed class MsrVeNodesView
    {
        private sealed class RackBucket
        {
            public MsrRackSnapshot Rack;
            public readonly List<MsrGroupMemberSnapshot> Members = new List<MsrGroupMemberSnapshot>(8);
            public int VmCount;
            public bool HasAlert;
        }

        private readonly List<MsrGroupMemberSnapshot> _computeMembers = new List<MsrGroupMemberSnapshot>();
        private readonly List<RackBucket> _rackBuckets = new List<RackBucket>(8);
        private readonly List<RackBucket> _bucketPool = new List<RackBucket>(8);
        private readonly Dictionary<long, RackBucket> _bucketLookup = new Dictionary<long, RackBucket>(8);
        private readonly HashSet<long> _collapsedRackIds = new HashSet<long>();
        private readonly MsrTableColumn[] _cols = new MsrTableColumn[9];
        private bool _groupByRack;

        internal bool GroupByRack
        {
            get => _groupByRack;
            set => _groupByRack = value;
        }

        public void Reset()
        {
            _groupByRack = false;
            _collapsedRackIds.Clear();
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            ref MsrTimedBanner feedback)
        {
            if (snap == null || grp == null) return;

            _computeMembers.Clear();
            for (int i = 0; i < grp.Members.Count; i++)
            {
                if (grp.Members[i].Unit.IsCompute)
                    _computeMembers.Add(grp.Members[i]);
            }

            int ovc = MsrHypervisorEngine.GetGroupOvercommitRatio(snap.ScopeId, grp.GroupName);
            MsrImGuiWidgets.BadgedSectionHeader(
                $"COMPUTE NODES — '{grp.GroupName}' ({_computeMembers.Count})",
                $"{grp.OnlineActiveComputeHosts}/{grp.TotalRegisteredComputeHosts} active · {grp.PlannedMaintComputeHosts} in maint · {grp.OnlineCpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} RAM",
                grp.HasQuorum ? "QUORUM HA" : (grp.TotalRegisteredComputeHosts >= 2 ? "LIVE-MIG OK" : "SINGLE HOST"),
                grp.HasQuorum ? MsrImGuiStyle.StatusOk : (grp.TotalRegisteredComputeHosts >= 2 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted),
                null,
                MsrImGuiStyle.UnitCompute,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.HaQuorumMaintenance);
            ImGui.Spacing();

            if (_computeMembers.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeNoComputeNodesBox",
                    $"No Compute Servers assigned to '{grp.GroupName}'",
                    "Click '+ Assign Hardware' to add unassigned 1U/2U Compute Servers or seated 4U Compute Blades.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "EMPTY",
                    drawFooter: !ctx.ViewOnly ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button("+ Assign Compute / Blades...##VeEmptyAddComp", MsrImGuiStyle.ToneOk))
                            ctx.HardwareAssignPopup.OpenForCluster(snap, grp.GroupName, MsrAssignTypeFilter.Compute);
                    }) : null);
                return;
            }

            bool hasAnyGpu = false;
            for (int i = 0; i < _computeMembers.Count; i++)
            {
                if (_computeMembers[i].Unit.Specs.GpuCores > 0)
                {
                    hasAnyGpu = true;
                    break;
                }
            }

            // Group compute members by Rack (ordered by snap.Racks order for deterministic physical layout)
            BuildRackBuckets(snap);

            // Flat / By Rack grouping toolbar
            float sp = ImGui.GetStyle().ItemSpacing.x;
            if (MsrNav.FilterChip($"Flat ({_computeMembers.Count})##VeNodesFlat_{grp.GroupName}", !_groupByRack))
                _groupByRack = false;
            ImGui.SameLine(0f, sp);
            if (MsrNav.FilterChip($"By Rack ({_rackBuckets.Count})##VeNodesByRack_{grp.GroupName}", _groupByRack))
                _groupByRack = true;

            if (_groupByRack && _rackBuckets.Count >= 2)
            {
                string expLbl = $"Expand All##VeNodesExp_{grp.GroupName}";
                string colLbl = $"Collapse All##VeNodesCol_{grp.GroupName}";
                float rightW = MsrImGuiWidgets.MeasureButtonWidth(expLbl) + sp + MsrImGuiWidgets.MeasureButtonWidth(colLbl) + 4f;
                if (ImGui.GetContentRegionAvail().x >= rightW + 10f)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
                }
                if (MsrImGuiWidgets.Button(expLbl, MsrImGuiStyle.ToneDark))
                    _collapsedRackIds.Clear();
                ImGui.SameLine(0f, sp);
                if (MsrImGuiWidgets.Button(colLbl, MsrImGuiStyle.ToneDark))
                {
                    for (int b = 0; b < _rackBuckets.Count; b++)
                        _collapsedRackIds.Add(_rackBuckets[b].Rack.ReferenceId);
                }
            }

            ImGui.Spacing();

            if (!_groupByRack)
            {
                DrawNodesTable(ctx, snap, anchorRack, grp, ovc, _computeMembers, "flat", hideRackInHostLabel: false, hasAnyGpu, ref feedback);
                return;
            }

            float inspectW = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float hdrH = Mathf.Max(MsrImGuiWidgets.FrameHeight, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f));

            for (int b = 0; b < _rackBuckets.Count; b++)
            {
                RackBucket bucket = _rackBuckets[b];
                MsrRackSnapshot rack = bucket.Rack;
                long rackId = rack.ReferenceId;
                bool isCollapsed = _collapsedRackIds.Contains(rackId);

                (string rst, Vector4 rcol) = MsrConsoleFormatters.GetRackStatus(rack);
                string summary = $"{rst}  ·  {bucket.Members.Count} Host{(bucket.Members.Count == 1 ? "" : "s")}  ·  {bucket.VmCount} VM  ·  {rack.ChassisTempC:F0}°C";
                int swatch = MsrPaintColors.IsCustomPainted(rack.PaintColorIndex) ? rack.PaintColorIndex : -1;

                float hdrW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - inspectW - sp);
                bool expanded = MsrImGuiWidgets.CollapsibleGroupHeader(
                    $"venoderk_{grp.GroupName}_{rackId}",
                    rack.DisplayName,
                    summary,
                    rcol,
                    ref isCollapsed,
                    highlightWhenCollapsed: bucket.HasAlert,
                    widthOverride: hdrW,
                    heightOverride: hdrH,
                    swatchColorIndex: swatch);

                if (isCollapsed) _collapsedRackIds.Add(rackId);
                else _collapsedRackIds.Remove(rackId);

                ImGui.SameLine(0f, sp);
                if (MsrImGuiWidgets.Button($"Inspect##venrk_{rackId}", MsrImGuiStyle.ToneDark, minWidth: inspectW, fixedHeight: hdrH))
                    ctx.InspectRack(rackId, 0L);

                if (expanded)
                {
                    DrawNodesTable(ctx, snap, anchorRack, grp, ovc, bucket.Members, $"rk_{rackId}", hideRackInHostLabel: true, hasAnyGpu, ref feedback);
                    ImGui.Spacing();
                }
            }
        }

        private void BuildRackBuckets(MsrNetworkSnapshot snap)
        {
            for (int i = 0; i < _rackBuckets.Count; i++)
            {
                _rackBuckets[i].Members.Clear();
                _rackBuckets[i].Rack = null;
                _rackBuckets[i].VmCount = 0;
                _rackBuckets[i].HasAlert = false;
                _bucketPool.Add(_rackBuckets[i]);
            }
            _rackBuckets.Clear();
            _bucketLookup.Clear();

            // Pre-seed bucket lookup in snap.Racks order so racks appear in consistent order
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rk = snap.Racks[r];
                bool hasAny = false;
                for (int m = 0; m < _computeMembers.Count; m++)
                {
                    if (_computeMembers[m].Rack != null && _computeMembers[m].Rack.ReferenceId == rk.ReferenceId)
                    {
                        hasAny = true;
                        break;
                    }
                }
                if (!hasAny) continue;
                RackBucket b = RentBucket(rk);
                _rackBuckets.Add(b);
                _bucketLookup[rk.ReferenceId] = b;
            }

            for (int i = 0; i < _computeMembers.Count; i++)
            {
                MsrGroupMemberSnapshot mem = _computeMembers[i];
                if (mem.Rack == null) continue;
                if (!_bucketLookup.TryGetValue(mem.Rack.ReferenceId, out RackBucket b))
                {
                    b = RentBucket(mem.Rack);
                    _rackBuckets.Add(b);
                    _bucketLookup[mem.Rack.ReferenceId] = b;
                }
                b.Members.Add(mem);
                MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(mem.Unit.ReferenceId);
                b.VmCount += hs.VmCount;
                if (!mem.Rack.IsOnline || mem.Rack.ChassisTempC >= 45f || hs.AnyDegradedVm)
                    b.HasAlert = true;
            }
        }

        private RackBucket RentBucket(MsrRackSnapshot rack)
        {
            RackBucket b;
            int last = _bucketPool.Count - 1;
            if (last >= 0)
            {
                b = _bucketPool[last];
                _bucketPool.RemoveAt(last);
            }
            else
            {
                b = new RackBucket();
            }
            b.Rack = rack;
            b.Members.Clear();
            b.VmCount = 0;
            b.HasAlert = false;
            return b;
        }

        private void DrawNodesTable(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            int ovc,
            List<MsrGroupMemberSnapshot> members,
            string tableIdSuffix,
            bool hideRackInHostLabel,
            bool hasAnyGpu,
            ref MsrTimedBanner feedback)
        {
            float stW = MsrKit.MeasureCellStatus("DRAIN 100%") + 4f;
            float roleW = Mathf.Max(82f, MsrImGuiWidgets.MeasureComboWidth("Compute", minWidth: 80f) - 10f);
            float delayW = Mathf.Max(46f, ImGui.CalcTextSize("+99 ms").x + 4f);
            float vmsW = Mathf.Max(56f, ImGui.CalcTextSize("99 VM · 9P").x + 4f);
            // Keep the 2 primary actions inline ('Move', 'Drain'/'Resume') and fold secondary/destructive
            // actions ('Locate', 'Remove') into '...' so wide tables stay clean and GPU/CPU meters breathe.
            float actW = MsrKit.MeasureRowActionsWidth("Move", "Resume", "...") + 10f;

            int colCount = hasAnyGpu ? 9 : 8;

            // Narrow layout (720p, explorer open): fold all row actions into one 'Actions' menu and use short meter values.
            float cellPadX = ImGui.GetStyle().CellPadding.x * 2f * colCount;
            float stretchMin = hasAnyGpu ? 520f : 420f;
            bool compact = ImGui.GetContentRegionAvail().x - (stW + roleW + delayW + vmsW + actW + cellPadX) < stretchMin;
            if (compact)
                actW = MsrKit.MeasureRowActionsMenuWidth("Actions") + 8f;

            int ci = 0;
            _cols[ci++] = MsrTableColumn.Status(stW);
            _cols[ci++] = MsrTableColumn.Stretch("Host", compact ? 1.45f : 1.55f);
            _cols[ci++] = MsrTableColumn.Fixed("Role", roleW);
            _cols[ci++] = MsrTableColumn.Fixed("VMs", vmsW);
            _cols[ci++] = MsrTableColumn.Stretch("CPU", compact ? 0.95f : 1.0f);
            _cols[ci++] = MsrTableColumn.Stretch(compact ? "RAM" : "RAM (1:1)", compact ? 0.90f : 0.95f);
            if (hasAnyGpu)
                _cols[ci++] = MsrTableColumn.Stretch("GPU", compact ? 0.95f : 1.15f);
            _cols[ci++] = MsrTableColumn.Fixed("Delay", delayW);
            _cols[ci++] = MsrTableColumn.Actions(actW, "##actions");

            if (MsrKit.BeginDataTable($"##MsrVeNodesTbl_{grp.GroupName}_{tableIdSuffix}", _cols, ci, alignToFrame: true))
            {
                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
                for (int i = 0; i < members.Count; i++)
                {
                    MsrGroupMemberSnapshot m = members[i];
                    MsrUnitSnapshot u = m.Unit;
                    MsrKit.DataRow((int)(u.ReferenceId & 0x7FFFFFFF), minHeight: rowH);

                    MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(u.ReferenceId);
                    float cpuFrac = u.Specs.CpuMhz > 1f ? hs.LiveCpuMhz / u.Specs.CpuMhz : 0f;
                    float ramFrac = u.Specs.RamGb > 0 ? (float)hs.AllocRamGb / u.Specs.RamGb : 0f;
                    int maxVgpu = Math.Max(1, u.Specs.GpuCores * ovc);
                    float gpuFrac = u.Specs.GpuMhz > 1f ? hs.LiveGpuMhz / u.Specs.GpuMhz : 0f;

                    int pinnedOnHost = 0;
                    if (hs.HostedVms != null)
                    {
                        for (int vi = 0; vi < hs.HostedVms.Count; vi++)
                        {
                            if (hs.HostedVms[vi].VmId > 0 && hs.HostedVms[vi].IsHostPinned)
                                pinnedOnHost++;
                        }
                    }

                    if (u.IsDraining)
                        MsrKit.CellStatusCol($"DRAIN {u.MaintenanceDrainProgress01 * 100f:F0}%", MsrTone.Info);
                    else if (u.IsInMaintenance)
                        MsrKit.CellStatusCol("MAINT", MsrTone.Warn);
                    else
                    {
                        (string mst, Vector4 mcol) = MsrConsoleFormatters.GetRackStatus(m.Rack);
                        MsrKit.CellStatusCol(mst, mcol);
                    }

                    // Host: optional subtle server paint chip + name link + rack/U position in muted text
                    ImGui.TableNextColumn();
                    if (MsrPaintColors.IsCustomPainted(u.PaintColorIndex))
                    {
                        MsrPaintColors.DrawInlinePaintChipOnly(u.PaintColorIndex, "Server Paint");
                        ImGui.SameLine(0f, 5f);
                    }
                    MsrKit.CellAlignText();
                    // The name gets the cell first; the rack/temperature note only shows when it fits whole
                    // (otherwise it lives in the hint bar), so a narrow column never shows "SRV-A... RA...".
                    float hostCellW = ImGui.GetContentRegionAvail().x;
                    float nameW = ImGui.CalcTextSize(u.DisplayName).x;
                    bool hot = m.Rack.ChassisTempC >= 45f;
                    string uRange = MsrConsoleFormatters.FormatUnitURange(u, "-");
                    string hostWhere = hideRackInHostLabel
                        ? uRange
                        : $"{m.Rack.DisplayName} {uRange} · {m.Rack.ChassisTempC:F0}°C";
                    bool whereFits = nameW + 8f + ImGui.CalcTextSize(hostWhere).x <= hostCellW;
                    if (MsrKit.LinkText(u.DisplayName, MsrImGuiStyle.UnitCompute, Mathf.Min(nameW, hostCellW)))
                        ctx.InspectRack(m.Rack.ReferenceId, u.ReferenceId);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(whereFits ? "Click to inspect this server & its hosted VMs in Hardware"
                            : $"{m.Rack.DisplayName} {uRange} · {m.Rack.ChassisTempC:F0}°C · click to inspect in Hardware", MsrHintTone.Info, "HOST");
                    if (whereFits)
                    {
                        ImGui.SameLine(0f, 8f);
                        MsrImGuiWidgets.TextColored(!hideRackInHostLabel && hot ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted, hostWhere);
                    }
                    else if (!hideRackInHostLabel && hot && nameW + 8f + ImGui.CalcTextSize("99°C").x <= hostCellW)
                    {
                        // Keep the one part that is an alert
                        ImGui.SameLine(0f, 8f);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"{m.Rack.ChassisTempC:F0}°C");
                    }

                    MsrRack12U hostAnchor = m.Rack?.RackRef ?? anchorRack;

                    ImGui.TableNextColumn();
                    MsrHostAffinityRole curAff = u.AffinityRole;
                    string affShort = MsrHostAffinityHelper.FormatShort(curAff);
                    Vector4 affCol = curAff == MsrHostAffinityRole.ControlAndLatency ? MsrImGuiStyle.AccentCyan
                                   : curAff == MsrHostAffinityRole.DataAndDb ? MsrImGuiStyle.UnitStorage
                                   : curAff == MsrHostAffinityRole.ComputeAndBatch ? MsrImGuiStyle.AccentOrange
                                   : MsrImGuiStyle.TextSecondary;
                    if (ctx.ViewOnly)
                    {
                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        MsrKit.Tag(affShort, affCol);
                    }
                    else
                    {
                        ImGui.SetNextItemWidth(-1f);
                        if (ImGui.BeginCombo($"##nrole_{tableIdSuffix}_{i}", affShort))
                        {
                            try
                            {
                                for (int r = 0; r <= 3; r++)
                                {
                                    var opt = (MsrHostAffinityRole)r;
                                    if (ImGui.Selectable(MsrHostAffinityHelper.FormatLabel(opt), opt == curAff) && !ctx.GuardPreviewMutation($"Set Host Affinity -> {MsrHostAffinityHelper.FormatShort(opt)}"))
                                    {
                                        ctx.Motherboard.SendSetHostAffinity(hostAnchor, u.ReferenceId, opt);
                                        feedback.Show($"Host '{u.DisplayName}' role affinity set to {MsrHostAffinityHelper.FormatLabel(opt)}.", 3.5f, affCol);
                                        ctx.RequestRefresh();
                                    }
                                }
                            }
                            finally
                            {
                                ImGui.EndCombo();
                            }
                        }
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Guides VM & Lab placement without locking capacity: Control=[CTL/NET/LAT] · Data=[MEM/STO] · Compute=[CMP/GPU/Batch]", MsrHintTone.Info, "AFFINITY");

                    string vmCellTxt = hs.VmCount == 0
                        ? "Idle"
                        : (pinnedOnHost > 0 ? $"{hs.VmCount} VM · {pinnedOnHost}P" : $"{hs.VmCount} VM");
                    Vector4 vmCellCol = hs.AnyDegradedVm ? MsrImGuiStyle.StatusWarn
                                      : hs.VmCount > 0 ? MsrImGuiStyle.TextPrimary
                                      : MsrImGuiStyle.TextMuted;
                    MsrKit.CellText(vmCellTxt, vmCellCol,
                        pinnedOnHost > 0 ? $"{hs.VmCount} VM(s) hosted ({pinnedOnHost} host-pinned) — use 'Move' to migrate VMs off or bulk-unpin." : null,
                        pinnedOnHost > 0 ? "PIN" : null);

                    if (u.Specs.CpuMhz > 1f)
                    {
                        MsrKit.CellMeterCol(cpuFrac, FormatMhzPair(hs.LiveCpuMhz, u.Specs.CpuMhz, compact),
                            hs.AnyDegradedVm ? MsrTone.Danger : cpuFrac > 0.85f ? MsrTone.Warn : MsrTone.Info,
                            compact ? $"CPU {FormatMhzPair(hs.LiveCpuMhz, u.Specs.CpuMhz, false)} live" : null);
                    }
                    else
                        MsrKit.CellMuted("No CPU");

                    if (u.Specs.RamGb > 0)
                    {
                        MsrKit.CellMeterCol(ramFrac, FormatGbPair(hs.AllocRamGb, u.Specs.RamGb, compact),
                            ramFrac > 0.92f ? MsrTone.Warn : MsrTone.Info,
                            compact ? $"RAM {FormatGbPair(hs.AllocRamGb, u.Specs.RamGb, false)} reserved (strict 1:1)" : null);
                    }
                    else
                        MsrKit.CellMuted("No RAM");

                    if (hasAnyGpu)
                    {
                        if (u.Specs.GpuCores > 0)
                        {
                            MsrKit.CellMeterCol(gpuFrac,
                                compact ? $"{hs.AllocVgpu}/{maxVgpu}v" : $"{MsrHardwareSpecs.FormatCpuFreqMhz(hs.LiveGpuMhz)} · {hs.AllocVgpu}/{maxVgpu} vGPU",
                                gpuFrac > 0.92f ? MsrTone.Warn : MsrTone.Info,
                                compact ? $"GPU {MsrHardwareSpecs.FormatCpuFreqMhz(hs.LiveGpuMhz)} live · {hs.AllocVgpu}/{maxVgpu} vGPU" : null);
                        }
                        else
                            MsrKit.CellMuted("—");
                    }

                    float worstDelay = Math.Max(hs.HostCpuDelayMs, hs.HostGpuDelayMs);
                    Vector4 dCol = worstDelay > 25f ? MsrImGuiStyle.StatusErr : worstDelay > 10f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary;
                    MsrKit.CellText(worstDelay > 0.1f ? $"+{worstDelay:F0} ms" : "0 ms", dCol);

                    int custVms = Math.Max(u.HostedLiveCustVms, MsrHypervisorEngine.GetHostedLiveCustVms(u.ReferenceId));
                    bool canMoveOff = !ctx.ViewOnly && !u.IsDraining && !u.IsInMaintenance && custVms > 0;
                    bool inMaint = u.IsDraining || u.IsInMaintenance;
                    string maintLbl = u.IsDraining ? "Cancel" : (u.IsInMaintenance ? "Resume" : "Drain");
                    bool locating = MsrLocateBeacon.IsTargetUnit(u.ReferenceId);
                    bool remLocked = custVms > 0;

                    int act = MsrKit.CellActions(
                        "##nact",
                        MsrAction.Ghost("##nmove", "Move", MsrTone.Info,
                            hint: canMoveOff
                                ? $"Live-migrate {custVms} Customer VM(s) off '{u.DisplayName}' onto peer hosts (keeps host Online & Active) or bulk-unpin."
                                : (inMaint ? "Host is already Draining or in Maintenance Mode." : "No active Customer VMs hosted on this server to migrate."),
                            hintTag: "MOVE",
                            disabled: !canMoveOff),
                        MsrAction.Ghost("##nmaint", maintLbl, inMaint ? MsrTone.Ok : MsrTone.Warn,
                            hint: u.IsDraining ? "Cancel Maintenance drain." : (u.IsInMaintenance ? "Exit Maintenance Mode and return host to active pool." : "Enter Maintenance Mode (Amber LED) to drain all VMs for safe hardware removal."),
                            hintTag: "MAINT",
                            disabled: ctx.ViewOnly,
                            active: inMaint),
                        MsrAction.Ghost("##nloc", locating ? "Stop locating" : "Locate in 3D", MsrTone.Brand,
                            hint: locating ? "Stop 3D UID Locator Beacon." : "Locate this Compute Host in 3D with the UID Beacon.",
                            hintTag: "LOCATE",
                            active: locating),
                        MsrAction.Danger("##nrem", "Remove from cluster",
                            hint: remLocked
                                ? $"Locked: hosting {custVms} live Customer VM(s) — use 'Move' or 'Drain' first before removing from cluster."
                                : $"Remove '{u.DisplayName}' from '{grp.GroupName}' (back to unassigned hardware).",
                            hintTag: remLocked ? "LOCK" : "UNASSIGN",
                            disabled: ctx.ViewOnly || remLocked,
                            separatorBefore: true,
                            hintTone: remLocked ? MsrHintTone.Warn : MsrHintTone.Info),
                        maxInline: compact ? 0 : 2,
                        foldToMenu: compact,
                        overflowLabel: compact ? "Actions" : "...",
                        overflowHint: $"More actions for '{u.DisplayName}' (Locate, Remove).");

                    switch (act)
                    {
                        case 0:
                            ctx.HostMigratePopup.Open(snap, m.Rack, u);
                            break;
                        case 1:
                            if (!ctx.GuardPreviewMutation($"{maintLbl} Maintenance on {u.DisplayName}"))
                            {
                                ctx.Motherboard.SendSetHostMaintenance(hostAnchor, u.ReferenceId, enter: !inMaint);
                                feedback.Show(
                                    inMaint
                                        ? (u.IsDraining ? $"Cancelled drain on '{u.DisplayName}'." : $"Exited Maintenance Mode on '{u.DisplayName}'.")
                                        : $"Started graceful Maintenance Mode on '{u.DisplayName}'.",
                                    inMaint ? 3.5f : 4.0f,
                                    inMaint ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan);
                                ctx.RequestRefresh();
                            }
                            break;
                        case 2:
                            if (locating)
                                MsrLocateBeacon.Stop();
                            else if (m.Rack != null)
                                MsrLocateBeacon.StartLocateUnit(m.Rack.ReferenceId, u.ReferenceId,
                                    $"{u.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(u)} on {m.Rack.DisplayName})");
                            break;
                        case 3:
                            if (!ctx.GuardPreviewMutation($"Unassign {u.DisplayName}"))
                            {
                                ctx.Motherboard.SendSetUnitGroup(u.TargetThing, string.Empty);
                                ctx.RequestRefresh();
                            }
                            break;
                    }

                    MsrKit.EndDataRow();
                }

                MsrKit.EndDataTable();
            }
        }

        private static string FormatMhzPair(float liveMhz, float capMhz, bool compact = false)
        {
            if (capMhz >= 1000f)
                return compact ? $"{liveMhz / 1000f:F1}/{capMhz / 1000f:F0}G" : $"{liveMhz / 1000f:F1} / {capMhz / 1000f:F0} GHz";
            return compact ? $"{liveMhz:F0}/{capMhz:F0}M" : $"{liveMhz:F0} / {capMhz:F0} MHz";
        }

        private static string FormatGbPair(int allocGb, int capGb, bool compact = false)
        {
            if (capGb >= 1024)
                return compact ? $"{allocGb / 1024f:F1}/{capGb / 1024f:F1}T" : $"{allocGb / 1024f:F1} / {capGb / 1024f:F1} TB";
            return compact ? $"{allocGb}/{capGb}G" : $"{allocGb} / {capGb} GB";
        }
    }
}
