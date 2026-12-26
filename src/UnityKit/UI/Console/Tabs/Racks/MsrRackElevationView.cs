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

                    float blockH = unit.SpanU >= 2
                        ? (unitH * unit.SpanU + slotGap * (unit.SpanU - 1))
                        : unitH;

                    if (unit.Kind == MsrUnitKind.BladeChassis4U)
                    {
                        DrawElevationBladeEnclosureBlock(ctx, selRack, unit, ref selUnit, railW, blockH, lineH);
                        continue;
                    }

                    bool isSel = selUnit != null && selUnit.ReferenceId == unit.ReferenceId;
                    MsrNetworkSnapshot hwSnap = ctx.GetActiveHardwareSnapshot() ?? ctx.Snapshot;
                    if (DrawElevationUnitBlock(hwSnap, selRack, unit, railW, blockH, lineH, isSel))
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
            if (MsrPaintColors.IsCustomPainted(unit.PaintColorIndex))
                MsrPaintColors.DrawTopPaintRail(dl, boxMin, boxMax, unit.PaintColorIndex, insetLeft: 9f, insetRight: 8f, height: 2.5f);

            bool is2U = unit.SpanU >= 2;
            bool isTall2U = is2U && blockH >= (lineH * 3.25f + 26f);
            bool is2Row1U = !is2U && (unit.IsNetworkUnit || unit.Kind == MsrUnitKind.Compute1U) && blockH >= (lineH * 2.10f + 12f);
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
                            if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, pMin, pMax, 1f, 2f))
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
                            if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, pMin, pMax, 1f, 2f))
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
                            if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, pMin, pMax, 1f, 2f))
                            {
                                hoveredPreviewSlotIdx = idx;
                                dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                            }
                            px += gpuW + (g < 3 ? pipGap : 0f);
                        }

                        float midRightBudget = textRightEdge - (px + 8f);
                        if (midRightBudget >= 36f)
                        {
                            string midRight = unit.Specs.GpuCores > 0
                                ? $"{unit.Specs.CpuCores}c · {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)} · {unit.Specs.GpuCores}p"
                                : $"{unit.Specs.CpuCores}c · {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)}";
                            string midFit = MsrImGuiWidgets.TruncateToWidth(midRight, midRightBudget);
                            float midFitW = ImGui.CalcTextSize(midFit).x;
                            float midTxtY = Mathf.Floor(midTop + (midAvailH - lineH) * 0.5f);
                            dl.AddText(new Vector2(textRightEdge - midFitW, midTxtY),
                                MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), midFit);
                        }
                    }
                    else if (unit.Kind == MsrUnitKind.CoreSwitch2U)
                    {
                        int bayCount = Mathf.Max(1, unit.TotalSlots > 0 ? unit.TotalSlots : 4);
                        float pillGap = 4f;
                        float pillW = Mathf.Clamp(Mathf.Floor((rowContentW * 0.56f - pillGap * (bayCount - 1)) / bayCount), 18f, 52f);
                        float pillH = Mathf.Clamp(midAvailH, 10f, 16f);
                        float pillY = Mathf.Floor(midTop + (midAvailH - pillH) * 0.5f);

                        float px = textLeft;
                        for (int b = 0; b < bayCount; b++)
                        {
                            MsrSlotSnapshot ss = b < unit.Slots.Count ? unit.Slots[b] : null;
                            MsrHardwareVisuals.GetNetworkBayVisual(ss, out Vector4 bayAccent, out Vector4 bayFill, out string tagShort, out string tagCompact);
                            Vector2 bMin = new Vector2(px, pillY);
                            Vector2 bMax = new Vector2(px + pillW, pillY + pillH);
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
                            if (pillH >= lineH - 2f)
                            {
                                string lbl = ImGui.CalcTextSize(tagShort).x <= pillW - 6f ? tagShort : tagCompact;
                                string fit = MsrImGuiWidgets.TruncateToWidth(lbl, Mathf.Max(8f, pillW - 6f));
                                float fw = ImGui.CalcTextSize(fit).x;
                                dl.AddText(new Vector2(bMin.x + Mathf.Max(4f, Mathf.Floor((pillW - fw) * 0.5f)),
                                    bMin.y + Mathf.Floor((pillH - lineH) * 0.5f)),
                                    MsrImGuiStyle.ToU32(ss != null && ss.IsOccupied ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted), fit);
                            }
                            if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, bMin, bMax, 1.5f, 1.5f))
                            {
                                hoveredPreviewSlotIdx = b;
                                dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 2.5f, 1f);
                            }
                            px += pillW + (b < bayCount - 1 ? pillGap : 0f);
                        }

                        float coreMidBudget = textRightEdge - (px + 8f);
                        if (coreMidBudget >= 36f)
                        {
                            string coreMid = unit.Specs.CoreTrunkPorts > 0
                                ? $"{unit.Specs.CoreTrunkPorts} Trunks · {unit.Specs.CoreBackplaneGbps:F0}G"
                                : "Empty Bays";
                            string coreFit = MsrImGuiWidgets.TruncateToWidth(coreMid, coreMidBudget);
                            float coreFitW = ImGui.CalcTextSize(coreFit).x;
                            float midTxtY = Mathf.Floor(midTop + (midAvailH - lineH) * 0.5f);
                            dl.AddText(new Vector2(textRightEdge - coreFitW, midTxtY),
                                MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), coreFit);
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
                                bool isEvicted = ss.BayRole == MsrBayRole.EvictedFailed;
                                bool isSpare = ss.BayRole == MsrBayRole.HotSpare;
                                bool isUnassigned = ss.BayRole == MsrBayRole.Unassigned;
                                bool isRebuilding = ss.BayRole == MsrBayRole.Rebuilding;
                                Vector4 driveLed = (isEvicted || (ss.InstalledKind == MsrComponentKind.Drive && ss.SmartHealthPct == 0))
                                                 ? (rackOnline ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOff)
                                                 : isRebuilding
                                                     ? (rackOnline ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusOff)
                                                     : (isSpare || isUnassigned)
                                                         ? MsrImGuiStyle.StatusOff
                                                         : (ss.InstalledKind == MsrComponentKind.Drive && ss.SmartHealthPct < 15)
                                                             ? (rackOnline ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOff)
                                                             : busyLit ? MsrImGuiStyle.AccentCyan
                                                             : rackOnline ? MsrImGuiStyle.StatusOk
                                                             : MsrImGuiStyle.StatusOff;
                                dl.AddCircleFilled(new Vector2((bMin.x + bMax.x) * 0.5f, bMax.y - 3f), 1.3f,
                                    MsrImGuiStyle.ToU32(driveLed), 8);
                            }
                            if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, bMin, bMax, 1.5f, 2f))
                            {
                                hoveredPreviewSlotIdx = b;
                                dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                            }
                            px += bayW + (b < MsrStorageServer.DriveBayCount - 1 ? bayGap : 0f);
                        }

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
                    string r3Left = unit.Kind == MsrUnitKind.CoreSwitch2U
                        ? "Core Spine Fabric"
                        : (!string.IsNullOrEmpty(unit.GroupName)
                            ? (unitDedicated ? $"DED · {unit.GroupName}" : unit.GroupName)
                            : "Unassigned");
                    // Cluster names are plain secondary text (orange is reserved for "selected")
                    Vector4 r3LeftCol = unit.Kind == MsrUnitKind.CoreSwitch2U ? MsrImGuiStyle.UnitNetwork
                                      : unitDedicated ? MsrImGuiStyle.GetTierVec(4)
                                      : !string.IsNullOrEmpty(unit.GroupName) ? MsrImGuiStyle.TextSecondary
                                      : MsrImGuiStyle.TextMuted;

                    string r3Right = string.Empty;
                    Vector4 r3RightCol = MsrImGuiStyle.TextMuted;
                    if (unit.Kind == MsrUnitKind.CoreSwitch2U)
                    {
                        r3Right = !rackOnline ? (rackHalted ? "Halted" : "Offline")
                                : unit.PopulatedSlots == 0 ? "NO MODULES"
                                : $"{unit.PopulatedSlots}/{unit.TotalSlots} MOD";
                        r3RightCol = !rackOnline ? (rackHalted ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextMuted)
                                   : unit.PopulatedSlots == 0 ? MsrImGuiStyle.StatusWarn
                                   : MsrImGuiStyle.StatusOk;
                    }
                    else if (unit.Kind == MsrUnitKind.Compute2U)
                    {
                        if (unit.IsDraining)
                        {
                            r3Right = $"DRAINING {unit.MaintenanceDrainProgress01 * 100f:F0}%";
                            r3RightCol = MsrImGuiStyle.AccentCyan;
                        }
                        else if (unit.IsInMaintenance)
                        {
                            r3Right = "MAINT (SAFE)";
                            r3RightCol = MsrImGuiStyle.StatusWarn;
                        }
                        else if (rackOnline)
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
                        if (unit.IsDraining)
                        {
                            r3Right = $"DRAINING {unit.MaintenanceDrainProgress01 * 100f:F0}%";
                            r3RightCol = MsrImGuiStyle.AccentCyan;
                        }
                        else if (unit.IsInMaintenance)
                        {
                            r3Right = "MAINT (SAFE)";
                            r3RightCol = MsrImGuiStyle.StatusWarn;
                        }
                        else if (unit.ArrayHealth == MsrArrayHealth.Offline)
                        {
                            r3Right = "VDEV FAULTED";
                            r3RightCol = MsrImGuiStyle.StatusErr;
                        }
                        else if (unit.ArrayHealth == MsrArrayHealth.Rebuilding || unit.ArrayRebuildingBayIndex >= 0)
                        {
                            r3Right = unit.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex
                                ? $"INIT {unit.ArrayRebuildProgress01 * 100f:F0}%"
                                : $"RESLV {unit.ArrayRebuildProgress01 * 100f:F0}%";
                            r3RightCol = MsrImGuiStyle.AccentCyan;
                        }
                        else if (unit.ArrayHealth == MsrArrayHealth.Degraded)
                        {
                            r3Right = "DEGRADED";
                            r3RightCol = MsrImGuiStyle.StatusWarn;
                        }
                        else if (unit.FailedDriveCount > 0 || unit.WarnDriveCount > 0)
                        {
                            string full = MsrConsoleFormatters.FormatStorageSsdStatus(unit);
                            r3Right = ImGui.CalcTextSize(full).x <= rowContentW * 0.55f
                                ? full
                                : (unit.FailedDriveCount > 0 && unit.WarnDriveCount > 0)
                                    ? $"{unit.HealthySsdCount} OK · {unit.FailedDriveCount}F {unit.WarnDriveCount}W"
                                    : (unit.FailedDriveCount > 0
                                        ? $"{unit.HealthySsdCount}/8 OK · {unit.FailedDriveCount}F"
                                        : $"{unit.HealthySsdCount}/8 OK · {unit.WarnDriveCount}W");
                            r3RightCol = unit.FailedDriveCount > 0 ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
                        }
                        else
                        {
                            r3Right = $"{unit.SsdCount}/8 SSD";
                            r3RightCol = unit.SsdCount >= 8 ? accent : MsrImGuiStyle.TextSecondary;
                        }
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
                    string r2Right;
                    Vector4 r2RightCol;
                    if ((unit.Kind == MsrUnitKind.Compute2U || unit.Kind == MsrUnitKind.Storage2U) && unit.IsDraining)
                    {
                        r2Right = $"DRAIN {unit.MaintenanceDrainProgress01 * 100f:F0}%";
                        r2RightCol = MsrImGuiStyle.AccentCyan;
                    }
                    else if ((unit.Kind == MsrUnitKind.Compute2U || unit.Kind == MsrUnitKind.Storage2U) && unit.IsInMaintenance)
                    {
                        r2Right = "MAINT";
                        r2RightCol = MsrImGuiStyle.StatusWarn;
                    }
                    else
                    {
                        r2Right = !string.IsNullOrEmpty(unit.GroupName)
                            ? unit.GroupName
                            : $"{unit.PopulatedSlots}/{unit.TotalSlots}";
                        r2RightCol = !string.IsNullOrEmpty(unit.GroupName) ? MsrImGuiStyle.TextSecondary : accent;
                    }
                    string r2RightFit = MsrImGuiWidgets.TruncateToWidth(r2Right, Mathf.Max(40f, rowContentW * 0.48f));
                    float r2RightW = ImGui.CalcTextSize(r2RightFit).x;
                    float r2LeftBudget = Mathf.Max(40f, rowContentW - r2RightW - 10f);
                    string r2Fit = MsrImGuiWidgets.TruncateToWidth(summary, r2LeftBudget);
                    dl.AddText(new Vector2(textLeft, y2), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), r2Fit);

                    float sumW = ImGui.CalcTextSize(r2Fit).x;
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
                                if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, mMin, mMax, 1f, 2f))
                                {
                                    hoveredPreviewSlotIdx = b;
                                    dl.AddRect(mMin, mMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                                }
                                mPx += 6f;
                            }
                        }
                    }

                    dl.AddText(new Vector2(textRightEdge - r2RightW, y2), MsrImGuiStyle.ToU32(r2RightCol), r2RightFit);
                }
            }
            else if (unit.Kind == MsrUnitKind.Compute1U)
            {
                MsrHostVmStats hostStats = rackOnline
                    ? MsrConsoleFormatters.GetHostVmStats(unit.ReferenceId)
                    : default;
                float uLoad = hostStats.UnitLoad;
                bool anyDegradedVm = hostStats.AnyDegradedVm;

                // Bottom live load bar (matches 2U Compute Servers!)
                float barLeft = boxMin.x + 8f;
                float barRight = boxMax.x - 8f;
                float barW = barRight - barLeft;
                if (barW >= 24f)
                {
                    float barY1 = boxMax.y - 4.0f;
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

                if (is2Row1U)
                {
                    dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                        MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, titleBudget));

                    float row2Y = row1Y + lineH + 2f;
                    float pipH = Mathf.Clamp(boxMax.y - 6f - row2Y, 7f, 11f);
                    float pipY = Mathf.Floor(row2Y + (lineH - pipH) * 0.5f);
                    float px = textLeft;

                    // 1 CPU pip + separator + 4 RAM pips
                    MsrSlotSnapshot cpuS = unit.Slots.Count > 0 ? unit.Slots[0] : null;
                    Vector2 cMin = new Vector2(px, pipY);
                    Vector2 cMax = new Vector2(px + 9f, pipY + pipH);
                    MsrHardwareVisuals.DrawSlotPip(dl, cMin, cMax, cpuS, rackOnline);
                    if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, cMin, cMax, 1.5f, 2f))
                    {
                        hoveredPreviewSlotIdx = 0;
                        dl.AddRect(cMin, cMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                    }
                    px += 12f;
                    dl.AddLine(new Vector2(px, pipY + 1f), new Vector2(px, pipY + pipH - 1f),
                        MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.75f), 1f);
                    px += 3f;

                    for (int r = 0; r < 4; r++)
                    {
                        int idx = MsrComputeServer1U.Slot1URamFirst + r;
                        MsrSlotSnapshot rs = idx < unit.Slots.Count ? unit.Slots[idx] : null;
                        Vector2 rMin = new Vector2(px, pipY);
                        Vector2 rMax = new Vector2(px + 5f, pipY + pipH);
                        MsrHardwareVisuals.DrawSlotPip(dl, rMin, rMax, rs, rackOnline);
                        if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, rMin, rMax, 1f, 2f))
                        {
                            hoveredPreviewSlotIdx = idx;
                            dl.AddRect(rMin, rMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                        }
                        px += 7f;
                    }

                    string r2Right = unit.IsDraining ? $"DRAIN {unit.MaintenanceDrainProgress01 * 100f:F0}%"
                                   : unit.IsInMaintenance ? "MAINT"
                                   : rackOnline
                                       ? (hostStats.VmCount > 0
                                           ? (anyDegradedVm ? $"!{hostStats.VmCount} VM · {uLoad * 100f:F0}%" : $"{hostStats.VmCount} VM · {uLoad * 100f:F0}%")
                                           : "Idle")
                                       : (rackHalted ? "Halted" : "Offline");
                    Vector4 r2RightCol = unit.IsDraining ? MsrImGuiStyle.AccentCyan
                                       : unit.IsInMaintenance ? MsrImGuiStyle.StatusWarn
                                       : !rackOnline ? (rackHalted ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextMuted)
                                       : hostStats.VmCount == 0 ? MsrImGuiStyle.TextMuted
                                       : anyDegradedVm ? MsrImGuiStyle.StatusErr
                                       : uLoad > 0.85f ? MsrImGuiStyle.StatusWarn
                                       : MsrImGuiStyle.StatusOk;

                    float r2RightW = ImGui.CalcTextSize(r2Right).x;
                    float grpLeftX = px + 6f;
                    float grpBudget = textRightEdge - r2RightW - 8f - grpLeftX;
                    if (grpBudget >= 32f)
                    {
                        string grpTxt = !string.IsNullOrEmpty(unit.GroupName) ? unit.GroupName : "Unassigned";
                        Vector4 grpCol = !string.IsNullOrEmpty(unit.GroupName) ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted;
                        dl.AddText(new Vector2(grpLeftX, row2Y), MsrImGuiStyle.ToU32(grpCol),
                            MsrImGuiWidgets.TruncateToWidth(grpTxt, grpBudget));
                    }
                    dl.AddText(new Vector2(textRightEdge - r2RightW, row2Y), MsrImGuiStyle.ToU32(r2RightCol), r2Right);
                }
                else
                {
                    // Compact single-row 1U Compute: Name + inline 1C|4R slot pips + status LEDs
                    float pipsRightX = boxMax.x - ledReserve - 4f;
                    const float miniBlockW = 42f;
                    float nameBudgetWithPips = pipsRightX - miniBlockW - 8f - textLeft;
                    if (nameBudgetWithPips >= 64f)
                    {
                        string c1uLbl = unit.IsDraining ? $"[DRAIN] {unit.DisplayName}"
                                      : unit.IsInMaintenance ? $"[MAINT] {unit.DisplayName}"
                                      : unit.DisplayName;
                        Vector4 c1uCol = unit.IsDraining ? MsrImGuiStyle.AccentCyan
                                       : unit.IsInMaintenance ? MsrImGuiStyle.StatusWarn
                                       : MsrImGuiStyle.TextPrimary;
                        dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(c1uCol),
                            MsrImGuiWidgets.TruncateToWidth(c1uLbl, nameBudgetWithPips));

                        float px = pipsRightX - miniBlockW;
                        float py = boxMin.y + Mathf.Floor((blockH - 10f) * 0.5f);
                        MsrSlotSnapshot cpuS = unit.Slots.Count > 0 ? unit.Slots[0] : null;
                        Vector2 cMin = new Vector2(px, py);
                        Vector2 cMax = new Vector2(px + 9f, py + 10f);
                        MsrHardwareVisuals.DrawSlotPip(dl, cMin, cMax, cpuS, rackOnline);
                        if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, cMin, cMax, 1.5f, 2f))
                        {
                            hoveredPreviewSlotIdx = 0;
                            dl.AddRect(cMin, cMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                        }
                        px += 13f;
                        for (int r = 0; r < 4; r++)
                        {
                            int idx = MsrComputeServer1U.Slot1URamFirst + r;
                            MsrSlotSnapshot rs = idx < unit.Slots.Count ? unit.Slots[idx] : null;
                            Vector2 rMin = new Vector2(px, py);
                            Vector2 rMax = new Vector2(px + 5f, py + 10f);
                            MsrHardwareVisuals.DrawSlotPip(dl, rMin, rMax, rs, rackOnline);
                            if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, rMin, rMax, 1f, 2f))
                            {
                                hoveredPreviewSlotIdx = idx;
                                dl.AddRect(rMin, rMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                            }
                            px += 7f;
                        }
                    }
                    else
                    {
                        dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth($"{unit.DisplayName} ({summary})", titleBudget));
                    }
                }
            }
            else if (unit.IsNetworkUnit)
            {
                int netBayCount = Mathf.Max(1, unit.TotalSlots > 0 ? unit.TotalSlots : (unit.Slots.Count > 0 ? unit.Slots.Count : MsrNetworkChassis.ModuleBayCount));
                if (is2Row1U)
                {
                    dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                        MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, titleBudget));

                    float pillTop = row1Y + lineH + 3f;
                    float pillBot = boxMax.y - 4f;
                    float pillH = Mathf.Max(7f, pillBot - pillTop);
                    const float pillGap = 4f;
                    float pillW = Mathf.Max(14f, Mathf.Floor((rowContentW - pillGap * (netBayCount - 1)) / netBayCount));
                    bool drawTags = pillH >= (lineH - 1f);

                    for (int b = 0; b < netBayCount; b++)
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

                        if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, bMin, bMax, 1.5f, 1.5f))
                        {
                            hoveredPreviewSlotIdx = b;
                            dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 2.5f, 1f);
                        }
                    }
                }
                else
                {
                    float pillsRightX = boxMax.x - ledReserve - 4f;
                    const float miniPillW = 16f;
                    const float miniPillH = 10f;
                    const float miniGap = 3f;
                    float miniBlockW = netBayCount * miniPillW + Mathf.Max(0, netBayCount - 1) * miniGap;
                    float nameBudgetWithPills = pillsRightX - miniBlockW - 8f - textLeft;

                    if (nameBudgetWithPills >= 68f)
                    {
                        dl.AddText(new Vector2(textLeft, row1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, nameBudgetWithPills));

                        float pillsStartX = pillsRightX - miniBlockW;
                        float px = pillsStartX;
                        float py = boxMin.y + Mathf.Floor((blockH - miniPillH) * 0.5f);
                        for (int b = 0; b < netBayCount; b++)
                        {
                            MsrSlotSnapshot ss = b < unit.Slots.Count ? unit.Slots[b] : null;
                            MsrHardwareVisuals.GetNetworkBayVisual(ss, out Vector4 bayAccent, out _, out _, out _);
                            Vector2 mMin = new Vector2(px, py);
                            Vector2 mMax = new Vector2(px + miniPillW, py + miniPillH);
                            MsrHardwareVisuals.DrawSlotPip(dl, mMin, mMax, ss, rackOnline, bayAccent);
                            if (hovered && MsrUiRuntime.CursorVisible && MsrHardwareVisuals.IsMouseInRect(mousePos, mMin, mMax, 1.5f, 2f))
                            {
                                hoveredPreviewSlotIdx = b;
                                dl.AddRect(mMin, mMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 1.5f, 1f);
                            }
                            px += miniPillW + miniGap;
                        }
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

            if (hoveredPreviewSlotIdx >= 0 && hoveredPreviewSlotIdx < unit.Slots.Count)
                MsrHardwareVisuals.SetHardwareSlotHint(unit.Slots[hoveredPreviewSlotIdx], unit.Kind);
            else if (hovered && MsrPaintColors.IsCustomPainted(unit.PaintColorIndex))
                MsrImGuiWidgets.SetHoverHint($"{unit.DisplayName} · Paint: {MsrPaintColors.GetDisplayName(unit.PaintColorIndex)}", MsrHintTone.Info, "PAINT");

            ImGui.PopID();
            return clicked;
        }

        private static void DrawElevationBladeEnclosureBlock(
            MsrConsoleContext ctx,
            MsrRackSnapshot parentRack,
            MsrUnitSnapshot enclosure,
            ref MsrUnitSnapshot selUnit,
            float railW,
            float blockH,
            float lineH)
        {
            ImGui.PushID((int)(enclosure.ReferenceId & 0x7FFFFFFF));
            Vector2 pos = ImGui.GetCursorScreenPos();
            float totalW = ImGui.GetContentRegionAvail().x;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            bool encSelected = selUnit != null && selUnit.ReferenceId == enclosure.ReferenceId;
            bool childBladeSelected = selUnit != null && selUnit.ParentEnclosure == enclosure;

            MsrHardwareVisuals.ComputeUnitLedStates(
                parentRack, enclosure,
                out bool rackOnline, out bool rackHalted, out bool encLocated,
                out bool blinkOn, out bool pwrLit, out bool busyLit, out bool warnLit);

            // Left U-rail labels spanning top U to bottom U (e.g. U04 .. U01)
            Vector4 railCol = (encSelected || childBladeSelected) ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted;
            uint railU32 = MsrImGuiStyle.ToU32(railCol);
            dl.AddText(pos + new Vector2(2f, 4f), railU32, MsrConsoleFormatters.FormatUNum(enclosure.BottomU + enclosure.SpanU - 1));
            dl.AddText(pos + new Vector2(2f, blockH - lineH - 4f), railU32, MsrConsoleFormatters.FormatUNum(enclosure.BottomU));

            Vector2 boxMin = pos + new Vector2(railW, 0f);
            Vector2 boxMax = pos + new Vector2(totalW, blockH);
            float boxW = Mathf.Max(80f, boxMax.x - boxMin.x);

            // Outer 4U enclosure frame
            Vector4 frameBg = encSelected ? MsrImGuiStyle.CardSelectedBg : MsrImGuiStyle.CardBg;
            Vector4 frameBorder = (encLocated && blinkOn) ? MsrImGuiStyle.AccentCyan
                                : encSelected ? MsrImGuiStyle.AccentOrange
                                : childBladeSelected ? MsrImGuiStyle.UnitCompute
                                : MsrImGuiStyle.Border;
            float borderThick = (encLocated && blinkOn) ? 2.0f : (encSelected ? 1.8f : 1f);
            dl.AddRectFilled(boxMin, boxMax, MsrImGuiStyle.ToU32(frameBg), 4f);
            dl.AddRect(boxMin, boxMax, MsrImGuiStyle.ToU32(frameBorder), 4f, borderThick);
            dl.AddRectFilled(boxMin + new Vector2(1f, 3f), new Vector2(boxMin.x + 5f, boxMax.y - 3f),
                MsrImGuiStyle.ToU32(MsrImGuiStyle.UnitCompute), 2f);
            if (MsrPaintColors.IsCustomPainted(enclosure.PaintColorIndex))
                MsrPaintColors.DrawTopPaintRail(dl, boxMin, boxMax, enclosure.PaintColorIndex, insetLeft: 8f, insetRight: 8f, height: 2.5f);

            // Compact clickable header strip selecting the 4U Enclosure itself
            float hdrH = Mathf.Ceil(lineH + 6f);
            ImGui.SetCursorScreenPos(boxMin);
            bool hdrClicked = ImGui.InvisibleButton("##EncHdrBtn", new Vector2(boxW, hdrH));
            bool hdrHovered = ImGui.IsItemHovered();
            if (hdrClicked)
            {
                ctx.SelectedUnitId = enclosure.ReferenceId;
                selUnit = enclosure;
            }
            if (hdrHovered)
                dl.AddRectFilled(boxMin + new Vector2(5f, 1f), new Vector2(boxMax.x - 1f, boxMin.y + hdrH),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.CardHoverBg, 0.65f), 2f);

            const float capH = 12f;
            float capX = boxMax.x - 42f;
            float capY = boxMin.y + Mathf.Floor((hdrH - capH) * 0.5f);
            MsrHardwareVisuals.DrawUnitStatusLedCapsule(dl, new Vector2(capX, capY), pwrLit, busyLit, warnLit, rackHalted);

            // Pre-collect live VM counts across seated blades so both the enclosure header & tiles display live totals
            int encVmTotal = 0;
            bool encAnyDegraded = false;
            if (rackOnline && enclosure.Blades != null)
            {
                for (int i = 0; i < enclosure.Blades.Length; i++)
                {
                    MsrUnitSnapshot bSnap = enclosure.Blades[i];
                    if (bSnap == null) continue;
                    MsrHostVmStats bStats = MsrConsoleFormatters.GetHostVmStats(bSnap.ReferenceId);
                    encVmTotal += bStats.VmCount;
                    if (bStats.AnyDegradedVm) encAnyDegraded = true;
                }
            }

            string encVmTag = (rackOnline && encVmTotal > 0)
                ? (encAnyDegraded ? $"!{encVmTotal} VM" : $"{encVmTotal} VM")
                : string.Empty;
            float encVmTagW = string.IsNullOrEmpty(encVmTag) ? 0f : (ImGui.CalcTextSize(encVmTag).x + 8f);
            if (!string.IsNullOrEmpty(encVmTag))
            {
                Vector4 encVmCol = encAnyDegraded ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk;
                dl.AddText(new Vector2(capX - encVmTagW, boxMin.y + 3f), MsrImGuiStyle.ToU32(encVmCol), encVmTag);
            }

            string hdrText = $"{enclosure.DisplayName} ({enclosure.SeatedBladeCount}/8)";
            float hdrBudget = Mathf.Max(40f, boxW - 58f - encVmTagW);
            dl.AddText(new Vector2(boxMin.x + 10f, boxMin.y + 3f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                MsrImGuiWidgets.TruncateToWidth(hdrText, hdrBudget));

            // 2 cols x 4 rows clickable horizontal blade bay tiles (B1..B8)
            const float padL = 9f;
            const float padR = 6f;
            const float padB = 5f;
            const float gapX = 4f;
            const float gapY = 3f;
            float gridTop = boxMin.y + hdrH + 2f;
            float gridAvailW = Mathf.Max(60f, boxW - padL - padR);
            float gridAvailH = Mathf.Max(40f, (boxMax.y - padB) - gridTop);
            float tileW = Mathf.Max(26f, Mathf.Floor((gridAvailW - gapX) * 0.5f));
            float tileH = Mathf.Max(12f, Mathf.Floor((gridAvailH - gapY * 3f) / 4f));
            bool twoRowTile = tileH >= (lineH * 2f + 10f);

            for (int b = 0; b < RackSpecs.BladeBayCount; b++)
            {
                int col = b & 1;
                int row = b >> 1;
                MsrUnitSnapshot blade = (enclosure.Blades != null && b < enclosure.Blades.Length) ? enclosure.Blades[b] : null;
                Vector2 tMin = new Vector2(boxMin.x + padL + col * (tileW + gapX), gridTop + row * (tileH + gapY));
                Vector2 tMax = tMin + new Vector2(tileW, tileH);

                ImGui.SetCursorScreenPos(tMin);
                ImGui.PushID(b);
                bool tClicked = ImGui.InvisibleButton("##BayTile", new Vector2(tileW, tileH));
                bool tHovered = ImGui.IsItemHovered();
                ImGui.PopID();

                if (blade != null)
                {
                    if (tClicked)
                    {
                        ctx.SelectedUnitId = blade.ReferenceId;
                        selUnit = blade;
                    }

                    bool bSel = selUnit != null && selUnit.ReferenceId == blade.ReferenceId;
                    bool bLoc = MsrLocateBeacon.IsTargetUnit(blade.ReferenceId) && MsrLocateBeacon.IsBlinkPhaseOn;
                    Vector4 bCol = MsrImGuiStyle.GetBladeKindVec(blade.BladeKind);
                    MsrHostVmStats hs = rackOnline ? MsrConsoleFormatters.GetHostVmStats(blade.ReferenceId) : default;

                    Vector4 tBg = bSel ? MsrImGuiStyle.CardSelectedBg
                                : tHovered ? MsrImGuiStyle.CardHoverBg
                                : MsrImGuiStyle.ChildBg;
                    Vector4 tBorder = bLoc ? MsrImGuiStyle.AccentCyan
                                    : bSel ? MsrImGuiStyle.AccentOrange
                                    : tHovered ? bCol
                                    : MsrImGuiStyle.Border;
                    dl.AddRectFilled(tMin, tMax, MsrImGuiStyle.ToU32(tBg), 2.5f);
                    dl.AddRect(tMin, tMax, MsrImGuiStyle.ToU32(tBorder), 2.5f, (bSel || bLoc) ? 1.5f : 1f);
                    dl.AddRectFilled(tMin + new Vector2(1f, 2f), new Vector2(tMin.x + 4f, tMax.y - 2f), MsrImGuiStyle.ToU32(bCol), 1f);
                    if (MsrPaintColors.IsCustomPainted(blade.PaintColorIndex))
                        MsrPaintColors.DrawTopPaintRail(dl, tMin, tMax, blade.PaintColorIndex, insetLeft: 6f, insetRight: 6f, height: 2f);

                    // Live blade LED dot on right edge
                    byte bFlags = MsrHypervisorEngine.GetUnitLedFlags(blade.ReferenceId);
                    bool bMaint = (bFlags & MsrHypervisorEngine.LedFlagMaint) != 0 || blade.IsDraining || blade.IsInMaintenance;
                    bool bBusy = !bMaint && (bFlags & MsrHypervisorEngine.LedFlagBusy) != 0;
                    bool bWarn = bMaint || (bFlags & MsrHypervisorEngine.LedFlagWarn) != 0 || hs.AnyDegradedVm;
                    Vector4 dotCol = bMaint ? MsrImGuiStyle.StatusWarn
                                   : !rackOnline || rackHalted ? MsrImGuiStyle.StatusOff
                                   : bWarn ? MsrImGuiStyle.StatusWarn
                                   : bBusy ? MsrImGuiStyle.AccentCyan
                                   : MsrImGuiStyle.StatusOk;

                    string tag = MsrConsoleFormatters.FormatBladeTypeCode(blade.BladeKind);
                    string lbl = tileW >= 96f ? $"{tag} {blade.DisplayName}" : $"B{b + 1} {tag}";

                    Vector4 vmCol = blade.IsDraining ? MsrImGuiStyle.AccentCyan
                                  : blade.IsInMaintenance ? MsrImGuiStyle.StatusWarn
                                  : !rackOnline ? (rackHalted ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextMuted)
                                  : hs.VmCount == 0 ? MsrImGuiStyle.TextMuted
                                  : hs.AnyDegradedVm ? MsrImGuiStyle.StatusErr
                                  : hs.UnitLoad > 0.85f ? MsrImGuiStyle.StatusWarn
                                  : MsrImGuiStyle.StatusOk;

                    if (twoRowTile)
                    {
                        float r1Y = tMin.y + 3f;
                        float r2Y = tMax.y - lineH - 4f;
                        dl.AddCircleFilled(new Vector2(tMax.x - 6f, r1Y + lineH * 0.5f), 2.3f, MsrImGuiStyle.ToU32(dotCol), 8);
                        dl.AddText(new Vector2(tMin.x + 7f, r1Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth(lbl, Mathf.Max(14f, tileW - 18f)));

                        string vmTxt = blade.IsDraining ? $"DRAIN {blade.MaintenanceDrainProgress01 * 100f:F0}%"
                                     : blade.IsInMaintenance ? "MAINT"
                                     : !rackOnline ? (rackHalted ? "Halted" : "Offline")
                                     : hs.VmCount > 0 ? (hs.AnyDegradedVm ? $"!{hs.VmCount} VM · {hs.UnitLoad * 100f:F0}%" : $"{hs.VmCount} VM · {hs.UnitLoad * 100f:F0}%")
                                     : "0 VM";
                        float vmW = ImGui.CalcTextSize(vmTxt).x;
                        if (vmW > tileW - 16f && hs.VmCount > 0 && !blade.IsDraining && !blade.IsInMaintenance)
                        {
                            vmTxt = hs.AnyDegradedVm ? $"!{hs.VmCount} VM" : $"{hs.VmCount} VM";
                            vmW = ImGui.CalcTextSize(vmTxt).x;
                        }
                        float r2RightEdge = tMax.x - 6f;
                        dl.AddText(new Vector2(r2RightEdge - vmW, r2Y), MsrImGuiStyle.ToU32(vmCol), vmTxt);

                        float grpBudget = (r2RightEdge - vmW - 6f) - (tMin.x + 7f);
                        if (grpBudget >= 28f)
                        {
                            string grpTxt = !string.IsNullOrEmpty(blade.GroupName) ? blade.GroupName : $"B{b + 1}";
                            Vector4 grpCol = !string.IsNullOrEmpty(blade.GroupName) ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted;
                            dl.AddText(new Vector2(tMin.x + 7f, r2Y), MsrImGuiStyle.ToU32(grpCol),
                                MsrImGuiWidgets.TruncateToWidth(grpTxt, grpBudget));
                        }
                    }
                    else
                    {
                        float ty = tMin.y + Mathf.Floor((tileH - lineH) * 0.5f);
                        dl.AddCircleFilled(new Vector2(tMax.x - 6f, tMin.y + tileH * 0.5f), 2.3f, MsrImGuiStyle.ToU32(dotCol), 8);

                        string vmTxt = blade.IsDraining ? "DRAIN"
                                     : blade.IsInMaintenance ? "MAINT"
                                     : !rackOnline ? (rackHalted ? "Halt" : "Off")
                                     : hs.VmCount > 0 ? (hs.AnyDegradedVm ? $"!{hs.VmCount} VM" : $"{hs.VmCount} VM")
                                     : "0 VM";
                        float vmW = ImGui.CalcTextSize(vmTxt).x;
                        float vmRightX = tMax.x - 13f;
                        float leftBudget = (vmRightX - vmW - 6f) - (tMin.x + 7f);

                        if (leftBudget >= 30f)
                        {
                            dl.AddText(new Vector2(tMin.x + 7f, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                                MsrImGuiWidgets.TruncateToWidth(lbl, leftBudget));
                            dl.AddText(new Vector2(vmRightX - vmW, ty), MsrImGuiStyle.ToU32(vmCol), vmTxt);
                        }
                        else
                        {
                            dl.AddText(new Vector2(tMin.x + 7f, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                                MsrImGuiWidgets.TruncateToWidth(lbl, Mathf.Max(14f, tileW - 18f)));
                        }
                    }

                    // Slim live load bar along bottom of blade tile
                    if (rackOnline && (hs.UnitLoad > 0.01f || hs.AnyDegradedVm) && tileH >= 14f)
                    {
                        float barFrac = Mathf.Clamp01(hs.AnyDegradedVm ? Mathf.Max(hs.UnitLoad, 0.25f) : hs.UnitLoad);
                        float barW = Mathf.Max(2f, Mathf.Round((tileW - 8f) * barFrac));
                        Vector4 loadCol = hs.AnyDegradedVm ? MsrImGuiStyle.StatusErr : (hs.UnitLoad > 0.85f ? MsrImGuiStyle.StatusWarn : bCol);
                        dl.AddRectFilled(new Vector2(tMin.x + 5f, tMax.y - 2.5f), new Vector2(tMin.x + 5f + barW, tMax.y - 1f),
                            MsrImGuiStyle.WithAlpha(loadCol, 0.90f), 1f);
                    }
                }
                else
                {
                    if (tClicked)
                    {
                        ctx.SelectedUnitId = enclosure.ReferenceId;
                        selUnit = enclosure;
                    }
                    dl.AddRectFilled(tMin, tMax, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.ChildBg, 0.72f), 2.5f);
                    dl.AddRect(tMin, tMax, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.BorderSubtle, tHovered ? 0.9f : 0.55f), 2.5f, 1f);
                    float ty = tMin.y + Mathf.Floor((tileH - lineH) * 0.5f);
                    dl.AddText(new Vector2(tMin.x + 6f, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth($"B{b + 1} —", Mathf.Max(14f, tileW - 10f)));
                }
            }

            // Advance ImGui cursor cleanly by exact blockH so next U-slot aligns flush
            ImGui.SetCursorScreenPos(pos);
            ImGui.Dummy(new Vector2(totalW, blockH));
            ImGui.PopID();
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
