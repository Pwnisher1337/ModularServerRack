using System;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared MSR-VE Cluster summary card displaying role/HA/fault status pill, 3-metric
    /// CPU / RAM / SAN micro-bars, and live Production Contract or Living R&amp;D Lab fleet footer.
    /// Used across Overview and MSR-VE cluster overview grids.
    /// </summary>
    internal static class MsrClusterCard
    {
        public static float MeasureCardHeight() => Mathf.Ceil(MsrImGuiWidgets.LineHeight * 3f + 36f);

        public static bool Draw(
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string siteLabel,
            bool isRemote,
            int index,
            float width,
            float height)
        {
            if (snap == null || grp == null) return false;

            MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);
            MsrActiveContract dedLease = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
            bool isLab = grp.Role == MsrClusterRole.ResearchLab;
            bool floorBreached = dedLease != null && dedLease.IsDedicatedFloorBreached;
            string drsTag = grp.DrsMode == MsrClusterDrsMode.AutoLatencyAware ? "Auto-DRS" : "Manual";

            bool hasCritical = grp.IsSplitQuorumFault || grp.HasOverheatMember || floorBreached ||
                               alloc.IsSanFull || alloc.HasCpuContention || alloc.HasGpuContention;
            bool hasWarn = !hasCritical && (grp.HasOfflineMember || alloc.IsSanHigh || grp.HasSingleRackQuorumRisk || grp.MemberCount == 0);

            string statusTag;
            Vector4 statusCol;
            bool statusStrongBorder = false;

            if (grp.IsSplitQuorumFault)       { statusTag = "SPLIT QUORUM"; statusCol = MsrImGuiStyle.StatusErr; statusStrongBorder = true; }
            else if (grp.HasOverheatMember)   { statusTag = "HOT!";         statusCol = MsrImGuiStyle.StatusErr; statusStrongBorder = true; }
            else if (floorBreached)           { statusTag = "FLOOR!";       statusCol = MsrImGuiStyle.StatusErr; statusStrongBorder = true; }
            else if (alloc.IsSanFull)         { statusTag = "SAN FULL";     statusCol = MsrImGuiStyle.StatusErr; statusStrongBorder = true; }
            else if (alloc.HasCpuContention)  { statusTag = "CPU DELAY";    statusCol = MsrImGuiStyle.StatusErr; statusStrongBorder = true; }
            else if (alloc.HasGpuContention)  { statusTag = "GPU DELAY";    statusCol = MsrImGuiStyle.StatusErr; statusStrongBorder = true; }
            else if (alloc.IsSanHigh)         { statusTag = "SAN HIGH";     statusCol = MsrImGuiStyle.StatusWarn; statusStrongBorder = true; }
            else if (isLab)                   { statusTag = $"R&D LAB · {grp.OnlineComputeCount}/{grp.ComputeCount}"; statusCol = MsrImGuiStyle.AccentCyan; statusStrongBorder = true; }
            else if (dedLease != null)        { statusTag = "DEDICATED";    statusCol = MsrImGuiStyle.GetTierVec(4); statusStrongBorder = true; }
            else if (grp.HasQuorum)           { statusTag = $"{grp.OnlineComputeCount}/{grp.ComputeCount} HA"; statusCol = MsrImGuiStyle.AccentOrange; }
            else if (grp.ComputeCount == 0 && grp.StorageCount == 0) { statusTag = "EMPTY"; statusCol = MsrImGuiStyle.TextMuted; }
            else if (grp.ComputeCount == 1)   { statusTag = "1 HOST";       statusCol = MsrImGuiStyle.TextSecondary; }
            else                              { statusTag = $"{grp.OnlineComputeCount}/{grp.ComputeCount} NODES"; statusCol = MsrImGuiStyle.TextSecondary; }

            int clstColIdx = MsrHypervisorEngine.GetClusterColorIndex(snap.ScopeId, grp.GroupName);
            bool hasClstCol = MsrPaintColors.IsValid(clstColIdx);
            Vector4 stripeCol = hasCritical ? MsrImGuiStyle.StatusErr
                              : hasWarn ? MsrImGuiStyle.StatusWarn
                              : hasClstCol ? MsrPaintColors.GetReadableAccent(clstColIdx)
                              : isLab ? MsrImGuiStyle.AccentCyan
                              : dedLease != null ? MsrImGuiStyle.GetTierVec(4)
                              : MsrImGuiStyle.AccentOrange;

            Vector4 dotCol = hasCritical ? MsrImGuiStyle.StatusErr
                           : hasWarn ? MsrImGuiStyle.StatusWarn
                           : isLab ? MsrImGuiStyle.AccentCyan
                           : MsrImGuiStyle.StatusOk;

            float cpuFrac = grp.OnlineCpuMhz > 1f ? Mathf.Clamp01(alloc.TotalDemandCpuMhz / grp.OnlineCpuMhz) : 0f;
            float ramFrac = grp.OnlineRamGb > 0 ? Mathf.Clamp01(alloc.TotalUsedRamGb / (float)grp.OnlineRamGb) : 0f;
            float sanFrac = grp.OnlineStorageTb > 0.01f ? Mathf.Clamp01(alloc.LiveTotalStorageTb / grp.OnlineStorageTb) : 0f;

            Vector2 pMin = ImGui.GetCursorScreenPos();
            Vector2 pMax = new Vector2(pMin.x + width, pMin.y + height);
            bool clicked = ImGui.InvisibleButton($"##MsrClstCard_{index}_{snap.ScopeId}_{grp.GroupName}", new Vector2(width, height));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bgCol = hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.CardBg;
            // Severity is carried by the stripe + status pill; a red outline on top of both was triple-signalling
            Vector4 borderCol = hovered ? stripeCol
                              : hasCritical ? new Vector4(MsrImGuiStyle.StatusErr.x, MsrImGuiStyle.StatusErr.y, MsrImGuiStyle.StatusErr.z, 0.35f)
                              : MsrImGuiStyle.BorderSubtle;

            dl.AddRectFilled(pMin, pMax, MsrImGuiStyle.ToU32(bgCol), 5f);
            dl.AddRectFilled(pMin, new Vector2(pMin.x + 3.5f, pMax.y), MsrImGuiStyle.ToU32(stripeCol), 5f);
            dl.AddRect(pMin, pMax, MsrImGuiStyle.ToU32(borderCol), 5f, ImDrawFlags.None, 1f);
            if (hasClstCol)
                MsrPaintColors.DrawTopPaintRail(dl, pMin, pMax, clstColIdx, insetLeft: 10f, insetRight: 10f, height: 2f);

            const float padL = 13f;
            const float padR = 10f;
            float lh = MsrImGuiWidgets.LineHeight;
            float y1 = pMin.y + 8f;

            // Row 1: Cluster swatch (or health dot) + Cluster Name (+ Remote Site tag) + Right Status Pill
            float nameX;
            if (hasClstCol && !hasCritical)
            {
                float chipSz = Mathf.Clamp(Mathf.Floor(lh * 0.44f), 8f, 11f);
                float chipX = pMin.x + padL;
                float chipY = y1 + Mathf.Floor((lh - chipSz) * 0.5f);
                MsrPaintColors.DrawSwatchChip(dl, new Vector2(chipX, chipY), new Vector2(chipX + chipSz, chipY + chipSz), clstColIdx, 2f);
                nameX = chipX + chipSz + 6f;
            }
            else
            {
                dl.AddCircleFilled(new Vector2(pMin.x + padL + 3f, y1 + lh * 0.5f), 3.5f, MsrImGuiStyle.ToU32(dotCol));
                nameX = pMin.x + padL + 12f;
            }

            Vector2 pillTxtSz = ImGui.CalcTextSize(statusTag);
            float pillW = pillTxtSz.x + 12f;
            float pillH = lh + 3f;
            float pillX = pMax.x - padR - pillW;
            float pillY = y1 - 1.5f;

            Vector4 pillBg = new Vector4(statusCol.x, statusCol.y, statusCol.z, statusStrongBorder ? 0.16f : 0.08f);
            Vector4 pillBd = new Vector4(statusCol.x, statusCol.y, statusCol.z, statusStrongBorder ? 0.72f : 0.30f);
            dl.AddRectFilled(new Vector2(pillX, pillY), new Vector2(pillX + pillW, pillY + pillH), MsrImGuiStyle.ToU32(pillBg), 3f);
            dl.AddRect(new Vector2(pillX, pillY), new Vector2(pillX + pillW, pillY + pillH), MsrImGuiStyle.ToU32(pillBd), 3f, ImDrawFlags.None, 1f);
            dl.AddText(new Vector2(pillX + 6f, y1), MsrImGuiStyle.ToU32(statusCol), statusTag);

            string titleStr = isRemote && !string.IsNullOrEmpty(siteLabel) ? $"{grp.GroupName}  ({siteLabel})" : grp.GroupName;
            float nameBudget = Mathf.Max(60f, pillX - nameX - 8f);
            dl.AddText(new Vector2(nameX, y1), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), MsrImGuiWidgets.TruncateToWidth(titleStr, nameBudget));

            // Row 2: 3 Clean Micro-Bars (CPU · RAM · SAN)
            float y2 = y1 + lh + 9f;
            float innerW = width - padL - padR;
            const float barGap = 10f;
            float segW = Mathf.Floor((innerW - barGap * 2f) / 3f);

            MsrImGuiWidgets.DrawMiniPoolBar(dl, pMin.x + padL, y2, segW, "CPU", cpuFrac,
                grp.OnlineCpuCores > 0 ? $"{cpuFrac * 100f:F0}%" : "—",
                alloc.HasCpuContention ? MsrImGuiStyle.StatusErr : cpuFrac > 0.85f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute);

            MsrImGuiWidgets.DrawMiniPoolBar(dl, pMin.x + padL + segW + barGap, y2, segW, "RAM", ramFrac,
                grp.OnlineRamGb > 0 ? $"{ramFrac * 100f:F0}%" : "—",
                ramFrac > 0.90f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan);

            MsrImGuiWidgets.DrawMiniPoolBar(dl, pMin.x + padL + (segW + barGap) * 2f, y2, segW, "SAN", sanFrac,
                grp.OnlineStorageTb > 0.01f ? $"{sanFrac * 100f:F0}%" : "—",
                alloc.IsSanFull ? MsrImGuiStyle.StatusErr : alloc.IsSanHigh ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitStorage);

            // Row 3: Role-Accurate Workload Footer
            float y3 = pMax.y - lh - 7f;
            string footLeft;
            string footRight;
            Vector4 footLeftCol = MsrImGuiStyle.TextSecondary;
            Vector4 footRightCol = MsrImGuiStyle.TextMuted;

            if (isLab)
            {
                bool hasTel = MsrResearchEngine.TryGetGroupTelemetry(snap.ScopeId, grp.GroupName, out MsrGroupRdTelemetry rdTel);
                MsrResearchNode activeNode = MsrResearchEngine.GetActiveNode();
                if (hasTel && rdTel.RunningVmCount > 0)
                {
                    string proj = activeNode != null ? activeNode.ShortLabel : "Lab Fleet";
                    footLeft = rdTel.QueuedVmCount > 0
                        ? $"{proj} · {rdTel.RunningVmCount} Run, {rdTel.QueuedVmCount} Queued"
                        : $"{proj} · {rdTel.RunningVmCount} Lab VMs";
                    footLeftCol = MsrImGuiStyle.AccentCyan;
                    footRight = $"{rdTel.RpPerSec * MsrDifficultyProfile.EffectiveResearchSpeedMult:F0} RP/s";
                    footRightCol = MsrImGuiStyle.AccentCyan;
                }
                else
                {
                    footLeft = $"{grp.OnlineComputeCount}C · {grp.OnlineStorageCount}S · Lab Standby";
                    footRight = MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb);
                }
            }
            else if (grp.IsSplitQuorumFault)
            {
                footLeft = $"{grp.SplitQuorumOfflineVms} VM(s) held offline — Quorum lost ({grp.OnlineActiveComputeHosts}/{grp.QuorumNeeded})";
                footLeftCol = MsrImGuiStyle.StatusErr;
                footRight = drsTag;
            }
            else if (alloc.ActiveContractCount > 0)
            {
                footLeft = $"{alloc.ActiveContractCount} Contract{(alloc.ActiveContractCount == 1 ? "" : "s")} · {alloc.RunningVmCount}/{alloc.TotalVmCount} VMs";
                if (alloc.RunningVmCount < alloc.TotalVmCount) footLeftCol = MsrImGuiStyle.StatusWarn;
                footRight = grp.OnlineGpuCores > 0 ? $"{grp.OnlineCpuCores}c · {grp.OnlineGpuCores}g" : $"{grp.OnlineCpuCores} pCPU";
            }
            else if (grp.MemberCount == 0)
            {
                footLeft = "Empty cluster — assign Compute & SAN in MSR-VE";
                footLeftCol = MsrImGuiStyle.TextMuted;
                footRight = string.Empty;
            }
            else
            {
                footLeft = $"Idle · {grp.OnlineComputeCount}C / {grp.OnlineStorageCount}S · {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}";
                footRight = drsTag;
            }

            float rightTxtW = string.IsNullOrEmpty(footRight) ? 0f : ImGui.CalcTextSize(footRight).x;
            float leftBudget = Mathf.Max(60f, innerW - rightTxtW - (rightTxtW > 0f ? 10f : 0f));
            dl.AddText(new Vector2(pMin.x + padL, y3), MsrImGuiStyle.ToU32(footLeftCol), MsrImGuiWidgets.TruncateToWidth(footLeft, leftBudget));
            if (rightTxtW > 0f)
                dl.AddText(new Vector2(pMax.x - padR - rightTxtW, y3), MsrImGuiStyle.ToU32(footRightCol), footRight);

            return clicked;
        }
    }
}
