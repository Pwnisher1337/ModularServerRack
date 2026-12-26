using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Reusable interactive visual hardware bay schematics for 2U Compute Servers (2 CPU + 8 RAM + 4 GPU),
    /// 2U Storage Servers (8 front hot-swap NVMe SSD bays), and 1U Network Chassis (4 universal hot-swap
    /// LAN / WAN / Firewall bays). Built for Racks &amp; Servers and future Hardware Wear / Workbench / AI Accelerator UIs.
    /// </summary>
    internal static class MsrServerBaySchematics
    {
        public static void DrawComputeMotherboard(MsrUnitSnapshot unit)
        {
            if (unit == null) return;

            int cpuSlots = Mathf.Max(1, unit.CpuSlotCount);
            int ramSlots = Mathf.Max(1, unit.RamSlotCount);
            int gpuSlots = Mathf.Max(0, unit.GpuSlotCount);
            int ramPerSocket = Mathf.Max(1, ramSlots / cpuSlots);
            int ramStart = cpuSlots;
            int gpuStart = cpuSlots + ramSlots;

            bool isBlade = unit.Kind == MsrUnitKind.BladeCompute;
            string title = isBlade
                ? (unit.BladeKind == BladeModelKind.Heavy ? "BLADE H2 TANDEM DUAL-SOCKET BOARD (2C / 16R)"
                 : unit.BladeKind == BladeModelKind.Gpu   ? "BLADE G1 ACCELERATOR BOARD (1C / 4R · 90° GPU RISER)"
                 : "BLADE S1 COMPUTE BOARD (1C / 8R)")
                : (gpuSlots > 0 ? "INTERNAL MOTHERBOARD & PCIe BAYS" : "INTERNAL 1U COMPACT MOTHERBOARD");
            string helpTip = isBlade
                ? "Hot-swap Twin-Node Blade — eject from its 4U Enclosure bay with a Screwdriver (0.65 s), service open-lid on a Blade Assembly Workbench, and seal/remove with a Screwdriver."
                : (gpuSlots > 0
                    ? "Internal chassis parts — use any Wrench to pack server (keeps installed CPU/RAM/GPU, name & group) and service open-lid on an Assembly Workbench."
                    : "Compact 1U chassis (no PCIe GPU bays) — use any Wrench to pack server (keeps installed CPU/RAM, name & group) and service open-lid on an Assembly Workbench.");

            MsrImGuiWidgets.BadgedSectionHeader(
                title,
                $"{unit.PopulatedSlots} / {unit.TotalSlots} Populated",
                isBlade ? "BLADE WORKBENCH" : "WORKBENCH SERVICE",
                isBlade ? MsrImGuiStyle.GetBladeKindVec(unit.BladeKind) : MsrImGuiStyle.AccentOrange,
                helpTip,
                isBlade ? MsrImGuiStyle.GetBladeKindVec(unit.BladeKind) : MsrImGuiStyle.UnitCompute);
            ImGui.Spacing();

            float availW = ImGui.GetContentRegionAvail().x;
            float lineH = MsrImGuiWidgets.LineHeight;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            bool twoColSockets = cpuSlots >= 2 && availW >= 420f;
            const float panelGap = 10f;
            const float pad = 8f;
            const float dimmGap = 5f;
            float panelW = twoColSockets ? Mathf.Floor((availW - panelGap) * 0.5f) : availW;
            float cpuCardW = Mathf.Max(80f, panelW - pad * 2f);
            float cpuH = Mathf.Ceil(lineH * 2f + 16f);
            int dimmCols = (ramPerSocket > 4 && (twoColSockets || cpuCardW < 420f)) ? 4 : ramPerSocket;
            int dimmRows = (ramPerSocket + dimmCols - 1) / dimmCols;
            float dimmW = Mathf.Max(24f, Mathf.Floor((cpuCardW - dimmGap * (dimmCols - 1)) / dimmCols));
            float dimmH = Mathf.Ceil(lineH * 2f + 12f);
            float panelH = pad + cpuH + 6f + dimmRows * dimmH + (dimmRows - 1) * dimmGap + pad;

            Vector2 origin = ImGui.GetCursorScreenPos();
            for (int s = 0; s < cpuSlots; s++)
            {
                Vector2 pMin = twoColSockets
                    ? origin + new Vector2(s * (panelW + panelGap), 0f)
                    : origin + new Vector2(0f, s * (panelH + 8f));
                Vector2 pMax = pMin + new Vector2(panelW, panelH);

                dl.AddRectFilled(pMin, pMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 5f);
                dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 5f, 1f);

                int cpuIdx = s;
                MsrSlotSnapshot cpuSlot = cpuIdx < unit.Slots.Count ? unit.Slots[cpuIdx] : null;
                Vector2 cMin = pMin + new Vector2(pad, pad);
                Vector2 cMax = cMin + new Vector2(cpuCardW, cpuH);

                ImGui.SetCursorScreenPos(cMin);
                ImGui.PushID(cpuIdx);
                ImGui.InvisibleButton("##CpuBay", new Vector2(cpuCardW, cpuH));
                bool cpuHov = ImGui.IsItemHovered();
                if (cpuHov && MsrUiRuntime.CursorVisible)
                    MsrHardwareVisuals.SetHardwareSlotHint(cpuSlot, unit.Kind);
                ImGui.PopID();

                bool cpuOcc = cpuSlot != null && cpuSlot.IsOccupied;
                Vector4 cpuTierCol = cpuOcc ? MsrImGuiStyle.GetTierVec(cpuSlot.InstalledTier) : MsrImGuiStyle.BorderSubtle;
                dl.AddRectFilled(cMin, cMax, MsrImGuiStyle.ToU32(cpuHov ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.CardBg), 4f);
                dl.AddRect(cMin, cMax, MsrImGuiStyle.ToU32(cpuHov ? cpuTierCol : (cpuOcc ? MsrImGuiStyle.Border : MsrImGuiStyle.BorderSubtle)), 4f, 1f);
                dl.AddRectFilled(cMin + new Vector2(1f, 3f), new Vector2(cMin.x + 5f, cMax.y - 3f), MsrImGuiStyle.ToU32(cpuTierCol), 1.5f);

                string cpuTag = cpuOcc ? $"T{cpuSlot.InstalledTier}" : "EMPTY";
                float cpuTagW = ImGui.CalcTextSize(cpuTag).x;
                float cLeft = cMin.x + 10f;
                float cRight = cMax.x - 8f;
                dl.AddText(new Vector2(cLeft, cMin.y + 6f),
                    MsrImGuiStyle.ToU32(cpuOcc ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted),
                    MsrImGuiWidgets.TruncateToWidth($"CPU {s + 1}", Mathf.Max(30f, cpuCardW - cpuTagW - 24f)));
                dl.AddText(new Vector2(cRight - cpuTagW, cMin.y + 6f),
                    MsrImGuiStyle.ToU32(cpuOcc ? cpuTierCol : MsrImGuiStyle.TextMuted), cpuTag);

                string cpuLine2 = "— Empty CPU Socket —";
                if (cpuOcc)
                {
                    MsrCpuSpec spec = MsrHardwareSpecs.GetCpu(cpuSlot.InstalledTier);
                    cpuLine2 = $"{spec.Cores} pCPU @ {spec.ClockGhz:F1} GHz ({spec.TotalMhz / 1000f:F1} GHz)";
                }
                dl.AddText(new Vector2(cLeft, cMin.y + 8f + lineH),
                    MsrImGuiStyle.ToU32(cpuOcc ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted),
                    MsrImGuiWidgets.TruncateToWidth(cpuLine2, Mathf.Max(40f, cpuCardW - 18f)));

                for (int d = 0; d < ramPerSocket; d++)
                {
                    int ramNum = s * ramPerSocket + d + 1;
                    int ramIdx = ramStart + s * ramPerSocket + d;
                    int dCol = d % dimmCols;
                    int dRow = d / dimmCols;
                    MsrSlotSnapshot ramSlot = ramIdx < unit.Slots.Count ? unit.Slots[ramIdx] : null;
                    Vector2 dMin = pMin + new Vector2(pad + dCol * (dimmW + dimmGap), pad + cpuH + 6f + dRow * (dimmH + dimmGap));
                    Vector2 dMax = dMin + new Vector2(dimmW, dimmH);

                    ImGui.SetCursorScreenPos(dMin);
                    ImGui.PushID(ramIdx);
                    ImGui.InvisibleButton("##RamBay", new Vector2(dimmW, dimmH));
                    bool ramHov = ImGui.IsItemHovered();
                    if (ramHov && MsrUiRuntime.CursorVisible)
                        MsrHardwareVisuals.SetHardwareSlotHint(ramSlot, unit.Kind);
                    ImGui.PopID();

                    bool ramOcc = ramSlot != null && ramSlot.IsOccupied;
                    Vector4 ramTierCol = ramOcc ? MsrImGuiStyle.GetTierVec(ramSlot.InstalledTier) : MsrImGuiStyle.BorderSubtle;
                    dl.AddRectFilled(dMin, dMax, MsrImGuiStyle.ToU32(ramHov ? MsrImGuiStyle.CardHoverBg : (ramOcc ? MsrImGuiStyle.CardBg : MsrImGuiStyle.ChildBg)), 3.5f);
                    dl.AddRect(dMin, dMax, MsrImGuiStyle.ToU32(ramHov ? ramTierCol : (ramOcc ? MsrImGuiStyle.Border : MsrImGuiStyle.BorderSubtle)), 3.5f, 1f);
                    dl.AddRectFilled(dMin + new Vector2(2f, 1f), new Vector2(dMax.x - 2f, dMin.y + 4f), MsrImGuiStyle.ToU32(ramTierCol), 1f);

                    string rLbl = $"R{ramNum}";
                    string tLbl = ramOcc ? $"T{ramSlot.InstalledTier}" : string.Empty;
                    float rLblW = ImGui.CalcTextSize(rLbl).x;
                    float tLblW = ramOcc ? ImGui.CalcTextSize(tLbl).x : 0f;
                    bool showTierInline = ramOcc && dimmW >= (rLblW + tLblW + 14f);

                    dl.AddText(new Vector2(dMin.x + 5f, dMin.y + 6f),
                        MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth(rLbl, Mathf.Max(16f, dimmW - 10f)));
                    if (showTierInline)
                    {
                        dl.AddText(new Vector2(dMax.x - tLblW - 5f, dMin.y + 6f),
                            MsrImGuiStyle.ToU32(ramTierCol), tLbl);
                    }

                    string capStr = "—";
                    if (ramOcc)
                    {
                        MsrRamSpec rSpec = MsrHardwareSpecs.GetRam(ramSlot.InstalledTier);
                        string fullCap = $"{rSpec.CapacityGb} GB";
                        capStr = ImGui.CalcTextSize(fullCap).x <= (dimmW - 10f) ? fullCap : $"{rSpec.CapacityGb}G";
                    }
                    dl.AddText(new Vector2(dMin.x + 5f, dMin.y + 8f + lineH),
                        MsrImGuiStyle.ToU32(ramOcc ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth(capStr, Mathf.Max(16f, dimmW - 10f)));
                }
            }

            float totalSocketBlockH = (twoColSockets || cpuSlots == 1) ? panelH : (panelH * cpuSlots + 8f * (cpuSlots - 1));
            ImGui.SetCursorScreenPos(new Vector2(origin.x, origin.y + totalSocketBlockH));
            ImGui.Dummy(Vector2.zero);

            if (gpuSlots <= 0)
                return;

            ImGui.Spacing();

            int gpuCols = availW >= 460f ? Mathf.Min(4, gpuSlots) : Mathf.Min(2, gpuSlots);
            const float gpuGap = 8f;
            float gpuW = Mathf.Max(90f, Mathf.Floor((availW - gpuGap * (gpuCols - 1)) / gpuCols));
            float gpuH = Mathf.Ceil(lineH * 2.1f + 16f);
            Vector2 gpuOrigin = ImGui.GetCursorScreenPos();

            for (int g = 0; g < gpuSlots; g++)
            {
                int col = g % gpuCols;
                int row = g / gpuCols;
                int gpuIdx = gpuStart + g;
                MsrSlotSnapshot gpuSlot = gpuIdx < unit.Slots.Count ? unit.Slots[gpuIdx] : null;

                Vector2 gMin = gpuOrigin + new Vector2(col * (gpuW + gpuGap), row * (gpuH + gpuGap));
                Vector2 gMax = gMin + new Vector2(gpuW, gpuH);

                ImGui.SetCursorScreenPos(gMin);
                ImGui.PushID(gpuIdx);
                ImGui.InvisibleButton("##GpuBay", new Vector2(gpuW, gpuH));
                bool gpuHov = ImGui.IsItemHovered();
                if (gpuHov && MsrUiRuntime.CursorVisible)
                    MsrHardwareVisuals.SetHardwareSlotHint(gpuSlot, unit.Kind);
                ImGui.PopID();

                bool gpuOcc = gpuSlot != null && gpuSlot.IsOccupied;
                Vector4 gpuTierCol = gpuOcc ? MsrImGuiStyle.GetTierVec(gpuSlot.InstalledTier) : MsrImGuiStyle.BorderSubtle;
                dl.AddRectFilled(gMin, gMax, MsrImGuiStyle.ToU32(gpuHov ? MsrImGuiStyle.CardHoverBg : (gpuOcc ? MsrImGuiStyle.CardBg : MsrImGuiStyle.ChildBg)), 4f);
                dl.AddRect(gMin, gMax, MsrImGuiStyle.ToU32(gpuHov ? gpuTierCol : (gpuOcc ? MsrImGuiStyle.Border : MsrImGuiStyle.BorderSubtle)), 4f, 1f);
                dl.AddRectFilled(gMin + new Vector2(1f, 3f), new Vector2(gMin.x + 5f, gMax.y - 3f), MsrImGuiStyle.ToU32(gpuTierCol), 1.5f);

                string gpuTag = gpuOcc ? $"T{gpuSlot.InstalledTier}" : "EMPTY";
                float gpuTagW = ImGui.CalcTextSize(gpuTag).x;
                float gLeft = gMin.x + 10f;
                dl.AddText(new Vector2(gLeft, gMin.y + 6f),
                    MsrImGuiStyle.ToU32(gpuOcc ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted),
                    MsrImGuiWidgets.TruncateToWidth($"GPU {g + 1}", Mathf.Max(30f, gpuW - gpuTagW - 22f)));
                dl.AddText(new Vector2(gMax.x - gpuTagW - 8f, gMin.y + 6f),
                    MsrImGuiStyle.ToU32(gpuOcc ? gpuTierCol : MsrImGuiStyle.TextMuted), gpuTag);

                string gpuLine2 = "— Empty PCIe —";
                if (gpuOcc)
                {
                    MsrGpuSpec gSpec = MsrHardwareSpecs.GetGpu(gpuSlot.InstalledTier);
                    string longSpec = $"{gSpec.Cores}p@{gSpec.ClockGhz:F1}G · {gSpec.VramGb}G VRAM";
                    gpuLine2 = ImGui.CalcTextSize(longSpec).x <= (gpuW - 18f)
                        ? longSpec
                        : $"{gSpec.Cores}p · {gSpec.VramGb}G";
                }
                dl.AddText(new Vector2(gLeft, gMin.y + 8f + lineH),
                    MsrImGuiStyle.ToU32(gpuOcc ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted),
                    MsrImGuiWidgets.TruncateToWidth(gpuLine2, Mathf.Max(30f, gpuW - 18f)));
            }

            int gpuRows = (gpuSlots + gpuCols - 1) / gpuCols;
            float totalGpuH = gpuRows * gpuH + (gpuRows - 1) * gpuGap;
            ImGui.SetCursorScreenPos(new Vector2(gpuOrigin.x, gpuOrigin.y + totalGpuH));
            ImGui.Dummy(Vector2.zero);
        }

        private static void DrawStorageBaysHeader(MsrUnitSnapshot unit, float rightInset)
        {
            bool hasFailed = unit.FailedDriveCount > 0;
            bool hasWarn = unit.WarnDriveCount > 0;
            bool hasRebuilding = unit.ArrayRebuildingBayIndex >= 0 || unit.ArrayHealth == MsrArrayHealth.Rebuilding;
            bool isEmpty = unit.SsdCount == 0 || unit.ArrayHealth == MsrArrayHealth.Empty;
            bool offline = unit.ArrayHealth == MsrArrayHealth.Offline;
            bool degraded = unit.ArrayHealth == MsrArrayHealth.Degraded;

            string summary = $"{unit.HealthySsdCount}/{unit.SsdCount} SSDs healthy";
            if (hasFailed) summary += $" · {unit.FailedDriveCount} dead";
            if (hasWarn) summary += $" · {unit.WarnDriveCount} worn";
            if (isEmpty) summary = "No SSDs installed";

            string badge = isEmpty ? "EMPTY"
                         : offline ? "OFFLINE"
                         : hasRebuilding ? $"RESILVER {unit.ArrayRebuildProgress01 * 100f:F0}%"
                         : degraded ? "DEGRADED"
                         : hasFailed ? "SSD FAULT"
                         : hasWarn ? "SMART WARN"
                         : MsrStorageArrayMath.FormatRaidModeShort(unit.ArrayMode);
            Vector4 badgeCol = isEmpty ? MsrImGuiStyle.TextMuted
                             : offline ? MsrImGuiStyle.StatusErr
                             : hasRebuilding ? MsrImGuiStyle.AccentCyan
                             : degraded ? MsrImGuiStyle.StatusWarn
                             : hasFailed ? MsrImGuiStyle.StatusErr
                             : hasWarn || unit.ArrayMode == MsrRaidMode.Jbod ? MsrImGuiStyle.StatusWarn
                             : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.BadgedSectionHeader(
                "SSD BAYS",
                summary,
                badge,
                badgeCol,
                "NVMe SSDs can be hot-swapped at the rack front while the VDEV runs. Standby hot spares incur 0 wear.",
                MsrImGuiStyle.UnitStorage,
                rightInset: rightInset);
            ImGui.Spacing();
        }

        /// <summary>Plain word for what an SSD bay does.</summary>
        public static string BayRoleName(MsrBayRole role)
        {
            switch (role)
            {
                case MsrBayRole.Data:          return "Data";
                case MsrBayRole.Parity:        return "Parity";
                case MsrBayRole.Mirror:        return "Mirror";
                case MsrBayRole.HotSpare:      return "Spare";
                case MsrBayRole.Rebuilding:    return "Rebuild";
                case MsrBayRole.Failed:
                case MsrBayRole.EvictedFailed: return "Dead";
                case MsrBayRole.Unassigned:    return "Unused";
                default:                       return "Empty";
            }
        }

        /// <summary>
        /// The 8 SSD bays as compact cards: bay + tier, what it does, capacity + SMART. Speed, wear rate and life are in the
        /// hover hint. <paramref name="showHeader"/> false when the caller already shows shelf status and SSD count.
        /// </summary>
        public static void DrawStorageDriveBays(MsrUnitSnapshot unit, bool unitActive, float uLoad,
            float rightInset = 0f, bool showHeader = true)
        {
            if (unit == null) return;

            if (showHeader) DrawStorageBaysHeader(unit, rightInset);

            float availW = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - rightInset);
            float lineH = MsrImGuiWidgets.LineHeight;
            int cols = availW >= 520f ? 8 : 4;
            const float gap = 6f;
            float cardW = Mathf.Max(46f, Mathf.Floor((availW - gap * (cols - 1)) / cols));
            float cardH = Mathf.Ceil(lineH * 3f + 27f);
            bool showCapacity = cardW - 10f >= ImGui.CalcTextSize("12 TB 100%").x; // SMART wins when both don't fit
            Vector2 origin = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            for (int b = 0; b < MsrStorageServer.DriveBayCount; b++)
            {
                int col = b % cols;
                int row = b / cols;
                MsrSlotSnapshot ss = b < unit.Slots.Count ? unit.Slots[b] : null;
                Vector2 bMin = origin + new Vector2(col * (cardW + gap), row * (cardH + gap));
                Vector2 bMax = bMin + new Vector2(cardW, cardH);

                ImGui.SetCursorScreenPos(bMin);
                ImGui.PushID(b);
                ImGui.InvisibleButton("##SsdBay", new Vector2(cardW, cardH));
                bool hovered = ImGui.IsItemHovered();
                if (hovered && MsrUiRuntime.CursorVisible)
                    MsrHardwareVisuals.SetHardwareSlotHint(ss, MsrUnitKind.Storage2U);
                ImGui.PopID();

                bool occ = ss != null && ss.IsOccupied;
                int smartPct = occ ? ss.SmartHealthPct : 100;
                MsrBayRole role = occ ? ss.BayRole : MsrBayRole.Empty;
                bool isEvicted = role == MsrBayRole.EvictedFailed;
                bool isSpare = role == MsrBayRole.HotSpare;
                bool isRebuilding = role == MsrBayRole.Rebuilding;
                bool isFailed = occ && (smartPct == 0 || role == MsrBayRole.Failed || isEvicted);
                bool isWarn = occ && !isFailed && smartPct > 0 && smartPct < 15;
                Vector4 tierCol = occ ? MsrImGuiStyle.GetTierVec(ss.InstalledTier) : MsrImGuiStyle.BorderSubtle;
                Vector4 roleAccent = isEvicted || isFailed ? MsrImGuiStyle.StatusErr
                                   : isRebuilding ? MsrImGuiStyle.AccentCyan
                                   : isSpare ? MsrImGuiStyle.TextMuted
                                   : isWarn ? MsrImGuiStyle.StatusWarn
                                   : tierCol;
                Vector4 stateBorder = isFailed ? MsrImGuiStyle.StatusErr
                                    : isRebuilding ? MsrImGuiStyle.AccentCyan
                                    : isWarn   ? MsrImGuiStyle.StatusWarn
                                    : occ      ? MsrImGuiStyle.Border
                                    : MsrImGuiStyle.BorderSubtle;

                dl.AddRectFilled(bMin, bMax, MsrImGuiStyle.ToU32(hovered ? MsrImGuiStyle.CardHoverBg : (occ ? MsrImGuiStyle.CardBg : MsrImGuiStyle.ChildBg)), 4f);
                dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(hovered ? roleAccent : stateBorder), 4f, (isFailed || isWarn || isRebuilding) ? 1.5f : 1f);
                dl.AddRectFilled(bMin + new Vector2(1f, 1f), new Vector2(bMax.x - 1f, bMin.y + 5f),
                    MsrImGuiStyle.ToU32(roleAccent), 1.5f);

                float innerW = Mathf.Max(20f, cardW - 10f);
                float xPad = bMin.x + 5f;
                string bayLbl = cardW >= 78f ? $"Bay {b + 1}" : $"B{b + 1}";

                if (occ)
                {
                    string tierTag = $"T{ss.InstalledTier}";
                    float tierW = ImGui.CalcTextSize(tierTag).x;
                    float bayMaxW = Mathf.Max(16f, innerW - tierW - 4f);
                    dl.AddText(new Vector2(xPad, bMin.y + 8f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth(bayLbl, bayMaxW));
                    dl.AddText(new Vector2(bMax.x - 5f - tierW, bMin.y + 8f), MsrImGuiStyle.ToU32(tierCol), tierTag);

                    string roleTxt = isFailed ? "Dead"
                        : isRebuilding && unit.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex ? "Format"
                        : BayRoleName(role == MsrBayRole.Empty ? MsrBayRole.Data : role);
                    Vector4 roleCol = isFailed ? MsrImGuiStyle.StatusErr
                                    : isRebuilding ? MsrImGuiStyle.AccentCyan
                                    : isSpare || role == MsrBayRole.Unassigned ? MsrImGuiStyle.TextMuted
                                    : MsrImGuiStyle.TextPrimary;
                    float row2Y = bMin.y + 10f + lineH;
                    dl.AddText(new Vector2(xPad, row2Y), MsrImGuiStyle.ToU32(roleCol), MsrImGuiWidgets.TruncateToWidth(roleTxt, innerW));

                    // Fast wearers are worth knowing about; slow ones are only in the hover hint
                    if (!isFailed && !isSpare && ss.WearRateTag == "FAST")
                    {
                        float fastBudget = innerW - ImGui.CalcTextSize(roleTxt).x - 6f;
                        string fastTxt = ImGui.CalcTextSize("fast wear").x <= fastBudget ? "fast wear" : "+wear";
                        float fastW = ImGui.CalcTextSize(fastTxt).x;
                        if (fastW <= fastBudget)
                            dl.AddText(new Vector2(bMax.x - 5f - fastW, row2Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.StatusWarn), fastTxt);
                    }

                    Vector4 healthCol = isFailed ? MsrImGuiStyle.StatusErr
                                      : isRebuilding ? MsrImGuiStyle.AccentCyan
                                      : isSpare ? MsrImGuiStyle.TextMuted
                                      : isWarn   ? MsrImGuiStyle.StatusWarn
                                      : !unitActive ? MsrImGuiStyle.StatusOff
                                      : smartPct < 30 ? new Vector4(0.68f, 0.82f, 0.30f, 1f)
                                      : (uLoad > 0.05f ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusOk);

                    float row3Y = bMin.y + 12f + lineH * 2f;
                    if (isFailed)
                    {
                        dl.AddText(new Vector2(xPad, row3Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary),
                            MsrImGuiWidgets.TruncateToWidth(ImGui.CalcTextSize("Replace SSD").x <= innerW ? "Replace SSD" : "Replace", innerW));
                    }
                    else
                    {
                        string pctTxt = isRebuilding ? $"{unit.ArrayRebuildProgress01 * 100f:F0}%" : $"{smartPct}%";
                        float pctX = showCapacity ? bMax.x - 5f - ImGui.CalcTextSize(pctTxt).x : xPad;
                        if (showCapacity)
                            dl.AddText(new Vector2(xPad, row3Y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                                $"{MsrHardwareSpecs.GetDrive(ss.InstalledTier).CapacityTb:F0} TB");
                        dl.AddText(new Vector2(pctX, row3Y),
                            MsrImGuiStyle.ToU32(isRebuilding ? MsrImGuiStyle.AccentCyan : isWarn ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary),
                            pctTxt);
                    }

                    // Live SMART or Rebuild progress bar along bottom edge
                    Vector2 barMin = new Vector2(xPad, bMax.y - 9f);
                    Vector2 barMax = new Vector2(bMax.x - 5f, bMax.y - 4f);
                    dl.AddRectFilled(barMin, barMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 1.5f);
                    if (isFailed)
                    {
                        dl.AddRect(barMin, barMax, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.StatusErr, 0.70f), 1.5f, 1f);
                    }
                    else
                    {
                        float frac = isRebuilding ? Mathf.Clamp01(unit.ArrayRebuildProgress01) : (smartPct / 100f);
                        float barW = barMax.x - barMin.x;
                        float fillW = Mathf.Max(2f, Mathf.Round(barW * frac));
                        dl.AddRectFilled(barMin, new Vector2(Mathf.Min(barMax.x, barMin.x + fillW), barMax.y),
                            MsrImGuiStyle.WithAlpha(healthCol, 0.92f), 1.5f);
                    }
                }
                else
                {
                    dl.AddText(new Vector2(xPad, bMin.y + 8f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth(bayLbl, innerW));
                    dl.AddText(new Vector2(xPad, bMin.y + 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth("Empty", innerW));
                }
            }

            int rows = (MsrStorageServer.DriveBayCount + cols - 1) / cols;
            float totalH = rows * cardH + (rows - 1) * gap;
            ImGui.SetCursorScreenPos(new Vector2(origin.x, origin.y + totalH));
            ImGui.Dummy(Vector2.zero);
        }

        public static void DrawNetworkModuleBays(MsrConsoleContext ctx, MsrUnitSnapshot unit)
        {
            if (ctx == null || ctx.Snapshot == null || unit == null) return;
            MsrNetworkSnapshot snap = ctx.Snapshot;

            int bayCount = Mathf.Max(1, unit.TotalSlots > 0 ? unit.TotalSlots : MsrNetworkChassis.ModuleBayCount);
            string headerTitle;
            string netBadge;
            string bayHelp;
            string emptyAccepts;
            switch (unit.Kind)
            {
                case MsrUnitKind.AccessSwitch1U:
                    headerTitle = "HOT-SWAP ACCESS SWITCH MODULE BAYS";
                    netBadge = $"{unit.LanCount}/{bayCount} LAN Switch Modules";
                    bayHelp = "2 dedicated front hot-swap bays — accepts LAN Switch Modules (T1–T4) for server access ports and uplinks.";
                    emptyAccepts = "LAN Switch (T1–T4)";
                    break;
                case MsrUnitKind.CoreSwitch2U:
                    headerTitle = "HOT-SWAP CORE SPINE SWITCH BAYS";
                    netBadge = $"{unit.LanCount}/{bayCount} Core Fabric Modules";
                    bayHelp = "4 high-speed spine bays — accepts LAN Switch Modules (T1–T4) operating in Core Trunk & Backplane mode.";
                    emptyAccepts = "LAN Switch (Core Mode)";
                    break;
                case MsrUnitKind.WanRouter1U:
                    headerTitle = "HOT-SWAP WAN EDGE UPLINK BAYS";
                    netBadge = $"{unit.WanCount}/{bayCount} WAN Uplink Modules";
                    bayHelp = "2 dedicated WAN edge bays — accepts WAN Uplink Modules (T1–T4) paired with orbital Satellite Dishes.";
                    emptyAccepts = "WAN Uplink (T1–T4)";
                    break;
                case MsrUnitKind.FirewallAppliance1U:
                    headerTitle = "HOT-SWAP FIREWALL & CRYPTO MODULE BAYS";
                    netBadge = $"{unit.FirewallCount}/{bayCount} Firewall Modules";
                    bayHelp = "2 dedicated security bays — accepts Firewall & Crypto Modules (T1–T4) for Shared Perimeter or Dedicated Enclave DPI.";
                    emptyAccepts = "Firewall Mod (T1–T4)";
                    break;
                default:
                    headerTitle = "UNIVERSAL HOT-SWAP MODULE BAYS";
                    netBadge = unit.FirewallCount > 0
                        ? $"{unit.LanCount} LAN · {unit.WanCount} WAN · {unit.FirewallCount} FW"
                        : $"{unit.LanCount} LAN · {unit.WanCount} WAN";
                    bayHelp = "4 universal front bays — hot-plug LAN Switch, WAN Uplink, or Firewall modules live in the rack.";
                    emptyAccepts = "LAN / WAN / FW";
                    break;
            }

            MsrImGuiWidgets.BadgedSectionHeader(
                headerTitle,
                netBadge,
                "FRONT HOT-SWAP",
                MsrImGuiStyle.StatusOk,
                bayHelp,
                MsrImGuiStyle.UnitNetwork);
            ImGui.Spacing();

            float availW = ImGui.GetContentRegionAvail().x;
            float lineH = MsrImGuiWidgets.LineHeight;
            int cols = Mathf.Min(bayCount, availW >= 500f ? 4 : 2);
            const float gap = 8f;
            float cardW = Mathf.Max(110f, Mathf.Floor((availW - gap * (cols - 1)) / cols));
            float cardH = Mathf.Ceil(lineH * 3.5f + 28f);
            Vector2 origin = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            MsrFirewallAppliance fwAppliance = unit.UnitRef as MsrFirewallAppliance;
            long primaryFwId = (snap.PrimaryFirewallEndpoint ?? snap.PrimaryFirewall)?.FirewallRefId ?? 0L;

            for (int b = 0; b < bayCount; b++)
            {
                int col = b % cols;
                int row = b / cols;
                MsrSlotSnapshot ss = b < unit.Slots.Count ? unit.Slots[b] : null;
                Vector2 bMin = origin + new Vector2(col * (cardW + gap), row * (cardH + gap));
                Vector2 bMax = bMin + new Vector2(cardW, cardH);

                ImGui.SetCursorScreenPos(bMin);
                ImGui.PushID(b);
                bool bayClicked = ImGui.InvisibleButton("##NetBay", new Vector2(cardW, cardH));
                bool hovered = ImGui.IsItemHovered();
                if (hovered && MsrUiRuntime.CursorVisible)
                    MsrHardwareVisuals.SetHardwareSlotHint(ss, unit.Kind);
                ImGui.PopID();

                bool occ = ss != null && ss.IsOccupied;
                bool isFw = occ && ss.InstalledKind == MsrComponentKind.FirewallModule;
                if (bayClicked && isFw)
                    ctx.OpenSiteSecurity(snap != null ? snap.ScopeId : 0L);

                MsrHardwareVisuals.GetNetworkBayVisual(ss, out Vector4 bayAccent, out Vector4 bayFill, out _, out _);
                dl.AddRectFilled(bMin, bMax, MsrImGuiStyle.ToU32(hovered ? MsrImGuiStyle.CardHoverBg : (occ ? MsrImGuiStyle.CardBg : MsrImGuiStyle.ChildBg)), 4f);
                dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(hovered ? (isFw ? MsrImGuiStyle.StatusErr : bayAccent) : (occ ? MsrImGuiStyle.Border : MsrImGuiStyle.BorderSubtle)), 4f, 1f);
                dl.AddRectFilled(bMin + new Vector2(1f, 1f), new Vector2(bMax.x - 1f, bMin.y + 5f),
                    MsrImGuiStyle.ToU32(occ ? bayAccent : MsrImGuiStyle.BorderSubtle), 1.5f);
                if (occ)
                {
                    dl.AddRectFilled(bMin + new Vector2(1f, 5f), new Vector2(bMin.x + 4.5f, bMax.y - 3f),
                        MsrImGuiStyle.ToU32(bayFill), 1f);
                }

                float innerLeft = bMin.x + 10f;
                float innerRight = bMax.x - 8f;
                float innerW = Mathf.Max(40f, innerRight - innerLeft);

                bool isPrimaryFw = isFw && ((fwAppliance != null && fwAppliance.ReferenceId == primaryFwId) ||
                                            (ss.FirewallRef != null && ss.FirewallRef.ReferenceId == primaryFwId));
                string tagRight = isFw
                    ? (fwAppliance != null && fwAppliance.IsDedicated ? $"DED T{ss.InstalledTier}" : (isPrimaryFw ? $"PRI T{ss.InstalledTier}" : $"FW T{ss.InstalledTier}"))
                    : (occ ? $"T{ss.InstalledTier}" : "EMPTY");
                Vector4 tagCol = isFw ? MsrImGuiStyle.StatusErr : (occ ? bayFill : MsrImGuiStyle.TextMuted);
                float tagW = ImGui.CalcTextSize(tagRight).x;

                dl.AddText(new Vector2(innerLeft, bMin.y + 8f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                    MsrImGuiWidgets.TruncateToWidth($"MOD {b + 1}", Mathf.Max(28f, innerW - tagW - 8f)));
                dl.AddText(new Vector2(innerRight - tagW, bMin.y + 8f), MsrImGuiStyle.ToU32(tagCol), tagRight);

                if (isFw)
                {
                    MsrFirewallSpec fwSpec = MsrHardwareSpecs.GetFirewall(ss.InstalledTier);
                    string fwId = fwAppliance != null ? fwAppliance.MgmtNetworkId
                                : ss.FirewallRef != null ? ss.FirewallRef.MgmtNetworkId
                                : "Firewall";
                    dl.AddText(new Vector2(innerLeft, bMin.y + 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                        MsrImGuiWidgets.TruncateToWidth(fwAppliance != null ? $"{fwSpec.InspectedGbps:F0}G DPI · {fwId}" : $"ID: {fwId}", innerW));

                    IMsrFirewallEndpoint ep = (IMsrFirewallEndpoint)fwAppliance ?? ss.FirewallRef;
                    string fwState = ep != null
                        ? $"PIN {(ep.HasPin ? "ON" : "OFF")} · WiFi {(ep.WirelessEnabled ? (ep.HideNetworkId ? "HIDE" : "ON") : "OFF")}"
                        : "Security & Wireless";
                    dl.AddText(new Vector2(innerLeft, bMin.y + 12f + lineH * 2f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary),
                        MsrImGuiWidgets.TruncateToWidth(fwState, innerW));

                    Vector2 pillMin = new Vector2(bMin.x + 8f, bMax.y - lineH - 9f);
                    Vector2 pillMax = new Vector2(bMax.x - 8f, bMax.y - 5f);
                    float pillW = Mathf.Max(30f, pillMax.x - pillMin.x);
                    float pillH = Mathf.Max(lineH, pillMax.y - pillMin.y);
                    dl.AddRectFilled(pillMin, pillMax, MsrImGuiStyle.ToU32(hovered ? MsrImGuiStyle.TonePrimary.Hover : MsrImGuiStyle.TonePrimary.Normal), 3.5f);
                    dl.AddRect(pillMin, pillMax, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentCyan, 0.75f), 3.5f, 1f);
                    string btnTxt = MsrImGuiWidgets.TruncateToWidth("Configure Security ->", pillW - 8f);
                    float btnTxtW = ImGui.CalcTextSize(btnTxt).x;
                    dl.AddText(new Vector2(pillMin.x + Mathf.Max(4f, Mathf.Floor((pillW - btnTxtW) * 0.5f)),
                        pillMin.y + Mathf.Floor((pillH - lineH) * 0.5f)),
                        MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), btnTxt);
                }
                else if (ss != null && ss.InstalledKind == MsrComponentKind.LanModule)
                {
                    MsrLanSpec lanSpec = MsrHardwareSpecs.GetLan(ss.InstalledTier);
                    if (unit.Kind == MsrUnitKind.CoreSwitch2U)
                    {
                        dl.AddText(new Vector2(innerLeft, bMin.y + 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.UnitNetwork),
                            MsrImGuiWidgets.TruncateToWidth("Core Spine Module", innerW));
                        dl.AddText(new Vector2(innerLeft, bMin.y + 12f + lineH * 2f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth($"+{lanSpec.CoreTrunkPorts} Trunks · {lanSpec.CoreBackplaneGbps:F0}G", innerW));
                    }
                    else if (unit.Kind == MsrUnitKind.AccessSwitch1U)
                    {
                        dl.AddText(new Vector2(innerLeft, bMin.y + 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.UnitNetwork),
                            MsrImGuiWidgets.TruncateToWidth("Access Switch", innerW));
                        dl.AddText(new Vector2(innerLeft, bMin.y + 12f + lineH * 2f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth($"+{lanSpec.AccessServerPorts} Ports · {lanSpec.AccessUplinkGbps:F0}G Up", innerW));
                    }
                    else
                    {
                        dl.AddText(new Vector2(innerLeft, bMin.y + 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.UnitNetwork),
                            MsrImGuiWidgets.TruncateToWidth("LAN Switch", innerW));
                        dl.AddText(new Vector2(innerLeft, bMin.y + 12f + lineH * 2f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth($"+{lanSpec.MaxServers} Srv · {lanSpec.FabricGbps:F0} Gbps", innerW));
                    }
                }
                else if (ss != null && ss.InstalledKind == MsrComponentKind.WanModule)
                {
                    MsrWanSpec wanSpec = MsrHardwareSpecs.GetWan(ss.InstalledTier);
                    dl.AddText(new Vector2(innerLeft, bMin.y + 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentCyan),
                        MsrImGuiWidgets.TruncateToWidth("WAN Uplink", innerW));
                    dl.AddText(new Vector2(innerLeft, bMin.y + 12f + lineH * 2f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                        MsrImGuiWidgets.TruncateToWidth($"+{wanSpec.BandwidthGbps:F0} Gbps · {wanSpec.LatencyMs}ms", innerW));
                }
                else
                {
                    dl.AddText(new Vector2(innerLeft, bMin.y + 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth("— Empty Bay —", innerW));
                    dl.AddText(new Vector2(innerLeft, bMin.y + 12f + lineH * 2f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth(emptyAccepts, innerW));
                }
            }

            int rows = (bayCount + cols - 1) / cols;
            float totalH = rows * cardH + (rows - 1) * gap;
            ImGui.SetCursorScreenPos(new Vector2(origin.x, origin.y + totalH));
            ImGui.Dummy(Vector2.zero);
        }

        /// <summary>
        /// Interactive 2x4 Twin-Node Blade Bay Grid for a 4U Blade Enclosure in Pane 3.
        /// Clicking any populated bay jumps directly into that Blade's motherboard &amp; VM inspector.
        /// </summary>
        public static void DrawBladeEnclosureBays(MsrConsoleContext ctx, MsrRackSnapshot parentRack, MsrUnitSnapshot enclosure)
        {
            if (ctx == null || parentRack == null || enclosure == null || enclosure.Blades == null) return;

            bool rackActive = parentRack.IsOnline && !parentRack.IsHalted;
            MsrImGuiWidgets.BadgedSectionHeader(
                "FRONT HOT-SWAP TWIN-NODE BLADE BAYS (2×4)",
                $"{enclosure.SeatedBladeCount} / 8 Seated  ·  {enclosure.LanPortDemand} LAN Port(s)",
                "FRONT HOT-SWAP",
                MsrImGuiStyle.StatusOk,
                "8 universal horizontal bays — snap a populated Blade (S1, H2, or G1) into any empty bay in Placement Mode, or hold a Screwdriver (0.65 s) to eject a seated blade. Click any populated bay below to inspect its motherboard and hosted VMs.",
                MsrImGuiStyle.UnitCompute);
            ImGui.Spacing();

            float availW = ImGui.GetContentRegionAvail().x;
            float lineH = MsrImGuiWidgets.LineHeight;
            const int rows = 4;
            const float gap = 8f;
            float cardW = Mathf.Max(140f, Mathf.Floor((availW - gap) * 0.5f));
            float cardH = Mathf.Ceil(lineH * 3.1f + 22f);
            Vector2 origin = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            for (int b = 0; b < RackSpecs.BladeBayCount; b++)
            {
                int col = b & 1;
                int row = b >> 1;
                MsrUnitSnapshot blade = b < enclosure.Blades.Length ? enclosure.Blades[b] : null;
                Vector2 bMin = origin + new Vector2(col * (cardW + gap), row * (cardH + gap));
                Vector2 bMax = bMin + new Vector2(cardW, cardH);

                ImGui.SetCursorScreenPos(bMin);
                ImGui.PushID(b);
                bool clicked = ImGui.InvisibleButton("##BladeEncBay", new Vector2(cardW, cardH));
                bool hovered = ImGui.IsItemHovered();
                ImGui.PopID();

                if (blade != null)
                {
                    if (clicked)
                        ctx.SelectedUnitId = blade.ReferenceId;

                    Vector4 bCol = MsrImGuiStyle.GetBladeKindVec(blade.BladeKind);
                    MsrHostVmStats hs = rackActive ? MsrConsoleFormatters.GetHostVmStats(blade.ReferenceId) : default;
                    bool bladeLocated = MsrLocateBeacon.IsTargetUnit(blade.ReferenceId) && MsrLocateBeacon.IsBlinkPhaseOn;

                    dl.AddRectFilled(bMin, bMax, MsrImGuiStyle.ToU32(hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.CardBg), 4f);
                    dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(bladeLocated ? MsrImGuiStyle.AccentCyan : (hovered ? bCol : MsrImGuiStyle.Border)), 4f, bladeLocated ? 1.8f : 1f);
                    dl.AddRectFilled(bMin + new Vector2(1f, 3f), new Vector2(bMin.x + 5f, bMax.y - 3f), MsrImGuiStyle.ToU32(bCol), 1.5f);

                    float xL = bMin.x + 11f;
                    float xR = bMax.x - 9f;
                    float innerW = Mathf.Max(40f, xR - xL);

                    string codeTag = $"B{b + 1} · {MsrConsoleFormatters.FormatBladeTypeCode(blade.BladeKind)}";
                    string grpTag = string.IsNullOrEmpty(blade.GroupName) ? "Unassigned" : blade.GroupName;
                    float grpW = ImGui.CalcTextSize(grpTag).x;

                    dl.AddText(new Vector2(xL, bMin.y + 6f), MsrImGuiStyle.ToU32(bCol), codeTag);
                    float nameStartX = xL + ImGui.CalcTextSize(codeTag).x + 8f;
                    float nameMaxW = Mathf.Max(20f, xR - nameStartX - grpW - 10f);
                    if (nameMaxW >= 24f)
                    {
                        dl.AddText(new Vector2(nameStartX, bMin.y + 6f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth(blade.DisplayName, nameMaxW));
                    }
                    dl.AddText(new Vector2(xR - grpW, bMin.y + 6f),
                        MsrImGuiStyle.ToU32(string.IsNullOrEmpty(blade.GroupName) ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.AccentOrange),
                        grpTag);

                    string specLine = blade.Specs.GpuCores > 0
                        ? $"{blade.Specs.CpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(blade.Specs.RamGb)} · {blade.Specs.GpuCores}p GPU ({blade.Specs.GpuVramGb}G)"
                        : $"{blade.Specs.CpuCores} pCPU ({MsrHardwareSpecs.FormatCpuFreqMhz(blade.Specs.CpuMhz)}) · {MsrHardwareSpecs.FormatCapacityGb(blade.Specs.RamGb)}";
                    dl.AddText(new Vector2(xL, bMin.y + 8f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary),
                        MsrImGuiWidgets.TruncateToWidth(specLine, innerW));

                    string vmLine = rackActive
                        ? (hs.VmCount > 0 ? $"{hs.VmCount} VM(s) · Load {hs.UnitLoad * 100f:F0}%" : "Online · Idle")
                        : "Rack Offline";
                    Vector4 vmCol = hs.AnyDegradedVm ? MsrImGuiStyle.StatusErr
                                  : hs.VmCount > 0 ? MsrImGuiStyle.AccentCyan
                                  : MsrImGuiStyle.TextMuted;
                    dl.AddText(new Vector2(xL, bMin.y + 10f + lineH * 2f), MsrImGuiStyle.ToU32(vmCol),
                        MsrImGuiWidgets.TruncateToWidth(vmLine, innerW));

                    // Slim live load bar along bottom edge
                    float barY1 = bMax.y - 4.5f;
                    float barY2 = bMax.y - 1.5f;
                    dl.AddRectFilled(new Vector2(xL, barY1), new Vector2(xR, barY2), MsrImGuiStyle.WithAlpha(MsrImGuiStyle.ChildBg, 0.90f), 1.5f);
                    float fillW = Mathf.Round((xR - xL) * Mathf.Clamp01(hs.AnyDegradedVm ? Mathf.Max(hs.UnitLoad, 0.25f) : hs.UnitLoad));
                    if (fillW >= 2f)
                    {
                        Vector4 lCol = hs.AnyDegradedVm ? MsrImGuiStyle.StatusErr : (hs.UnitLoad > 0.85f ? MsrImGuiStyle.StatusWarn : bCol);
                        dl.AddRectFilled(new Vector2(xL, barY1), new Vector2(xL + fillW, barY2), MsrImGuiStyle.WithAlpha(lCol, 0.92f), 1.5f);
                    }
                }
                else
                {
                    dl.AddRectFilled(bMin, bMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 4f);
                    dl.AddRect(bMin, bMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 4f, 1f);
                    float xL = bMin.x + 10f;
                    dl.AddText(new Vector2(xL, bMin.y + 6f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), $"B{b + 1} · EMPTY BAY");
                    dl.AddText(new Vector2(xL, bMin.y + 10f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth("Accepts Blade S1 / H2 / G1", Mathf.Max(40f, cardW - 18f)));
                }
            }

            float totalH = rows * cardH + (rows - 1) * gap;
            ImGui.SetCursorScreenPos(new Vector2(origin.x, origin.y + totalH));
            ImGui.Dummy(Vector2.zero);
        }
    }
}
