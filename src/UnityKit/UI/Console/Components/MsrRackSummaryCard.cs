using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared Rack list card (mirroring <see cref="MsrGroupSummaryCard"/>) displaying rack status dot,
    /// thermal/fault tag, U-slot fill, live power, Dedicated Lease border tint, and bottom power/fault micro-bar.
    /// </summary>
    internal static class MsrRackSummaryCard
    {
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
                drawHoverTooltip: () => MsrConsoleFormatters.DrawRackHoverTooltip(rack),
                borderColor: borderTint,
                progressFrac: rack.IsOnline || faulted ? (float?)barFrac : null,
                progressColor: barCol);
        }
    }
}
