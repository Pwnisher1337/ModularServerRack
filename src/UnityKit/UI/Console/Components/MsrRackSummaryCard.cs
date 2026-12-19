using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared Rack list card and compact fault-first Rack Health pill displaying rack status dot,
    /// thermal/fault tag, U-slot fill, live power, Dedicated Lease border tint, and power micro-bar.
    /// </summary>
    internal static class MsrRackSummaryCard
    {
        public static float MeasureCompactPillHeight() => Mathf.Ceil(MsrImGuiWidgets.LineHeight * 2f + 13f);

        /// <summary>
        /// Compact 2-line clickable Rack Health pill used in Executive Overview and multi-rack grids.
        /// Quiet neutral chrome when online/nominal; vivid amber/red accent stripe when faulted.
        /// </summary>
        public static bool DrawCompactPill(ImDrawListPtr dl, MsrRackSnapshot rack, int idx, float width, float height)
        {
            if (rack == null) return false;

            bool faulted = MsrConsoleFormatters.IsRackFaulted(rack);
            (string stTxt, Vector4 stCol) = MsrConsoleFormatters.GetRackStatus(rack);
            Vector4 accent = faulted ? stCol : (rack.IsOnline ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusOff);

            Vector2 pMin = ImGui.GetCursorScreenPos();
            Vector2 pMax = new Vector2(pMin.x + width, pMin.y + height);
            bool clicked = ImGui.InvisibleButton($"##MsrRkPill_{idx}_{rack.ReferenceId}", new Vector2(width, height));
            bool hovered = ImGui.IsItemHovered();

            Vector4 bg = hovered ? MsrImGuiStyle.CardHoverBg
                       : faulted ? Vector4.Lerp(MsrImGuiStyle.CardBg, stCol, 0.07f)
                       : MsrImGuiStyle.CardBg;
            Vector4 border = hovered ? accent : MsrImGuiStyle.BorderSubtle;

            dl.AddRectFilled(pMin, pMax, MsrImGuiStyle.ToU32(bg), 4f);
            if (MsrPaintColors.IsCustomPainted(rack.PaintColorIndex))
                MsrPaintColors.DrawTopPaintRail(dl, pMin, pMax, rack.PaintColorIndex, insetLeft: 10f, insetRight: 10f, height: 2f);
            if (faulted)
                dl.AddRectFilled(pMin, new Vector2(pMin.x + 3f, pMax.y), MsrImGuiStyle.ToU32(stCol), 4f);
            dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(border), 4f, ImDrawFlags.None, 1f);

            float lh = MsrImGuiWidgets.LineHeight;
            float y1 = pMin.y + 5f;
            float y2 = y1 + lh + 2f;

            float xL = pMin.x + 10f;
            dl.AddCircleFilled(new Vector2(xL + 2f, y1 + lh * 0.5f), 3.2f, MsrImGuiStyle.ToU32(accent));

            string rightTop = faulted ? stTxt : $"{rack.ChassisTempC:F0}°C";
            Vector4 rightTopCol = faulted ? stCol : MsrConsoleFormatters.GetThermalColor(rack.ThermalStatus);
            float rtW = ImGui.CalcTextSize(rightTop).x;
            float nameBudget = Mathf.Max(42f, width - 22f - rtW - 8f);
            dl.AddText(new Vector2(xL + 9f, y1), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                MsrImGuiWidgets.TruncateToWidth(rack.DisplayName, nameBudget));
            dl.AddText(new Vector2(pMax.x - 8f - rtW, y1), MsrImGuiStyle.ToU32(rightTopCol), rightTop);

            string sub = faulted && rack.IsLowPressureShutdown
                ? $"{rack.AmbientPressureKpa:F0} kPa · Halted"
                : faulted && rack.ThermalStatus == MsrThermalStatus.Throttling
                    ? $"{rack.ChassisTempC:F1}°C · {rack.PerformanceScale * 100f:F0}% clk"
                    : $"{rack.UsedU}/12U · {MsrHardwareSpecs.FormatPower(rack.Watts)}";
            dl.AddText(new Vector2(xL + 9f, y2), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                MsrImGuiWidgets.TruncateToWidth(sub, width - 22f));

            return clicked;
        }

        public static bool Draw(
            MsrNetworkSnapshot snap,
            MsrRackSnapshot rack,
            bool selected,
            bool hideGroupInRow2 = false,
            string idPrefix = "rack")
        {
            if (rack == null) return false;

            (_, Vector4 dotCol) = MsrConsoleFormatters.GetRackStatus(rack);
            bool faulted = MsrConsoleFormatters.IsRackFaulted(rack);
            string grpState = MsrConsoleFormatters.DescribeRackGroupState(rack);

            string row2Extra = string.Empty;
            if (!rack.IsCompleted) row2Extra = "  ·  Build";
            else if (!rack.IsOn) row2Extra = "  ·  OFF";
            else if (rack.HasPowerFault) row2Extra = "  ·  No Pwr";
            else if (!rack.IsInSealedRoom) row2Extra = "  ·  Outdoors!";
            else if (rack.IsLowPressureShutdown) row2Extra = $"  ·  {rack.AmbientPressureKpa:F0} kPa!";
            else if (rack.ThermalStatus == MsrThermalStatus.Throttling) row2Extra = "  ·  Throttle";
            else if (!hideGroupInRow2)
            {
                if (!string.IsNullOrEmpty(grpState) && grpState != "UNASSIGNED" && grpState != "MIXED GROUPS")
                    row2Extra = $"  ·  {grpState}";
                else if (grpState == "MIXED GROUPS")
                    row2Extra = "  ·  Mixed";
                else if (MsrConsoleFormatters.CountGroupableServers(rack) == 0 && rack.Specs.NetworkChassisCount > 0)
                    row2Extra = "  ·  Network";
            }

            string rightTag = (rack.IsOnline && !rack.IsInSealedRoom) ? "NO ROOM"
                            : (rack.IsOnline && rack.IsLowPressureShutdown) ? "LOW AIR"
                            : rack.IsThermalShutdown ? "HOT!"
                            : rack.HasPowerFault ? "NO PWR"
                            : $"{rack.ChassisTempC:F0}°C";

            bool isDedicatedRack = snap != null &&
                                   !string.IsNullOrEmpty(grpState) &&
                                   grpState != "UNASSIGNED" &&
                                   grpState != "MIXED GROUPS" &&
                                   MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grpState) != null;

            float barFrac = faulted ? 1f
                          : (rack.IsOnline && rack.PeakWatts > 1f) ? Mathf.Clamp01(rack.Watts / rack.PeakWatts)
                          : 0f;
            Vector4 barCol = faulted ? MsrImGuiStyle.StatusErr
                           : rack.ThermalStatus == MsrThermalStatus.Warm ? MsrImGuiStyle.StatusWarn
                           : isDedicatedRack ? MsrImGuiStyle.GetTierVec(4)
                           : MsrImGuiStyle.UnitCompute;

            Vector4? borderTint = null;
            if (!selected)
            {
                if (faulted)
                    borderTint = MsrImGuiStyle.StatusErr;
                else if (isDedicatedRack)
                    borderTint = new Vector4(MsrImGuiStyle.Tier4.x, MsrImGuiStyle.Tier4.y, MsrImGuiStyle.Tier4.z, 0.45f);
            }

            return MsrImGuiWidgets.SelectableCard(
                $"{idPrefix}_{rack.ReferenceId}",
                rack.DisplayName,
                $"{rack.UsedU}/12 U  ·  {MsrHardwareSpecs.FormatPower(rack.Watts)}{row2Extra}",
                dotCol,
                selected: selected,
                rightTag: rightTag,
                rightTagColor: faulted ? MsrImGuiStyle.StatusErr : MsrConsoleFormatters.GetThermalColor(rack.ThermalStatus),
                borderColor: borderTint,
                progressFrac: rack.IsOnline || faulted ? (float?)barFrac : null,
                progressColor: barCol,
                paintColorIndex: rack.PaintColorIndex);
        }
    }
}
