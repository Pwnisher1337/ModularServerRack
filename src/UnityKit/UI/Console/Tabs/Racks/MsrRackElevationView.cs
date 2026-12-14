using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Pane 2 of Racks &amp; Servers: Interactive vector 12U Front Rack Elevation Diagram
    /// with 3-LED status capsules, hardware mini-preview silhouettes, and pip-scoped hover tooltips.
    /// </summary>
    internal sealed class MsrRackElevationView
    {
        public void Draw(MsrConsoleContext ctx, MsrRackSnapshot selRack, ref MsrUnitSnapshot selUnit)
        {
            MsrImGuiWidgets.SectionHeader("12U RACK ELEVATION", "U01–U12 · click to inspect");
            ImGui.Spacing();

            float lineH = MsrImGuiWidgets.LineHeight;
            float railW = Mathf.Ceil(ImGui.CalcTextSize("U12").x + 14f);
            const float slotGap = 4f;
            float availH = ImGui.GetContentRegionAvail().y;
            float minUnitH = Mathf.Ceil(lineH * 1.85f);
            float fittedUnitH = Mathf.Floor((availH - slotGap * 11f - 4f) / 12f);
            float unitH = Mathf.Clamp(fittedUnitH, minUnitH, Mathf.Ceil(lineH * 3.45f));

            for (int u = RackSpecs.TotalUnits - 1; u >= 0; u--)
            {
                MsrUnitSnapshot unit = selRack.UnitByU[u];
                if (unit != null)
                {
                    int topU = unit.BottomU + unit.SpanU - 1;
                    if (u != topU) continue;

                    float blockH = unit.SpanU >= 2 ? (unitH * 2f + slotGap) : unitH;
                    bool isSel = selUnit != null && selUnit.ReferenceId == unit.ReferenceId;
                    if (DrawElevationUnitBlock(ctx.Snapshot, selRack, unit, railW, blockH, lineH, isSel))
                    {
                        ctx.SelectedUnitId = unit.ReferenceId;
                        selUnit = unit;
                    }
                }
                else
                {
                    DrawElevationEmptySlot(u, railW, unitH, lineH);
                }
            }
        }

        private static bool DrawElevationUnitBlock(
            MsrNetworkSnapshot snap,
            MsrRackSnapshot parentRack,
            MsrUnitSnapshot unit,
            float railW,
            float blockH,
            float lineH,
            bool selected)
        {
            ImGui.PushID((int)(unit.ReferenceId & 0x7FFFFFFF));
            Vector2 pos = ImGui.GetCursorScreenPos();
            float totalW = ImGui.GetContentRegionAvail().x;

            bool clicked = ImGui.InvisibleButton("##UnitBlock", new Vector2(totalW, blockH));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 accent = MsrImGuiStyle.GetUnitVec(unit.Kind);

            MsrHardwareVisuals.ComputeUnitLedStates(
                parentRack, unit,
                out bool rackOnline, out bool rackHalted, out bool unitLocated,
                out bool blinkOn, out bool pwrLit, out bool busyLit, out bool warnLit);

            // Left U01-U12 rail column (guaranteed clear of boxMin.x!)
            Vector4 railTextCol = selected ? MsrImGuiStyle.AccentOrange
                                : hovered ? accent
                                : MsrImGuiStyle.TextMuted;
            uint railU32 = MsrImGuiStyle.ToU32(railTextCol);
            if (unit.SpanU >= 2)
            {
                dl.AddText(pos + new Vector2(2f, 5f), railU32, MsrConsoleFormatters.FormatUNum(unit.BottomU + 1));
                dl.AddText(pos + new Vector2(2f, blockH - lineH - 5f), railU32, MsrConsoleFormatters.FormatUNum(unit.BottomU));
            }
            else
            {
                float uY = Mathf.Floor((blockH - lineH) * 0.5f);
                dl.AddText(pos + new Vector2(2f, uY), railU32, MsrConsoleFormatters.FormatUNum(unit.BottomU));
            }

            Vector2 boxMin = pos + new Vector2(railW, 0f);
            Vector2 boxMax = pos + new Vector2(totalW, blockH);
            float boxW = Mathf.Max(80f, boxMax.x - boxMin.x);

            Vector4 bg = selected ? MsrImGuiStyle.CardSelectedBg
                       : hovered ? MsrImGuiStyle.CardHoverBg
                       : MsrImGuiStyle.CardBg;
            Vector4 border = (unitLocated && blinkOn) ? MsrImGuiStyle.AccentCyan
                           : selected ? MsrImGuiStyle.AccentOrange
                           : hovered ? accent
                           : MsrImGuiStyle.Border;
            float borderThick = (unitLocated && blinkOn) ? 2.0f : (selected ? 1.8f : 1f);

            dl.AddRectFilled(boxMin, boxMax, MsrImGuiStyle.ToU32(bg), 4f);
            dl.AddRect(boxMin, boxMax, MsrImGuiStyle.ToU32(border), 4f, borderThick);
            dl.AddRectFilled(boxMin + new Vector2(1f, 3f), new Vector2(boxMin.x + 6f, boxMax.y - 3f), MsrImGuiStyle.ToU32(accent), 2f);

            bool is2U = unit.SpanU >= 2;
            bool isTall2U = is2U && blockH >= (lineH * 3.25f + 26f);
            bool is2Row1U = !is2U && unit.Kind == MsrUnitKind.Network1U && blockH >= (lineH * 2.10f + 12f);
            float row1Y = isTall2U ? (boxMin.y + 5f)
                        : is2U ? (boxMin.y + Mathf.Floor((blockH - (lineH * 2f + 4f)) * 0.5f))
                        : is2Row1U ? (boxMin.y + 4f)
                        : (boxMin.y + Mathf.Floor((blockH - lineH) * 0.5f));

            float ledReserve = 12f;
            if (unit.Kind != MsrUnitKind.Blanking1U)
            {
                const float capH = 12f;
                float capX = boxMax.x - 44f;
                float capY = Mathf.Clamp(Mathf.Round(row1Y + lineH * 0.5f - capH * 0.5f), boxMin.y + 3f, boxMax.y - capH - 3f);
                MsrHardwareVisuals.DrawUnitStatusLedCapsule(dl, new Vector2(capX, capY), pwrLit, busyLit, warnLit, rackHalted);
                ledReserve = 50f;
            }

            float textLeft = boxMin.x + 12f;
            float textRightEdge = boxMax.x - 10f;
            float titleBudget = Mathf.Max(40f, boxW - 20f - ledReserve);
            float rowContentW = Mathf.Max(40f, textRightEdge - textLeft);
            string summary = MsrConsoleFormatters.FormatUnitShortSummary(unit);

            Vector2 mousePos = ImGui.GetIO().MousePos;
            bool hasPreviewRect = false;
            Vector2 previewMin = Vector2.zero;
            Vector2 previewMax = Vector2.zero;
            int hoveredPreviewSlotIdx = -1;

            if (is2U)
            {
                MsrHostVmStats hostStats = (unit.Kind == MsrUnitKind.Compute2U && rackOnline)
                    ? MsrConsoleFormatters.GetHostVmStats(unit.ReferenceId)
                    : default;
                float uLoad = hostStats.UnitLoad;
                bool anyDegradedVm = hostStats.AnyDegradedVm;

                if (unit.Kind == MsrUnitKind.Compute2U)
                {
                    float barLeft = boxMin.x + 8f;
                    float barRight = boxMax.x - 8f;
                    float barW = barRight - barLeft;
                    if (barW >= 24f)
                    {
                        float barY1 = boxMax.y - 4.5f;
                        float barY2 = boxMax.y - 1.5f;
                        dl.AddRectFilled(new Vector2(barLeft, barY1), new Vector2(barRight, barY2),
                            MsrImGuiStyle.WithAlpha(MsrImGuiStyle.ChildBg, 0.90f), 1.5f);
                        float fillW = Mathf.Round(barW * Mathf.Clamp01(anyDegradedVm ? Mathf.Max(uLoad, 0.25f) : uLoad));
                        if (fillW >= 2f)
                        {
                            Vector4 loadCol = anyDegradedVm ? MsrImGuiStyle.StatusErr
                                            : uLoad > 0.85f ? MsrImGuiStyle.StatusWarn
                                            : MsrImGuiStyle.UnitCompute;
                            dl.AddRectFilled(new Vector2(barLeft, barY1), new Vector2(barLeft + fillW, barY2),
                                MsrImGuiStyle.WithAlpha(loadCol, 0.90f), 1.5f);
                        }
                    }
                }

                if (isTall2U)
                {
                    dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                        MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, titleBudget));

                    float y3 = boxMax.y - lineH - (unit.Kind == MsrUnitKind.Compute2U ? 7f : 6f);
                    float midTop = row1Y + lineH + 3f;
                    float midBot = y3 - 3f;
                    float midAvailH = Mathf.Max(8f, midBot - midTop);

                    if (unit.Kind == MsrUnitKind.Compute2U)
                    {
                        float s = rowContentW < 210f ? 0.78f : 1.0f;
                        float cpuW = Mathf.Round(9f * s);
                        float ramW = Mathf.Round(4f * s);
                        float gpuW = Mathf.Round(7f * s);
                        float pipGap = rowContentW < 210f ? 1.5f : 2f;
                        float groupGap = rowContentW < 210f ? 4f : 6f;
                        float dimmSplit = rowContentW < 210f ? 2.5f : 4f;
                        float pipH = Mathf.Clamp(midAvailH, 9f, 13f);
                        float pipY = Mathf.Floor(midTop + (midAvailH - pipH) * 0.5f);

                        float px = textLeft;
                        for (int c = 0; c < 2; c++)
                        {
                            int idx = MsrComputeServer.SlotIndexCpuFirst + c;
                            MsrSlotSnapshot ss = idx < unit.Slots.Count ? unit.Slots[idx] : null;
                            Vector2 pMin = new Vector2(px, pipY);
                            Vector2 pMax = new Vector2(px + cpuW, pipY + pipH);
                            MsrHardwareVisuals.DrawSlotPip(dl, pMin, pMax, ss, rackOnline);
                            if (hovered && Cursor.visible && MsrHardwareVisuals.IsMouseInRect(mousePos, pMin, pMax, 1f, 2f))
                            {
                                hoveredPreviewSlotIdx = idx;
                                dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                            }
                            px += cpuW + (c == 0 ? pipGap : 0f);
                        }

                        float sep1X = px + groupGap * 0.5f;
                        dl.AddLine(new Vector2(sep1X, pipY + 1f), new Vector2(sep1X, pipY + pipH - 1f),
                            MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.75f), 1f);
                        px += groupGap;

                        for (int r = 0; r < 8; r++)
                        {
                            int idx = MsrComputeServer.SlotIndexRamFirst + r;
                            MsrSlotSnapshot ss = idx < unit.Slots.Count ? unit.Slots[idx] : null;
                            Vector2 pMin = new Vector2(px, pipY);
                            Vector2 pMax = new Vector2(px + ramW, pipY + pipH);
                            MsrHardwareVisuals.DrawSlotPip(dl, pMin, pMax, ss, rackOnline);
                            if (hovered && Cursor.visible && MsrHardwareVisuals.IsMouseInRect(mousePos, pMin, pMax, 1f, 2f))
                            {
                                hoveredPreviewSlotIdx = idx;
                                dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                            }
                            px += ramW + (r == 3 ? dimmSplit : (r < 7 ? pipGap : 0f));
                        }

                        float sep2X = px + groupGap * 0.5f;
                        dl.AddLine(new Vector2(sep2X, pipY + 1f), new Vector2(sep2X, pipY + pipH - 1f),
                            MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.75f), 1f);
                        px += groupGap;

                        for (int g = 0; g < 4; g++)
                        {
                            int idx = MsrComputeServer.SlotIndexGpuFirst + g;
                            MsrSlotSnapshot ss = idx < unit.Slots.Count ? unit.Slots[idx] : null;
                            Vector2 pMin = new Vector2(px, pipY);
                            Vector2 pMax = new Vector2(px + gpuW, pipY + pipH);
                            MsrHardwareVisuals.DrawSlotPip(dl, pMin, pMax, ss, rackOnline);
                            if (hovered && Cursor.visible && MsrHardwareVisuals.IsMouseInRect(mousePos, pMin, pMax, 1f, 2f))
                            {
                                hoveredPreviewSlotIdx = idx;
                                dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                            }
                            px += gpuW + (g < 3 ? pipGap : 0f);
                        }

                        hasPreviewRect = true;
                        previewMin = new Vector2(textLeft, pipY);
                        previewMax = new Vector2(px, pipY + pipH);

                        float midRightBudget = textRightEdge - (px + 8f);
                        if (midRightBudget >= 36f)
                        {
                            string midRight = unit.Specs.GpuTflops > 0.01f
                                ? $"{unit.Specs.CpuCores}c · {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)} · {unit.Specs.GpuTflops:F0}TF"
                                : $"{unit.Specs.CpuCores}c · {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)}";
                            string midFit = MsrImGuiWidgets.TruncateToWidth(midRight, midRightBudget);
                            float midFitW = ImGui.CalcTextSize(midFit).x;
                            float midTxtY = Mathf.Floor(midTop + (midAvailH - lineH) * 0.5f);
                            dl.AddText(new Vector2(textRightEdge - midFitW, midTxtY),
                                MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), midFit);
                        }
                    }
                    else
                    {
                        float bayGap = 3f;
                        float bayW = Mathf.Clamp(Mathf.Floor((rowContentW * 0.48f - bayGap * 7f) / 8f), 6f, 13f);
                        float bayH = Mathf.Clamp(midAvailH, 10f, 16f);
                        float bayY = Mathf.Floor(midTop + (midAvailH - bayH) * 0.5f);

                        float px = textLeft;
                        for (int b = 0; b < MsrStorageServer.DriveBayCount; b++)
                        {
                            MsrSlotSnapshot ss = b < unit.Slots.Count ? unit.Slots[b] : null;
                            Vector2 bMin = new Vector2(px, bayY);
                            Vector2 bMax = new Vector2(px + bayW, bayY + bayH);
                            MsrHardwareVisuals.DrawSlotPip(dl, bMin, bMax, ss, rackOnline);
                            if (ss != null && ss.IsOccupied && bayH >= 10f)
                            {
                                Vector4 driveLed = busyLit ? MsrImGuiStyle.AccentCyan
                                                 : rackOnline ? MsrImGuiStyle.StatusOk
                                                 : MsrImGuiStyle.StatusOff;
                                dl.AddCircleFilled(new Vector2((bMin.x + bMax.x) * 0.5f, bMax.y - 3f), 1.3f,
                                    MsrImGuiStyle.ToU32(driveLed), 8);
                            }
                            if (hovered && Cursor.visible && MsrHardwareVisuals.IsMouseInRect(mousePos, bMin, bMax, 1.5f, 2f))
                            {
                                hoveredPreviewSlotIdx = b;
                                dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                            }
                            px += bayW + (b < MsrStorageServer.DriveBayCount - 1 ? bayGap : 0f);
                        }

                        hasPreviewRect = true;
                        previewMin = new Vector2(textLeft, bayY);
                        previewMax = new Vector2(px, bayY + bayH);

                        float storMidBudget = textRightEdge - (px + 8f);
                        if (storMidBudget >= 36f)
                        {
                            string storMid = $"{MsrHardwareSpecs.FormatStorageTb(unit.Specs.StorageTb)} · {unit.Specs.StorageThroughputGbps:F0} GB/s";
                            string storFit = MsrImGuiWidgets.TruncateToWidth(storMid, storMidBudget);
                            float storFitW = ImGui.CalcTextSize(storFit).x;
                            float midTxtY = Mathf.Floor(midTop + (midAvailH - lineH) * 0.5f);
                            dl.AddText(new Vector2(textRightEdge - storFitW, midTxtY),
                                MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), storFit);
                        }
                    }

                    bool unitDedicated = !string.IsNullOrEmpty(unit.GroupName) &&
                                         snap != null &&
                                         MsrHypervisorEngine.FindDedicatedContractForGroup(snap, unit.GroupName) != null;
                    string r3Left = !string.IsNullOrEmpty(unit.GroupName)
                        ? (unitDedicated ? $"[DED · {unit.GroupName}]" : $"[{unit.GroupName}]")
                        : "Unassigned";
                    Vector4 r3LeftCol = unitDedicated ? MsrImGuiStyle.GetTierVec(4)
                                      : !string.IsNullOrEmpty(unit.GroupName) ? MsrImGuiStyle.AccentOrange
                                      : MsrImGuiStyle.TextMuted;

                    string r3Right = string.Empty;
                    Vector4 r3RightCol = MsrImGuiStyle.TextMuted;
                    if (unit.Kind == MsrUnitKind.Compute2U)
                    {
                        if (rackOnline)
                        {
                            int vmCnt = hostStats.VmCount;
                            if (vmCnt > 0)
                            {
                                r3Right = anyDegradedVm
                                    ? $"!{vmCnt} VM · {uLoad * 100f:F0}%"
                                    : $"{vmCnt} VM · {uLoad * 100f:F0}%";
                                r3RightCol = anyDegradedVm ? MsrImGuiStyle.StatusErr
                                           : uLoad > 0.85f ? MsrImGuiStyle.StatusWarn
                                           : MsrImGuiStyle.StatusOk;
                            }
                            else
                            {
                                r3Right = "Idle";
                            }
                        }
                        else
                        {
                            r3Right = rackHalted ? "Halted" : "Offline";
                            if (rackHalted) r3RightCol = MsrImGuiStyle.StatusErr;
                        }
                    }
                    else if (unit.Kind == MsrUnitKind.Storage2U)
                    {
                        r3Right = $"{unit.SsdCount}/8 SSD";
                        r3RightCol = unit.SsdCount >= 8 ? accent : MsrImGuiStyle.TextSecondary;
                    }

                    if (!string.IsNullOrEmpty(r3Right))
                    {
                        float r3RightW = ImGui.CalcTextSize(r3Right).x;
                        float r3LeftBudget = Mathf.Max(40f, rowContentW - r3RightW - 10f);
                        dl.AddText(new Vector2(textLeft, y3), MsrImGuiStyle.ToU32(r3LeftCol),
                            MsrImGuiWidgets.TruncateToWidth(r3Left, r3LeftBudget));
                        dl.AddText(new Vector2(textRightEdge - r3RightW, y3), MsrImGuiStyle.ToU32(r3RightCol), r3Right);
                    }
                    else
                    {
                        dl.AddText(new Vector2(textLeft, y3), MsrImGuiStyle.ToU32(r3LeftCol),
                            MsrImGuiWidgets.TruncateToWidth(r3Left, rowContentW));
                    }
                }
                else
                {
                    float y2 = row1Y + lineH + 4f;
                    dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                        MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, titleBudget));
                    string r2Right = !string.IsNullOrEmpty(unit.GroupName)
                        ? $"[{unit.GroupName}]"
                        : $"{unit.PopulatedSlots}/{unit.TotalSlots}";
                    Vector4 r2RightCol = !string.IsNullOrEmpty(unit.GroupName) ? MsrImGuiStyle.AccentOrange : accent;
                    string r2RightFit = MsrImGuiWidgets.TruncateToWidth(r2Right, Mathf.Max(40f, rowContentW * 0.48f));
                    float r2RightW = ImGui.CalcTextSize(r2RightFit).x;
                    float r2LeftBudget = Mathf.Max(40f, rowContentW - r2RightW - 10f);
                    string r2Fit = MsrImGuiWidgets.TruncateToWidth(summary, r2LeftBudget);
                    dl.AddText(new Vector2(textLeft, y2), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), r2Fit);

                    float sumW = ImGui.CalcTextSize(r2Fit).x;
                    bool drewMiniDrivePips = false;
                    if (unit.Kind == MsrUnitKind.Storage2U)
                    {
                        float spareW = r2LeftBudget - sumW - 10f;
                        if (spareW >= 48f)
                        {
                            float mStart = textLeft + sumW + 8f;
                            float mPx = mStart;
                            float mPy = y2 + Mathf.Floor((lineH - 8f) * 0.5f);
                            for (int b = 0; b < MsrStorageServer.DriveBayCount; b++)
                            {
                                MsrSlotSnapshot ss = b < unit.Slots.Count ? unit.Slots[b] : null;
                                Vector2 mMin = new Vector2(mPx, mPy);
                                Vector2 mMax = new Vector2(mPx + 4f, mPy + 8f);
                                MsrHardwareVisuals.DrawSlotPip(dl, mMin, mMax, ss, rackOnline);
                                if (hovered && Cursor.visible && MsrHardwareVisuals.IsMouseInRect(mousePos, mMin, mMax, 1f, 2f))
                                {
                                    hoveredPreviewSlotIdx = b;
                                    dl.AddRect(mMin, mMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                                }
                                mPx += 6f;
                            }
                            hasPreviewRect = true;
                            previewMin = new Vector2(mStart, mPy);
                            previewMax = new Vector2(mPx - 2f, mPy + 8f);
                            drewMiniDrivePips = true;
                        }
                    }

                    if (!drewMiniDrivePips && unit.TotalSlots > 0)
                    {
                        hasPreviewRect = true;
                        previewMin = new Vector2(textLeft, y2);
                        previewMax = new Vector2(textLeft + Mathf.Max(24f, sumW), y2 + lineH);
                    }

                    dl.AddText(new Vector2(textRightEdge - r2RightW, y2), MsrImGuiStyle.ToU32(r2RightCol), r2RightFit);
                }
            }
            else if (unit.Kind == MsrUnitKind.Network1U)
            {
                if (is2Row1U)
                {
                    dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                        MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, titleBudget));

                    float pillTop = row1Y + lineH + 3f;
                    float pillBot = boxMax.y - 4f;
                    float pillH = Mathf.Max(7f, pillBot - pillTop);
                    const float pillGap = 4f;
                    float pillW = Mathf.Max(14f, Mathf.Floor((rowContentW - pillGap * 3f) / 4f));
                    bool drawTags = pillH >= (lineH - 1f);

                    for (int b = 0; b < MsrNetworkChassis.ModuleBayCount; b++)
                    {
                        MsrSlotSnapshot ss = b < unit.Slots.Count ? unit.Slots[b] : null;
                        MsrHardwareVisuals.GetNetworkBayVisual(ss, out Vector4 bayAccent, out Vector4 bayFill, out string tagShort, out string tagCompact);
                        float bx = textLeft + b * (pillW + pillGap);
                        Vector2 bMin = new Vector2(bx, pillTop);
                        Vector2 bMax = new Vector2(bx + pillW, pillTop + pillH);

                        if (ss != null && ss.IsOccupied)
                        {
                            dl.AddRectFilled(bMin, bMax, MsrImGuiStyle.WithAlpha(bayFill, rackOnline ? 0.24f : 0.12f), 2.5f);
                            dl.AddRect(bMin, bMax, MsrImGuiStyle.WithAlpha(bayFill, rackOnline ? 0.85f : 0.45f), 2.5f, 1f);
                            dl.AddRectFilled(bMin + new Vector2(1f, 2f), new Vector2(bMin.x + 3.5f, bMax.y - 2f),
                                MsrImGuiStyle.WithAlpha(bayAccent, rackOnline ? 0.95f : 0.50f), 1f);
                        }
                        else
                        {
                            dl.AddRectFilled(bMin, bMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 2.5f);
                            dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 2.5f, 1f);
                        }

                        if (drawTags)
                        {
                            float tagMaxW = Mathf.Max(10f, pillW - 6f);
                            string label = ImGui.CalcTextSize(tagShort).x <= tagMaxW ? tagShort : tagCompact;
                            string fitted = MsrImGuiWidgets.TruncateToWidth(label, tagMaxW);
                            float fw = ImGui.CalcTextSize(fitted).x;
                            float tx = bMin.x + Mathf.Max(4f, Mathf.Floor((pillW - fw) * 0.5f));
                            float ty = bMin.y + Mathf.Floor((pillH - lineH) * 0.5f);
                            Vector4 txtCol = (ss != null && ss.IsOccupied) ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted;
                            dl.AddText(new Vector2(tx, ty), MsrImGuiStyle.ToU32(txtCol), fitted);
                        }

                        if (hovered && Cursor.visible && MsrHardwareVisuals.IsMouseInRect(mousePos, bMin, bMax, 1.5f, 1.5f))
                        {
                            hoveredPreviewSlotIdx = b;
                            dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 2.5f, 1f);
                        }
                    }

                    hasPreviewRect = true;
                    previewMin = new Vector2(textLeft, pillTop);
                    previewMax = new Vector2(textLeft + 4f * pillW + 3f * pillGap, pillTop + pillH);
                }
                else
                {
                    float pillsRightX = boxMax.x - ledReserve - 4f;
                    const float miniPillW = 16f;
                    const float miniPillH = 10f;
                    const float miniGap = 3f;
                    float miniBlockW = 4f * miniPillW + 3f * miniGap;
                    float nameBudgetWithPills = pillsRightX - miniBlockW - 8f - textLeft;

                    if (nameBudgetWithPills >= 68f)
                    {
                        dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, nameBudgetWithPills));

                        float pillsStartX = pillsRightX - miniBlockW;
                        float px = pillsStartX;
                        float py = boxMin.y + Mathf.Floor((blockH - miniPillH) * 0.5f);
                        for (int b = 0; b < MsrNetworkChassis.ModuleBayCount; b++)
                        {
                            MsrSlotSnapshot ss = b < unit.Slots.Count ? unit.Slots[b] : null;
                            MsrHardwareVisuals.GetNetworkBayVisual(ss, out Vector4 bayAccent, out _, out _, out _);
                            Vector2 mMin = new Vector2(px, py);
                            Vector2 mMax = new Vector2(px + miniPillW, py + miniPillH);
                            MsrHardwareVisuals.DrawSlotPip(dl, mMin, mMax, ss, rackOnline, bayAccent);
                            if (hovered && Cursor.visible && MsrHardwareVisuals.IsMouseInRect(mousePos, mMin, mMax, 1.5f, 2f))
                            {
                                hoveredPreviewSlotIdx = b;
                                dl.AddRect(mMin, mMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                            }
                            px += miniPillW + miniGap;
                        }
                        hasPreviewRect = true;
                        previewMin = new Vector2(pillsStartX, py);
                        previewMax = new Vector2(pillsRightX, py + miniPillH);
                    }
                    else
                    {
                        dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth($"{unit.DisplayName} ({summary})", titleBudget));
                    }
                }
            }
            else
            {
                if (blockH >= 16f && rowContentW >= 40f)
                {
                    float bafTop = boxMin.y + 4f;
                    float bafBot = boxMax.y - 4f;
                    dl.AddRect(new Vector2(boxMin.x + 9f, bafTop), new Vector2(boxMax.x - 6f, bafBot),
                        MsrImGuiStyle.WithAlpha(MsrImGuiStyle.BorderSubtle, 0.35f), 2f, 1f);
                }
                dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                    MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, titleBudget));
            }

            bool previewHovered = hovered && Cursor.visible && hasPreviewRect &&
                                  (hoveredPreviewSlotIdx >= 0 || MsrHardwareVisuals.IsMouseInRect(mousePos, previewMin, previewMax, 3f, 3f));
            if (previewHovered)
                MsrConsoleFormatters.DrawUnitHoverTooltip(unit, hoveredPreviewSlotIdx);

            ImGui.PopID();
            return clicked;
        }

        private static void DrawElevationEmptySlot(int uIndex, float railW, float unitH, float lineH)
        {
            Vector2 pos = ImGui.GetCursorScreenPos();
            float totalW = ImGui.GetContentRegionAvail().x;
            float ty = Mathf.Floor((unitH - lineH) * 0.5f);

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddText(pos + new Vector2(2f, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), MsrConsoleFormatters.FormatUNum(uIndex));

            Vector2 boxMin = pos + new Vector2(railW, 0f);
            Vector2 boxMax = pos + new Vector2(totalW, unitH);
            dl.AddRectFilled(boxMin, boxMax, MsrImGuiStyle.ToU32(new Vector4(0.068f, 0.076f, 0.088f, 0.78f)), 3f);
            dl.AddRect(boxMin, boxMax, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.45f), 3f, 1f);
            dl.AddText(boxMin + new Vector2(12f, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), "— empty 1U —");

            ImGui.Dummy(new Vector2(totalW, unitH));
        }
    }
}
