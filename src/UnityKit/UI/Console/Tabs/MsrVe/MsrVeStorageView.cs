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

            if (_storageMembers.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeNoStorageNodesBox",
                    $"No 2U Storage Servers assigned to '{grp.GroupName}'",
                    "Assign at least one 2U Storage Server with populated SSDs to back VM disk templates and SAN volumes.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "EMPTY SAN",
                    drawFooter: !ctx.ViewOnly ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button("+ Assign 2U Storage...##VeEmptyAddStor", MsrImGuiStyle.ToneOk))
                            ctx.HardwareAssignPopup.OpenForCluster(snap, grp.GroupName, MsrAssignTypeFilter.Storage);
                    }) : null);
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float colStatusW = Mathf.Ceil(
                Mathf.Max(MsrImGuiWidgets.MeasureBadgeWidth("OVERHEAT"), MsrImGuiWidgets.MeasureBadgeWidth("SMART WARN")) + st.CellPadding.x * 2f + 2f);
            float colTempW = Mathf.Ceil(ImGui.CalcTextSize("-99.9°C").x + st.CellPadding.x * 2f + 4f);
            float locateW = MsrImGuiWidgets.MeasureButtonWidth("Locate");
            float inspectW = MsrImGuiWidgets.MeasureButtonWidth("Hardware");
            float removeW = MsrImGuiWidgets.MeasureButtonWidth("Remove");
            float colActW = locateW + inspectW + removeW + st.ItemSpacing.x * 2f + st.CellPadding.x * 2f + 12f;

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable($"##MsrVeStorageTbl_{grp.GroupName}", 6, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, colStatusW);
                ImGui.TableSetupColumn("Storage Server", ImGuiTableColumnFlags.WidthStretch, 0.86f);
                ImGui.TableSetupColumn("Rack & Slot", ImGuiTableColumnFlags.WidthStretch, 1.32f);
                ImGui.TableSetupColumn("SAN Capacity & I/O", ImGuiTableColumnFlags.WidthStretch, 1.52f);
                ImGui.TableSetupColumn("Temp", ImGuiTableColumnFlags.WidthFixed, colTempW);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, colActW);
                MsrKit.TableHeaders();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < _storageMembers.Count; i++)
                {
                    MsrGroupMemberSnapshot m = _storageMembers[i];
                    MsrUnitSnapshot u = m.Unit;
                    ImGui.PushID((int)(u.ReferenceId & 0x7FFFFFFF));
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    (string mst, Vector4 mcol) = MsrConsoleFormatters.GetRackStatus(m.Rack);
                    if (m.Rack.IsOnline && !m.Rack.IsHalted && m.Rack.ThermalStatus != MsrThermalStatus.Throttling)
                    {
                        if (u.FailedDriveCount > 0)
                        {
                            mst = "SSD FAULT";
                            mcol = MsrImGuiStyle.StatusErr;
                        }
                        else if (u.WarnDriveCount > 0)
                        {
                            mst = "SMART WARN";
                            mcol = MsrImGuiStyle.StatusWarn;
                        }
                    }
                    MsrImGuiWidgets.Badge(mst, mcol);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.UnitStorage, u.DisplayName);

                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, $"{m.Rack.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(u, "-")})");

                    ImGui.TableSetColumnIndex(3);
                    if (u.FailedDriveCount == 0 && u.WarnDriveCount == 0)
                    {
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                            $"{MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)} · {u.Specs.StorageThroughputGbps:F1} GB/s · {u.SsdCount}/8 SSDs");
                    }
                    else
                    {
                        string capBase = $"{MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)} · {u.Specs.StorageThroughputGbps:F1} GB/s";
                        string capFull = $"{capBase} · {u.HealthySsdCount}/8 OK";
                        string failFull = u.FailedDriveCount > 0 ? $"{u.FailedDriveCount} FAILED" : null;
                        string warnFull = u.WarnDriveCount > 0 ? $"{u.WarnDriveCount} SMART WARN" : null;

                        float fullTagsW = 0f;
                        if (failFull != null) fullTagsW += MsrKit.MeasureTag(failFull) + 6f;
                        if (warnFull != null) fullTagsW += MsrKit.MeasureTag(warnFull) + 6f;

                        float availColW = ImGui.GetContentRegionAvail().x;
                        string failTag = failFull;
                        string warnTag = warnFull;
                        float tagsW = fullTagsW;
                        string capLine = capFull;

                        if (ImGui.CalcTextSize(capFull).x + fullTagsW > availColW)
                        {
                            failTag = u.FailedDriveCount > 0 ? $"{u.FailedDriveCount} FAIL" : null;
                            warnTag = u.WarnDriveCount > 0 ? $"{u.WarnDriveCount} WARN" : null;
                            tagsW = 0f;
                            if (failTag != null) tagsW += MsrKit.MeasureTag(failTag) + 6f;
                            if (warnTag != null) tagsW += MsrKit.MeasureTag(warnTag) + 6f;

                            if (ImGui.CalcTextSize(capFull).x + tagsW > availColW)
                            {
                                string capMid = $"{MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)} · {u.Specs.StorageThroughputGbps:F1}G/s · {u.HealthySsdCount}/8";
                                if (ImGui.CalcTextSize(capMid).x + tagsW <= availColW)
                                {
                                    capLine = capMid;
                                }
                                else
                                {
                                    failTag = u.FailedDriveCount > 0 ? $"{u.FailedDriveCount}F" : null;
                                    warnTag = u.WarnDriveCount > 0 ? $"{u.WarnDriveCount}W" : null;
                                    tagsW = 0f;
                                    if (failTag != null) tagsW += MsrKit.MeasureTag(failTag) + 6f;
                                    if (warnTag != null) tagsW += MsrKit.MeasureTag(warnTag) + 6f;
                                    capLine = ImGui.CalcTextSize(capMid).x + tagsW <= availColW
                                        ? capMid
                                        : $"{MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)} · {u.Specs.StorageThroughputGbps:F1}G/s";
                                }
                            }
                        }

                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, capLine, Mathf.Max(36f, availColW - tagsW));
                        if (failTag != null)
                        {
                            ImGui.SameLine(0f, 6f);
                            MsrKit.Tag(failTag, MsrImGuiStyle.StatusErr);
                        }
                        if (warnTag != null)
                        {
                            ImGui.SameLine(0f, 6f);
                            MsrKit.Tag(warnTag, MsrImGuiStyle.StatusWarn);
                        }
                    }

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
    }
}
