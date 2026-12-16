using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Research Sub-Tab 2: Multi-Room World R&amp;D Pool summary and per-Cluster R&amp;D allocation
    /// table with clickable Cluster links, Black-Box Dedicated air-gap lock enforcement, and batch toggles.
    /// </summary>
    internal sealed class MsrResearchClustersView
    {
        public void Draw(
            MsrConsoleContext ctx,
            float speedMult,
            float worldRpPerSec,
            float totalRdStoredTb,
            float totalRdPoolTb,
            ref MsrTimedBanner feedback)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            long rdScopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);

            int eligibleCount = 0;
            int enabledCount = 0;
            int airGapLockedCount = 0;
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                string gn = snap.Groups[i].GroupName;
                if (MsrHypervisorEngine.IsGroupBlackBoxDedicatedLocked(snap, gn))
                {
                    airGapLockedCount++;
                    continue;
                }
                eligibleCount++;
                if (MsrResearchEngine.IsGroupRdEnabled(rdScopeId, gn))
                    enabledCount++;
            }

            // 1. World R&D Pool Overview Card + Batch Controls
            MsrTimedBanner localFeedback = feedback;
            MsrImGuiWidgets.FramedCard(
                "RdWorldPoolOverview",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    float availW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR);
                    MsrImGuiWidgets.Badge("MULTI-ROOM R&D POOL", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextEllipsis(
                        MsrImGuiStyle.TextPrimary,
                        $"{MsrResearchEngine.ContributingGroupCount} Cluster(s) Contributing · {worldRpPerSec:F1} RP/s · SAN {MsrHardwareSpecs.FormatStorageTb(totalRdStoredTb)} / {MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)}",
                        Mathf.Max(100f, availW - MsrImGuiWidgets.MeasureBadgeWidth("MULTI-ROOM R&D POOL") - 16f));

                    ImGui.Spacing();
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + availW);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                        "Preemptible R&D absorbs spare physical CPU/GPU GHz and free SAN headroom across every R&D-enabled MSR-VE Cluster (even across separate Datacenter rooms!), yielding automatically to live Client Contracts while pulling real Peak Watts & Heat.");
                    ImGui.PopTextWrapPos();

                    if (snap.Groups.Count > 0)
                    {
                        ImGui.Spacing();
                        bool canEnableAny = eligibleCount > enabledCount;
                        bool canDisableAny = enabledCount > 0;

                        if (MsrImGuiWidgets.ControlButton("Enable All Eligible##RdEnAll", MsrImGuiStyle.ToneOk, ctx.ViewOnly || !canEnableAny))
                        {
                            MsrRack12U anchor = ctx.GetAnchorRackForGroupOps();
                            for (int i = 0; i < snap.Groups.Count; i++)
                            {
                                string gn = snap.Groups[i].GroupName;
                                if (!MsrHypervisorEngine.IsGroupBlackBoxDedicatedLocked(snap, gn) &&
                                    !MsrResearchEngine.IsGroupRdEnabled(rdScopeId, gn))
                                {
                                    ctx.Motherboard.SendSetGroupRd(anchor, gn, true);
                                }
                            }
                            localFeedback.Show($"Enabled R&D on all {eligibleCount} eligible MSR-VE Cluster(s) on this network.", 4.5f, MsrImGuiStyle.StatusOk);
                        }

                        ImGui.SameLine();
                        if (MsrImGuiWidgets.ControlButton("Disable All on Network##RdDisAll", MsrImGuiStyle.ToneDark, ctx.ViewOnly || !canDisableAny))
                        {
                            MsrRack12U anchor = ctx.GetAnchorRackForGroupOps();
                            for (int i = 0; i < snap.Groups.Count; i++)
                            {
                                string gn = snap.Groups[i].GroupName;
                                if (MsrResearchEngine.IsGroupRdEnabled(rdScopeId, gn))
                                    ctx.Motherboard.SendSetGroupRd(anchor, gn, false);
                            }
                            localFeedback.Show("Disabled R&D on all MSR-VE Clusters on this network.", 4.5f, MsrImGuiStyle.TextSecondary);
                        }

                        if (airGapLockedCount > 0)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn,
                                $"{airGapLockedCount} Black-Box Dedicated cluster(s) locked out of R&D.");
                        }
                    }
                });
            feedback = localFeedback;

            ImGui.Spacing();

            MsrImGuiWidgets.SectionHeader(
                $"MSR-VE CLUSTERS ON THIS NETWORK — R&D ALLOCATION ({snap.Groups.Count})",
                "Click any Cluster name to inspect hardware, HA & VLAN policy",
                MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            if (snap.Groups.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "RdNoGroupsInfo",
                    "Create an MSR-VE Cluster to assign servers to R&D",
                    "Build a Compute + Storage cluster in the MSR-VE tab and enable R&D. Free Compute/GPU/RAM/SAN headroom across all R&D-enabled Clusters feeds directly into your active Research project.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "NO CLUSTERS",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Go to MSR-VE Tab##RdToGroups", MsrImGuiStyle.ToneOrange))
                            ctx.SwitchTab(MsrConsoleTabId.MsrVe);
                    });
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float stW  = Mathf.Max(108f, MsrImGuiWidgets.MeasureBadgeWidth("AIR-GAP LOCK") + st.CellPadding.x * 2f + 6f);
            float rpW  = Mathf.Max(112f, ImGui.CalcTextSize("99,999 RP/s").x + st.CellPadding.x * 2f + 10f);
            float actW = Mathf.Max(
                MsrImGuiWidgets.MeasureButtonWidth("Disable R&D"),
                Mathf.Max(MsrImGuiWidgets.MeasureButtonWidth("Enable R&D"), MsrImGuiWidgets.MeasureButtonWidth("Air-Gap Locked"))) + st.CellPadding.x * 2f + 8f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable("##RdGroupsTable", 6, flags))
            {
                ImGui.TableSetupColumn("MSR-VE Cluster", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("R&D State", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("Free Compute & SAN Pool", ImGuiTableColumnFlags.WidthStretch, 1.45f);
                ImGui.TableSetupColumn("Output", ImGuiTableColumnFlags.WidthFixed, rpW);
                ImGui.TableSetupColumn("Efficiency & Guidance", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Control", ImGuiTableColumnFlags.WidthFixed, actW);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < snap.Groups.Count; i++)
                {
                    MsrGroupSnapshot grp = snap.Groups[i];
                    MsrActiveContract dedLease = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
                    bool airGapLocked = MsrHypervisorEngine.IsGroupBlackBoxDedicatedLocked(snap, grp.GroupName);
                    bool rdOn = !airGapLocked && MsrResearchEngine.IsGroupRdEnabled(rdScopeId, grp.GroupName);
                    bool hasTel = MsrResearchEngine.TryGetGroupTelemetry(rdScopeId, grp.GroupName, out MsrGroupRdTelemetry tel);

                    ImGui.PushID($"rdg_{i}_{grp.GroupName}");
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                    // Col 0: Clickable Group name (+ DED badge if Dedicated leased)
                    ImGui.TableSetColumnIndex(0);
                    float dedW = dedLease != null ? (MsrImGuiWidgets.MeasureBadgeWidth("DED") + 6f) : 0f;
                    Vector4 nameCol = dedLease != null ? MsrImGuiStyle.GetTierVec(4) : MsrImGuiStyle.AccentOrange;
                    string fittedGrp = MsrImGuiWidgets.TruncateToWidth(grp.GroupName, Mathf.Max(56f, ImGui.GetContentRegionAvail().x - dedW));
                    MsrImGuiWidgets.TextColored(nameCol, fittedGrp);
                    if (ImGui.IsItemHovered())
                    {
                        Vector2 min = ImGui.GetItemRectMin();
                        Vector2 max = ImGui.GetItemRectMax();
                        ImGui.GetWindowDrawList().AddLine(
                            new Vector2(min.x, max.y), new Vector2(max.x, max.y),
                            MsrImGuiStyle.WithAlpha(nameCol, 0.85f), 1f);
                        MsrImGuiWidgets.ShowTooltip(dedLease != null
                            ? $"{grp.GroupName} (Dedicated Lease: {dedLease.Title})\nClick to inspect MSR-VE Cluster."
                            : $"{grp.GroupName}\nClick to inspect MSR-VE Cluster.");
                        if (ImGui.IsItemClicked())
                            ctx.OpenCluster(grp.GroupName, MsrVeNodeKind.ClusterRoot, rdScopeId);
                    }
                    if (dedLease != null)
                    {
                        ImGui.SameLine(0f, 5f);
                        MsrImGuiWidgets.Badge("DED", MsrImGuiStyle.GetTierVec(4));
                    }

                    // Col 1: R&D State Badge
                    ImGui.TableSetColumnIndex(1);
                    if (airGapLocked)
                        MsrImGuiWidgets.Badge("AIR-GAP LOCK", MsrImGuiStyle.StatusWarn);
                    else
                        MsrImGuiWidgets.Badge(rdOn ? "R&D ON" : "OFF", rdOn ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.StatusOff);

                    // Col 2: Free Compute & SAN Pool
                    ImGui.TableSetColumnIndex(2);
                    string freeStr = hasTel
                        ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(tel.FreeCpuCores * MsrHardwareSpecs.ReferenceCoreClockMhz)} · {tel.FreeGpuCores} pGPU ({MsrHardwareSpecs.FormatCpuFreqMhz(tel.FreeGpuMhz)}) · SAN {tel.FreeStorageTb:F1} TB" +
                          (tel.ReservedRdStorageTb > 0.01f ? $" ({tel.ReservedRdStorageTb:F1} TB R&D)" : string.Empty)
                        : $"{MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)} · {grp.OnlineGpuCores} pGPU ({MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineGpuMhz)}) · SAN {grp.OnlineStorageTb:F1} TB";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, freeStr);

                    // Col 3: Output RP/s
                    ImGui.TableSetColumnIndex(3);
                    float effRp = (!airGapLocked && hasTel) ? tel.RpPerSec * speedMult : 0f;
                    MsrImGuiWidgets.TextColored(
                        rdOn && effRp > 0.01f ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                        airGapLocked ? "0.0 RP/s" : (rdOn ? $"{effRp:F1} RP/s" : $"({effRp:F1} est.)"));

                    // Col 4: Efficiency & Guidance
                    ImGui.TableSetColumnIndex(4);
                    string note = airGapLocked
                        ? "Black-Box Dedicated air-gap prohibits background R&D"
                        : (hasTel ? tel.StatusNote : "Waiting for online servers");
                    Vector4 noteCol = airGapLocked ? MsrImGuiStyle.StatusWarn
                                    : (hasTel && tel.Efficiency >= 0.99f ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn);
                    MsrImGuiWidgets.TextEllipsis(noteCol, note);

                    // Col 5: Control Button
                    ImGui.TableSetColumnIndex(5);
                    float btnW = actW - st.CellPadding.x * 2f - 4f;
                    if (airGapLocked)
                    {
                        MsrImGuiWidgets.ControlButton("Air-Gap Locked##RdLockedBtn", MsrImGuiStyle.ToneDark, disabled: true, minWidth: btnW);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip("Air-gapped Black-Box Dedicated leases prohibit background R&D workloads on this MSR-VE Cluster.");
                    }
                    else if (ctx.ControlButton(rdOn ? "Disable R&D" : "Enable R&D",
                            rdOn ? MsrImGuiStyle.ToneDark : MsrImGuiStyle.ToneOk, minWidth: btnW))
                    {
                        ctx.Motherboard.SendSetGroupRd(ctx.GetAnchorRackForGroupOps(), grp.GroupName, !rdOn);
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }
    }
}
