using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Groups Sub-Tab 1 (Cluster Members with split Compute/Storage tables &amp; live per-host
    /// CPU/RAM/GPU utilization bars) plus the Unassigned Servers pool view.
    /// </summary>
    internal sealed class MsrGroupMembersView
    {
        private enum MemberKindFilter
        {
            All = 0,
            Compute = 1,
            Storage = 2
        }

        private MemberKindFilter _kindFilter = MemberKindFilter.All;
        private readonly List<MsrGroupMemberSnapshot> _computeMembers = new List<MsrGroupMemberSnapshot>();
        private readonly List<MsrGroupMemberSnapshot> _storageMembers = new List<MsrGroupMemberSnapshot>();

        public void Reset()
        {
            _kindFilter = MemberKindFilter.All;
        }

        public void Draw(MsrConsoleContext ctx, MsrGroupSnapshot grp, ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null || grp == null) return;

            _computeMembers.Clear();
            _storageMembers.Clear();
            for (int i = 0; i < grp.Members.Count; i++)
            {
                MsrGroupMemberSnapshot m = grp.Members[i];
                if (m.Unit.IsCompute) _computeMembers.Add(m);
                else if (m.Unit.Kind == MsrUnitKind.Storage2U) _storageMembers.Add(m);
            }

            if (_kindFilter == MemberKindFilter.Compute && _computeMembers.Count == 0 && _storageMembers.Count > 0)
                _kindFilter = MemberKindFilter.All;
            else if (_kindFilter == MemberKindFilter.Storage && _storageMembers.Count == 0 && _computeMembers.Count > 0)
                _kindFilter = MemberKindFilter.All;

            // =================================================================
            // MEMBERSHIP TOOLBAR (Assign Rack, Add Unassigned, Compute/Storage Filter)
            // =================================================================
            DrawMembershipToolbar(ctx, grp, ref feedback);
            ImGui.Spacing();

            if (grp.Members.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "EmptyGroupMembersInfo",
                    $"Group '{grp.GroupName}' has no servers yet",
                    "Use 'Assign Entire Rack...' or 'Add Unassigned Server...' above, or assign individual Compute & Storage servers from the Racks & Servers tab. 1U Modular Network Chassis remain shared across the entire Data Cable network.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "EMPTY");
                return;
            }

            bool showCompute = (_kindFilter == MemberKindFilter.All || _kindFilter == MemberKindFilter.Compute) && _computeMembers.Count > 0;
            bool showStorage = (_kindFilter == MemberKindFilter.All || _kindFilter == MemberKindFilter.Storage) && _storageMembers.Count > 0;

            if (showCompute)
            {
                DrawComputeMembersTable(ctx, grp);
                if (showStorage) ImGui.Spacing();
            }

            if (showStorage)
            {
                DrawStorageMembersTable(ctx, grp);
            }
        }

        private void DrawMembershipToolbar(MsrConsoleContext ctx, MsrGroupSnapshot grp, ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            float sp = ImGui.GetStyle().ItemSpacing.x;
            bool drewLeft = false;

            if (!ctx.ViewOnly)
            {
                const string assignRackLbl = "Assign Rack to Group...";
                if (MsrImGuiWidgets.BeginAutoCombo("##AssignRackToGrpCombo", assignRackLbl, minWidth: 205f))
                {
                    int shownRacks = 0;
                    for (int r = 0; r < snap.Racks.Count; r++)
                    {
                        MsrRackSnapshot rack = snap.Racks[r];
                        int cnt = MsrConsoleFormatters.CountGroupableServers(rack);
                        if (cnt == 0) continue;
                        shownRacks++;
                        string curState = MsrConsoleFormatters.DescribeRackGroupState(rack);
                        bool alreadyAll = string.Equals(curState, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                        string lbl = $"{rack.DisplayName}  ({cnt} Srv · {curState})##add_rack_{rack.ReferenceId}";
                        if (ImGui.Selectable(lbl, alreadyAll))
                        {
                            ctx.Motherboard.SendSetRackGroup(rack.RackRef, grp.GroupName);
                            feedback.Show($"Assigned {cnt} server(s) in '{rack.DisplayName}' to '{grp.GroupName}'.", 4.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                    }
                    if (shownRacks == 0)
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No racks contain Compute or Storage servers.");
                    ImGui.EndCombo();
                }

                ImGui.SameLine();
                string addUnLbl = snap.UnassignedGroup.MemberCount > 0
                    ? $"Add Unassigned ({snap.UnassignedGroup.MemberCount})..."
                    : "No Unassigned Servers";
                if (MsrImGuiWidgets.BeginAutoCombo("##AddUnassignedToGrpCombo", addUnLbl, minWidth: 185f))
                {
                    if (snap.UnassignedGroup.Members.Count == 0)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "All Compute & Storage servers are already assigned.");
                    }
                    else
                    {
                        for (int m = 0; m < snap.UnassignedGroup.Members.Count; m++)
                        {
                            MsrGroupMemberSnapshot mem = snap.UnassignedGroup.Members[m];
                            string uPos = MsrConsoleFormatters.FormatUnitURange(mem.Unit, "-");
                            string kindTag = mem.Unit.Kind == MsrUnitKind.BladeCompute
                                           ? $"Blade {MsrConsoleFormatters.FormatBladeTypeCode(mem.Unit.BladeKind)}"
                                           : mem.Unit.Kind == MsrUnitKind.Compute1U ? "1U Compute"
                                           : mem.Unit.IsCompute ? "2U Compute"
                                           : "Storage";
                            string lbl = $"[{kindTag}] {mem.Unit.DisplayName}  ({mem.Rack.DisplayName} {uPos})##add_un_{mem.Unit.ReferenceId}";
                            if (ImGui.Selectable(lbl, false))
                            {
                                ctx.Motherboard.SendSetUnitGroup(mem.Unit.TargetThing, grp.GroupName);
                                feedback.Show($"Added '{mem.Unit.DisplayName}' to '{grp.GroupName}'.", 4.0f, MsrImGuiStyle.StatusOk);
                                ctx.RequestRefresh();
                            }
                        }
                    }
                    ImGui.EndCombo();
                }
                drewLeft = true;
            }

            if (_computeMembers.Count > 0 && _storageMembers.Count > 0)
            {
                string allLbl = $"All ({grp.MemberCount})##mf_all";
                string compLbl = $"Compute ({_computeMembers.Count})##mf_comp";
                string storLbl = $"Storage ({_storageMembers.Count})##mf_stor";
                float rightW = MsrImGuiWidgets.MeasureButtonWidth(allLbl) + sp +
                               MsrImGuiWidgets.MeasureButtonWidth(compLbl) + sp +
                               MsrImGuiWidgets.MeasureButtonWidth(storLbl) + 4f;

                if (drewLeft)
                {
                    if (ImGui.GetContentRegionAvail().x >= rightW + 12f)
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
                    }
                }

                if (MsrImGuiWidgets.Button(allLbl, _kindFilter == MemberKindFilter.All ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                    _kindFilter = MemberKindFilter.All;
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button(compLbl, _kindFilter == MemberKindFilter.Compute ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    _kindFilter = MemberKindFilter.Compute;
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button(storLbl, _kindFilter == MemberKindFilter.Storage ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    _kindFilter = MemberKindFilter.Storage;
            }
        }

        private void DrawComputeMembersTable(MsrConsoleContext ctx, MsrGroupSnapshot grp)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            MsrImGuiWidgets.BadgedSectionHeader(
                $"COMPUTE SERVERS ({_computeMembers.Count})",
                $"{grp.OnlineComputeCount}/{grp.ComputeCount} online · {grp.OnlineCpuCores} pCPU ({MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}) · {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} RAM · {grp.OnlineGpuTflops:F0} TF",
                grp.HasComputeRedundancy ? "N+1 COMPUTE" : "SINGLE HOST",
                grp.HasComputeRedundancy ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                grp.HasComputeRedundancy
                    ? "2+ online Compute Servers provide N+1 failover headroom during Workbench service."
                    : "Add a second online Compute Server for N+1 compute failover.",
                MsrImGuiStyle.UnitCompute);
            ImGui.Spacing();

            float colStatusW = Mathf.Max(98f, MsrImGuiWidgets.MeasureBadgeWidth("OVERHEAT") + st.CellPadding.x * 2f);
            float colVmsW    = Mathf.Max(56f, ImGui.CalcTextSize("99 VM").x + st.CellPadding.x * 2f + 6f);
            float locateW    = MsrImGuiWidgets.MeasureButtonWidth("Locate");
            float inspectW   = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float removeW    = MsrImGuiWidgets.MeasureButtonWidth("Remove");
            float colActW    = locateW + st.ItemSpacing.x + inspectW + st.ItemSpacing.x + removeW + st.CellPadding.x * 2f + 10f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable("##GrpComputeMembersTbl", 7, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, colStatusW);
                ImGui.TableSetupColumn("Compute Host", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("VMs", ImGuiTableColumnFlags.WidthFixed, colVmsW);
                ImGui.TableSetupColumn("Live CPU MHz", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("RAM (1:1)", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("GPU Pool", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, colActW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < _computeMembers.Count; i++)
                {
                    MsrGroupMemberSnapshot m = _computeMembers[i];
                    MsrUnitSnapshot u = m.Unit;
                    ImGui.PushID((int)(u.ReferenceId & 0x7FFFFFFF));
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(u.ReferenceId);
                    int vmCnt = hs.VmCount;
                    int allocRam = hs.AllocRamGb;
                    float allocTf = hs.AllocGpuTflops;
                    bool anyDegradedVm = hs.AnyDegradedVm;

                    float liveMhz = hs.LiveCpuMhz;
                    float cpuFrac = u.Specs.CpuMhz > 1f ? liveMhz / u.Specs.CpuMhz : 0f;
                    float ramFrac = u.Specs.RamGb > 0 ? (float)allocRam / u.Specs.RamGb : 0f;
                    float gpuFrac = u.Specs.GpuTflops > 0.01f ? allocTf / u.Specs.GpuTflops : 0f;

                    ImGui.TableSetColumnIndex(0);
                    (string mst, Vector4 mcol) = MsrConsoleFormatters.GetRackStatus(m.Rack);
                    MsrImGuiWidgets.Badge(mst, mcol);

                    ImGui.TableSetColumnIndex(1);
                    string hostLine = $"{u.DisplayName}  ({m.Rack.DisplayName} {MsrConsoleFormatters.FormatUnitURange(u, "-")} · {m.Rack.ChassisTempC:F0}°C)";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.UnitCompute, hostLine);
                    if (ImGui.IsItemHovered() && Cursor.visible)
                        MsrConsoleFormatters.DrawUnitHoverTooltip(u);

                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextColored(
                        anyDegradedVm ? MsrImGuiStyle.StatusWarn : (vmCnt > 0 ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted),
                        vmCnt > 0 ? $"{vmCnt} VM" : "Idle");

                    ImGui.TableSetColumnIndex(3);
                    Vector4 cpuBarCol = anyDegradedVm ? MsrImGuiStyle.StatusErr
                                      : cpuFrac > 0.85f ? MsrImGuiStyle.StatusWarn
                                      : MsrImGuiStyle.UnitCompute;
                    string cpuTxt = u.Specs.CpuMhz > 1f
                        ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(liveMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(u.Specs.CpuMhz)}"
                        : "No CPU";
                    MsrImGuiWidgets.UsageBar(cpuFrac, cpuTxt, cpuBarCol);

                    ImGui.TableSetColumnIndex(4);
                    Vector4 ramBarCol = ramFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan;
                    string ramTxt = u.Specs.RamGb > 0
                        ? $"{MsrHardwareSpecs.FormatCapacityGb(allocRam)} / {MsrHardwareSpecs.FormatCapacityGb(u.Specs.RamGb)}"
                        : "No RAM";
                    MsrImGuiWidgets.UsageBar(ramFrac, ramTxt, ramBarCol);

                    ImGui.TableSetColumnIndex(5);
                    if (u.Specs.GpuTflops > 0.01f)
                    {
                        Vector4 gpuBarCol = gpuFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentOrange;
                        MsrImGuiWidgets.UsageBar(gpuFrac, $"{allocTf:F0} / {u.Specs.GpuTflops:F0} TF", gpuBarCol);
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "—");
                    }

                    ImGui.TableSetColumnIndex(6);
                    MsrLocateButton.DrawUnitButton("CMemLoc", m.Rack, u, minWidth: locateW, compactStopLabel: true);
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Inspect", MsrImGuiStyle.TonePrimary, minWidth: inspectW))
                        ctx.InspectRack(m.Rack.ReferenceId, u.ReferenceId);
                    ImGui.SameLine();
                    if (ctx.ControlButton("Remove", MsrImGuiStyle.ToneDanger, minWidth: removeW))
                    {
                        ctx.Motherboard.SendSetUnitGroup(u.TargetThing, string.Empty);
                        ctx.RequestRefresh();
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        private void DrawStorageMembersTable(MsrConsoleContext ctx, MsrGroupSnapshot grp)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            MsrImGuiWidgets.BadgedSectionHeader(
                $"STORAGE SERVERS — ALL-FLASH SAN ({_storageMembers.Count})",
                $"{grp.OnlineStorageCount}/{grp.StorageCount} online · {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} · {grp.OnlineStorageThroughputGbps:F1} GB/s pooled I/O",
                grp.HasStorageRedundancy ? "N+1 STORAGE" : "SINGLE SAN",
                grp.HasStorageRedundancy ? MsrImGuiStyle.UnitStorage : MsrImGuiStyle.TextMuted,
                grp.HasStorageRedundancy
                    ? "2+ online Storage Servers provide N+1 SAN failover capacity."
                    : "Add a second online Storage Server for N+1 SAN redundancy.",
                MsrImGuiStyle.UnitStorage);
            ImGui.Spacing();

            float colStatusW = Mathf.Max(98f, MsrImGuiWidgets.MeasureBadgeWidth("OVERHEAT") + st.CellPadding.x * 2f);
            float colTempW   = Mathf.Max(82f, ImGui.CalcTextSize("-99.9°C").x + st.CellPadding.x * 2f + 10f);
            float locateW    = MsrImGuiWidgets.MeasureButtonWidth("Locate");
            float inspectW   = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float removeW    = MsrImGuiWidgets.MeasureButtonWidth("Remove");
            float colActW    = locateW + st.ItemSpacing.x + inspectW + st.ItemSpacing.x + removeW + st.CellPadding.x * 2f + 10f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable("##GrpStorageMembersTbl", 6, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, colStatusW);
                ImGui.TableSetupColumn("Storage Server", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("Rack & Slot", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("SAN Capacity & I/O", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Temp", ImGuiTableColumnFlags.WidthFixed, colTempW);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, colActW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < _storageMembers.Count; i++)
                {
                    MsrGroupMemberSnapshot m = _storageMembers[i];
                    MsrUnitSnapshot u = m.Unit;
                    ImGui.PushID((int)(u.ReferenceId & 0x7FFFFFFF));
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    (string mst, Vector4 mcol) = MsrConsoleFormatters.GetRackStatus(m.Rack);
                    MsrImGuiWidgets.Badge(mst, mcol);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.UnitStorage, u.DisplayName);
                    if (ImGui.IsItemHovered() && Cursor.visible)
                        MsrConsoleFormatters.DrawUnitHoverTooltip(u);

                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                        $"{m.Rack.DisplayName}  ({MsrConsoleFormatters.FormatUnitURange(u, "-")})");

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                        $"{MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)}  ·  {u.Specs.StorageThroughputGbps:F1} GB/s  ·  {u.SsdCount}/8 SSDs");

                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextColored(MsrConsoleFormatters.GetThermalColor(m.Rack.ThermalStatus), $"{m.Rack.ChassisTempC:F1}°C");

                    ImGui.TableSetColumnIndex(5);
                    MsrLocateButton.DrawUnitButton("SMemLoc", m.Rack, u, minWidth: locateW, compactStopLabel: true);
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Inspect", MsrImGuiStyle.TonePrimary, minWidth: inspectW))
                        ctx.InspectRack(m.Rack.ReferenceId, u.ReferenceId);
                    ImGui.SameLine();
                    if (ctx.ControlButton("Remove", MsrImGuiStyle.ToneDanger, minWidth: removeW))
                    {
                        ctx.Motherboard.SendSetUnitGroup(u.TargetThing, string.Empty);
                        ctx.RequestRefresh();
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        public static void DrawUnassignedPool(MsrConsoleContext ctx, MsrGroupSnapshot un)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            ImGuiStylePtr st = ImGui.GetStyle();
            MsrImGuiWidgets.SectionHeader($"UNASSIGNED SERVERS ({un.MemberCount})", "Not in any Cluster", MsrImGuiStyle.StatusWarn);
            ImGui.Spacing();

            MsrImGuiWidgets.InfoBox(
                "UnassignedPoolInfo",
                "Pooled Server Groups & N+1 Failover",
                "Group your 2U Compute Servers and 2U Storage Servers into dedicated clusters (e.g. 'Cloud-Prod', 'AI-Farm', 'Archive-SAN'). Multiple client Contracts allocate against a Group's pooled online capacity, or you can dedicate an entire empty Group to an exclusive Private Cloud lease.\n\n" +
                "1U Modular Network Chassis (LAN, WAN, Firewall) serve the entire Data Cable network automatically and do not need to be assigned to a Group.",
                MsrImGuiStyle.AccentCyan,
                badgeText: "HOW GROUPS WORK");

            ImGui.Spacing();

            if (un.Members.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, "All mounted Compute and Storage servers on this network are assigned to a Server Group.");
                return;
            }

            float colStatusW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("OVERHEAT") + st.CellPadding.x * 2f);
            float locateW    = MsrImGuiWidgets.MeasureButtonWidth("Locate");
            float inspectW   = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float assignW    = (!ctx.ViewOnly && snap.Groups.Count > 0)
                ? MsrImGuiWidgets.MeasureComboWidth("Assign Group...", minWidth: 165f)
                : 0f;
            float colActW    = (assignW > 0f ? assignW + st.ItemSpacing.x : 0f) + locateW + st.ItemSpacing.x + inspectW + st.CellPadding.x * 2f + 10f;

            ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##UnassignedMembersTable", 5, tblFlags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, colStatusW);
                ImGui.TableSetupColumn("Server", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("Rack & Slot", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("Specs", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Assign / Inspect", ImGuiTableColumnFlags.WidthFixed, colActW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < un.Members.Count; i++)
                {
                    MsrGroupMemberSnapshot m = un.Members[i];
                    ImGui.PushID((int)(m.Unit.ReferenceId & 0x7FFFFFFF));
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    (string mst, Vector4 mcol) = MsrConsoleFormatters.GetRackStatus(m.Rack);
                    MsrImGuiWidgets.Badge(mst, mcol);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.GetUnitVec(m.Unit.Kind), m.Unit.DisplayName);
                    if (ImGui.IsItemHovered() && Cursor.visible)
                        MsrConsoleFormatters.DrawUnitHoverTooltip(m.Unit);

                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                        $"{m.Rack.DisplayName}  ({MsrConsoleFormatters.FormatUnitURange(m.Unit, "-")})");

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, MsrConsoleFormatters.FormatMemberCompactSpecs(m.Unit));

                    ImGui.TableSetColumnIndex(4);
                    if (assignW > 0f)
                    {
                        MsrGroupPicker.DrawQuickAssignUnitCombo(ctx, "##AssignRowCombo", m.Unit, assignW);
                        ImGui.SameLine();
                    }

                    MsrLocateButton.DrawUnitButton("UnLoc", m.Rack, m.Unit, minWidth: locateW, compactStopLabel: true);
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Inspect", MsrImGuiStyle.TonePrimary, minWidth: inspectW))
                        ctx.InspectRack(m.Rack.ReferenceId, m.Unit.ReferenceId);

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }
    }
}
