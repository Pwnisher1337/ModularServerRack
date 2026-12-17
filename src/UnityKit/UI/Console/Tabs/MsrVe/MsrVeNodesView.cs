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
        private readonly List<MsrGroupMemberSnapshot> _computeMembers = new List<MsrGroupMemberSnapshot>();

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
                MsrImGuiStyle.UnitCompute);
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

            float stW = Mathf.Max(74f, MsrImGuiWidgets.MeasureBadgeWidth("THROTTLE") + 2f);
            float roleW = Mathf.Max(82f, MsrImGuiWidgets.MeasureComboWidth("Compute", minWidth: 80f) - 10f);
            float delayW = Mathf.Max(46f, ImGui.CalcTextSize("+99ms").x + 4f);
            float vmsW = Mathf.Max(56f, ImGui.CalcTextSize("99 VM·9P").x + 4f);
            float moveW = MsrImGuiWidgets.MeasureChipButtonWidth("Move");
            float maintW = Mathf.Max(MsrImGuiWidgets.MeasureChipButtonWidth("Resume"), MsrImGuiWidgets.MeasureChipButtonWidth("Drain"));
            float locW = Mathf.Max(MsrImGuiWidgets.MeasureChipButtonWidth("Loc"), MsrImGuiWidgets.MeasureChipButtonWidth("Stop"));
            float remW = MsrImGuiWidgets.MeasureChipButtonWidth("X");
            float actW = moveW + maintW + locW + remW + 14f;

            int colCount = hasAnyGpu ? 9 : 8;
            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##MsrVeNodesTbl_{grp.GroupName}", colCount, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("Compute Host & Rack", ImGuiTableColumnFlags.WidthStretch, 2.0f);
                ImGui.TableSetupColumn("Role", ImGuiTableColumnFlags.WidthFixed, roleW);
                ImGui.TableSetupColumn("VMs", ImGuiTableColumnFlags.WidthFixed, vmsW);
                ImGui.TableSetupColumn("CPU Load", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("RAM (1:1)", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                if (hasAnyGpu)
                    ImGui.TableSetupColumn("GPU Pool", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                ImGui.TableSetupColumn("Delay", ImGuiTableColumnFlags.WidthFixed, delayW);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
                for (int i = 0; i < _computeMembers.Count; i++)
                {
                    MsrGroupMemberSnapshot m = _computeMembers[i];
                    MsrUnitSnapshot u = m.Unit;
                    ImGui.PushID((int)(u.ReferenceId & 0x7FFFFFFF));
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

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

                    int col = 0;
                    ImGui.TableSetColumnIndex(col++);
                    if (u.IsDraining)
                        MsrImGuiWidgets.Badge($"DRAIN {u.MaintenanceDrainProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan);
                    else if (u.IsInMaintenance)
                        MsrImGuiWidgets.Badge("MAINT", MsrImGuiStyle.StatusWarn);
                    else
                    {
                        (string mst, Vector4 mcol) = MsrConsoleFormatters.GetRackStatus(m.Rack);
                        MsrImGuiWidgets.Badge(mst, mcol);
                    }

                    ImGui.TableSetColumnIndex(col++);
                    string hostFull = $"{u.DisplayName} ({m.Rack.DisplayName} {MsrConsoleFormatters.FormatUnitURange(u, "-")} · {m.Rack.ChassisTempC:F0}°C)";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.UnitCompute, hostFull);
                    if (ImGui.IsItemHovered())
                    {
                        Vector2 rMin = ImGui.GetItemRectMin();
                        Vector2 rMax = ImGui.GetItemRectMax();
                        ImGui.GetWindowDrawList().AddLine(
                            new Vector2(rMin.x, rMax.y),
                            new Vector2(rMax.x, rMax.y),
                            MsrImGuiStyle.WithAlpha(MsrImGuiStyle.UnitCompute, 0.85f), 1f);
                        MsrImGuiWidgets.SetHoverHint($"{hostFull} · Click to inspect server & hosted VMs in Hardware", MsrHintTone.Info, "HOST");
                        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
                            ctx.InspectRack(m.Rack.ReferenceId, u.ReferenceId);
                    }

                    MsrRack12U hostAnchor = m.Rack?.RackRef ?? anchorRack;

                    ImGui.TableSetColumnIndex(col++);
                    MsrHostAffinityRole curAff = u.AffinityRole;
                    string affShort = MsrHostAffinityHelper.FormatShort(curAff);
                    Vector4 affCol = curAff == MsrHostAffinityRole.ControlAndLatency ? MsrImGuiStyle.AccentCyan
                                   : curAff == MsrHostAffinityRole.DataAndDb ? MsrImGuiStyle.UnitStorage
                                   : curAff == MsrHostAffinityRole.ComputeAndBatch ? MsrImGuiStyle.AccentOrange
                                   : MsrImGuiStyle.TextSecondary;
                    if (ctx.ViewOnly)
                    {
                        MsrImGuiWidgets.Badge(affShort, affCol);
                    }
                    else
                    {
                        ImGui.SetNextItemWidth(-1f);
                        if (ImGui.BeginCombo($"##nrole_{i}", affShort))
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

                    ImGui.TableSetColumnIndex(col++);
                    string vmCellTxt = hs.VmCount == 0
                        ? "Idle"
                        : (pinnedOnHost > 0 ? $"{hs.VmCount} VM·{pinnedOnHost}P" : $"{hs.VmCount} VM");
                    Vector4 vmCellCol = hs.AnyDegradedVm ? MsrImGuiStyle.StatusWarn
                                      : pinnedOnHost > 0 ? MsrImGuiStyle.AccentCyan
                                      : hs.VmCount > 0 ? MsrImGuiStyle.TextPrimary
                                      : MsrImGuiStyle.TextMuted;
                    MsrImGuiWidgets.TextColored(vmCellCol, vmCellTxt);
                    if (pinnedOnHost > 0 && ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"{hs.VmCount} VM(s) hosted ({pinnedOnHost} host-pinned) — click 'Move' to migrate VMs off or bulk-unpin.", MsrHintTone.Info, "PIN");

                    ImGui.TableSetColumnIndex(col++);
                    MsrImGuiWidgets.UsageBar(cpuFrac,
                        u.Specs.CpuMhz > 1f ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(hs.LiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(u.Specs.CpuMhz)}" : "No CPU",
                        hs.AnyDegradedVm ? MsrImGuiStyle.StatusErr : cpuFrac > 0.85f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute);

                    ImGui.TableSetColumnIndex(col++);
                    MsrImGuiWidgets.UsageBar(ramFrac,
                        u.Specs.RamGb > 0 ? $"{MsrHardwareSpecs.FormatCapacityGb(hs.AllocRamGb)} / {MsrHardwareSpecs.FormatCapacityGb(u.Specs.RamGb)}" : "No RAM",
                        ramFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan);

                    if (hasAnyGpu)
                    {
                        ImGui.TableSetColumnIndex(col++);
                        if (u.Specs.GpuCores > 0)
                            MsrImGuiWidgets.UsageBar(gpuFrac, $"{MsrHardwareSpecs.FormatCpuFreqMhz(hs.LiveGpuMhz)} · {hs.AllocVgpu}/{maxVgpu}v", gpuFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentOrange);
                        else
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "—");
                    }

                    ImGui.TableSetColumnIndex(col++);
                    float worstDelay = Math.Max(hs.HostCpuDelayMs, hs.HostGpuDelayMs);
                    Vector4 dCol = worstDelay > 25f ? MsrImGuiStyle.StatusErr : worstDelay > 10f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary;
                    MsrImGuiWidgets.TextColored(dCol, worstDelay > 0.1f ? $"+{worstDelay:F0}ms" : "0ms");

                    ImGui.TableSetColumnIndex(col++);
                    int custVms = Math.Max(u.HostedLiveCustVms, MsrHypervisorEngine.GetHostedLiveCustVms(u.ReferenceId));
                    bool canMoveOff = !ctx.ViewOnly && !u.IsDraining && !u.IsInMaintenance && custVms > 0;
                    if (MsrImGuiWidgets.ChipButton("##nmove", "Move", canMoveOff ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted, disabled: !canMoveOff))
                        ctx.HostMigratePopup.Open(snap, m.Rack, u);
                    if (ImGui.IsItemHovered())
                    {
                        MsrImGuiWidgets.SetHoverHint(
                            canMoveOff
                                ? $"Live-migrate {custVms} Customer VM(s) off '{u.DisplayName}' onto peer hosts (keeps host Online & Active) or bulk-unpin."
                                : (u.IsDraining || u.IsInMaintenance
                                    ? "Host is already Draining or in Maintenance Mode."
                                    : "No active Customer VMs hosted on this server to migrate."),
                            MsrHintTone.Info,
                            "MOVE");
                    }
                    ImGui.SameLine(0f, 4f);

                    if (u.IsDraining || u.IsInMaintenance)
                    {
                        string lbl = u.IsDraining ? "Cancel" : "Resume";
                        if (MsrImGuiWidgets.ChipButton("##nmaint", lbl, MsrImGuiStyle.StatusOk, disabled: ctx.ViewOnly) &&
                            !ctx.GuardPreviewMutation($"{lbl} Maintenance on {u.DisplayName}"))
                        {
                            ctx.Motherboard.SendSetHostMaintenance(hostAnchor, u.ReferenceId, enter: false);
                            feedback.Show(u.IsDraining ? $"Cancelled drain on '{u.DisplayName}'." : $"Exited Maintenance Mode on '{u.DisplayName}'.", 3.5f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                    }
                    else
                    {
                        if (MsrImGuiWidgets.ChipButton("##nmaint", "Drain", MsrImGuiStyle.AccentOrange, disabled: ctx.ViewOnly) &&
                            !ctx.GuardPreviewMutation($"Enter Maintenance on {u.DisplayName}"))
                        {
                            ctx.Motherboard.SendSetHostMaintenance(hostAnchor, u.ReferenceId, enter: true);
                            feedback.Show($"Started graceful Maintenance Mode on '{u.DisplayName}'.", 4.0f, MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(u.IsDraining ? "Cancel Maintenance drain." : (u.IsInMaintenance ? "Exit Maintenance Mode and return host to active pool." : "Enter Maintenance Mode (Amber LED) to drain all VMs for safe hardware removal."), MsrHintTone.Info, "MAINT");
                    ImGui.SameLine(0f, 4f);

                    bool locating = MsrLocateBeacon.IsTargetUnit(u.ReferenceId);
                    if (MsrImGuiWidgets.ChipButton("##nloc", locating ? "Stop" : "Loc", locating ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextSecondary))
                    {
                        if (locating)
                            MsrLocateBeacon.Stop();
                        else if (m.Rack != null)
                            MsrLocateBeacon.StartLocateUnit(m.Rack.ReferenceId, u.ReferenceId,
                                $"{u.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(u)} on {m.Rack.DisplayName})");
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(locating ? "Stop 3D UID Locator Beacon." : "Locate this Compute Host in 3D with the UID Beacon.", MsrHintTone.Info, "LOCATE");
                    ImGui.SameLine(0f, 4f);

                    bool remLocked = custVms > 0;
                    if (MsrImGuiWidgets.ChipButton("##nrem", "X", MsrImGuiStyle.StatusErr, disabled: ctx.ViewOnly || remLocked) &&
                        !ctx.GuardPreviewMutation($"Unassign {u.DisplayName}"))
                    {
                        ctx.Motherboard.SendSetUnitGroup(u.TargetThing, string.Empty);
                        ctx.RequestRefresh();
                    }
                    if (ImGui.IsItemHovered())
                    {
                        MsrImGuiWidgets.SetHoverHint(
                            remLocked
                                ? $"Locked: hosting {custVms} live Customer VM(s) — click 'Move' or 'Drain' first before removing from cluster."
                                : $"Unassign '{u.DisplayName}' from '{grp.GroupName}'.",
                            remLocked ? MsrHintTone.Warn : MsrHintTone.Info,
                            remLocked ? "LOCK" : "UNASSIGN");
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }
    }
}
