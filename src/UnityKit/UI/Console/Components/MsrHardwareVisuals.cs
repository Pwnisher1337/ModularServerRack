using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared hardware visual helpers: 3-LED status capsules, tier pips, network bay styling,
    /// hit testing, and per-slot hover tooltips shared between the 12U Elevation and Unit Schematics.
    /// </summary>
    internal static class MsrHardwareVisuals
    {
        public static bool IsMouseInRect(Vector2 mouse, Vector2 min, Vector2 max, float padX = 1.5f, float padY = 2f)
        {
            return mouse.x >= (min.x - padX) && mouse.x <= (max.x + padX) &&
                   mouse.y >= (min.y - padY) && mouse.y <= (max.y + padY);
        }

        public static void ComputeUnitLedStates(
            MsrRackSnapshot parentRack,
            MsrUnitSnapshot unit,
            out bool rackOnline,
            out bool rackHalted,
            out bool unitLocated,
            out bool blinkOn,
            out bool pwrLit,
            out bool busyLit,
            out bool warnLit)
        {
            rackOnline = parentRack != null && parentRack.IsOnline && !parentRack.IsHalted;
            rackHalted = parentRack != null && parentRack.IsOnline && parentRack.IsHalted;
            bool rackThermalWarn = parentRack != null && parentRack.IsOnline &&
                (parentRack.ThermalStatus == MsrThermalStatus.Warm ||
                 parentRack.ThermalStatus == MsrThermalStatus.Throttling ||
                 parentRack.IsHalted);
            bool rackLocated = parentRack != null && MsrLocateBeacon.IsTargetRack(parentRack.ReferenceId);
            unitLocated = (unit != null && MsrLocateBeacon.IsTargetUnit(unit.ReferenceId)) ||
                          (rackLocated && MsrLocateBeacon.TargetUnitRefId == 0L);
            blinkOn = MsrLocateBeacon.IsBlinkPhaseOn;
            byte ledFlags = unit != null ? MsrHypervisorEngine.GetUnitLedFlags(unit.ReferenceId) : (byte)0;

            if (unitLocated)
            {
                pwrLit = blinkOn;
                busyLit = blinkOn;
                warnLit = blinkOn;
            }
            else if (rackOnline)
            {
                pwrLit = true;
                bool maintLit = (ledFlags & MsrHypervisorEngine.LedFlagMaint) != 0;
                busyLit = !maintLit && (ledFlags & MsrHypervisorEngine.LedFlagBusy) != 0;
                warnLit = maintLit || (ledFlags & MsrHypervisorEngine.LedFlagWarn) != 0 || rackThermalWarn;
            }
            else
            {
                bool maintLit = (ledFlags & MsrHypervisorEngine.LedFlagMaint) != 0;
                pwrLit = maintLit;
                busyLit = false;
                warnLit = rackHalted || maintLit;
            }
        }

        public static void DrawUnitStatusLedCapsule(
            ImDrawListPtr dl,
            Vector2 capMin,
            bool pwrLit,
            bool busyLit,
            bool warnLit,
            bool rackHalted)
        {
            const float capW = 36f;
            const float capH = 12f;
            Vector2 capMax = capMin + new Vector2(capW, capH);

            dl.AddRectFilled(capMin, capMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 6f);
            dl.AddRect(capMin, capMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 6f, 1f);

            Vector4 unlitLed = new Vector4(0.16f, 0.20f, 0.24f, 0.85f);
            Vector4 pwrCol = pwrLit ? MsrImGuiStyle.StatusOk : unlitLed;
            Vector4 busyCol = busyLit ? MsrImGuiStyle.AccentCyan : unlitLed;
            Vector4 warnCol = warnLit ? (rackHalted ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn) : unlitLed;
            float ledCy = capMin.y + capH * 0.5f;

            dl.AddCircleFilled(new Vector2(capMin.x + 8f, ledCy), 3.0f, MsrImGuiStyle.ToU32(pwrCol), 10);
            dl.AddCircleFilled(new Vector2(capMin.x + 18f, ledCy), 3.0f, MsrImGuiStyle.ToU32(busyCol), 10);
            dl.AddCircleFilled(new Vector2(capMin.x + 28f, ledCy), 3.0f, MsrImGuiStyle.ToU32(warnCol), 10);
        }

        public static void DrawSlotPip(
            ImDrawListPtr dl,
            Vector2 min,
            Vector2 max,
            MsrSlotSnapshot ss,
            bool rackOnline,
            Vector4? accentLeftTick = null)
        {
            if (ss != null && ss.IsOccupied)
            {
                Vector4 tierCol = ss.InstalledKind == MsrComponentKind.FirewallModule
                    ? MsrImGuiStyle.StatusErr
                    : MsrImGuiStyle.GetTierVec(ss.InstalledTier);
                dl.AddRectFilled(min, max, MsrImGuiStyle.WithAlpha(tierCol, rackOnline ? 0.90f : 0.45f), 1.5f);
                dl.AddRect(min, max, MsrImGuiStyle.WithAlpha(tierCol, rackOnline ? 0.98f : 0.55f), 1.5f, 1f);
                if (accentLeftTick.HasValue && (max.x - min.x) >= 6f)
                {
                    dl.AddRectFilled(min + new Vector2(1f, 1f), new Vector2(min.x + 2.5f, max.y - 1f),
                        MsrImGuiStyle.WithAlpha(accentLeftTick.Value, rackOnline ? 0.95f : 0.50f), 1f);
                }
            }
            else
            {
                dl.AddRectFilled(min, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 1.5f);
                dl.AddRect(min, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 1.5f, 1f);
            }
        }

        public static void GetNetworkBayVisual(
            MsrSlotSnapshot ss,
            out Vector4 accentCol,
            out Vector4 fillCol,
            out string tagShort,
            out string tagCompact)
        {
            if (ss == null || !ss.IsOccupied)
            {
                accentCol = MsrImGuiStyle.BorderSubtle;
                fillCol = MsrImGuiStyle.ChildBg;
                tagShort = "—";
                tagCompact = "—";
                return;
            }

            switch (ss.InstalledKind)
            {
                case MsrComponentKind.FirewallModule:
                    accentCol = MsrImGuiStyle.StatusErr;
                    fillCol = MsrImGuiStyle.StatusErr;
                    tagShort = (ss.FirewallRef != null && ss.FirewallRef.HasPin) ? "FW·PIN" : "FW";
                    tagCompact = "FW";
                    break;
                case MsrComponentKind.LanModule:
                    accentCol = MsrImGuiStyle.UnitNetwork;
                    fillCol = MsrImGuiStyle.GetTierVec(ss.InstalledTier);
                    tagShort = $"LAN T{ss.InstalledTier}";
                    tagCompact = $"L{ss.InstalledTier}";
                    break;
                case MsrComponentKind.WanModule:
                    accentCol = MsrImGuiStyle.AccentCyan;
                    fillCol = MsrImGuiStyle.GetTierVec(ss.InstalledTier);
                    tagShort = $"WAN T{ss.InstalledTier}";
                    tagCompact = $"W{ss.InstalledTier}";
                    break;
                default:
                    accentCol = MsrImGuiStyle.UnitNetwork;
                    fillCol = MsrImGuiStyle.GetTierVec(ss.InstalledTier);
                    tagShort = $"T{ss.InstalledTier}";
                    tagCompact = $"T{ss.InstalledTier}";
                    break;
            }
        }

        public static void DrawHardwareSlotTooltip(MsrSlotSnapshot ss, MsrUnitKind unitKind)
        {
            if (ss == null || !MsrUiRuntime.CursorVisible) return;
            ImGui.BeginTooltip();
            if (ss.IsOccupied)
            {
                if (ss.InstalledKind == MsrComponentKind.FirewallModule)
                {
                    string fwId = ss.FirewallRef != null ? ss.FirewallRef.MgmtNetworkId : "Firewall";
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"{ss.SlotLabel}  ·  Firewall & Mgmt Module");
                    ImGui.Separator();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"Network ID: {fwId}");
                    if (ss.FirewallRef != null)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                            $"PIN: {(ss.FirewallRef.HasPin ? "Locked" : "Open")}  ·  Wireless: {(ss.FirewallRef.WirelessEnabled ? (ss.FirewallRef.HideNetworkId ? "Stealth (35m)" : "Visible (35m)") : "Off")}");
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, "Click this bay to open MSR-VE -> Firewall & SDN.");
                    }
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                        $"Power: Idle {MsrHardwareSpecs.FirewallIdleWatts:F0} W · Peak {MsrHardwareSpecs.FirewallLoadWatts:F0} W");
                }
                else
                {
                    Vector4 tCol = MsrImGuiStyle.GetTierVec(ss.InstalledTier);
                    MsrImGuiWidgets.TextColored(tCol, $"{ss.SlotLabel}  ·  [T{ss.InstalledTier}] {MsrConsoleFormatters.FormatCompactPart(ss)}");
                    if (!string.IsNullOrEmpty(ss.InstalledName))
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, ss.InstalledName);
                    ImGui.Separator();
                    string spec = MsrHardwareSpecs.FormatComponentSpecBadge(ss.InstalledKind, ss.InstalledTier);
                    if (!string.IsNullOrEmpty(spec))
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, spec);
                    MsrConsoleFormatters.GetComponentWatts(ss.InstalledKind, ss.InstalledTier, out float idleW, out float peakW);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"Power: Idle {idleW:F0} W · Peak {peakW:F0} W");
                }
            }
            else
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{ss.SlotLabel}  ·  Empty Bay");
                ImGui.Separator();
                string acceptHint;
                switch (ss.ExpectedKind)
                {
                    case MsrComponentKind.Cpu:   acceptHint = "Accepts Server CPU (T1–T4) on Workbench"; break;
                    case MsrComponentKind.Ram:   acceptHint = "Accepts ECC RAM DIMM (T1–T4) on Workbench"; break;
                    case MsrComponentKind.Gpu:   acceptHint = "Accepts Compute GPU (T1–T4) on Workbench"; break;
                    case MsrComponentKind.Drive: acceptHint = "Accepts Hot-Swap Enterprise SSD (T1–T4)"; break;
                    default:
                        acceptHint = unitKind == MsrUnitKind.Network1U
                            ? "Accepts Hot-Swap LAN Switch, WAN Uplink, or Firewall Module"
                            : "Empty hardware socket";
                        break;
                }
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, acceptHint);
            }
            ImGui.EndTooltip();
        }
    }
}
