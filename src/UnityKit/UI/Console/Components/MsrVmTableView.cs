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

    internal readonly struct MsrFlatVmRow
    {
        public readonly MsrVmInstance Vm;
        public readonly MsrActiveContract OwnerContract;
        public readonly string GroupName;
        public readonly string RdProjectTitle;
        public readonly bool IsRdWorker;
        public readonly bool IsHostPinned;
        public readonly float EffectiveDelayMs;
        public readonly bool IsCpuClockCapped;
        public readonly bool IsGpuClockCapped;

        public MsrFlatVmRow(
            MsrVmInstance vm,
            MsrActiveContract ownerContract,
            string groupName,
            string rdProjectTitle,
            bool isRdWorker)
        {
            Vm = vm;
            OwnerContract = ownerContract;
            GroupName = groupName ?? string.Empty;
            RdProjectTitle = rdProjectTitle ?? string.Empty;
            IsRdWorker = isRdWorker;
            IsHostPinned = vm != null && vm.IsHostPinned;
            EffectiveDelayMs = vm != null ? vm.EffectiveDelayMs : 0f;
            IsCpuClockCapped = vm != null && vm.IsCpuClockCapped;
            IsGpuClockCapped = vm != null && vm.IsGpuClockCapped;
        }
    }

    /// <summary>
    /// Shared Hypervisor VM tables (Host Inspector, Workloads, Groups, and Contract Inspector)
    /// with consistent status badges, class badges, contract grouping, clickable host/group/contract links,
    /// zero-alloc row buffering, and ImGuiListClipper virtualization for 1,500+ VM scalability.
    /// </summary>
    internal static class MsrVmTableView
    {
        private const int ClipperThreshold = 20;
        private static readonly List<MsrFlatVmRow> _flatRowBuffer = new List<MsrFlatVmRow>(256);

        internal static int ComputeStableVmRowId(MsrVmInstance vm, MsrActiveContract owner, bool isRdWorker)
        {
            int vmId = vm != null ? vm.VmId : 0;
            if (isRdWorker || owner == null) return vmId;
            return unchecked(owner.ContractId * 10007 + vmId);
        }
        public static void DrawVmNameWithClassBadge(MsrVmInstance vm, Vector4 nameColor)
        {
            (string clsTag, Vector4 clsCol, string clsFull) = MsrConsoleFormatters.GetVmClassBadge(vm);
            MsrImGuiWidgets.Badge(clsTag, clsCol);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint($"{clsTag} — {clsFull}", MsrHintTone.Info, "CLASS");

            ImGui.SameLine(0f, 5f);
            string raw = vm != null ? (vm.Name ?? string.Empty) : string.Empty;
            MsrImGuiWidgets.TextEllipsis(nameColor, raw, Mathf.Max(48f, ImGui.GetContentRegionAvail().x), $"{raw} ({clsFull})");
        }

        public static void DrawHostServerCell(
            MsrConsoleContext ctx,
            MsrVmInstance vm,
            string emptyText,
            MsrActiveContract ownerContract = null,
            bool isRdWorker = false)
        {
            bool canPinUi = !isRdWorker && vm != null && vm.VmId > 0 && ctx != null && !ctx.ViewOnly &&
                            (ctx.Motherboard != null || MsrUiRuntime.IsPreviewMode);
            if (vm == null || vm.HostComputeRefId == 0L)
            {
                if (canPinUi)
                {
                    if (MsrImGuiWidgets.ChipButton("##vmAssignBtn", "Assign...", MsrImGuiStyle.AccentCyan) ||
                        (ImGui.IsItemHovered() && ImGui.IsItemClicked(ImGuiMouseButton.Right)))
                    {
                        ImGui.OpenPopup("##vmHostPinPopup");
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Assign this unplaced VM to a Compute Host in its cluster.", MsrHintTone.Info, "ASSIGN");
                    DrawVmHostPinPopup(ctx, vm, ownerContract);
                }
                else
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, emptyText);
                }
                return;
            }

            MsrActiveContract resolvedOwner = ownerContract;
            float moveReserve = canPinUi ? (MsrImGuiWidgets.MeasureChipButtonWidth("Move") + 6f) : 0f;

            if (vm.IsHostPinned)
            {
                if (canPinUi)
                {
                    if (MsrImGuiWidgets.ChipButton("##vmUnpinChip", "PIN x", MsrImGuiStyle.AccentCyan))
                    {
                        MsrActiveContract owner = resolvedOwner ?? ResolveOwnerContract(ctx, vm);
                        if (owner != null && !ctx.GuardPreviewMutation($"Unpin VM {vm.Name}"))
                        {
                            ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, 0L, pinned: false);
                            ctx.RequestRefresh();
                        }
                    }
                    if (ImGui.IsItemHovered())
                    {
                        MsrImGuiWidgets.SetHoverHint("Pinned to host — click 'PIN x' to unpin immediately, or click 'Move' to migrate to another host.", MsrHintTone.Info, "UNPIN");
                        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                            ImGui.OpenPopup("##vmHostPinPopup");
                    }
                }
                else
                {
                    MsrImGuiWidgets.Badge("PIN", MsrImGuiStyle.AccentCyan);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Host-pinned: excluded from automatic rebalance & Auto-DRS.", MsrHintTone.Info, "PIN");
                }
                ImGui.SameLine(0f, 4f);
            }

            string hostStr = $"{vm.HostComputeName} ({vm.HostRackName})";
            float textBudget = Mathf.Max(36f, ImGui.GetContentRegionAvail().x - moveReserve);
            string fitted = MsrImGuiWidgets.TruncateToWidth(hostStr, textBudget);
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
                MsrImGuiWidgets.SetHoverHint(
                    canPinUi
                        ? $"{hostStr} · Click to inspect host in Hardware · Click 'Move' to migrate or pin"
                        : $"{hostStr} · Click to inspect host in Hardware",
                    MsrHintTone.Info, "HOST");
                if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
                    ctx.InspectHostByRefId(vm.HostComputeRefId);
                if (canPinUi && ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    ImGui.OpenPopup("##vmHostPinPopup");
            }
            else if (fitted != hostStr && ImGui.IsItemHovered())
            {
                MsrImGuiWidgets.SetHoverHint(hostStr, MsrHintTone.Info, "HOST");
            }

            if (canPinUi)
            {
                ImGui.SameLine(0f, 4f);
                MsrImGuiWidgets.AlignRight(MsrImGuiWidgets.MeasureChipButtonWidth("Move"), minGap: 2f);
                if (MsrImGuiWidgets.ChipButton("##vmMoveChip", "Move", MsrImGuiStyle.TextSecondary))
                    ImGui.OpenPopup("##vmHostPinPopup");
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Live-migrate this VM to another Compute Host or pin/unpin it.", MsrHintTone.Info, "MOVE");

                DrawVmHostPinPopup(ctx, vm, resolvedOwner);
            }
        }

        private static void DrawInlineHostVmActionCell(MsrConsoleContext ctx, MsrVmInstance vm, MsrActiveContract ownerContract)
        {
            if (vm == null || vm.VmId < 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "R&D Auto");
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Preemptible R&D worker — managed automatically by the R&D Lab scheduler.", MsrHintTone.Info, "R&D");
                return;
            }

            bool canPinUi = ctx != null && !ctx.ViewOnly && (ctx.Motherboard != null || MsrUiRuntime.IsPreviewMode);
            if (!canPinUi)
            {
                if (vm.IsHostPinned)
                    MsrImGuiWidgets.Badge("PIN", MsrImGuiStyle.AccentCyan);
                else
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Auto");
                return;
            }

            if (vm.IsHostPinned)
            {
                if (MsrImGuiWidgets.ChipButton("##hvmUnpin", "PIN x", MsrImGuiStyle.AccentCyan))
                {
                    MsrActiveContract owner = ownerContract ?? ResolveOwnerContract(ctx, vm);
                    if (owner != null && !ctx.GuardPreviewMutation($"Unpin VM {vm.Name}"))
                    {
                        ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, 0L, pinned: false);
                        ctx.RequestRefresh();
                    }
                }
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Pinned to this host — click 'PIN x' to unpin immediately.", MsrHintTone.Info, "UNPIN");
            }
            else
            {
                if (MsrImGuiWidgets.ChipButton("##hvmPin", "Pin", MsrImGuiStyle.TextSecondary))
                {
                    MsrActiveContract owner = ownerContract ?? ResolveOwnerContract(ctx, vm);
                    if (owner != null && vm.HostComputeRefId != 0L && !ctx.GuardPreviewMutation($"Pin VM {vm.Name}"))
                    {
                        ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, vm.HostComputeRefId, pinned: true);
                        ctx.RequestRefresh();
                    }
                }
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Pin this VM to the current host (excluded from Auto-DRS & Rebalance).", MsrHintTone.Info, "PIN");
            }

            ImGui.SameLine(0f, 4f);
            if (MsrImGuiWidgets.ChipButton("##hvmMove", "Move", MsrImGuiStyle.AccentOrange))
                ImGui.OpenPopup("##vmHostPinPopup");
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint("Live-migrate this VM to another Compute Host in the cluster (without Maintenance Mode).", MsrHintTone.Info, "MOVE");

            DrawVmHostPinPopup(ctx, vm, ownerContract);
        }

        private static MsrActiveContract ResolveOwnerContract(MsrConsoleContext ctx, MsrVmInstance vm)
        {
            if (ctx == null || vm == null || vm.VmId <= 0) return null;
            if (ctx.Snapshot != null)
            {
                MsrActiveContract found = FindOwnerContract(MsrHypervisorEngine.GetContractsForSnapshot(ctx.Snapshot), vm);
                if (found != null) return found;
            }
            for (int i = 0; i < ctx.LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                if (ls == null || !ls.IsUp || ls.Snapshot == null) continue;
                MsrActiveContract found = FindOwnerContract(MsrHypervisorEngine.GetContractsForSnapshot(ls.Snapshot), vm);
                if (found != null) return found;
            }
            return null;
        }

        private static void ResolveSiteAndGroupForContract(
            MsrConsoleContext ctx,
            MsrActiveContract owner,
            out MsrNetworkSnapshot siteSnap,
            out MsrGroupSnapshot grp)
        {
            siteSnap = ctx?.Snapshot;
            grp = null;
            if (ctx == null || owner == null) return;

            if (ctx.Snapshot != null &&
                (owner.AnchorRackRefId == 0L || MsrConsoleContext.FindRack(ctx.Snapshot, owner.AnchorRackRefId) != null))
            {
                MsrGroupSnapshot localGrp = MsrConsoleContext.FindGroup(ctx.Snapshot, owner.GroupName);
                if (localGrp != null)
                {
                    siteSnap = ctx.Snapshot;
                    grp = localGrp;
                    return;
                }
            }

            for (int i = 0; i < ctx.LinkedSites.Count; i++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[i];
                if (ls == null || !ls.IsUp || ls.Snapshot == null) continue;
                if (owner.AnchorRackRefId != 0L && MsrConsoleContext.FindRack(ls.Snapshot, owner.AnchorRackRefId) == null)
                    continue;
                MsrGroupSnapshot remoteGrp = MsrConsoleContext.FindGroup(ls.Snapshot, owner.GroupName);
                if (remoteGrp != null)
                {
                    siteSnap = ls.Snapshot;
                    grp = remoteGrp;
                    return;
                }
            }

            if (ctx.Snapshot != null)
                grp = MsrConsoleContext.FindGroup(ctx.Snapshot, owner.GroupName);
        }

        private static void DrawVmHostPinPopup(MsrConsoleContext ctx, MsrVmInstance vm, MsrActiveContract ownerContract)
        {
            ImGui.SetNextWindowSizeConstraints(new Vector2(490f, 0f), new Vector2(740f, 460f));
            if (!ImGui.BeginPopup("##vmHostPinPopup")) return;

            MsrActiveContract owner = ownerContract ?? ResolveOwnerContract(ctx, vm);

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, "VM LIVE MIGRATION & HOST PINNING");
            string gpuPart = vm.GpuCores > 0 ? $" · {vm.GpuCores} vGPU ({vm.GpuVramGb}G)" : string.Empty;
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary,
                $"{vm.Name}  —  {vm.CpuCores} vCPU · {MsrHardwareSpecs.FormatCapacityGb(vm.RamGb)}{gpuPart}");

            if (vm.HostComputeRefId != 0L)
            {
                string modeLabel = vm.IsHostPinned ? "Pinned to" : "Running (unpinned) on";
                MsrImGuiWidgets.TextColored(vm.IsHostPinned ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextSecondary,
                    $"{modeLabel}: {vm.HostComputeName} ({vm.HostRackName})");
            }
            else
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "Currently unplaced (no current physical host)");
            }

            if (owner == null)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Contract context unavailable.");
                ImGui.EndPopup();
                return;
            }

            ImGui.Spacing();
            if (vm.HostComputeRefId != 0L)
            {
                if (!vm.IsHostPinned)
                {
                    if (ctx.ControlButton("Pin to Current Host##pin_cur", MsrImGuiStyle.TonePrimary))
                    {
                        ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, vm.HostComputeRefId, pinned: true);
                        ctx.RequestRefresh();
                        ImGui.CloseCurrentPopup();
                    }
                }
                else
                {
                    if (ctx.ControlButton("Unpin (Allow Auto-Placement)##unpin_cur", MsrImGuiStyle.ToneOrange))
                    {
                        ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, 0L, pinned: false);
                        ctx.RequestRefresh();
                        ImGui.CloseCurrentPopup();
                    }
                }

                MsrRackSnapshot curHostRack = ctx.FindRackContainingUnit(vm.HostComputeRefId);
                if (curHostRack != null)
                {
                    ImGui.SameLine(0f, 6f);
                    bool locatingHost = MsrLocateBeacon.IsTargetUnit(vm.HostComputeRefId);
                    string locLbl = locatingHost ? "Stop Locate##loc_cur" : "Locate in 3D##loc_cur";
                    if (MsrImGuiWidgets.Button(locLbl, locatingHost ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    {
                        if (locatingHost)
                            MsrLocateBeacon.Stop();
                        else
                            MsrLocateBeacon.StartLocateUnit(curHostRack.ReferenceId, vm.HostComputeRefId, $"{vm.HostComputeName} ({vm.HostRackName})");
                    }
                }
                ImGui.Spacing();
            }

            ImGui.Separator();
            ImGui.Spacing();

            ResolveSiteAndGroupForContract(ctx, owner, out MsrNetworkSnapshot siteSnap, out MsrGroupSnapshot grp);
            if (grp == null)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"Cluster '{owner.GroupName}' not found on this network.");
                ImGui.EndPopup();
                return;
            }

            int ovc = MsrHypervisorEngine.GetGroupOvercommitRatio(
                MsrHypervisorEngine.GetNetworkScopeId(siteSnap), grp.GroupName);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"Cluster '{grp.GroupName}' Compute Hosts ({ovc}:1 vCPU/vGPU cap):");
            ImGui.Spacing();

            int shown = 0;
            for (int m = 0; m < grp.Members.Count; m++)
            {
                MsrGroupMemberSnapshot member = grp.Members[m];
                MsrUnitSnapshot u = member.Unit;
                if (u == null || !u.IsCompute) continue;
                shown++;

                bool rackOnline = member.Rack != null && member.Rack.IsOnline && !member.Rack.IsHalted;
                bool hostReady = rackOnline && !u.IsDraining && !u.IsInMaintenance;
                bool isCurrent = u.ReferenceId == vm.HostComputeRefId;
                MsrHostVmStats hs = MsrConsoleFormatters.GetHostVmStats(u.ReferenceId);
                int freeVcpu = Math.Max(0, u.Specs.CpuCores * ovc - hs.AllocVcpu);
                int freeRam = Math.Max(0, u.Specs.RamGb - hs.AllocRamGb);
                int freeVgpu = Math.Max(0, u.Specs.GpuCores * ovc - hs.AllocVgpu);
                int freeVram = Math.Max(0, u.Specs.GpuVramGb - hs.AllocGpuVramGb);
                bool canFitSelf = isCurrent || (freeVcpu >= vm.CpuCores && freeRam >= vm.RamGb &&
                                  (vm.GpuCores <= 0 || (freeVgpu >= vm.GpuCores && freeVram >= vm.GpuVramGb)));

                ImGui.PushID(m);
                string statusTag = !rackOnline ? "[OFFLINE] "
                                 : u.IsDraining ? "[DRAINING] "
                                 : u.IsInMaintenance ? "[MAINT] "
                                 : (isCurrent ? "[CURRENT] " : string.Empty);
                Vector4 hdrCol = !rackOnline ? MsrImGuiStyle.StatusErr
                               : (u.IsDraining || u.IsInMaintenance) ? MsrImGuiStyle.StatusWarn
                               : (isCurrent ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.UnitCompute);
                string rackName = member.Rack != null ? member.Rack.DisplayName : "Unknown Rack";
                MsrImGuiWidgets.TextColored(hdrCol, $"{statusTag}{u.DisplayName} ({rackName})");

                string gpuHead = (vm.GpuCores > 0 || u.Specs.GpuCores > 0)
                    ? $" · GPU {freeVgpu}g/{freeVram}G @ {u.Specs.AvgGpuClockGhz:F2} GHz"
                    : string.Empty;
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"  {u.Specs.AvgCpuClockGhz:F2} GHz · {u.HostCpuDelayMs:F0} ms delay · Free: {freeVcpu}v / {MsrHardwareSpecs.FormatCapacityGb(freeRam)}{gpuHead}");

                if (hostReady && canFitSelf)
                {
                    if (!isCurrent)
                    {
                        string moveLbl = vm.HostComputeRefId == 0L ? "Assign Here##aa" : "Move Here##mr";
                        if (ctx.ControlButton(moveLbl, MsrImGuiStyle.TonePrimary))
                        {
                            ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, u.ReferenceId, pinned: false);
                            ctx.RequestRefresh();
                            ImGui.CloseCurrentPopup();
                        }
                        ImGui.SameLine(0f, 6f);
                    }
                    if (!isCurrent || !vm.IsHostPinned)
                    {
                        string pinLbl = isCurrent ? "Pin Here##ap"
                                      : (vm.HostComputeRefId == 0L ? "Assign & Pin##ap" : "Move & Pin##mp");
                        if (ctx.ControlButton(pinLbl, MsrImGuiStyle.ToneDark))
                        {
                            ctx.Motherboard.SendSetVmHostPin(owner.ContractId, vm.VmId, u.ReferenceId, pinned: true);
                            ctx.RequestRefresh();
                            ImGui.CloseCurrentPopup();
                        }
                    }
                }
                else if (hostReady)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "  Insufficient free vCPU/RAM/vGPU headroom for this VM");
                }
                else if (u.IsDraining || u.IsInMaintenance)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, "  Host in Maintenance / Draining — exit Maintenance first");
                }
                ImGui.Spacing();
                ImGui.PopID();
            }

            if (shown == 0)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No Compute hosts in this Cluster.");

            ImGui.EndPopup();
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
            MsrVmViewState state = null,
            Action drawToolbarExtra = null)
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
            bool showModeToggle = state != null && workloadGroups >= 2;
            if (showModeToggle || drawToolbarExtra != null)
            {
                if (showModeToggle)
                {
                    if (MsrImGuiWidgets.Button($"Flat ({hostedVms.Count})##hvmf_{tableId}", !state.GroupedByContract ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                        state.GroupedByContract = false;
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button($"By Contract ({workloadGroups})##hvmc_{tableId}", state.GroupedByContract ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                        state.GroupedByContract = true;
                }
                if (drawToolbarExtra != null)
                {
                    if (showModeToggle) ImGui.SameLine();
                    drawToolbarExtra();
                }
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
                        DrawHostCompactVmRows(ctx, $"{tableId}_hct_{c.ContractId}", vms, c);
                        ImGui.Spacing();
                    }
                }

                if (rdVms.Count > 0)
                {
                    const string rdKey = "HRD";
                    bool isCollapsed = state.CollapsedBuckets.Contains(rdKey);
                    var activeRds = MsrResearchEngine.FillActiveNodes();
                    string rdTitle = activeRds.Count == 1
                        ? $"R&D Lab — {activeRds[0].Title}"
                        : (activeRds.Count > 1 ? $"R&D Lab — {activeRds.Count} Concurrent Projects" : "R&D Lab Workers");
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
                        DrawHostCompactVmRows(ctx, $"{tableId}_hrdt", rdVms);
                        ImGui.Spacing();
                    }
                }

                if (unknownVms.Count > 0)
                    DrawHostCompactVmRows(ctx, $"{tableId}_hunk", unknownVms);
                return;
            }

            // Crisp uniform-height 6-column flat table (virtualized via MsrListClipper above 20 rows)
            float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
            ImGuiTableFlags vmFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                      ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 6, vmFlags))
            {
                float padX = ImGui.GetStyle().CellPadding.x;
                float stW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + padX * 2f);
                float plW = Mathf.Max(104f, MsrImGuiWidgets.MeasureChipButtonWidth("PIN x") + MsrImGuiWidgets.MeasureChipButtonWidth("Move") + padX * 2f + 10f);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("VM Name", ImGuiTableColumnFlags.WidthStretch, 0.90f);
                ImGui.TableSetupColumn("Workload", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("Allocated", ImGuiTableColumnFlags.WidthStretch, 1.20f);
                ImGui.TableSetupColumn("Live Activity", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                ImGui.TableSetupColumn("Placement", ImGuiTableColumnFlags.WidthFixed, plW);
                ImGui.TableHeadersRow();

                if (hostedVms.Count > ClipperThreshold)
                {
                    using (var clipper = MsrListClipper.Begin(hostedVms.Count, -1f))
                    {
                        while (clipper.Step())
                        {
                            for (int v = clipper.DisplayStart; v < clipper.DisplayEnd; v++)
                                DrawHostFlatVmRow(ctx, netContracts, hostedVms[v], rH);
                        }
                    }
                }
                else
                {
                    for (int v = 0; v < hostedVms.Count; v++)
                        DrawHostFlatVmRow(ctx, netContracts, hostedVms[v], rH);
                }
                ImGui.EndTable();
            }
        }

        private static void DrawHostFlatVmRow(
            MsrConsoleContext ctx,
            List<MsrActiveContract> netContracts,
            MsrVmInstance vm,
            float rH)
        {
            (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
            MsrActiveContract owner = vm.VmId > 0 ? FindOwnerContract(netContracts, vm) : null;
            ImGui.PushID(ComputeStableVmRowId(vm, owner, vm.VmId < 0));
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.Badge(vst, vcol);
            ImGui.TableSetColumnIndex(1);
            DrawVmNameWithClassBadge(vm, vm.VmId < 0 ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary);
            ImGui.TableSetColumnIndex(2);
            if (vm.VmId < 0)
            {
                MsrResearchNode vmRdNode = null;
                string roleNote = string.Empty;
                for (int ri = 0; ri < MsrHypervisorContext.ActiveRdVms.Count; ri++)
                {
                    var re = MsrHypervisorContext.ActiveRdVms[ri];
                    if (re?.Vm != null && (ReferenceEquals(re.Vm, vm) || re.Vm.VmId == vm.VmId))
                    {
                        vmRdNode = MsrResearchEngine.GetNode(re.NodeId);
                        roleNote = re.IsTransferWorker ? "Transfer" : (re.IsSweepWorker ? "Sweep" : "Core");
                        break;
                    }
                }
                if (vmRdNode == null) vmRdNode = MsrResearchEngine.GetActiveNode();
                string rdLabel = vmRdNode != null
                    ? (string.IsNullOrEmpty(roleNote) ? $"R&D: {vmRdNode.Title}" : $"R&D ({roleNote}): {vmRdNode.Title}")
                    : "R&D Lab VM";
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.AccentOrange, rdLabel, Mathf.Max(50f, ImGui.GetContentRegionAvail().x));
                if (ctx != null && ImGui.IsItemHovered())
                {
                    Vector2 min = ImGui.GetItemRectMin();
                    Vector2 max = ImGui.GetItemRectMax();
                    ImGui.GetWindowDrawList().AddLine(
                        new Vector2(min.x, max.y),
                        new Vector2(max.x, max.y),
                        MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentOrange, 0.85f), 1f);
                    if (ImGui.IsItemClicked())
                        ctx.OpenResearch();
                }
            }
            else
            {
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
                MsrImGuiWidgets.SetHoverHint(MsrConsoleFormatters.FormatVmDevicesSingleLine(vm), MsrHintTone.Metric, "VM");
            ImGui.TableSetColumnIndex(4);
            DrawVmActivityCell(vm, owner, muted: true);
            ImGui.TableSetColumnIndex(5);
            DrawInlineHostVmActionCell(ctx, vm, owner);
            ImGui.PopID();
        }

        private static void DrawHostCompactVmRows(MsrConsoleContext ctx, string tableId, List<MsrVmInstance> vms, MsrActiveContract ownerContract = null)
        {
            if (vms == null || vms.Count == 0) return;

            float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 5, flags))
            {
                float padX = ImGui.GetStyle().CellPadding.x;
                float stW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + padX * 2f);
                float plW = Mathf.Max(104f, MsrImGuiWidgets.MeasureChipButtonWidth("PIN x") + MsrImGuiWidgets.MeasureChipButtonWidth("Move") + padX * 2f + 10f);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("VM Name", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("Allocated", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Live Activity", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("Placement", ImGuiTableColumnFlags.WidthFixed, plW);
                ImGui.TableHeadersRow();

                if (vms.Count > ClipperThreshold)
                {
                    using (var clipper = MsrListClipper.Begin(vms.Count, -1f))
                    {
                        while (clipper.Step())
                        {
                            for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                                DrawHostCompactVmRow(ctx, vms[i], rH, ownerContract);
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < vms.Count; i++)
                        DrawHostCompactVmRow(ctx, vms[i], rH, ownerContract);
                }
                ImGui.EndTable();
            }
        }

        private static void DrawHostCompactVmRow(MsrConsoleContext ctx, MsrVmInstance vm, float rH, MsrActiveContract ownerContract = null)
        {
            (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
            ImGui.PushID(ComputeStableVmRowId(vm, ownerContract, vm.VmId < 0));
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
                MsrImGuiWidgets.SetHoverHint(MsrConsoleFormatters.FormatVmDevicesSingleLine(vm), MsrHintTone.Metric, "VM");
            ImGui.TableSetColumnIndex(3);
            DrawVmActivityCell(vm, ownerContract, muted: true);
            ImGui.TableSetColumnIndex(4);
            DrawInlineHostVmActionCell(ctx, vm, ownerContract);
            ImGui.PopID();
        }

        internal static void DrawVmActivityCell(MsrVmInstance vm, MsrActiveContract ownerContract, bool muted = false, bool showDownloadBar = false, bool includeDelayBadges = true)
        {
            if (vm == null) return;
            if (showDownloadBar && vm.IsDownloadingExpansion)
            {
                MsrImGuiWidgets.UsageBar(vm.DownloadFraction, $"DL {vm.DownloadFraction * 100f:F0}%", MsrImGuiStyle.AccentCyan, height: Mathf.Ceil(MsrImGuiWidgets.LineHeight + 4f));
                return;
            }

            if (includeDelayBadges && (vm.IsCpuClockCapped || vm.IsGpuClockCapped))
            {
                MsrImGuiWidgets.Badge("CLOCK CAP", MsrImGuiStyle.StatusWarn);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint("Host silicon clock is below Contract tier reference — throughput clipped & delay added.", MsrHintTone.Warn, "CAP");
                ImGui.SameLine(0f, 5f);
            }

            if (includeDelayBadges && vm.Status == MsrVmStatus.Running && vm.EffectiveDelayMs > 0.1f)
            {
                MsrWorkloadArchetype arch = ownerContract != null
                    ? ownerContract.Archetype
                    : (vm.VmId < 0 ? MsrWorkloadArchetype.ThroughputBatch : MsrWorkloadArchetype.InteractiveBurst);
                Vector4 dCol = MsrConsoleFormatters.GetDelayColor(arch, vm.EffectiveDelayMs);
                MsrImGuiWidgets.TextColored(dCol, $"{vm.EffectiveDelayMs:F0}ms");
                ImGui.SameLine(0f, 5f);
            }

            MsrImGuiWidgets.TextEllipsis(muted ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextSecondary,
                vm.StatusNote ?? string.Empty, Mathf.Max(40f, ImGui.GetContentRegionAvail().x));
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
        public static void DrawContractVmTable(
            MsrConsoleContext ctx,
            string tableId,
            List<MsrVmInstance> vms,
            MsrActiveContract ownerContract = null,
            bool isRdWorker = false)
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

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                if (vms.Count > ClipperThreshold)
                {
                    using (var clipper = MsrListClipper.Begin(vms.Count, -1f))
                    {
                        while (clipper.Step())
                        {
                            for (int v = clipper.DisplayStart; v < clipper.DisplayEnd; v++)
                                DrawContractVmRow(ctx, vms[v], rH, ownerContract, isRdWorker);
                        }
                    }
                }
                else
                {
                    for (int v = 0; v < vms.Count; v++)
                        DrawContractVmRow(ctx, vms[v], rH, ownerContract, isRdWorker);
                }
                ImGui.EndTable();
            }
        }

        private static void DrawContractVmRow(MsrConsoleContext ctx, MsrVmInstance vm, float rH, MsrActiveContract ownerContract, bool isRdWorker)
        {
            (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
            ImGui.PushID(ComputeStableVmRowId(vm, ownerContract, isRdWorker || vm.VmId < 0));
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.Badge(vst, vcol);
            ImGui.TableSetColumnIndex(1);
            DrawVmNameWithClassBadge(vm, isRdWorker ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary);
            ImGui.TableSetColumnIndex(2);
            DrawHostServerCell(ctx, vm, "— pending placement —", ownerContract, isRdWorker);
            ImGui.TableSetColumnIndex(3);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, MsrConsoleFormatters.FormatVmComputeAndMemory(vm));
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(MsrConsoleFormatters.FormatVmDevicesSingleLine(vm), MsrHintTone.Metric, "VM");
            ImGui.TableSetColumnIndex(4);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, MsrConsoleFormatters.FormatVmDiskAndNic(vm));
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(MsrConsoleFormatters.FormatVmDevicesSingleLine(vm), MsrHintTone.Metric, "VM");
            ImGui.TableSetColumnIndex(5);
            DrawVmActivityCell(vm, ownerContract, muted: false, showDownloadBar: true);
            ImGui.PopID();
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
                string gpuPart = c.TotalGpuCores > 0 ? $" · {c.TotalGpuCores} vGPU" : string.Empty;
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
                    DrawContractVmTable(ctx, $"{tableId}_ctbl_{c.ContractId}", c.Vms, c);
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
                    DrawContractVmTable(ctx, $"{tableId}_rdtbl_{r}", rdVmList, ownerContract: null, isRdWorker: true);
                    ImGui.Spacing();
                }
            }
        }

        /// <summary>
        /// 6-column network-wide live Hypervisor VMs table (Contract + ephemeral R&amp;D VMs) for Workloads.
        /// Virtualized via zero-alloc <see cref="MsrFlatVmRow"/> buffer and <see cref="MsrListClipper"/> for 1,500+ VMs.
        /// </summary>
        public static void DrawNetworkVmTable(
            MsrConsoleContext ctx,
            string tableId,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms,
            string groupFilter)
        {
            _flatRowBuffer.Clear();
            if (contracts != null)
            {
                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract c = contracts[ci];
                    if (!string.IsNullOrEmpty(groupFilter) &&
                        !string.Equals(c.GroupName, groupFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    for (int vi = 0; vi < c.Vms.Count; vi++)
                        _flatRowBuffer.Add(new MsrFlatVmRow(c.Vms[vi], c, c.GroupName, null, isRdWorker: false));
                }
            }

            if (rdVms != null)
            {
                for (int ri = 0; ri < rdVms.Count; ri++)
                {
                    MsrHypervisorEngine.MsrRdVmEntry entry = rdVms[ri];
                    if (!string.IsNullOrEmpty(groupFilter) &&
                        !string.Equals(entry.GroupName, groupFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    _flatRowBuffer.Add(new MsrFlatVmRow(entry.Vm, null, entry.GroupName, entry.ProjectTitle, isRdWorker: true));
                }
            }

            if (_flatRowBuffer.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No VMs match the current Group filter.");
                return;
            }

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
                using (var clipper = MsrListClipper.Begin(_flatRowBuffer.Count, -1f))
                {
                    while (clipper.Step())
                    {
                        for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                            DrawNetworkVmRow(ctx, _flatRowBuffer[i], rowH);
                    }
                }

                ImGui.EndTable();
            }
        }

        private static void DrawNetworkVmRow(MsrConsoleContext ctx, MsrFlatVmRow row, float rowH)
        {
            MsrVmInstance vm = row.Vm;
            (string vst, Vector4 vcol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
            ImGui.PushID(ComputeStableVmRowId(vm, row.OwnerContract, row.IsRdWorker));
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.Badge(vst, vcol);

            ImGui.TableSetColumnIndex(1);
            DrawVmNameWithClassBadge(vm, row.IsRdWorker ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary);

            ImGui.TableSetColumnIndex(2);
            if (row.IsRdWorker)
            {
                DrawClickableGroupPrefix(ctx, row.GroupName, $"[R&D · {row.GroupName}]");
                ImGui.SameLine();
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, row.RdProjectTitle);
            }
            else
            {
                DrawClickableGroupPrefix(ctx, row.GroupName, $"[{row.GroupName}]");
                ImGui.SameLine();
                DrawClickableContractTitle(ctx, row.OwnerContract);
            }

            ImGui.TableSetColumnIndex(3);
            DrawHostServerCell(ctx, vm, "— unplaced —", row.OwnerContract, isRdWorker: row.IsRdWorker);

            ImGui.TableSetColumnIndex(4);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, MsrConsoleFormatters.FormatVmFootprint(vm));
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(MsrConsoleFormatters.FormatVmDevicesSingleLine(vm), MsrHintTone.Metric, "VM");

            ImGui.TableSetColumnIndex(5);
            DrawVmActivityCell(vm, row.OwnerContract, muted: false);

            ImGui.PopID();
        }

        private sealed class VmBlueprintGroup
        {
            public MsrVmClass Class;
            public int CpuCores;
            public int RamGb;
            public int GpuCores;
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
                    offer.VmCpuCores, offer.VmRamGb, offer.VmGpuCores, offer.VmGpuVramGb,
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
                        cur.GpuCores == s.GpuCores &&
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
                        GpuCores = s.GpuCores,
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
                        MsrImGuiWidgets.SetHoverHint($"{tag} — {full}", MsrHintTone.Info, "CLASS");

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"{r.Count}x");

                    ImGui.TableSetColumnIndex(2);
                    string gpu = r.GpuCores > 0 ? $" · {r.GpuCores} vGPU ({r.GpuVramGb}G VRAM)" : string.Empty;
                    string stor = r.StorageTb > 0.01f ? $" · {MsrHardwareSpecs.FormatStorageTb(r.StorageTb)}" : string.Empty;
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                        $"{r.CpuCores} vCPU · {MsrHardwareSpecs.FormatCapacityGb(r.RamGb)} RAM{gpu}{stor}");

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, string.Join(", ", r.Roles));
                }
                ImGui.EndTable();
            }
        }

        internal static void DrawClickableGroupPrefix(MsrConsoleContext ctx, string groupName, string displayLabel)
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
                if (ImGui.IsItemClicked())
                    ctx.OpenCluster(groupName);
            }
        }

        internal static void DrawClickableContractTitle(MsrConsoleContext ctx, MsrActiveContract contract)
        {
            if (contract == null) return;
            string fitted = MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, contract.Title, tooltipWhenTruncated: $"{contract.Title} ({contract.ClientName})");
            if (ctx != null && ImGui.IsItemHovered())
            {
                Vector2 min = ImGui.GetItemRectMin();
                Vector2 max = ImGui.GetItemRectMax();
                ImGui.GetWindowDrawList().AddLine(
                    new Vector2(min.x, max.y),
                    new Vector2(max.x, max.y),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.TextSecondary, 0.85f), 1f);
                if (ImGui.IsItemClicked())
                    ctx.OpenContract(contract.ContractId);
            }
        }

        /// <summary>
        /// Fixed 2-line VM Telemetry &amp; Physics Inspector Strip docked below VM triage tables.
        /// Replaces cursor-following VM device &amp; delay popups with a predictable, jitter-free panel.
        /// </summary>
        public static void DrawFixedVmInspectorStrip(
            MsrConsoleContext ctx,
            MsrVmInstance vm,
            MsrActiveContract con,
            bool isRdWorker,
            float stripH)
        {
            float w = Mathf.Max(240f, ImGui.GetContentRegionAvail().x);
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(w, stripH);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float lineH = MsrImGuiWidgets.LineHeight;

            if (vm == null)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 5f);
                dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 5f, 1f);
                dl.AddRectFilled(pos + new Vector2(1f, 5f), pos + new Vector2(4f, stripH - 5f), MsrImGuiStyle.ToU32(MsrImGuiStyle.Border), 2f);
                dl.AddText(pos + new Vector2(12f, 7f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary),
                    MsrImGuiWidgets.TruncateToWidth("VM TELEMETRY INSPECTOR  —  Hover any VM row above to inspect all 5 virtual devices & scheduling physics", w - 24f));
                dl.AddText(pos + new Vector2(12f, 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                    MsrImGuiWidgets.TruncateToWidth("Click 'PIN x' to unpin · Click 'Move' (or right-click Host) to migrate or pin · Click Host/Cluster/Contract to jump", w - 24f));
                ImGui.Dummy(new Vector2(w, stripH));
                return;
            }

            (string stTxt, Vector4 stCol) = MsrConsoleFormatters.GetVmStatusBadge(vm.Status);
            Vector4 accent = (vm.IsCpuClockCapped || vm.IsGpuClockCapped) ? MsrImGuiStyle.StatusWarn : stCol;

            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.CardBg), 5f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.Border), 5f, 1f);
            dl.AddRectFilled(pos + new Vector2(1f, 5f), pos + new Vector2(4.5f, stripH - 5f), MsrImGuiStyle.ToU32(accent), 2f);

            // Line 1: Identity + Host + Delay & Clock Physics Breakdown
            string hostPart = vm.HostComputeRefId != 0L
                ? $"{vm.HostComputeName} ({vm.HostRackName}){(vm.IsHostPinned ? " [PIN]" : "")}"
                : "Unplaced";
            MsrHostVmStats hs = vm.HostComputeRefId != 0L ? MsrConsoleFormatters.GetHostVmStats(vm.HostComputeRefId) : default;
            float stretchMs = vm.CpuClockOverrunMs + vm.GpuClockOverrunMs;

            string physicsPart;
            if (isRdWorker || con == null)
            {
                string capInfo = string.Empty;
                if (vm.IsCpuClockCapped || vm.IsGpuClockCapped)
                {
                    int labTier = MsrResearchWorkerScheduler.ResolveExpectedLabSiliconTierForRdVm(vm.VmId);
                    float refGhz = (vm.IsGpuClockCapped && !vm.IsCpuClockCapped)
                        ? MsrComputePhysics.GetRefGpuClockGhz(labTier)
                        : MsrComputePhysics.GetRefCpuClockGhz(labTier);
                    capInfo = $"  [CLOCK CAP < T{labTier} {refGhz:F2}GHz]";
                }
                physicsPart = $"Delay {vm.EffectiveDelayMs:F1}ms (CPU Q {hs.HostCpuDelayMs:F1}ms){capInfo}";
            }
            else
            {
                string gpuQ = (vm.GpuCores > 0 || hs.HostGpuDelayMs > 0.05f) ? $" / GPU Q {hs.HostGpuDelayMs:F1}ms" : string.Empty;
                string stretchTxt = stretchMs > 0.1f ? $" + Clock +{stretchMs:F1}ms" : string.Empty;
                string capInfo = string.Empty;
                if ((vm.IsCpuClockCapped || vm.IsGpuClockCapped) && vm.HostComputeRefId != 0L && ctx != null)
                {
                    MsrRackSnapshot hRack = ctx.FindRackContainingUnit(vm.HostComputeRefId);
                    MsrUnitSnapshot hUnit = MsrConsoleContext.FindUnit(hRack, vm.HostComputeRefId);
                    if (hUnit != null)
                    {
                        float refGhz = (vm.IsGpuClockCapped && !vm.IsCpuClockCapped)
                            ? MsrComputePhysics.GetRefGpuClockGhz(con.Tier)
                            : MsrComputePhysics.GetRefCpuClockGhz(con.Tier);
                        float hostGhz = (vm.IsGpuClockCapped && !vm.IsCpuClockCapped)
                            ? hUnit.Specs.AvgGpuClockGhz
                            : hUnit.Specs.AvgCpuClockGhz;
                        capInfo = $"  [CAP {hostGhz:F2} vs T{con.Tier} {refGhz:F2}GHz]";
                    }
                }
                physicsPart = $"Delay {vm.EffectiveDelayMs:F1}ms (CPU Q {hs.HostCpuDelayMs:F1}ms{gpuQ}{stretchTxt} · SAN {con.GroupSanIoDelayMs:F1}ms){capInfo}";
            }

            string line1 = $"[{stTxt}] {vm.Name}   ·   Host: {hostPart}   ·   {physicsPart}";
            string line2 = MsrConsoleFormatters.FormatVmDevicesSingleLine(vm);

            dl.AddText(pos + new Vector2(12f, 7f), MsrImGuiStyle.ToU32(accent), MsrImGuiWidgets.TruncateToWidth(line1, w - 24f));
            dl.AddText(pos + new Vector2(12f, 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), MsrImGuiWidgets.TruncateToWidth(line2, w - 24f));
            ImGui.Dummy(new Vector2(w, stripH));
        }
    }
}
