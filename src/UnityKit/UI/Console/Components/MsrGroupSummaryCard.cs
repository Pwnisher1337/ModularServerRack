using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared Server Group status/utilization card used in both the Groups sidebar and the Overview
    /// NOC dashboard. Renders live alert/lease badges, contract/VM counts, and a bottom peak-pool
    /// utilization micro-bar via <see cref="MsrImGuiWidgets.SelectableCard"/>.
    /// </summary>
    internal static class MsrGroupSummaryCard
    {
        public static bool Draw(
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            string idPrefix,
            bool selected,
            bool showPeakPercentInSubtitle = false)
        {
            if (snap == null || grp == null) return false;

            MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);
            MsrActiveContract dedLease = MsrHypervisorEngine.FindDedicatedContractForGroup(snap, grp.GroupName);
            bool floorBreached = dedLease != null && dedLease.IsDedicatedFloorBreached;

            Vector4 dotCol = (grp.HasOverheatMember || alloc.HasCpuContention || alloc.HasGpuContention || floorBreached || alloc.IsSanFull) ? MsrImGuiStyle.StatusErr
                           : (grp.MemberCount == 0 || grp.HasOfflineMember || alloc.IsSanHigh) ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.StatusOk;

            string rightTag;
            Vector4 rightCol;
            if (grp.HasOverheatMember)
            {
                rightTag = "HOT!";
                rightCol = MsrImGuiStyle.StatusErr;
            }
            else if (floorBreached)
            {
                rightTag = "FLOOR!";
                rightCol = MsrImGuiStyle.StatusErr;
            }
            else if (alloc.IsSanFull)
            {
                rightTag = "SAN FULL";
                rightCol = MsrImGuiStyle.StatusErr;
            }
            else if (alloc.HasCpuContention)
            {
                rightTag = "CPU!";
                rightCol = MsrImGuiStyle.StatusErr;
            }
            else if (alloc.HasGpuContention)
            {
                rightTag = "GPU!";
                rightCol = MsrImGuiStyle.StatusErr;
            }
            else if (alloc.IsSanHigh)
            {
                rightTag = "SAN HIGH";
                rightCol = MsrImGuiStyle.StatusWarn;
            }
            else if (dedLease != null)
            {
                rightTag = "DEDICATED";
                rightCol = MsrImGuiStyle.GetTierVec(4);
            }
            else if (grp.MemberCount == 0)
            {
                rightTag = "EMPTY";
                rightCol = MsrImGuiStyle.TextMuted;
            }
            else if (grp.HasComputeRedundancy || grp.HasStorageRedundancy)
            {
                rightTag = "N+1";
                rightCol = MsrImGuiStyle.AccentCyan;
            }
            else
            {
                rightTag = $"{grp.MemberCount} SRV";
                rightCol = MsrImGuiStyle.TextSecondary;
            }

            float cpuFrac = grp.OnlineCpuMhz > 1f ? alloc.TotalDemandCpuMhz / grp.OnlineCpuMhz : 0f;
            float ramFrac = grp.OnlineRamGb > 0 ? alloc.LiveRamGb / grp.OnlineRamGb : 0f;
            float gpuFrac = grp.OnlineGpuMhz > 1f ? alloc.TotalDemandGpuMhz / grp.OnlineGpuMhz : 0f;
            float sanFrac = grp.OnlineStorageTb > 0.01f ? alloc.LiveTotalStorageTb / grp.OnlineStorageTb : 0f;
            float peakUtil = Mathf.Clamp01(Mathf.Max(Mathf.Max(cpuFrac, ramFrac), Mathf.Max(gpuFrac, sanFrac)));

            Vector4 barCol = (alloc.HasCpuContention || alloc.HasGpuContention || floorBreached || grp.HasOverheatMember || alloc.IsSanFull) ? MsrImGuiStyle.StatusErr
                           : (Mathf.Max(cpuFrac, Mathf.Max(ramFrac, gpuFrac)) > 0.85f || alloc.IsSanHigh) ? MsrImGuiStyle.StatusWarn
                           : dedLease != null ? MsrImGuiStyle.GetTierVec(4)
                           : MsrImGuiStyle.AccentCyan;

            Vector4? borderTint = null;
            if (!selected)
            {
                if (grp.HasOverheatMember || alloc.HasCpuContention || alloc.HasGpuContention || floorBreached || alloc.IsSanFull)
                    borderTint = MsrImGuiStyle.StatusErr;
                else if (alloc.IsSanHigh)
                    borderTint = MsrImGuiStyle.StatusWarn;
                else if (dedLease != null)
                    borderTint = new Vector4(MsrImGuiStyle.Tier4.x, MsrImGuiStyle.Tier4.y, MsrImGuiStyle.Tier4.z, 0.52f);
            }

            string sub;
            if (grp.MemberCount == 0)
            {
                sub = "No servers assigned yet";
            }
            else if (showPeakPercentInSubtitle)
            {
                sub = $"{grp.ComputeCount}C · {grp.StorageCount}S  ·  {alloc.ActiveContractCount} Con · {alloc.RunningVmCount}/{alloc.TotalVmCount} VM  ·  Peak {peakUtil * 100f:F0}%";
            }
            else
            {
                string conPart = alloc.ActiveContractCount > 0 ? $" · {alloc.ActiveContractCount} Con" : string.Empty;
                sub = $"{grp.ComputeCount}C · {grp.StorageCount}S{conPart}  ·  {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}  ·  {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}";
            }

            return MsrImGuiWidgets.SelectableCard(
                $"{idPrefix}_{grp.GroupName}",
                grp.GroupName,
                sub,
                dotCol,
                selected: selected,
                rightTag: rightTag,
                rightTagColor: rightCol,
                drawHoverTooltip: () =>
                {
                    string leaseTxt = dedLease != null ? $"\nDedicated Lease: {dedLease.Title}" : string.Empty;
                    MsrImGuiWidgets.ShowTooltip(
                        $"{grp.GroupName}  ({grp.OnlineComputeCount}/{grp.ComputeCount} Compute, {grp.OnlineStorageCount}/{grp.StorageCount} Storage)\n" +
                        $"Contracts: {alloc.ActiveContractCount} · VMs: {alloc.RunningVmCount}/{alloc.TotalVmCount}" +
                        (alloc.RdVmCount > 0 ? $" (+{alloc.RdVmCount} R&D)" : string.Empty) +
                        $"\nPeak Pool Load: {peakUtil * 100f:F0}%{leaseTxt}");
                },
                borderColor: borderTint,
                progressFrac: grp.MemberCount > 0 ? (float?)peakUtil : null,
                progressColor: barCol);
        }
    }
}
