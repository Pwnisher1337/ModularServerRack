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
                bool driveWarn = unit != null && (unit.WarnDriveCount > 0 || unit.FailedDriveCount > 0);
                busyLit = !maintLit && (ledFlags & MsrHypervisorEngine.LedFlagBusy) != 0;
                warnLit = maintLit || (ledFlags & MsrHypervisorEngine.LedFlagWarn) != 0 || rackThermalWarn || driveWarn;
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
                    : (ss.InstalledKind == MsrComponentKind.Drive &&
                       (ss.SmartHealthPct == 0 || ss.BayRole == MsrBayRole.Failed || ss.BayRole == MsrBayRole.EvictedFailed))
                        ? MsrImGuiStyle.StatusErr
                        : (ss.InstalledKind == MsrComponentKind.Drive && ss.BayRole == MsrBayRole.HotSpare)
                            ? MsrImGuiStyle.StatusOff
                            : (ss.InstalledKind == MsrComponentKind.Drive && ss.BayRole == MsrBayRole.Rebuilding)
                                ? MsrImGuiStyle.AccentCyan
                                : (ss.InstalledKind == MsrComponentKind.Drive && ss.SmartHealthPct < 15)
                                    ? MsrImGuiStyle.StatusWarn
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

        /// <summary>
        /// Routes a crisp single-line hardware bay spec/power summary to the fixed Console Bottom Hint Bar
        /// instead of spawning a floating cursor-following tooltip over the schematic.
        /// </summary>
        public static void SetHardwareSlotHint(MsrSlotSnapshot ss, MsrUnitKind unitKind)
        {
            if (ss == null || !MsrUiRuntime.CursorVisible) return;
            if (ss.IsOccupied)
            {
                if (ss.InstalledKind == MsrComponentKind.FirewallModule)
                {
                    string fwId = ss.FirewallRef != null ? ss.FirewallRef.MgmtNetworkId : "Firewall";
                    string fwMeta = ss.FirewallRef != null
                        ? $"PIN {(ss.FirewallRef.HasPin ? "Locked" : "Open")} · WiFi {(ss.FirewallRef.WirelessEnabled ? (ss.FirewallRef.HideNetworkId ? "Stealth 35m" : "Visible 35m") : "Off")} · Click to configure Security"
                        : "Security & Wireless Module";
                    MsrImGuiWidgets.SetHoverHint(
                        $"Firewall & Mgmt ({fwId}) · {fwMeta} · {MsrHardwareSpecs.FirewallIdleWatts:F0}–{MsrHardwareSpecs.FirewallLoadWatts:F0} W",
                        MsrHintTone.Metric,
                        ss.SlotLabel);
                }
                else if (ss.InstalledKind == MsrComponentKind.Drive)
                {
                    MsrDriveSpec drv = MsrHardwareSpecs.GetDrive(ss.InstalledTier);
                    int pct = ss.SmartHealthPct;
                    bool failed = pct == 0 || ss.BayRole == MsrBayRole.Failed || ss.BayRole == MsrBayRole.EvictedFailed;
                    bool warn = !failed && pct > 0 && pct < 15;
                    string what = failed ? "Dead SSD"
                                : ss.BayRole == MsrBayRole.HotSpare ? "Hot spare"
                                : ss.BayRole == MsrBayRole.Rebuilding ? "Rebuilding"
                                : ss.BayRole == MsrBayRole.Unassigned || ss.BayRole == MsrBayRole.Empty ? "Unused"
                                : MsrServerBaySchematics.BayRoleName(ss.BayRole);
                    string capIo = failed ? string.Empty : $" · {drv.CapacityTb:F0} TB · {drv.ThroughputGbps:F1} GB/s · SMART {pct}%";
                    string wearPart = failed || string.IsNullOrEmpty(ss.WearRateTag) || ss.WearRateTag == "NOMINAL"
                        ? string.Empty
                        : $" · wears {(ss.WearRateTag == "FAST" ? "fast" : "slowly")} ({ss.WearRateFactor:F2}x)";
                    string lifePart = ss.EstLifeHours > 0f && !failed
                        ? $" · about {ss.EstLifeHours:F0}h left"
                        : string.Empty;
                    string actionHint = ss.BayRole == MsrBayRole.EvictedFailed
                        ? "A spare took over: pull it and insert a new one"
                        : failed ? "Pull it at the rack front and insert a new one"
                        : ss.BayRole == MsrBayRole.HotSpare ? "Takes over when an SSD dies, no wear until then"
                        : warn ? "Nearly worn out: replace it soon"
                        : $"{drv.EnduranceGb / 1000f:F0} TB write endurance";
                    MsrImGuiWidgets.SetHoverHint(
                        $"{what} · T{ss.InstalledTier}{capIo}{wearPart}{lifePart} · {actionHint}",
                        (failed || warn) ? MsrHintTone.Warn : (ss.BayRole == MsrBayRole.Rebuilding ? MsrHintTone.Info : MsrHintTone.Metric),
                        ss.SlotLabel);
                }
                else
                {
                    string spec = MsrHardwareSpecs.FormatComponentSpecBadge(ss.InstalledKind, ss.InstalledTier);
                    MsrConsoleFormatters.GetComponentWatts(ss.InstalledKind, ss.InstalledTier, out float idleW, out float peakW);
                    string specPart = !string.IsNullOrEmpty(spec) ? $" · {spec}" : string.Empty;
                    string namePart = !string.IsNullOrEmpty(ss.InstalledName) ? ss.InstalledName : MsrConsoleFormatters.FormatCompactPart(ss);
                    MsrImGuiWidgets.SetHoverHint(
                        $"[T{ss.InstalledTier}] {namePart}{specPart} · Power {idleW:F0} W idle / {peakW:F0} W peak",
                        MsrHintTone.Metric,
                        ss.SlotLabel);
                }
            }
            else
            {
                string acceptHint;
                switch (ss.ExpectedKind)
                {
                    case MsrComponentKind.Cpu:   acceptHint = "Empty Bay · Accepts Server CPU (T1–T4) on Workbench"; break;
                    case MsrComponentKind.Ram:   acceptHint = "Empty Bay · Accepts ECC RAM DIMM (T1–T4) on Workbench"; break;
                    case MsrComponentKind.Gpu:   acceptHint = "Empty Bay · Accepts Compute GPU (T1–T4) on Workbench"; break;
                    case MsrComponentKind.Drive: acceptHint = "Empty Bay · Accepts Hot-Swap Enterprise SSD (T1–T4)"; break;
                    case MsrComponentKind.LanModule:
                        acceptHint = unitKind == MsrUnitKind.CoreSwitch2U
                            ? "Empty Bay · Accepts Hot-Swap LAN Switch Module (T1–T4, Core Spine Trunk Mode)"
                            : "Empty Bay · Accepts Hot-Swap LAN Switch Module (T1–T4)";
                        break;
                    case MsrComponentKind.WanModule:
                        acceptHint = "Empty Bay · Accepts Hot-Swap WAN Uplink Module (T1–T4)";
                        break;
                    case MsrComponentKind.FirewallModule:
                        acceptHint = "Empty Bay · Accepts Hot-Swap Firewall & Crypto Module (T1–T4)";
                        break;
                    default:
                        acceptHint = unitKind == MsrUnitKind.Network1U
                            ? "Empty Bay · Accepts Hot-Swap LAN Switch, WAN Uplink, or Firewall Module"
                            : unitKind == MsrUnitKind.AccessSwitch1U
                                ? "Empty Bay · Accepts Hot-Swap LAN Switch Module (T1–T4)"
                                : unitKind == MsrUnitKind.CoreSwitch2U
                                    ? "Empty Bay · Accepts Hot-Swap LAN Switch Module (T1–T4, Core Spine Mode)"
                                    : unitKind == MsrUnitKind.WanRouter1U
                                        ? "Empty Bay · Accepts Hot-Swap WAN Uplink Module (T1–T4)"
                                        : unitKind == MsrUnitKind.FirewallAppliance1U
                                            ? "Empty Bay · Accepts Hot-Swap Firewall & Crypto Module (T1–T4)"
                                            : "Empty hardware socket";
                        break;
                }
                MsrImGuiWidgets.SetHoverHint(acceptHint, MsrHintTone.Info, ss.SlotLabel);
            }
        }

        /// <summary>
        /// Renders a compact, consistent form-factor pill badge (<c>1U</c>, <c>2U</c>, <c>S1</c>,
        /// <c>G1</c>, <c>H2</c>, <c>4U</c>, <c>SAN</c>, <c>NET</c>, <c>ACC</c>, <c>CORE</c>, <c>WAN</c>, <c>FW</c>) for any rack unit or blade.
        /// </summary>
        public static void DrawUnitKindBadge(MsrUnitSnapshot u)
        {
            if (u == null) return;
            switch (u.Kind)
            {
                case MsrUnitKind.Storage2U:
                    MsrImGuiWidgets.Badge("SAN", MsrImGuiStyle.UnitStorage);
                    break;
                case MsrUnitKind.BladeCompute:
                {
                    string tag = u.BladeKind == BladeModelKind.Heavy ? "H2"
                               : u.BladeKind == BladeModelKind.Gpu ? "G1"
                               : "S1";
                    Vector4 col = u.BladeKind == BladeModelKind.Gpu ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.UnitCompute;
                    MsrImGuiWidgets.Badge(tag, col);
                    break;
                }
                case MsrUnitKind.BladeChassis4U:
                    MsrImGuiWidgets.Badge("4U", MsrImGuiStyle.UnitCompute);
                    break;
                case MsrUnitKind.Compute1U:
                    MsrImGuiWidgets.Badge("1U", MsrImGuiStyle.UnitCompute);
                    break;
                case MsrUnitKind.Network1U:
                    MsrImGuiWidgets.Badge("NET", MsrImGuiStyle.UnitNetwork);
                    break;
                case MsrUnitKind.AccessSwitch1U:
                    MsrImGuiWidgets.Badge("ACC", MsrImGuiStyle.UnitNetwork);
                    break;
                case MsrUnitKind.CoreSwitch2U:
                    MsrImGuiWidgets.Badge("CORE", MsrImGuiStyle.UnitNetwork);
                    break;
                case MsrUnitKind.WanRouter1U:
                    MsrImGuiWidgets.Badge("WAN", MsrImGuiStyle.AccentCyan);
                    break;
                case MsrUnitKind.FirewallAppliance1U:
                    MsrImGuiWidgets.Badge("FW", MsrImGuiStyle.StatusErr);
                    break;
                case MsrUnitKind.Blanking1U:
                    MsrImGuiWidgets.Badge("BLK", MsrImGuiStyle.UnitBlank);
                    break;
                default:
                    MsrImGuiWidgets.Badge("2U", MsrImGuiStyle.UnitCompute);
                    break;
            }
        }
    }
}
