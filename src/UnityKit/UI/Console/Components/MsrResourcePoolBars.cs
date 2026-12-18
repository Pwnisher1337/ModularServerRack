using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared utilization bar tables across Groups, Unit Inspectors, and Workloads.
    /// </summary>
    internal static class MsrResourcePoolBars
    {
        public static void DrawComputeHostAllocationBars(
            string tableId,
            MsrUnitSnapshot unit,
            float hostLiveMhz,
            int allocRamGb,
            int allocVgpu,
            bool anyDegradedVm,
            float liveRamGb = 0f,
            float liveGpuMhz = 0f)
        {
            if (unit == null) return;

            bool hasGpu = unit.Specs.GpuCores > 0;
            int cols = hasGpu ? 3 : 2;
            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, cols, flags))
            {
                ImGui.TableSetupColumn("Host CPU Clock (Live)", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Host RAM (Live / Reserved)", ImGuiTableColumnFlags.WidthStretch, 1f);
                if (hasGpu)
                    ImGui.TableSetupColumn("Host GPU Clock & vGPU", ImGuiTableColumnFlags.WidthStretch, 1f);
                MsrKit.TableHeaders();

                float cpuFrac = unit.Specs.CpuMhz > 1f ? hostLiveMhz / unit.Specs.CpuMhz : 0f;
                Vector4 cpuCol = anyDegradedVm ? MsrImGuiStyle.StatusErr
                               : cpuFrac > 0.85f ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.UnitCompute;

                float ramResFrac = unit.Specs.RamGb > 0 ? (float)allocRamGb / unit.Specs.RamGb : 0f;
                float ramLiveFrac = unit.Specs.RamGb > 0 ? liveRamGb / unit.Specs.RamGb : 0f;
                Vector4 ramCol = ramLiveFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan;
                string ramTxt = liveRamGb > 0.05f
                    ? $"{liveRamGb:F0} / {allocRamGb} / {unit.Specs.RamGb} GB"
                    : $"{MsrHardwareSpecs.FormatCapacityGb(allocRamGb)} / {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)}";
                string ramTip = $"RAM Live Active: {liveRamGb:F1} GB\nRAM Reserved Quota (1:1): {allocRamGb} GB\nPhysical DIMM Capacity: {unit.Specs.RamGb} GB";

                ImGui.TableNextRow(ImGuiTableRowFlags.None, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f));
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.UsageBar(cpuFrac,
                    $"{MsrHardwareSpecs.FormatCpuFreqMhz(hostLiveMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(unit.Specs.CpuMhz)}",
                    cpuCol);

                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.DualUsageBar(ramLiveFrac, ramResFrac, ramTxt, ramCol, tooltip: ramTip);

                if (hasGpu)
                {
                    int ovc = !string.IsNullOrEmpty(unit.GroupName)
                        ? MsrHypervisorEngine.GetGroupOvercommitRatio(unit.GroupName)
                        : MsrHypervisorEngine.DefaultOvercommitRatio;
                    int maxHostVgpu = System.Math.Max(1, unit.Specs.GpuCores * ovc);
                    float gpuResFrac = (float)allocVgpu / maxHostVgpu;
                    float gpuLiveFrac = unit.Specs.GpuMhz > 1f ? liveGpuMhz / unit.Specs.GpuMhz : 0f;
                    string gpuTxt = $"{MsrHardwareSpecs.FormatCpuFreqMhz(liveGpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(unit.Specs.GpuMhz)} · {allocVgpu}v";
                    string gpuTip = $"GPU Live Active: {MsrHardwareSpecs.FormatCpuFreqMhz(liveGpuMhz)}\nvGPU Reserved: {allocVgpu} / {maxHostVgpu} vGPU ({ovc}:1 cap)\nPhysical Host GPU: {unit.Specs.GpuCores} pGPU ({MsrHardwareSpecs.FormatCpuFreqMhz(unit.Specs.GpuMhz)})";
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.DualUsageBar(gpuLiveFrac, gpuResFrac, gpuTxt,
                        gpuLiveFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentOrange, tooltip: gpuTip);
                }

                ImGui.EndTable();
            }
        }

        public static void DrawGroupAllocationBars(string tableId, MsrGroupSnapshot grp, MsrGroupAllocation grpAlloc)
        {
            if (grp == null) return;

            ImGuiTableFlags allocFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                         ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 4, allocFlags))
            {
                ImGui.TableSetupColumn("CPU Clock Pool (Live / Peak)", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("RAM Pool (Live / Res)", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("GPU Clock & vGPU Pool", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("SAN Storage (Live / Virt)", ImGuiTableColumnFlags.WidthStretch, 1f);
                MsrKit.TableHeaders();

                float cpuLiveFrac = grp.OnlineCpuMhz > 1f ? grpAlloc.TotalDemandCpuMhz / grp.OnlineCpuMhz : 0f;
                float cpuPeakFrac = grp.OnlineCpuMhz > 1f ? grpAlloc.EstimatedPeakCpuMhz / grp.OnlineCpuMhz : 0f;
                Vector4 cpuBarCol = grpAlloc.HasCpuContention ? MsrImGuiStyle.StatusErr
                                  : cpuLiveFrac > 0.90f ? MsrImGuiStyle.StatusWarn
                                  : MsrImGuiStyle.UnitCompute;
                string cpuBarTxt = grpAlloc.HasCpuContention
                    ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.ContractDemandCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)} (OVER!)"
                    : $"{MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.TotalLiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}";
                string cpuTip = $"Live CPU Clock: {MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.TotalLiveCpuMhz)}\n1.15x Diurnal Peak Est.: {MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.EstimatedPeakCpuMhz)}\nOnline Physical CPU Pool: {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}";

                float ramLiveFrac = grp.OnlineRamGb > 0 ? grpAlloc.LiveRamGb / grp.OnlineRamGb : 0f;
                float ramResFrac = grp.OnlineRamGb > 0 ? (float)grpAlloc.TotalUsedRamGb / grp.OnlineRamGb : 0f;
                string ramTxt = grpAlloc.LiveRamGb > 0.05f
                    ? $"{grpAlloc.LiveRamGb:F0} / {grpAlloc.TotalUsedRamGb} / {grp.OnlineRamGb} GB"
                    : $"{MsrHardwareSpecs.FormatCapacityGb(grpAlloc.TotalUsedRamGb)} / {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}";
                string ramTip = $"RAM Live Guest Demand: {grpAlloc.LiveRamGb:F1} GB\nRAM Reserved (1:1): {MsrHardwareSpecs.FormatCapacityGb(grpAlloc.TotalUsedRamGb)}\nOnline Physical RAM: {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}";

                int ovc = MsrHypervisorEngine.GetGroupOvercommitRatio(grp.GroupName);
                int maxVgpu = System.Math.Max(1, grp.OnlineGpuCores * ovc);
                float gpuLiveFrac = grp.OnlineGpuMhz > 1f ? grpAlloc.TotalDemandGpuMhz / grp.OnlineGpuMhz : 0f;
                float gpuResFrac = grp.OnlineGpuCores > 0 ? (float)grpAlloc.TotalUsedGpuCores / maxVgpu : 0f;
                string gpuTxt = grpAlloc.HasGpuContention
                    ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.ContractDemandGpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineGpuMhz)} (OVER!)"
                    : $"{MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.TotalLiveGpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineGpuMhz)}";
                string gpuTip = $"GPU Live Clock: {MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.TotalLiveGpuMhz)}\nGPU Demand: {MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.TotalDemandGpuMhz)}\nvGPU Reserved: {grpAlloc.TotalUsedGpuCores} / {grp.OnlineGpuCores * ovc} ({ovc}:1 cap)\nVRAM (1:1): {grpAlloc.CommittedGpuVramGb} / {grp.OnlineGpuVramGb} GB\nOnline Physical GPU Pool: {grp.OnlineGpuCores} pGPU ({MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineGpuMhz)})";

                float sanPhysFrac = grp.OnlineStorageTb > 0.01f ? grpAlloc.LiveTotalStorageTb / grp.OnlineStorageTb : 0f;
                float sanResFrac = grp.OnlineStorageTb > 0.01f ? Mathf.Clamp01(grpAlloc.CommittedStorageTb / grp.OnlineStorageTb) : 0f;
                Vector4 sanCol = grpAlloc.IsSanFull ? MsrImGuiStyle.StatusErr
                               : grpAlloc.IsSanHigh ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.UnitStorage;
                string sanTxt = grpAlloc.SanThinRatio > 1.01f
                    ? $"{MsrHardwareSpecs.FormatStorageTb(grpAlloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} phys ({MsrHardwareSpecs.FormatStorageTb(grpAlloc.CommittedStorageTb)} virt)"
                    : grpAlloc.CommittedStorageTb > grp.OnlineStorageTb + 0.05f
                        ? $"{MsrHardwareSpecs.FormatStorageTb(grpAlloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} ({MsrHardwareSpecs.FormatStorageTb(grpAlloc.CommittedStorageTb)} res!)"
                        : $"{MsrHardwareSpecs.FormatStorageTb(grpAlloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}";
                string sanTip = $"Live Physical SAN Used: {MsrHardwareSpecs.FormatStorageTb(grpAlloc.LiveTotalStorageTb)}\nReserved Quota (incl. R&D): {MsrHardwareSpecs.FormatStorageTb(grpAlloc.CommittedStorageTb)}\nOnline Physical SSDs: {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}";

                ImGui.TableNextRow(ImGuiTableRowFlags.None, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f));
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.DualUsageBar(cpuLiveFrac, cpuPeakFrac, cpuBarTxt, cpuBarCol, tooltip: cpuTip);
                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.DualUsageBar(ramLiveFrac, ramResFrac, ramTxt, MsrImGuiStyle.AccentCyan, tooltip: ramTip);
                ImGui.TableSetColumnIndex(2);
                MsrImGuiWidgets.DualUsageBar(gpuLiveFrac, gpuResFrac, gpuTxt, MsrImGuiStyle.AccentOrange, tooltip: gpuTip);
                ImGui.TableSetColumnIndex(3);
                MsrImGuiWidgets.DualUsageBar(sanPhysFrac, sanResFrac, sanTxt, sanCol, tooltip: sanTip);
                ImGui.EndTable();
            }
        }

        public static void DrawGroupSanTelemetryBars(string tableId, MsrGroupSnapshot grp, MsrGroupAllocation alloc, float customerTransferGBps, float displayTransferGBps = -1f)
        {
            if (grp == null) return;

            ImGuiTableFlags sanFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 2, sanFlags))
            {
                ImGui.TableSetupColumn("Pooled SAN Capacity (Live / Res)", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Pooled SAN I/O (Live / Res)", ImGuiTableColumnFlags.WidthStretch, 1f);
                MsrKit.TableHeaders();

                float physFrac = grp.OnlineStorageTb > 0.01f ? alloc.LiveTotalStorageTb / grp.OnlineStorageTb : 0f;
                float resFrac = grp.OnlineStorageTb > 0.01f ? Mathf.Clamp01(alloc.CommittedStorageTb / grp.OnlineStorageTb) : 0f;
                float shownXfer = displayTransferGBps >= 0f ? displayTransferGBps : customerTransferGBps;
                float ioLiveDemand = alloc.LiveStorageIoGbps + Mathf.Max(0f, customerTransferGBps);
                float ioResDemand = Mathf.Max(alloc.CommittedStorageIoGbps, ioLiveDemand);
                float ioLiveFrac = grp.OnlineStorageThroughputGbps > 0.01f ? ioLiveDemand / grp.OnlineStorageThroughputGbps : 0f;
                float ioResFrac = grp.OnlineStorageThroughputGbps > 0.01f ? ioResDemand / grp.OnlineStorageThroughputGbps : 0f;
                string capTxt = alloc.SanThinRatio > 1.01f
                    ? $"{MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} phys · {MsrHardwareSpecs.FormatStorageTb(alloc.CommittedStorageTb)} virt"
                    : $"{MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} phys · {MsrHardwareSpecs.FormatStorageTb(alloc.CommittedStorageTb)} res";
                string ioTxt = shownXfer > 0.01f
                    ? $"{ioLiveDemand:F1} / {alloc.CommittedStorageIoGbps:F1} / {grp.OnlineStorageThroughputGbps:F1} GB/s · Xfer {shownXfer:F2}"
                    : $"{ioLiveDemand:F1} / {alloc.CommittedStorageIoGbps:F1} / {grp.OnlineStorageThroughputGbps:F1} GB/s";

                Vector4 sanBarCol = alloc.IsSanFull ? MsrImGuiStyle.StatusErr
                                  : alloc.IsSanHigh ? MsrImGuiStyle.StatusWarn
                                  : MsrImGuiStyle.UnitStorage;

                ImGui.TableNextRow(ImGuiTableRowFlags.None, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f));
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.DualUsageBar(physFrac, resFrac, capTxt, sanBarCol,
                    tooltip: $"Live Physical Used: {MsrHardwareSpecs.FormatStorageTb(alloc.LiveTotalStorageTb)}\nReserved Virtual Quota: {MsrHardwareSpecs.FormatStorageTb(alloc.CommittedStorageTb)}\nOnline Physical SSDs: {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}");
                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.DualUsageBar(ioLiveFrac, ioResFrac, ioTxt, ioLiveFrac > 0.90f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan,
                    tooltip: $"Live Physical SAN I/O: {ioLiveDemand:F2} GB/s\nReserved Tenant I/O: {alloc.CommittedStorageIoGbps:F1} GB/s\nOnline SSD Throughput: {grp.OnlineStorageThroughputGbps:F1} GB/s");
                ImGui.EndTable();
            }
        }

        public static void DrawNetworkFabricTelemetryBars(
            string tableId,
            MsrNetworkSnapshot snapshot,
            float usedWanGbps,
            float totalLiveWanGbps,
            float totalLiveLanGbps,
            float activeWanXferGBps = 0f,
            float activeLanMigGBps = 0f)
        {
            if (snapshot == null) return;

            ImGuiTableFlags netTblFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                          ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 3, netTblFlags))
            {
                ImGui.TableSetupColumn("LAN Port Subscription", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("LAN Fabric Throughput (Live)", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Network WAN (Live / Reserved)", ImGuiTableColumnFlags.WidthStretch, 1f);
                MsrKit.TableHeaders();

                bool zeroLanFault = snapshot.ManagedServers > 0 && snapshot.TotalLanMaxServers == 0;
                float lanFrac = snapshot.TotalLanMaxServers > 0
                    ? (float)snapshot.ManagedServers / snapshot.TotalLanMaxServers
                    : (zeroLanFault ? 1f : 0f);
                string lanTxt = zeroLanFault
                    ? $"0 / 0 Switches! ({snapshot.ManagedServers} Srv unlinked)"
                    : $"{snapshot.ManagedServers} / {snapshot.TotalLanMaxServers} Srv ({snapshot.TotalLanModules} Mod)";
                string lanPortTip = $"Managed Compute & Storage Servers: {snapshot.ManagedServers}\nSwitch Port Capacity: {snapshot.TotalLanMaxServers} Srv ({snapshot.TotalLanModules} LAN Module(s))";

                float lanBwFrac = snapshot.TotalLanFabricGbps > 0.01f
                    ? Mathf.Clamp01(totalLiveLanGbps / snapshot.TotalLanFabricGbps)
                    : (zeroLanFault && totalLiveLanGbps > 0.01f ? 1f : 0f);
                string lanBwTxt = snapshot.TotalLanFabricGbps > 0.01f
                    ? (activeLanMigGBps > 0.01f
                        ? $"{totalLiveLanGbps:F1} / {snapshot.TotalLanFabricGbps:F0} Gbps · Mig {activeLanMigGBps:F2} GB/s"
                        : $"{totalLiveLanGbps:F1} / {snapshot.TotalLanFabricGbps:F0} Gbps")
                    : "0 Gbps (No LAN)";
                string lanBwTip = $"Live East-West LAN Traffic: {totalLiveLanGbps:F2} Gbps ({totalLiveLanGbps / 8f:F2} GB/s)\n"
                                + (activeLanMigGBps > 0.01f ? $"Active Live Migration: {activeLanMigGBps * 8f:F2} Gbps ({activeLanMigGBps:F2} GB/s)\n" : string.Empty)
                                + $"Installed Switch Fabric Capacity: {MsrHardwareSpecs.FormatBandwidthGbps(snapshot.TotalLanFabricGbps)}";

                float wanResGbps = Mathf.Max(usedWanGbps, totalLiveWanGbps);
                float wanLiveFrac = snapshot.TotalWanBandwidthGbps > 0.01f ? totalLiveWanGbps / snapshot.TotalWanBandwidthGbps : 0f;
                float wanResFrac = snapshot.TotalWanBandwidthGbps > 0.01f ? wanResGbps / snapshot.TotalWanBandwidthGbps : 0f;
                string wanTxt = snapshot.TotalWanBandwidthGbps > 0.01f
                    ? (activeWanXferGBps > 0.01f
                        ? $"{totalLiveWanGbps:F1} / {usedWanGbps:F1} / {snapshot.TotalWanBandwidthGbps:F1} Gbps · Xfer {activeWanXferGBps:F2}"
                        : $"{totalLiveWanGbps:F1} / {usedWanGbps:F1} / {snapshot.TotalWanBandwidthGbps:F1} Gbps")
                    : "0 Gbps (No WAN)";
                string wanTip = $"Live WAN Traffic (VMs + Transfers): {totalLiveWanGbps:F2} Gbps\nReserved WAN Quota: {usedWanGbps:F1} Gbps\nOnline WAN Capacity: {snapshot.TotalWanBandwidthGbps:F1} Gbps";

                ImGui.TableNextRow(ImGuiTableRowFlags.None, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f));
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.UsageBar(lanFrac, lanTxt,
                    (zeroLanFault || snapshot.LanCapacityShortfall) ? MsrImGuiStyle.StatusErr : (lanFrac > 0.90f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitNetwork));
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint(lanPortTip, MsrHintTone.Metric, "LAN");
                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.UsageBar(lanBwFrac, lanBwTxt,
                    zeroLanFault ? MsrImGuiStyle.StatusErr : (lanBwFrac > 0.90f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitNetwork));
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint(lanBwTip, MsrHintTone.Metric, "LAN");
                ImGui.TableSetColumnIndex(2);
                MsrImGuiWidgets.DualUsageBar(wanLiveFrac, wanResFrac, wanTxt,
                    wanLiveFrac > 0.90f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan, tooltip: wanTip);
                ImGui.EndTable();
            }
        }

        public static void DrawWholeNetworkPoolTable(
            string tableId,
            MsrNetworkSnapshot snapshot,
            float totalLiveCpuMhz,
            float demandContractMhz,
            bool netCpuContention,
            int usedContractVcpu,
            float netVcpuRatio,
            int usedRam,
            int usedGpuCores,
            int usedGpuVram,
            float usedStorTb,
            float usedStorIo,
            float usedWanGbps,
            float liveRamGb = 0f,
            float liveGpuMhz = 0f,
            float liveStorTb = 0f,
            float liveStorIo = 0f,
            float liveWanGbps = 0f,
            bool anySanFull = false,
            bool anySanHigh = false,
            float liveLanGbps = 0f)
        {
            if (snapshot == null) return;

            ImGuiStylePtr stPool = ImGui.GetStyle();
            float poolNameColW = Mathf.Max(190f, ImGui.CalcTextSize("All-Flash SAN Storage").x + stPool.CellPadding.x * 2f + 18f);

            ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 3, flags))
            {
                ImGui.TableSetupColumn("Resource Pool", ImGuiTableColumnFlags.WidthFixed, poolNameColW);
                ImGui.TableSetupColumn("Live / Reserved / Capacity", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("Details & Bottleneck Status", ImGuiTableColumnFlags.WidthStretch, 1.85f);
                MsrKit.TableHeaders();

                string cpuBarText = netCpuContention
                    ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(demandContractMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(snapshot.TotalCpuMhz)} (OVER!)"
                    : $"{MsrHardwareSpecs.FormatCpuFreqMhz(totalLiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(snapshot.TotalCpuMhz)}";
                string cpuDetails = $"{snapshot.TotalCpus} CPU(s) ({snapshot.TotalCpuCores} pCPU @ max {snapshot.MaxCpuClockGhz:F1} GHz) · {usedContractVcpu} customer vCPU ({netVcpuRatio:F2}:1)";
                AddPoolBarRow("Compute CPUs",
                    snapshot.TotalCpuMhz > 1f ? (netCpuContention ? 1f : totalLiveCpuMhz / snapshot.TotalCpuMhz) : 0f,
                    cpuBarText,
                    cpuDetails,
                    netCpuContention ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitCompute);

                float ramLiveFrac = snapshot.TotalRamGb > 0 ? liveRamGb / snapshot.TotalRamGb : 0f;
                float ramResFrac = snapshot.TotalRamGb > 0 ? (float)usedRam / snapshot.TotalRamGb : 0f;
                string ramTxt = liveRamGb > 0.05f
                    ? $"{liveRamGb:F0} / {usedRam} / {snapshot.TotalRamGb} GB"
                    : $"{MsrHardwareSpecs.FormatCapacityGb(usedRam)} / {MsrHardwareSpecs.FormatCapacityGb(snapshot.TotalRamGb)}";
                AddDualPoolBarRow("ECC Memory", ramLiveFrac, ramResFrac, ramTxt,
                    $"{snapshot.TotalRams} DIMM(s) installed across Compute hosts · Live {liveRamGb:F1} GB / Reserved {MsrHardwareSpecs.FormatCapacityGb(usedRam)}",
                    MsrImGuiStyle.AccentCyan);

                int estNetMaxVgpu = snapshot.TotalGpuCores * MsrHypervisorEngine.DefaultOvercommitRatio;
                float gpuLiveFrac = snapshot.TotalGpuMhz > 1f ? liveGpuMhz / snapshot.TotalGpuMhz : 0f;
                float gpuResFrac = estNetMaxVgpu > 0 ? Mathf.Clamp01((float)usedGpuCores / estNetMaxVgpu) : 0f;
                string gpuTxt = $"{MsrHardwareSpecs.FormatCpuFreqMhz(liveGpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(snapshot.TotalGpuMhz)}";
                AddDualPoolBarRow("GPU Accelerators", gpuLiveFrac, gpuResFrac, gpuTxt,
                    $"{snapshot.TotalGpus} GPU card(s) ({snapshot.TotalGpuCores} pGPU @ max {snapshot.MaxGpuClockGhz:F1} GHz) · {usedGpuCores} vGPU · VRAM {usedGpuVram}/{snapshot.TotalGpuVramGb} GB",
                    MsrImGuiStyle.AccentOrange);

                float sanLiveFrac = snapshot.TotalStorageTb > 0.01f ? liveStorTb / snapshot.TotalStorageTb : 0f;
                float sanResFrac = snapshot.TotalStorageTb > 0.01f ? Mathf.Clamp01(usedStorTb / snapshot.TotalStorageTb) : 0f;
                string sanTxt = usedStorTb > snapshot.TotalStorageTb + 0.05f
                    ? $"{MsrHardwareSpecs.FormatStorageTb(liveStorTb)} / {MsrHardwareSpecs.FormatStorageTb(snapshot.TotalStorageTb)} phys ({MsrHardwareSpecs.FormatStorageTb(usedStorTb)} virt)"
                    : $"{MsrHardwareSpecs.FormatStorageTb(liveStorTb)} / {MsrHardwareSpecs.FormatStorageTb(snapshot.TotalStorageTb)} phys";
                string sanStatusPrefix = anySanFull ? "SAN FULL! · "
                                       : anySanHigh ? "SAN HIGH (>=85% oversubscribed) · "
                                       : string.Empty;
                Vector4 sanRowCol = anySanFull ? MsrImGuiStyle.StatusErr
                                  : anySanHigh ? MsrImGuiStyle.StatusWarn
                                  : MsrImGuiStyle.UnitStorage;
                AddDualPoolBarRow("All-Flash SAN Storage", sanLiveFrac, sanResFrac, sanTxt,
                    $"{sanStatusPrefix}Reserved {MsrHardwareSpecs.FormatStorageTb(usedStorTb)} · Live I/O {liveStorIo:F1}/{usedStorIo:F1}/{snapshot.TotalStorageThroughputGbps:F1} GB/s · {snapshot.TotalSsds} SSD(s)",
                    sanRowCol,
                    warnOnHighLive: false);

                bool zeroLanFault = snapshot.ManagedServers > 0 && snapshot.TotalLanMaxServers == 0;
                bool lanBad = zeroLanFault || snapshot.LanCapacityShortfall;
                AddPoolBarRow("LAN Switch Fabric",
                    snapshot.TotalLanMaxServers > 0 ? (float)snapshot.ManagedServers / snapshot.TotalLanMaxServers : (zeroLanFault ? 1f : 0f),
                    zeroLanFault ? $"0 / 0 Switches!" : $"{snapshot.ManagedServers} / {snapshot.TotalLanMaxServers} Servers",
                    zeroLanFault
                        ? "SEVERE FAULT: No LAN Switch Module installed on this Data Cable Network!"
                        : snapshot.LanCapacityShortfall
                            ? "OVER-SUBSCRIBED: Add LAN Switch Modules! Mild SLA trouble & slow migrations."
                            : $"Live {liveLanGbps:F1} / {MsrHardwareSpecs.FormatBandwidthGbps(snapshot.TotalLanFabricGbps)} ({liveLanGbps / 8f:F2} / {snapshot.TotalLanFabricGbps / 8f:F2} GB/s) · {snapshot.TotalLanModules} LAN module(s)",
                    lanBad ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitNetwork);

                float wanLiveFrac = snapshot.TotalWanBandwidthGbps > 0.01f ? liveWanGbps / snapshot.TotalWanBandwidthGbps : 0f;
                float wanResFrac = snapshot.TotalWanBandwidthGbps > 0.01f ? usedWanGbps / snapshot.TotalWanBandwidthGbps : 0f;
                string wanTxt = snapshot.TotalWanBandwidthGbps > 0.01f
                    ? $"{liveWanGbps:F1} / {usedWanGbps:F1} / {snapshot.TotalWanBandwidthGbps:F1} Gbps"
                    : "0 Gbps (Offline)";
                AddDualPoolBarRow("WAN External Uplinks", wanLiveFrac, wanResFrac, wanTxt,
                    snapshot.BestWanTier > 0
                        ? $"{snapshot.TotalWanBandwidthGbps / 8f:F2} GB/s · Latency {snapshot.BestWanLatencyMs} ms (T{snapshot.BestWanTier}) · Live {liveWanGbps:F2} / Res {usedWanGbps:F1} Gbps"
                        : "Install a Hot-Swap WAN Uplink Module to download and host Contracts",
                    MsrImGuiStyle.AccentCyan);
                AddPoolRow("Firewall & Security",
                    MsrHardwareSpecs.FormatSecurityLevelShort(snapshot.SecurityLevel),
                    snapshot.SecurityLevel == MsrSecurityLevel.HardenedBlackBox
                        ? $"Air-gapped PIN-locked enclave ('{snapshot.SecurityNetworkId}') — qualifies for Black Box Defense!"
                        : snapshot.IsBridgedAirGapBroken
                            ? $"Air-gap broken by bridged wireless/unsecured Firewall (Primary '{snapshot.SecurityNetworkId}' — check MSR-VE -> Network & SDN)"
                            : snapshot.HasFirewall
                                ? $"ID '{snapshot.SecurityNetworkId}' · PIN {(snapshot.HasPin ? "ON" : "OFF")} · Wireless {(snapshot.WirelessEnabled ? "ON" : "OFF")} (configure in MSR-VE -> Network & SDN)"
                                : "No Firewall Module installed",
                    snapshot.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                        : snapshot.IsBridgedAirGapBroken ? MsrImGuiStyle.StatusWarn
                        : snapshot.HasFirewall ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusErr);

                ImGui.EndTable();
            }
        }

        private static void AddPoolBarRow(string name, float fraction, string barText, string notes, Vector4 col)
        {
            float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.TextColored(col, name);
            ImGui.TableSetColumnIndex(1);
            Vector4 barCol = col == MsrImGuiStyle.StatusErr ? MsrImGuiStyle.StatusErr
                           : fraction > 0.90f ? MsrImGuiStyle.StatusWarn
                           : col;
            MsrImGuiWidgets.UsageBar(fraction, barText, barCol);
            ImGui.TableSetColumnIndex(2);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, notes);
        }

        private static void AddDualPoolBarRow(string name, float liveFrac, float resFrac, string barText, string notes, Vector4 col, bool warnOnHighLive = true)
        {
            float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.TextColored(col, name);
            ImGui.TableSetColumnIndex(1);
            Vector4 barCol = col == MsrImGuiStyle.StatusErr ? MsrImGuiStyle.StatusErr
                           : (col == MsrImGuiStyle.StatusWarn || (warnOnHighLive && liveFrac > 0.90f)) ? MsrImGuiStyle.StatusWarn
                           : col;
            MsrImGuiWidgets.DualUsageBar(liveFrac, resFrac, barText, barCol, tooltip: notes);
            ImGui.TableSetColumnIndex(2);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, notes);
        }

        private static void AddPoolRow(string name, string count, string notes, Vector4 col)
        {
            float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.TextColored(col, name);
            ImGui.TableSetColumnIndex(1);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary, count);
            ImGui.TableSetColumnIndex(2);
            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, notes);
        }
    }
}
