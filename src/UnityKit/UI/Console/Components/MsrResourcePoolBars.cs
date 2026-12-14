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
            float allocGpuTf,
            bool anyDegradedVm)
        {
            if (unit == null) return;

            bool hasGpu = unit.Specs.GpuTflops > 0.01f;
            int cols = hasGpu ? 3 : 2;
            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, cols, flags))
            {
                ImGui.TableSetupColumn("Host CPU Clock (Live)", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Host RAM (1:1 Physical)", ImGuiTableColumnFlags.WidthStretch, 1f);
                if (hasGpu)
                    ImGui.TableSetupColumn("Host GPU (1:1 Physical)", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableHeadersRow();

                float cpuFrac = unit.Specs.CpuMhz > 1f ? hostLiveMhz / unit.Specs.CpuMhz : 0f;
                Vector4 cpuCol = anyDegradedVm ? MsrImGuiStyle.StatusErr
                               : cpuFrac > 0.85f ? MsrImGuiStyle.StatusWarn
                               : MsrImGuiStyle.UnitCompute;

                float ramFrac = unit.Specs.RamGb > 0 ? (float)allocRamGb / unit.Specs.RamGb : 0f;
                Vector4 ramCol = ramFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan;

                ImGui.TableNextRow(ImGuiTableRowFlags.None, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f));
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.UsageBar(cpuFrac,
                    $"{MsrHardwareSpecs.FormatCpuFreqMhz(hostLiveMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(unit.Specs.CpuMhz)}",
                    cpuCol);

                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.UsageBar(ramFrac,
                    $"{MsrHardwareSpecs.FormatCapacityGb(allocRamGb)} / {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)}",
                    ramCol);

                if (hasGpu)
                {
                    float gpuFrac = allocGpuTf / unit.Specs.GpuTflops;
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.UsageBar(gpuFrac,
                        $"{allocGpuTf:F0} / {unit.Specs.GpuTflops:F0} TF",
                        gpuFrac > 0.92f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentOrange);
                }

                ImGui.EndTable();
            }
        }

        public static void DrawGroupAllocationBars(string tableId, MsrGroupSnapshot grp, MsrGroupAllocation grpAlloc)
        {
            if (grp == null) return;

            ImGuiTableFlags allocFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                         ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 4, allocFlags))
            {
                ImGui.TableSetupColumn("CPU Clock Pool (Live)", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("RAM Pool (1:1)", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("GPU Pool", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("SAN Storage", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableHeadersRow();

                float cpuMhzFrac = grp.OnlineCpuMhz > 1f ? grpAlloc.TotalDemandCpuMhz / grp.OnlineCpuMhz : 0f;
                Vector4 cpuBarCol = grpAlloc.HasCpuContention ? MsrImGuiStyle.StatusErr
                                  : cpuMhzFrac > 0.90f ? MsrImGuiStyle.StatusWarn
                                  : MsrImGuiStyle.UnitCompute;
                string cpuBarTxt = grpAlloc.HasCpuContention
                    ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.ContractDemandCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)} (OVER!)"
                    : $"{MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.TotalLiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}";

                ImGui.TableNextRow(ImGuiTableRowFlags.None, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f));
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.UsageBar(cpuMhzFrac, cpuBarTxt, cpuBarCol);
                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.UsageBar(grp.OnlineRamGb > 0 ? (float)grpAlloc.TotalUsedRamGb / grp.OnlineRamGb : 0f,
                    $"{MsrHardwareSpecs.FormatCapacityGb(grpAlloc.TotalUsedRamGb)} / {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}", MsrImGuiStyle.AccentCyan);
                ImGui.TableSetColumnIndex(2);
                MsrImGuiWidgets.UsageBar(grp.OnlineGpuTflops > 0.01f ? grpAlloc.TotalUsedGpuTflops / grp.OnlineGpuTflops : 0f,
                    $"{grpAlloc.TotalUsedGpuTflops:F0} / {grp.OnlineGpuTflops:F0} TF", MsrImGuiStyle.AccentOrange);
                ImGui.TableSetColumnIndex(3);
                MsrImGuiWidgets.UsageBar(grp.OnlineStorageTb > 0.01f ? grpAlloc.CommittedStorageTb / grp.OnlineStorageTb : 0f,
                    $"{MsrHardwareSpecs.FormatStorageTb(grpAlloc.CommittedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}", MsrImGuiStyle.UnitStorage);
                ImGui.EndTable();
            }
        }

        public static void DrawGroupSanTelemetryBars(string tableId, MsrGroupSnapshot grp, MsrGroupAllocation alloc, float activeTransferGBps)
        {
            if (grp == null) return;

            ImGuiTableFlags sanFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 2, sanFlags))
            {
                ImGui.TableSetupColumn("Pooled SAN Capacity", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Pooled SAN I/O", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableHeadersRow();

                float capFrac = grp.OnlineStorageTb > 0.01f ? alloc.CommittedStorageTb / grp.OnlineStorageTb : 0f;
                float ioDemand = Mathf.Max(alloc.CommittedStorageIoGbps, activeTransferGBps);
                float ioFrac = grp.OnlineStorageThroughputGbps > 0.01f ? ioDemand / grp.OnlineStorageThroughputGbps : 0f;
                string ioTxt = activeTransferGBps > 0.01f
                    ? $"{alloc.CommittedStorageIoGbps:F1} / {grp.OnlineStorageThroughputGbps:F1} GB/s · Xfer {activeTransferGBps:F2} GB/s"
                    : $"{alloc.CommittedStorageIoGbps:F1} / {grp.OnlineStorageThroughputGbps:F1} GB/s";

                ImGui.TableNextRow(ImGuiTableRowFlags.None, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f));
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.UsageBar(capFrac,
                    $"{MsrHardwareSpecs.FormatStorageTb(alloc.CommittedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}",
                    capFrac > 0.90f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitStorage);
                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.UsageBar(ioFrac, ioTxt, ioFrac > 0.90f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan);
                ImGui.EndTable();
            }
        }

        public static void DrawNetworkFabricTelemetryBars(
            string tableId,
            MsrNetworkSnapshot snapshot,
            float usedWanGbps,
            float liveWanXferGBps,
            float liveLanMigGBps)
        {
            if (snapshot == null) return;

            ImGuiTableFlags netTblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                          ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 2, netTblFlags))
            {
                ImGui.TableSetupColumn("Network LAN Subscription", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Network WAN Bandwidth", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableHeadersRow();

                float lanFrac = snapshot.TotalLanMaxServers > 0
                    ? (float)snapshot.ManagedServers / snapshot.TotalLanMaxServers
                    : (snapshot.ManagedServers > 0 ? 1f : 0f);
                string lanTxt = liveLanMigGBps > 0.01f
                    ? $"{snapshot.ManagedServers} / {snapshot.TotalLanMaxServers} Srv · Mig {liveLanMigGBps:F2} GB/s"
                    : $"{snapshot.ManagedServers} / {snapshot.TotalLanMaxServers} Srv ({MsrHardwareSpecs.FormatBandwidthGbps(snapshot.TotalLanFabricGbps)})";

                float wanUseGbps = Mathf.Max(usedWanGbps, liveWanXferGBps * 8f);
                float wanFrac = snapshot.TotalWanBandwidthGbps > 0.01f ? wanUseGbps / snapshot.TotalWanBandwidthGbps : 0f;
                string wanTxt = snapshot.TotalWanBandwidthGbps > 0.01f
                    ? (liveWanXferGBps > 0.01f
                        ? $"{usedWanGbps:F1} / {snapshot.TotalWanBandwidthGbps:F1} Gbps · Xfer {liveWanXferGBps:F2} GB/s"
                        : $"{usedWanGbps:F1} / {snapshot.TotalWanBandwidthGbps:F1} Gbps")
                    : "0 Gbps (No WAN)";

                ImGui.TableNextRow(ImGuiTableRowFlags.None, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f));
                ImGui.TableSetColumnIndex(0);
                MsrImGuiWidgets.UsageBar(lanFrac, lanTxt,
                    snapshot.LanCapacityShortfall ? MsrImGuiStyle.StatusErr : (lanFrac > 0.90f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitNetwork));
                ImGui.TableSetColumnIndex(1);
                MsrImGuiWidgets.UsageBar(wanFrac, wanTxt,
                    wanFrac > 0.90f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan);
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
            float usedGpuTf,
            int usedGpuVram,
            float usedStorTb,
            float usedStorIo,
            float usedWanGbps)
        {
            if (snapshot == null) return;

            ImGuiStylePtr stPool = ImGui.GetStyle();
            float poolNameColW = Mathf.Max(190f, ImGui.CalcTextSize("All-Flash SAN Storage").x + stPool.CellPadding.x * 2f + 18f);

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 3, flags))
            {
                ImGui.TableSetupColumn("Resource Pool", ImGuiTableColumnFlags.WidthFixed, poolNameColW);
                ImGui.TableSetupColumn("Allocated / Online Capacity", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("Details & Bottleneck Status", ImGuiTableColumnFlags.WidthStretch, 1.85f);
                ImGui.TableHeadersRow();

                string cpuBarText = netCpuContention
                    ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(demandContractMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(snapshot.TotalCpuMhz)} (OVER!)"
                    : $"{MsrHardwareSpecs.FormatCpuFreqMhz(totalLiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(snapshot.TotalCpuMhz)}";
                string cpuDetails = $"{snapshot.TotalCpus} CPU(s) ({snapshot.TotalCpuCores} pCPU @ max {snapshot.MaxCpuClockGhz:F1} GHz) · {usedContractVcpu} customer vCPU ({netVcpuRatio:F2}:1)";
                AddPoolBarRow("Compute CPUs",
                    snapshot.TotalCpuMhz > 1f ? (netCpuContention ? 1f : totalLiveCpuMhz / snapshot.TotalCpuMhz) : 0f,
                    cpuBarText,
                    cpuDetails,
                    netCpuContention ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitCompute);
                AddPoolBarRow("ECC Memory",
                    snapshot.TotalRamGb > 0 ? (float)usedRam / snapshot.TotalRamGb : 0f,
                    $"{MsrHardwareSpecs.FormatCapacityGb(usedRam)} / {MsrHardwareSpecs.FormatCapacityGb(snapshot.TotalRamGb)}",
                    $"{snapshot.TotalRams} DIMM(s) installed across Compute hosts",
                    MsrImGuiStyle.AccentCyan);
                AddPoolBarRow("GPU Accelerators",
                    snapshot.TotalGpuTflops > 0.01f ? usedGpuTf / snapshot.TotalGpuTflops : 0f,
                    $"{usedGpuTf:F0} / {snapshot.TotalGpuTflops:F0} TF",
                    $"VRAM {usedGpuVram}/{snapshot.TotalGpuVramGb} GB · {snapshot.TotalGpus} GPU card(s) — Rendering & AI",
                    MsrImGuiStyle.AccentOrange);
                AddPoolBarRow("All-Flash SAN Storage",
                    snapshot.TotalStorageTb > 0.01f ? usedStorTb / snapshot.TotalStorageTb : 0f,
                    $"{MsrHardwareSpecs.FormatStorageTb(usedStorTb)} / {MsrHardwareSpecs.FormatStorageTb(snapshot.TotalStorageTb)}",
                    $"I/O {usedStorIo:F1}/{snapshot.TotalStorageThroughputGbps:F1} GB/s · {snapshot.TotalSsds} SSD(s) across {snapshot.StorageServers} Storage Server(s)",
                    MsrImGuiStyle.UnitStorage);
                AddPoolBarRow("LAN Switch Fabric",
                    snapshot.TotalLanMaxServers > 0 ? (float)snapshot.ManagedServers / snapshot.TotalLanMaxServers : 0f,
                    $"{snapshot.ManagedServers} / {snapshot.TotalLanMaxServers} Servers",
                    snapshot.LanCapacityShortfall
                        ? "OVER-SUBSCRIBED: Add LAN Switch Modules! Controls Live Migration speed."
                        : $"{MsrHardwareSpecs.FormatBandwidthGbps(snapshot.TotalLanFabricGbps)} ({snapshot.TotalLanFabricGbps / 8f:F2} GB/s) · {snapshot.TotalLanModules} LAN module(s)",
                    snapshot.LanCapacityShortfall ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitNetwork);
                AddPoolBarRow("WAN External Uplinks",
                    snapshot.TotalWanBandwidthGbps > 0.01f ? usedWanGbps / snapshot.TotalWanBandwidthGbps : 0f,
                    snapshot.TotalWanBandwidthGbps > 0.01f
                        ? $"{usedWanGbps:F1} / {snapshot.TotalWanBandwidthGbps:F1} Gbps"
                        : "0 Gbps (Offline)",
                    snapshot.BestWanTier > 0
                        ? $"{snapshot.TotalWanBandwidthGbps / 8f:F2} GB/s · Latency {snapshot.BestWanLatencyMs} ms (T{snapshot.BestWanTier}) · Contract & R&D transfers"
                        : "Install a Hot-Swap WAN Uplink Module to download and host Contracts",
                    MsrImGuiStyle.AccentCyan);
                AddPoolRow("Firewall & Security",
                    MsrHardwareSpecs.FormatSecurityLevelShort(snapshot.SecurityLevel),
                    snapshot.SecurityLevel == MsrSecurityLevel.HardenedBlackBox
                        ? $"Air-gapped PIN-locked enclave ('{snapshot.SecurityNetworkId}') — qualifies for Black Box Defense!"
                        : snapshot.HasFirewall
                            ? $"ID '{snapshot.SecurityNetworkId}' · PIN {(snapshot.HasPin ? "ON" : "OFF")} · Wireless {(snapshot.WirelessEnabled ? "ON" : "OFF")} (configure in Security tab)"
                            : "No Firewall Module installed",
                    snapshot.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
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
