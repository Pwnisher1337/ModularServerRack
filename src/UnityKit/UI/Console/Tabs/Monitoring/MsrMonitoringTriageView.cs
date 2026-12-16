using System.Collections.Generic;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Monitoring Sub-Tab 1: Health &amp; Triage.
    /// Renders the root-cause Bottlenecks Feed with 1-click Remediation &amp; 3D UID Location above
    /// the row-virtualized Physical Host Heatmap Grid.
    /// </summary>
    internal sealed class MsrMonitoringTriageView
    {
        private const int DefaultVisibleRows = 6;
        private bool _showAllBottlenecks;

        public void Reset()
        {
            _showAllBottlenecks = false;
        }

        public void Draw(MsrConsoleContext ctx, MsrBottleneckCollector bottlenecks, MsrHostHeatmapView heatmap)
            => Draw(ctx, bottlenecks, heatmap, null);

        public void Draw(
            MsrConsoleContext ctx,
            MsrBottleneckCollector bottlenecks,
            MsrHostHeatmapView heatmap,
            IReadOnlyList<MsrNetworkSnapshot> scopeSnaps)
        {
            if (ctx == null || ctx.Snapshot == null || bottlenecks == null || heatmap == null) return;

            IReadOnlyList<MsrBottleneckItem> items = bottlenecks.Items;
            if (items.Count == 0)
            {
                MsrImGuiWidgets.FramedCard(
                    "MonTriageNominalStrip",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.BorderSubtle,
                    MsrImGuiStyle.StatusOk,
                    4f,
                    padR =>
                    {
                        MsrImGuiWidgets.Badge("ALL HOSTS & QUEUES NOMINAL", MsrImGuiStyle.StatusOk);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextSecondary,
                            "No noisy-neighbor queue spikes, silicon clock caps, offline pins, batch overruns, or thermal faults detected.",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - padR - 14f));
                    });
            }
            else
            {
                Vector4 hdrCol = bottlenecks.CriticalCount > 0 ? MsrImGuiStyle.StatusErr
                               : bottlenecks.WarningCount > 0 ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.AccentOrange;
                bool hasOverflow = items.Count > DefaultVisibleRows;
                string moreLbl = _showAllBottlenecks ? "Collapse##MonBnMore" : $"Show All ({items.Count})##MonBnMore";
                float moreW = hasOverflow ? MsrImGuiWidgets.MeasureButtonWidth(moreLbl) + 4f : 0f;

                MsrImGuiWidgets.FramedCard(
                    "MonBnHdrStrip",
                    MsrImGuiStyle.CardBg,
                    hdrCol,
                    hdrCol,
                    4f,
                    padR =>
                    {
                        string badge = bottlenecks.CriticalCount > 0 ? $"{bottlenecks.CriticalCount} CRITICAL"
                                     : bottlenecks.WarningCount > 0 ? $"{bottlenecks.WarningCount} WARNING"
                                     : $"{items.Count} ADVISORY";
                        MsrImGuiWidgets.Badge(badge, hdrCol);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextPrimary,
                            $"{items.Count} active bottleneck(s) — jump directly to affected VMs or blink hardware UID in 3D",
                            Mathf.Max(120f, ImGui.GetContentRegionAvail().x - moreW - padR - 14f));

                        if (hasOverflow)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(moreW + padR, minGap: 8f);
                            if (MsrImGuiWidgets.Button(moreLbl, MsrImGuiStyle.ToneDark))
                                _showAllBottlenecks = !_showAllBottlenecks;
                        }
                    });

                ImGui.Spacing();

                // Top-level 4-column ImGui table outside FramedCard (never nest BeginTable inside FramedCard!)
                ImGuiStylePtr st = ImGui.GetStyle();
                float badgeW = Mathf.Max(114f, MsrImGuiWidgets.MeasureBadgeWidth("SPLIT QUORUM") + st.CellPadding.x * 2f + 4f);
                float actW = Mathf.Max(158f, MsrImGuiWidgets.MeasureButtonWidth("Inspect Rack") + MsrImGuiWidgets.MeasureButtonWidth("Locate") + st.ItemSpacing.x + st.CellPadding.x * 2f + 8f);

                ImGuiTableFlags tblFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg |
                                           ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
                if (ImGui.BeginTable("##MonBottlenecksTbl", 4, tblFlags))
                {
                    ImGui.TableSetupColumn("Severity", ImGuiTableColumnFlags.WidthFixed, badgeW);
                    ImGui.TableSetupColumn("Physical Target", ImGuiTableColumnFlags.WidthStretch, 0.85f);
                    ImGui.TableSetupColumn("Root-Cause Diagnosis", ImGuiTableColumnFlags.WidthStretch, 1.85f);
                    ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actW);
                    ImGui.TableHeadersRow();

                    float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 6f);
                    int limit = _showAllBottlenecks ? items.Count : System.Math.Min(DefaultVisibleRows, items.Count);
                    for (int i = 0; i < limit; i++)
                    {
                        MsrBottleneckItem item = items[i];
                        ImGui.PushID(i);
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                        ImGui.TableSetColumnIndex(0);
                        MsrImGuiWidgets.Badge(item.BadgeText, item.BadgeColor);

                        ImGui.TableSetColumnIndex(1);
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, item.TargetLabel);

                        ImGui.TableSetColumnIndex(2);
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, item.Diagnosis);

                        ImGui.TableSetColumnIndex(3);
                        bool drewPrimary = false;
                        if (item.JumpKind != MsrBottleneckJumpKind.None && !string.IsNullOrEmpty(item.PrimaryActionLabel))
                        {
                            MsrButtonTone tone = item.Severity == MsrBottleneckSeverity.Critical ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary;
                            if (MsrImGuiWidgets.Button($"{item.PrimaryActionLabel}##bnj_{i}", tone))
                                MsrBottleneckCollector.ExecuteJump(ctx, item);
                            drewPrimary = true;
                        }

                        if (item.LocateRackRefId != 0L)
                        {
                            if (drewPrimary) ImGui.SameLine(0f, 4f);
                            bool isLocating = item.LocateUnitRefId != 0L
                                ? MsrLocateBeacon.IsTargetUnit(item.LocateUnitRefId)
                                : (MsrLocateBeacon.IsTargetRack(item.LocateRackRefId) && MsrLocateBeacon.TargetUnitRefId == 0L);
                            string locLbl = isLocating ? "Stop" : "Locate";
                            if (MsrImGuiWidgets.Button($"{locLbl}##bnl_{i}", isLocating ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                            {
                                if (isLocating)
                                {
                                    MsrLocateBeacon.Stop();
                                }
                                else if (item.LocateUnitRefId != 0L)
                                {
                                    MsrLocateBeacon.StartLocateUnit(item.LocateRackRefId, item.LocateUnitRefId, item.LocateLabel);
                                }
                                else
                                {
                                    MsrLocateBeacon.StartLocateRack(item.LocateRackRefId, item.LocateLabel);
                                }
                            }
                        }

                        ImGui.PopID();
                    }

                    ImGui.EndTable();
                }
            }

            ImGui.Spacing();
            ImGui.Spacing();

            heatmap.Draw(ctx, scopeSnaps);
        }
    }
}
