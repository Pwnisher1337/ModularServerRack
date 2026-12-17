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

            ImGuiStylePtr st = ImGui.GetStyle();
            float stW = Mathf.Max(98f, MsrImGuiWidgets.MeasureBadgeWidth("DRAINING") + st.CellPadding.x * 2f);
            float roleW = Mathf.Max(104f, MsrImGuiWidgets.MeasureComboWidth("Compute", minWidth: 96f) + st.CellPadding.x * 2f);
            float delayW = Mathf.Max(78f, ImGui.CalcTextSize("+99.9 ms").x + st.CellPadding.x * 2f + 6f);
            float vmsW = Mathf.Max(56f, ImGui.CalcTextSize("99 VM").x + st.CellPadding.x * 2f + 6f);
            float maintW = MsrImGuiWidgets.MeasureButtonWidth("Resume");
            float hwW = MsrImGuiWidgets.MeasureButtonWidth("HW");
            float locW = MsrImGuiWidgets.MeasureButtonWidth("Loc");
            float remW = MsrImGuiWidgets.MeasureButtonWidth("X");
            float actW = maintW + hwW + locW + remW + st.ItemSpacing.x * 3f + st.CellPadding.x * 2f + 12f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##MsrVeNodesTbl_{grp.GroupName}", 9, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("Compute Host & Rack", ImGuiTableColumnFlags.WidthStretch, 1.2f);
                ImGui.TableSetupColumn("Role Affinity", ImGuiTableColumnFlags.WidthFixed, roleW);
                ImGui.TableSetupColumn("VMs", ImGuiTableColumnFlags.WidthFixed, vmsW);
                ImGui.TableSetupColumn("CPU Load", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                ImGui.TableSetupColumn("RAM (1:1)", ImGuiTableColumnFlags.WidthStretch, 0.8f);
                ImGui.TableSetupColumn("GPU Pool", ImGuiTableColumnFlags.WidthStretch, 0.75f);
                ImGui.TableSetupColumn("Delay", ImGuiTableColumnFlags.WidthFixed, delayW);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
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

                    ImGui.TableSetColumnIndex(0);
                    if (u.IsDraining)
                        MsrImGuiWidgets.Badge($"DRAIN {u.MaintenanceDrainProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan);
                    else if (u.IsInMaintenance)
                        MsrImGuiWidgets.Badge("MAINT", MsrImGuiStyle.StatusWarn);
                    else
                    {
                        (string mst, Vector4 mcol) = MsrConsoleFormatters.GetRackStatus(m.Rack);
                        MsrImGuiWidgets.Badge(mst, mcol);
                    }

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.UnitCompute,
                        $"{u.DisplayName} ({m.Rack.DisplayName} {MsrConsoleFormatters.FormatUnitURange(u, "-")} · {m.Rack.ChassisTempC:F0}°C)");

                    MsrRack12U hostAnchor = m.Rack?.RackRef ?? anchorRack;

                    ImGui.TableSetColumnIndex(2);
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

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextColored(hs.AnyDegradedVm ? MsrImGuiStyle.StatusWarn : hs.VmCount > 0 ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted,
                        hs.VmCount > 0 ? $"{hs.VmCount} VM" : "Idle");

                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.UsageBar(cpuFrac,
                        u.Specs.CpuMhz > 1f ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(hs.LiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(u.Specs.CpuMhz)}" : "No CPU",
                        hs.AnyDegradedVm ? MsrImGuiStyle.StatusErr : cpuFrac > 0.85f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute);

                    ImGui.TableSetColumnIndex(5);
                    MsrImGuiWidgets.UsageBar(ramFrac,
                        u.Specs.RamGb > 0 ? $"{MsrHardwareSpecs.FormatCapacityGb(hs.AllocRamGb)} / {MsrHardwareSpecs.FormatCapacityGb(u.Specs.RamGb)}" : "No RAM",
                        ramFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan);

                    ImGui.TableSetColumnIndex(6);
                    if (u.Specs.GpuCores > 0)
                        MsrImGuiWidgets.UsageBar(gpuFrac, $"{MsrHardwareSpecs.FormatCpuFreqMhz(hs.LiveGpuMhz)} · {hs.AllocVgpu}/{maxVgpu}v", gpuFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentOrange);
                    else
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "—");

                    ImGui.TableSetColumnIndex(7);
                    float worstDelay = Math.Max(hs.HostCpuDelayMs, hs.HostGpuDelayMs);
                    Vector4 dCol = worstDelay > 25f ? MsrImGuiStyle.StatusErr : worstDelay > 10f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary;
                    MsrImGuiWidgets.TextColored(dCol, worstDelay > 0.1f ? $"+{worstDelay:F0} ms" : "0 ms");

                    ImGui.TableSetColumnIndex(8);
                    if (u.IsDraining || u.IsInMaintenance)
                    {
                        string lbl = u.IsDraining ? "Cancel" : "Resume";
                        if (ctx.ControlButton($"{lbl}##nmaint", MsrImGuiStyle.ToneOk, minWidth: maintW))
                        {
                            ctx.Motherboard.SendSetHostMaintenance(hostAnchor, u.ReferenceId, enter: false);
                            feedback.Show(u.IsDraining ? $"Cancelled drain on '{u.DisplayName}'." : $"Exited Maintenance Mode on '{u.DisplayName}'.", 3.5f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                    }
                    else
                    {
                        if (ctx.ControlButton("Drain##nmaint", MsrImGuiStyle.ToneOrange, minWidth: maintW))
                        {
                            ctx.Motherboard.SendSetHostMaintenance(hostAnchor, u.ReferenceId, enter: true);
                            feedback.Show($"Started graceful Maintenance Mode on '{u.DisplayName}'.", 4.0f, MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                    }
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("HW##nhw", MsrImGuiStyle.TonePrimary, minWidth: hwW))
                        ctx.InspectRack(m.Rack.ReferenceId, u.ReferenceId);
                    ImGui.SameLine();
                    MsrLocateButton.DrawUnitButton("NLoc", m.Rack, u, minWidth: locW, compactStopLabel: true);
                    ImGui.SameLine();
                    int custVms = Math.Max(u.HostedLiveCustVms, MsrHypervisorEngine.GetHostedLiveCustVms(u.ReferenceId));
                    bool remLocked = custVms > 0;
                    if (ctx.ControlButton("X##nrem", MsrImGuiStyle.ToneDanger, disabled: remLocked, minWidth: remW))
                    {
                        ctx.Motherboard.SendSetUnitGroup(u.TargetThing, string.Empty);
                        ctx.RequestRefresh();
                    }
                    if (remLocked && ImGui.IsItemHovered())
                    {
                        MsrImGuiWidgets.SetHoverHint(
                            $"Locked: hosting {custVms} live Customer VM(s) — click 'Drain' first before removing from cluster.",
                            MsrHintTone.Warn,
                            "LOCK");
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }
    }
}
