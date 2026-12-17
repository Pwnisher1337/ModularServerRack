using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Cluster -> Storage Pool (SAN) Inspector inside Tab 3 (MSR-VE):
    /// displays physical TB, Thin Provisioning virtual ceiling, GroupSanIoDelayMs, bound 2U Storage nodes,
    /// and unassigned 2U Storage Server assignment.
    /// </summary>
    internal sealed class MsrVeStorageView
    {
        private readonly List<MsrGroupMemberSnapshot> _storageMembers = new List<MsrGroupMemberSnapshot>();

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            ref MsrTimedBanner feedback)
        {
            if (snap == null || grp == null) return;

            _storageMembers.Clear();
            for (int i = 0; i < grp.Members.Count; i++)
            {
                if (grp.Members[i].Unit.Kind == MsrUnitKind.Storage2U)
                    _storageMembers.Add(grp.Members[i]);
            }

            MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);
            float thin = MsrHypervisorEngine.GetGroupSanThinRatio(snap.ScopeId, grp.GroupName);
            float virtCapTb = grp.OnlineStorageTb * thin;
            float sanDelay = MsrHypervisorEngine.GetGroupSanIoDelayMs(snap.ScopeId, grp.GroupName);

            MsrImGuiWidgets.BadgedSectionHeader(
                $"STORAGE POOL (SAN) — '{grp.GroupName}' ({_storageMembers.Count})",
                $"{grp.OnlineStorageCount}/{grp.StorageCount} online · {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} physical · {grp.OnlineStorageThroughputGbps:F1} GB/s",
                grp.HasStorageRedundancy ? "N+1 STORAGE" : "SINGLE SAN",
                grp.HasStorageRedundancy ? MsrImGuiStyle.UnitStorage : MsrImGuiStyle.TextMuted,
                null,
                MsrImGuiStyle.UnitStorage);
            ImGui.Spacing();

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("PHYSICAL SAN", MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb),
                    $"{grp.OnlineStorageCount} online 2U Storage node(s)", MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("THIN CEILING", MsrHardwareSpecs.FormatStorageTb(virtCapTb),
                    $"{MsrHypervisorEngine.FormatSanThinRatioShort(thin)} · {MsrHardwareSpecs.FormatStorageTb(alloc.CommittedStorageTb)} res", MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("LIVE WRITTEN", MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb),
                    alloc.IsSanFull ? "SAN FULL 100%!" : alloc.IsSanHigh ? "SAN HIGH >= 85%" : "Within physical SSD capacity",
                    alloc.IsSanFull ? MsrImGuiStyle.StatusErr : alloc.IsSanHigh ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk),
                new MsrKpiItem("SAN I/O QUEUE", $"{grp.OnlineStorageThroughputGbps:F1} GB/s",
                    sanDelay > 0.1f ? $"I/O Delay +{sanDelay:F0} ms" : "0 ms queue delay",
                    sanDelay > 15f ? MsrImGuiStyle.StatusErr : sanDelay > 5f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk));

            ImGui.Spacing();

            if (!ctx.ViewOnly)
            {
                DrawAssignStorageBar(ctx, snap, grp, ref feedback);
                ImGui.Spacing();
            }

            if (_storageMembers.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeNoStorageNodesBox",
                    $"No 2U Storage Servers assigned to '{grp.GroupName}'",
                    "Assign at least one 2U Storage Server with populated SSDs to back VM disk templates and SAN volumes.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "EMPTY SAN");
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float colStatusW = Mathf.Max(98f, MsrImGuiWidgets.MeasureBadgeWidth("OVERHEAT") + st.CellPadding.x * 2f);
            float colTempW = Mathf.Max(82f, ImGui.CalcTextSize("-99.9°C").x + st.CellPadding.x * 2f + 10f);
            float locateW = MsrImGuiWidgets.MeasureButtonWidth("Locate");
            float inspectW = MsrImGuiWidgets.MeasureButtonWidth("Hardware");
            float removeW = MsrImGuiWidgets.MeasureButtonWidth("Remove");
            float colActW = locateW + inspectW + removeW + st.ItemSpacing.x * 2f + st.CellPadding.x * 2f + 12f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##MsrVeStorageTbl_{grp.GroupName}", 6, flags))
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

                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, $"{m.Rack.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(u, "-")})");

                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                        $"{MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)} · {u.Specs.StorageThroughputGbps:F1} GB/s · {u.SsdCount}/8 SSDs");

                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextColored(MsrConsoleFormatters.GetThermalColor(m.Rack.ThermalStatus), $"{m.Rack.ChassisTempC:F1}°C");

                    ImGui.TableSetColumnIndex(5);
                    MsrLocateButton.DrawUnitButton("VeSMemLoc", m.Rack, u, minWidth: locateW, compactStopLabel: true);
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Hardware", MsrImGuiStyle.TonePrimary, minWidth: inspectW))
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

        private static void DrawAssignStorageBar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            ref MsrTimedBanner feedback)
        {
            int unStorCount = 0;
            for (int m = 0; m < snap.UnassignedGroup.Members.Count; m++)
                if (snap.UnassignedGroup.Members[m].Unit.Kind == MsrUnitKind.Storage2U) unStorCount++;

            string lbl = unStorCount > 0
                ? $"+ Assign Unassigned 2U Storage ({unStorCount})..."
                : "No Unassigned Storage Servers";
            if (MsrImGuiWidgets.BeginAutoCombo("##VeAddStorCombo", lbl, minWidth: 260f))
            {
                if (unStorCount == 0)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "All 2U Storage servers on this site are assigned.");
                }
                else
                {
                    for (int m = 0; m < snap.UnassignedGroup.Members.Count; m++)
                    {
                        MsrGroupMemberSnapshot mem = snap.UnassignedGroup.Members[m];
                        if (mem.Unit.Kind != MsrUnitKind.Storage2U) continue;
                        string pos = MsrConsoleFormatters.FormatUnitURange(mem.Unit, "-");
                        if (ImGui.Selectable($"{mem.Unit.DisplayName} ({mem.Rack.DisplayName} {pos}) · {MsrHardwareSpecs.FormatStorageTb(mem.Unit.Specs.StorageTb)}##veas_{mem.Unit.ReferenceId}", false) &&
                            !ctx.GuardPreviewMutation($"Assign {mem.Unit.DisplayName} -> {grp.GroupName}"))
                        {
                            ctx.Motherboard.SendSetUnitGroup(mem.Unit.TargetThing, grp.GroupName);
                            feedback.Show($"Added '{mem.Unit.DisplayName}' to '{grp.GroupName}'.", 4.0f, MsrImGuiStyle.StatusOk);
                            ctx.RequestRefresh();
                        }
                    }
                }
                ImGui.EndCombo();
            }
        }
    }
}
