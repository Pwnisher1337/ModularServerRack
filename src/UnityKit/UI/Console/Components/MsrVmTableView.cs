using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Per-view state for toggling between Contract-Grouped collapsible buckets and Flat VM tables.
    /// </summary>
    internal sealed class MsrVmViewState
    {
        public bool GroupedByContract = true;
        public readonly HashSet<string> CollapsedBuckets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public void Reset()
        {
            GroupedByContract = true;
            CollapsedBuckets.Clear();
        }
    }

    /// <summary>
    /// Shared Hypervisor VM tables (Host Inspector, Workloads, Groups, and Contract Inspector)
    /// with consistent status badges, class badges, contract grouping, clickable host/group/contract links, and pixel truncation.
    /// </summary>
    internal static class MsrVmTableView
    {
        public static void DrawVmNameWithClassBadge(MsrVmInstance vm, Vector4 nameColor)
        {
            (string clsTag, Vector4 clsCol, string clsFull) = MsrConsoleFormatters.GetVmClassBadge(vm);
            MsrImGuiWidgets.Badge(clsTag, clsCol);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.ShowTooltip($"{clsTag} — {clsFull}");

            ImGui.SameLine(0f, 5f);
            string raw = vm != null ? (vm.Name ?? string.Empty) : string.Empty;
            MsrImGuiWidgets.TextEllipsis(nameColor, raw, Mathf.Max(48f, ImGui.GetContentRegionAvail().x), $"{raw}  ({clsFull})");
        }

        public static void DrawHostServerCell(MsrConsoleContext ctx, MsrVmInstance vm, string emptyText)
        {
            if (vm == null || vm.HostComputeRefId == 0L)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, emptyText);
                return;
            }

            string hostStr = $"{vm.HostComputeName} ({vm.HostRackName})";
            string fitted = MsrImGuiWidgets.TruncateToWidth(hostStr, Mathf.Max(48f, ImGui.GetContentRegionAvail().x));
            bool interactive = ctx != null;

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.UnitCompute, fitted);
            if (interactive && ImGui.IsItemHovered())
            {
                Vector2 min = ImGui.GetItemRectMin();
                Vector2 max = ImGui.GetItemRectMax();
                ImGui.GetWindowDrawList().AddLine(
                    new Vector2(min.x, max.y),
                    new Vector2(max.x, max.y),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.UnitCompute, 0.85f), 1f);
                MsrImGuiWidgets.ShowTooltip($"{hostStr}\nClick to inspect host server.");
                if (ImGui.IsItemClicked())
                    ctx.InspectHostByRefId(vm.HostComputeRefId);
            }
            else if (fitted != hostStr && ImGui.IsItemHovered())
            {
                MsrImGuiWidgets.ShowTooltip(hostStr);
            }
        }

        /// <summary>
        /// Auto-sizing (non-clipping) Hosted VMs view for a single physical Compute Server Inspector.
        /// Supports clickable Contract / Research workload links, compact non-redundant Footprints,
        /// and a By-Contract / Flat toggle whenever the host runs 2+ distinct workloads.
        /// </summary>
        public static void DrawHostServerVmView(
            MsrConsoleContext ctx,
            string tableId,
            List<MsrVmInstance> hostedVms,
            MsrVmViewState state = null)
        {
            if (hostedVms == null || hostedVms.Count == 0) return;

            List<MsrActiveContract> netContracts = ctx != null && ctx.Snapshot != null
                ? MsrHypervisorEngine.GetContractsForSnapshot(ctx.Snapshot)
                : null;

            // Group VMs by owning contract (or R&D) to know whether By-Contract grouping is helpful
            var contractOrder = new List<MsrActiveContract>();
            var byContract = new Dictionary<int, List<MsrVmInstance>>();
            var rdVms = new List<MsrVmInstance>();
            var unknownVms = new List<MsrVmInstance>();

            for (int v = 0; v < hostedVms.Count; v++)
            {
                MsrVmInstance vm = hostedVms[v];
                if (vm.VmId < 0)
                {
                    rdVms.Add(vm);
                    continue;
                }
                MsrActiveContract owner = FindOwnerContract(netContracts, vm);
                if (owner != null)
                {
                    if (!byContract.TryGetValue(owner.ContractId, out List<MsrVmInstance> list))
                    {
                        list = new List<MsrVmInstance>();
                        byContract[owner.ContractId] = list;
                        contractOrder.Add(owner);
                    }
                    list.Add(vm);
                }
                else
                {
                    unknownVms.Add(vm);
                }
            }

            int workloadGroups = contractOrder.Count + (rdVms.Count > 0 ? 1 : 0) + (unknownVms.Count > 0 ? 1 : 0);
            if (state != null && workloadGroups >= 2)
            {
                if (MsrImGuiWidgets.Button($"Flat ({hostedVms.Count})##hvmf_{tableId}", !state.GroupedByContract ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    state.GroupedByContract = false;
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button($"By Contract ({workloadGroups})##hvmc_{tableId}", state.GroupedByContract ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    state.GroupedByContract = true;
                ImGui.Spacing();
            }

            if (state != null && state.GroupedByContract && workloadGroups >= 2)
            {
                float sp = ImGui.GetStyle().ItemSpacing.x;
                float inspectW = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
                float hdrH = Mathf.Max(MsrImGuiWidgets.FrameHeight, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f));

                for (int i = 0; i < contractOrder.Count; i++)
                {
                    MsrActiveContract c = contractOrder[i];
                    List<MsrVmInstance> vms = byContract[c.ContractId];
                    string bKey = $"HCON:{c.ContractId}";
                    bool isCollapsed = state.CollapsedBuckets.Contains(bKey);
                    (string phTxt, Vector4 phCol) = MsrConsoleFormatters.GetContractPhaseBadge(c);

                    float hdrW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - inspectW - sp);
                    bool expanded = MsrImGuiWidgets.CollapsibleGroupHeader(
                        $"{tableId}_hch_{c.ContractId}",
                        $"{c.Title}  —  {c.ClientName}",
                        $"{phTxt} · {vms.Count} VM on host",
                        phCol,
                        ref isCollapsed,
                        widthOverride: hdrW,
                        heightOverride: hdrH);

                    if (isCollapsed) state.CollapsedBuckets.Add(bKey);
                    else state.CollapsedBuckets.Remove(bKey);

                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button($"Inspect##hvmcon_{tableId}_{c.ContractId}", MsrImGuiStyle.ToneDark, minWidth: inspectW, fixedHeight: hdrH))
                        ctx?.OpenContract(c.ContractId);

                    if (expanded)
                    {
                        DrawHostCompactVmRows($"{tableId}_hct_{c.ContractId}", vms);
                        ImGui.Spacing();
                    }
                }

                if (rdVms.Count > 0)
                {
                    const string rdKey = "HRD";
                    bool isCollapsed = state.CollapsedBuckets.Contains(rdKey);
                    MsrResearchNode activeRd = MsrResearchEngine.GetActiveNode();
                    string rdTitle = activeRd != null ? $"R&D Workers — {activeRd.Title}" : "R&D Workers";
                    bool expanded = MsrImGuiWidgets.CollapsibleGroupHeader(
                        $"{tableId}_hrdh",
                        rdTitle,
                        $"{rdVms.Count} R&D VM",
                        MsrImGuiStyle.AccentOrange,
                        ref isCollapsed,
                        heightOverride: hdrH);
                    if (isCollapsed) state.CollapsedBuckets.Add(rdKey);
                    else state.CollapsedBuckets.Remove(rdKey);
                    if (expanded)
                    {
                        DrawHostCompactVmRows($"{tableId}_hrdt", rdVms);
                        ImGui.Spacing();
                    }
                }

                if (unknownVms.Count > 0)
                    DrawHostCompactVmRows($"{tableId}_hunk", unknownVms);
                return;
            }

            // Crisp auto-sizing 5-column flat table (no nested ScrollY clipping!)
            float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);
            ImGuiTableFlags vmFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                      ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 5, vmFlags))
            {
                float stW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + ImGui.GetStyle().CellPadding.x * 2f);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("VM Name", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("Workload", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("Allocated", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Live Activity", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableHeadersRow();

                for (int v = 0; v < hostedVms.Count; v++)
                {
                    MsrVmInstance vm = hostedVms[v];
                    (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
                    ImGui.PushID(v);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(vst, vcol);
                    ImGui.TableSetColumnIndex(1);
                    DrawVmNameWithClassBadge(vm, vm.VmId < 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary);
                    ImGui.TableSetColumnIndex(2);
                    if (vm.VmId < 0)
                    {
                        MsrResearchNode activeRd = MsrResearchEngine.GetActiveNode();
                        string rdLabel = activeRd != null ? $"R&D: {activeRd.Title}" : "R&D Worker";
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.AccentOrange, rdLabel, Mathf.Max(50f, ImGui.GetContentRegionAvail().x));
                        if (ctx != null && ImGui.IsItemHovered())
                        {
                            MsrImGuiWidgets.ShowTooltip($"{rdLabel} — click to open Research tab.");
                            if (ImGui.IsItemClicked())
                                ctx.OpenResearch();
                        }
                    }
                    else
                    {
                        MsrActiveContract owner = FindOwnerContract(netContracts, vm);
                        if (owner != null)
                            DrawClickableContractTitle(ctx, owner);
                        else
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "—");
                    }
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                        MsrConsoleFormatters.FormatVmFootprint(vm, includeLiveMhz: false),
                        Mathf.Max(60f, ImGui.GetContentRegionAvail().x));
                    if (ImGui.IsItemHovered())
                        MsrConsoleFormatters.DrawVmDevicesTooltip(vm);
                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, vm.StatusNote ?? string.Empty,
                        Mathf.Max(60f, ImGui.GetContentRegionAvail().x));
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
        }

        private static void DrawHostCompactVmRows(string tableId, List<MsrVmInstance> vms)
        {
            if (vms == null || vms.Count == 0) return;

            float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);
            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 4, flags))
            {
                float stW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + ImGui.GetStyle().CellPadding.x * 2f);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("VM Name", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("Allocated", ImGuiTableColumnFlags.WidthStretch, 1.45f);
                ImGui.TableSetupColumn("Live Activity", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableHeadersRow();

                for (int i = 0; i < vms.Count; i++)
                {
                    MsrVmInstance vm = vms[i];
                    (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
                    ImGui.PushID(i);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(vst, vcol);
                    ImGui.TableSetColumnIndex(1);
                    DrawVmNameWithClassBadge(vm, vm.VmId < 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary);
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                        MsrConsoleFormatters.FormatVmFootprint(vm, includeLiveMhz: false),
                        Mathf.Max(60f, ImGui.GetContentRegionAvail().x));
                    if (ImGui.IsItemHovered())
                        MsrConsoleFormatters.DrawVmDevicesTooltip(vm);
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, vm.StatusNote ?? string.Empty,
                        Mathf.Max(60f, ImGui.GetContentRegionAvail().x));
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
        }

        private static MsrActiveContract FindOwnerContract(List<MsrActiveContract> contracts, MsrVmInstance vm)
        {
            if (contracts == null || vm == null) return null;
            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                for (int j = 0; j < c.Vms.Count; j++)
                {
                    if (ReferenceEquals(c.Vms[j], vm) || (vm.VmId > 0 && c.Vms[j].VmId == vm.VmId))
                        return c;
                }
            }
            return null;
        }

        /// <summary>
        /// 6-column VM table rendered outside InfoBox when a Contract card is expanded.
        /// Exposes all 5 virtual devices (Compute/RAM/GPU + vDisk/vNIC live readouts).
        /// </summary>
        public static void DrawContractVmTable(MsrConsoleContext ctx, string tableId, List<MsrVmInstance> vms)
        {
            if (vms == null || vms.Count == 0) return;

            ImGuiStylePtr st = ImGui.GetStyle();
            float stColW = Mathf.Max(112f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + st.CellPadding.x * 2f + 6f);
            ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 6, tblFlags))
            {
                ImGui.TableSetupColumn("VM Status", ImGuiTableColumnFlags.WidthFixed, stColW);
                ImGui.TableSetupColumn("VM Name", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                ImGui.TableSetupColumn("Physical Host Server", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("Compute & RAM/GPU", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                ImGui.TableSetupColumn("vDisk & vNIC", ImGuiTableColumnFlags.WidthStretch, 1.10f);
                ImGui.TableSetupColumn("Live Activity", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);
                for (int v = 0; v < vms.Count; v++)
                {
                    MsrVmInstance vm = vms[v];
                    (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
                    ImGui.PushID(v);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(vst, vcol);
                    ImGui.TableSetColumnIndex(1);
                    DrawVmNameWithClassBadge(vm, MsrImGuiStyle.TextPrimary);
                    ImGui.TableSetColumnIndex(2);
                    DrawHostServerCell(ctx, vm, "— pending placement —");
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, MsrConsoleFormatters.FormatVmComputeAndMemory(vm));
                    if (ImGui.IsItemHovered())
                        MsrConsoleFormatters.DrawVmDevicesTooltip(vm);
                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, MsrConsoleFormatters.FormatVmDiskAndNic(vm));
                    if (ImGui.IsItemHovered())
                        MsrConsoleFormatters.DrawVmDevicesTooltip(vm);
                    ImGui.TableSetColumnIndex(5);
                    if (vm.IsDownloadingExpansion)
                        MsrImGuiWidgets.UsageBar(vm.DownloadFraction, $"DL {vm.DownloadFraction * 100f:F0}%", MsrImGuiStyle.AccentCyan);
                    else
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, vm.StatusNote ?? string.Empty);
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
        }

        /// <summary>
        /// Renders live Hypervisor VMs with a Grouped-by-Contract (collapsible per-contract &amp; R&amp;D buckets)
        /// or Flat table toggle, Expand/Collapse All controls, and an optional leading toolbar control (e.g. Group filter).
        /// </summary>
        public static void DrawGroupedOrFlatNetworkVms(
            MsrConsoleContext ctx,
            string tableId,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms,
            string groupFilter,
            MsrVmViewState state,
            Action drawLeadingControl = null)
        {
            if (state == null)
            {
                DrawNetworkVmTable(ctx, tableId, contracts, rdVms, groupFilter);
                return;
            }

            // Collect matching contract buckets and grouped R&D buckets
            var matchedContracts = new List<MsrActiveContract>();
            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count; i++)
                {
                    MsrActiveContract c = contracts[i];
                    if (c.Vms.Count == 0) continue;
                    if (!string.IsNullOrEmpty(groupFilter) &&
                        !string.Equals(c.GroupName, groupFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    matchedContracts.Add(c);
                }
            }

            var rdBucketOrder = new List<string>();
            var rdBuckets = new Dictionary<string, List<MsrHypervisorEngine.MsrRdVmEntry>>(StringComparer.OrdinalIgnoreCase);
            if (rdVms != null)
            {
                for (int i = 0; i < rdVms.Count; i++)
                {
                    MsrHypervisorEngine.MsrRdVmEntry e = rdVms[i];
                    if (!string.IsNullOrEmpty(groupFilter) &&
                        !string.Equals(e.GroupName, groupFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string key = string.IsNullOrEmpty(groupFilter)
                        ? $"RD:{e.GroupName}:{e.ProjectTitle}"
                        : $"RD:{e.ProjectTitle}";
                    if (!rdBuckets.TryGetValue(key, out List<MsrHypervisorEngine.MsrRdVmEntry> list))
                    {
                        list = new List<MsrHypervisorEngine.MsrRdVmEntry>();
                        rdBuckets[key] = list;
                        rdBucketOrder.Add(key);
                    }
                    list.Add(e);
                }
            }

            int totalBuckets = matchedContracts.Count + rdBucketOrder.Count;

            // Toolbar row: optional leading control + Grouped/Flat toggle + Expand/Collapse All
            float sp = ImGui.GetStyle().ItemSpacing.x;
            bool hasLeading = drawLeadingControl != null;
            if (hasLeading)
            {
                drawLeadingControl();
                ImGui.SameLine();
            }

            if (MsrImGuiWidgets.Button($"By Contract##vmg_{tableId}", state.GroupedByContract ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                state.GroupedByContract = true;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"Flat##vmf_{tableId}", !state.GroupedByContract ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                state.GroupedByContract = false;

            if (state.GroupedByContract && totalBuckets >= 2)
            {
                string expLbl = $"Expand All##vmexp_{tableId}";
                string colLbl = $"Collapse All##vmcol_{tableId}";
                float rightW = MsrImGuiWidgets.MeasureButtonWidth(expLbl) + sp + MsrImGuiWidgets.MeasureButtonWidth(colLbl) + 4f;
                if (ImGui.GetContentRegionAvail().x >= rightW + 10f)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
                }
                if (MsrImGuiWidgets.Button(expLbl, MsrImGuiStyle.ToneDark))
                    state.CollapsedBuckets.Clear();
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button(colLbl, MsrImGuiStyle.ToneDark))
                {
                    for (int i = 0; i < matchedContracts.Count; i++)
                        state.CollapsedBuckets.Add($"CON:{matchedContracts[i].ContractId}");
                    for (int i = 0; i < rdBucketOrder.Count; i++)
                        state.CollapsedBuckets.Add(rdBucketOrder[i]);
                }
            }

            ImGui.Spacing();

            if (!state.GroupedByContract)
            {
                DrawNetworkVmTable(ctx, tableId, contracts, rdVms, groupFilter);
                return;
            }

            if (totalBuckets == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No VMs match the current Group filter.");
                return;
            }

            float inspectW = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float hdrH = Mathf.Max(MsrImGuiWidgets.FrameHeight, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f));

            // 1. Contract VM Buckets
            for (int i = 0; i < matchedContracts.Count; i++)
            {
                MsrActiveContract c = matchedContracts[i];
                string bKey = $"CON:{c.ContractId}";
                bool isCollapsed = state.CollapsedBuckets.Contains(bKey);

                (string phTxt, Vector4 phCol) = MsrConsoleFormatters.GetContractPhaseBadge(c);
                bool hasAlert = c.IsDedicatedFloorBreached ||
                                (c.Mode == MsrWorkloadMode.SlaContinuous && c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth) ||
                                c.RunningVmCount < c.ActiveVmCount;

                string dedPrefix = c.IsDedicatedGroup ? "[DED] " : string.Empty;
                string grpPrefix = string.IsNullOrEmpty(groupFilter) ? $"[{c.GroupName}] " : string.Empty;
                string title = $"{grpPrefix}{dedPrefix}{c.Title}  —  {c.ClientName}";
                string gpuPart = c.TotalGpuTflops > 0.01f ? $" · {c.TotalGpuTflops:F0} TF" : string.Empty;
                string summary = $"{phTxt}  ·  {c.RunningVmCount}/{c.Vms.Count} VM  ·  {c.TotalCpuCores}v · {MsrHardwareSpecs.FormatCapacityGb(c.TotalRamGb)}{gpuPart}";

                float hdrW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - inspectW - sp);
                bool expanded = MsrImGuiWidgets.CollapsibleGroupHeader(
                    $"{tableId}_chdr_{c.ContractId}",
                    title,
                    summary,
                    phCol,
                    ref isCollapsed,
                    highlightWhenCollapsed: hasAlert,
                    widthOverride: hdrW,
                    heightOverride: hdrH);

                if (isCollapsed) state.CollapsedBuckets.Add(bKey);
                else state.CollapsedBuckets.Remove(bKey);

                ImGui.SameLine();
                if (MsrImGuiWidgets.Button($"Inspect##vmcon_{tableId}_{c.ContractId}", MsrImGuiStyle.ToneDark, minWidth: inspectW, fixedHeight: hdrH))
                    ctx?.OpenContract(c.ContractId);

                if (expanded)
                {
                    DrawContractVmTable(ctx, $"{tableId}_ctbl_{c.ContractId}", c.Vms);
                    ImGui.Spacing();
                }
            }

            // 2. Preemptible R&D VM Buckets
            for (int r = 0; r < rdBucketOrder.Count; r++)
            {
                string bKey = rdBucketOrder[r];
                List<MsrHypervisorEngine.MsrRdVmEntry> entries = rdBuckets[bKey];
                if (entries.Count == 0) continue;

                bool isCollapsed = state.CollapsedBuckets.Contains(bKey);
                MsrHypervisorEngine.MsrRdVmEntry first = entries[0];
                string grpPrefix = string.IsNullOrEmpty(groupFilter) ? $"[{first.GroupName}] " : string.Empty;
                string title = $"{grpPrefix}R&D Workers  —  {first.ProjectTitle}";
                string summary = $"{entries.Count} R&D VM  ·  Preemptible";

                bool expanded = MsrImGuiWidgets.CollapsibleGroupHeader(
                    $"{tableId}_rdhdr_{r}",
                    title,
                    summary,
                    MsrImGuiStyle.AccentOrange,
                    ref isCollapsed,
                    heightOverride: hdrH);

                if (isCollapsed) state.CollapsedBuckets.Add(bKey);
                else state.CollapsedBuckets.Remove(bKey);

                if (expanded)
                {
                    var rdVmList = new List<MsrVmInstance>(entries.Count);
                    for (int j = 0; j < entries.Count; j++)
                        rdVmList.Add(entries[j].Vm);
                    DrawContractVmTable(ctx, $"{tableId}_rdtbl_{r}", rdVmList);
                    ImGui.Spacing();
                }
            }
        }

        /// <summary>
        /// 6-column network-wide live Hypervisor VMs table (Contract + ephemeral R&D VMs) for Workloads.
        /// </summary>
        public static void DrawNetworkVmTable(
            MsrConsoleContext ctx,
            string tableId,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms,
            string groupFilter)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float stColW = Mathf.Max(112f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + st.CellPadding.x * 2f + 6f);
            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 6, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stColW);
                ImGui.TableSetupColumn("VM Name", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("Workload & Group", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Physical Host Server", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                ImGui.TableSetupColumn("Allocated Resources", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("State / Progress", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                int rowKey = 0;

                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract c = contracts[ci];
                    if (!string.IsNullOrEmpty(groupFilter) &&
                        !string.Equals(c.GroupName, groupFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    for (int vi = 0; vi < c.Vms.Count; vi++)
                    {
                        MsrVmInstance vm = c.Vms[vi];
                        (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
                        ImGui.PushID(rowKey++);
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                        ImGui.TableSetColumnIndex(0);
                        MsrImGuiWidgets.Badge(vst, vcol);

                        ImGui.TableSetColumnIndex(1);
                        DrawVmNameWithClassBadge(vm, MsrImGuiStyle.TextPrimary);

                        ImGui.TableSetColumnIndex(2);
                        DrawClickableGroupPrefix(ctx, c.GroupName, $"[{c.GroupName}]");
                        ImGui.SameLine();
                        DrawClickableContractTitle(ctx, c);

                        ImGui.TableSetColumnIndex(3);
                        DrawHostServerCell(ctx, vm, "— unplaced —");

                        ImGui.TableSetColumnIndex(4);
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, MsrConsoleFormatters.FormatVmFootprint(vm));
                        if (ImGui.IsItemHovered())
                            MsrConsoleFormatters.DrawVmDevicesTooltip(vm);

                        ImGui.TableSetColumnIndex(5);
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, vm.StatusNote ?? string.Empty);

                        ImGui.PopID();
                    }
                }

                for (int ri = 0; ri < rdVms.Count; ri++)
                {
                    MsrHypervisorEngine.MsrRdVmEntry entry = rdVms[ri];
                    if (!string.IsNullOrEmpty(groupFilter) &&
                        !string.Equals(entry.GroupName, groupFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    MsrVmInstance vm = entry.Vm;
                    (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
                    ImGui.PushID(rowKey++);
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(vst, vcol);

                    ImGui.TableSetColumnIndex(1);
                    DrawVmNameWithClassBadge(vm, MsrImGuiStyle.AccentOrange);

                    ImGui.TableSetColumnIndex(2);
                    DrawClickableGroupPrefix(ctx, entry.GroupName, $"[R&D · {entry.GroupName}]");
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, entry.ProjectTitle);

                    ImGui.TableSetColumnIndex(3);
                    DrawHostServerCell(ctx, vm, "— unplaced —");

                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, MsrConsoleFormatters.FormatVmFootprint(vm));
                    if (ImGui.IsItemHovered())
                        MsrConsoleFormatters.DrawVmDevicesTooltip(vm);

                    ImGui.TableSetColumnIndex(5);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, vm.StatusNote ?? string.Empty);

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        private sealed class VmBlueprintGroup
        {
            public MsrVmClass Class;
            public int CpuCores;
            public int RamGb;
            public float GpuTflops;
            public int GpuVramGb;
            public float StorageTb;
            public int Count;
            public readonly List<string> Roles = new List<string>();
        }

        /// <summary>
        /// Compact 4-column grouped VM fleet blueprint table ([Class | Qty | Per-VM Spec | Roles])
        /// previewing the starting VM composition of an Offer (or any future workload template).
        /// </summary>
        public static void DrawOfferVmBlueprintTable(string tableId, MsrContractOffer offer)
        {
            if (offer == null || offer.StartVms <= 0) return;

            var specs = new List<MsrVmSpec>(offer.StartVms);
            for (int i = 0; i < offer.StartVms; i++)
            {
                specs.Add(MsrContractGenerator.ComputeVmSpecForSlot(
                    offer.Path, offer.Title, i, offer.StartVms,
                    offer.VmCpuCores, offer.VmRamGb, offer.VmGpuTflops, offer.VmGpuVramGb,
                    offer.VmStorageTb, offer.VmStorageIoGbps, offer.VmWanGbps));
            }
            DrawVmBlueprintTable(tableId, specs);
        }

        public static void DrawVmBlueprintTable(string tableId, IReadOnlyList<MsrVmSpec> specs)
        {
            if (specs == null || specs.Count == 0) return;

            var rows = new List<VmBlueprintGroup>();
            for (int i = 0; i < specs.Count; i++)
            {
                MsrVmSpec s = specs[i];
                VmBlueprintGroup match = null;
                for (int r = 0; r < rows.Count; r++)
                {
                    VmBlueprintGroup cur = rows[r];
                    if (cur.Class == s.Class &&
                        cur.CpuCores == s.CpuCores &&
                        cur.RamGb == s.RamGb &&
                        Mathf.Abs(cur.GpuTflops - s.GpuTflops) < 0.05f &&
                        cur.GpuVramGb == s.GpuVramGb &&
                        Mathf.Abs(cur.StorageTb - s.StorageTb) < 0.05f)
                    {
                        match = cur;
                        break;
                    }
                }

                if (match == null)
                {
                    match = new VmBlueprintGroup
                    {
                        Class = s.Class,
                        CpuCores = s.CpuCores,
                        RamGb = s.RamGb,
                        GpuTflops = s.GpuTflops,
                        GpuVramGb = s.GpuVramGb,
                        StorageTb = s.StorageTb
                    };
                    rows.Add(match);
                }

                match.Count++;
                if (!string.IsNullOrEmpty(s.Role) && !match.Roles.Contains(s.Role))
                    match.Roles.Add(s.Role);
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float clsW = Mathf.Max(80f, MsrImGuiWidgets.MeasureBadgeWidth("GPU") + st.CellPadding.x * 2f + 16f);
            float qtyW = Mathf.Max(52f, ImGui.CalcTextSize("99x").x + st.CellPadding.x * 2f + 8f);
            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable(tableId, 4, flags))
            {
                ImGui.TableSetupColumn("Class", ImGuiTableColumnFlags.WidthFixed, clsW);
                ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, qtyW);
                ImGui.TableSetupColumn("Per-VM Spec", ImGuiTableColumnFlags.WidthStretch, 1.45f);
                ImGui.TableSetupColumn("Roles", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);
                for (int i = 0; i < rows.Count; i++)
                {
                    VmBlueprintGroup r = rows[i];
                    string tag = MsrContractGenerator.GetVmClassTag(r.Class);
                    string full = MsrContractGenerator.GetVmClassFullName(r.Class);
                    Vector4 col = MsrConsoleFormatters.GetVmClassColor(r.Class);

                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(tag, col);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.ShowTooltip($"{tag} — {full}");

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"{r.Count}x");

                    ImGui.TableSetColumnIndex(2);
                    string gpu = r.GpuTflops > 0.01f ? $" · {r.GpuTflops:F0} TF ({r.GpuVramGb}G VRAM)" : string.Empty;
                    string stor = r.StorageTb > 0.01f ? $" · {MsrHardwareSpecs.FormatStorageTb(r.StorageTb)}" : string.Empty;
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                        $"{r.CpuCores} vCPU · {MsrHardwareSpecs.FormatCapacityGb(r.RamGb)} RAM{gpu}{stor}");

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, string.Join(", ", r.Roles));
                }
                ImGui.EndTable();
            }
        }

        private static void DrawClickableGroupPrefix(MsrConsoleContext ctx, string groupName, string displayLabel)
        {
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, displayLabel);
            if (ctx != null && !string.IsNullOrEmpty(groupName) && ImGui.IsItemHovered())
            {
                Vector2 min = ImGui.GetItemRectMin();
                Vector2 max = ImGui.GetItemRectMax();
                ImGui.GetWindowDrawList().AddLine(
                    new Vector2(min.x, max.y),
                    new Vector2(max.x, max.y),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentOrange, 0.85f), 1f);
                MsrImGuiWidgets.ShowTooltip($"Group '{groupName}' — click to open Groups tab.");
                if (ImGui.IsItemClicked())
                    ctx.OpenGroup(groupName);
            }
        }

        private static void DrawClickableContractTitle(MsrConsoleContext ctx, MsrActiveContract contract)
        {
            if (contract == null) return;
            string fitted = MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, contract.Title);
            if (ctx != null && ImGui.IsItemHovered())
            {
                Vector2 min = ImGui.GetItemRectMin();
                Vector2 max = ImGui.GetItemRectMax();
                ImGui.GetWindowDrawList().AddLine(
                    new Vector2(min.x, max.y),
                    new Vector2(max.x, max.y),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.TextSecondary, 0.85f), 1f);
                MsrImGuiWidgets.ShowTooltip($"{contract.Title} ({contract.ClientName}) — click to inspect Contract.");
                if (ImGui.IsItemClicked())
                    ctx.OpenContract(contract.ContractId);
            }
            else if (fitted != contract.Title && ImGui.IsItemHovered())
            {
                MsrImGuiWidgets.ShowTooltip($"{contract.Title} ({contract.ClientName})");
            }
        }
    }
}
