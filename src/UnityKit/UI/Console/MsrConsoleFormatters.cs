using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Per-host aggregated VM allocation &amp; health stats computed once for Compute server displays.
    /// </summary>
    internal struct MsrHostVmStats
    {
        public List<MsrVmInstance> HostedVms;
        public int VmCount;
        public int AllocVcpu;
        public int AllocRamGb;
        public float LiveRamGb;
        public int AllocVgpu;
        public float LiveGpuMhz;
        public int AllocGpuVramGb;
        public float LiveCpuMhz;
        public float HostCpuDelayMs;
        public float HostGpuDelayMs;
        public float UnitLoad;
        public bool AnyDegradedVm;
    }

    /// <summary>
    /// Stateless formatting, status/badge classification, and rich hover tooltip helpers shared across console views.
    /// </summary>
    internal static class MsrConsoleFormatters
    {
        public static bool IsRackFaulted(MsrRackSnapshot r)
        {
            if (r == null) return false;
            return (r.IsOnline && (!r.IsInSealedRoom || r.IsLowPressureShutdown)) ||
                   r.IsThermalShutdown ||
                   r.HasPowerFault ||
                   r.ThermalStatus == MsrThermalStatus.Throttling;
        }

        public static MsrHostVmStats GetHostVmStats(long unitRefId)
        {
            var stats = new MsrHostVmStats
            {
                HostedVms = MsrHypervisorEngine.GetHostedVms(unitRefId),
                LiveCpuMhz = MsrHypervisorEngine.GetHostLiveCpuMhz(unitRefId),
                LiveGpuMhz = MsrHypervisorEngine.GetHostLiveGpuMhz(unitRefId),
                UnitLoad = MsrHypervisorEngine.GetUnitLoad(unitRefId),
                AllocVcpu = MsrHypervisorEngine.GetHostAllocatedVcpu(unitRefId),
                AllocVgpu = MsrHypervisorEngine.GetHostAllocatedVgpu(unitRefId),
                HostCpuDelayMs = MsrHypervisorEngine.GetHostCpuDelayMs(unitRefId),
                HostGpuDelayMs = MsrHypervisorEngine.GetHostGpuDelayMs(unitRefId)
            };

            int vmVcpu = 0;
            int vmVgpu = 0;
            if (stats.HostedVms != null)
            {
                stats.VmCount = stats.HostedVms.Count;
                for (int i = 0; i < stats.HostedVms.Count; i++)
                {
                    MsrVmInstance vm = stats.HostedVms[i];
                    if (vm.Status == MsrVmStatus.Degraded || vm.Status == MsrVmStatus.Offline)
                        stats.AnyDegradedVm = true;
                    if (!vm.IsHoldingPoolResources) continue;
                    vmVcpu += vm.CpuCores;
                    stats.AllocRamGb += vm.RamGb;
                    stats.LiveRamGb += vm.LiveRamGb;
                    vmVgpu += vm.GpuCores;
                    stats.AllocGpuVramGb += vm.GpuVramGb;
                }
            }
            if (stats.AllocVcpu == 0 && vmVcpu > 0)
                stats.AllocVcpu = vmVcpu;
            if (stats.AllocVgpu == 0 && vmVgpu > 0)
                stats.AllocVgpu = vmVgpu;
            return stats;
        }
        public static (string text, Vector4 color) GetRackStatus(MsrRackSnapshot rack)
        {
            if (rack.IsOnline && !rack.IsInSealedRoom) return ("NO ROOM", MsrImGuiStyle.StatusErr);
            if (rack.IsOnline && rack.IsLowPressureShutdown) return ("LOW AIR", MsrImGuiStyle.StatusErr);
            if (rack.IsThermalShutdown) return ("OVERHEAT", MsrImGuiStyle.StatusErr);
            if (rack.ThermalStatus == MsrThermalStatus.Throttling) return ("THROTTLE", MsrImGuiStyle.StatusWarn);
            if (rack.IsOnline) return ("ONLINE", MsrImGuiStyle.StatusOk);
            if (!rack.IsCompleted) return ("FRAME", MsrImGuiStyle.StatusWarn);
            if (rack.HasPowerFault) return ("NO PWR", MsrImGuiStyle.StatusErr);
            return ("STANDBY", MsrImGuiStyle.StatusOff);
        }

        public static Vector4 GetThermalColor(MsrThermalStatus status)
        {
            switch (status)
            {
                case MsrThermalStatus.NoRoom:
                case MsrThermalStatus.LowPressure:
                case MsrThermalStatus.Shutdown:   return MsrImGuiStyle.StatusErr;
                case MsrThermalStatus.Throttling: return MsrImGuiStyle.AccentOrange;
                case MsrThermalStatus.Warm:       return MsrImGuiStyle.StatusWarn;
                case MsrThermalStatus.Nominal:    return MsrImGuiStyle.StatusOk;
                default:                          return MsrImGuiStyle.TextMuted;
            }
        }

        public static bool RackMatchesFilter(MsrRackSnapshot rack, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;
            if (rack.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (!string.IsNullOrEmpty(u.GroupName) && u.GroupName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                if (u.Blades != null)
                {
                    for (int b = 0; b < u.Blades.Length; b++)
                    {
                        MsrUnitSnapshot bs = u.Blades[b];
                        if (bs == null) continue;
                        if (!string.IsNullOrEmpty(bs.GroupName) && bs.GroupName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                        if (!string.IsNullOrEmpty(bs.DisplayName) && bs.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                }
            }
            return false;
        }

        public static int CountGroupableServers(MsrRackSnapshot rack)
        {
            int count = 0;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (u.Kind == MsrUnitKind.BladeChassis4U) count += u.SeatedBladeCount;
                else if (u.IsCompute || u.Kind == MsrUnitKind.Storage2U) count++;
            }
            return count;
        }

        public static string DescribeRackGroupState(MsrRackSnapshot rack)
        {
            string found = null;
            bool hasUnassigned = false;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (u.Kind == MsrUnitKind.BladeChassis4U && u.Blades != null)
                {
                    for (int b = 0; b < u.Blades.Length; b++)
                    {
                        MsrUnitSnapshot bs = u.Blades[b];
                        if (bs == null) continue;
                        if (string.IsNullOrEmpty(bs.GroupName)) hasUnassigned = true;
                        else if (found == null) found = bs.GroupName;
                        else if (!string.Equals(found, bs.GroupName, StringComparison.OrdinalIgnoreCase)) return "MIXED GROUPS";
                    }
                    continue;
                }
                if (!u.IsCompute && u.Kind != MsrUnitKind.Storage2U) continue;
                if (string.IsNullOrEmpty(u.GroupName))
                {
                    hasUnassigned = true;
                }
                else if (found == null)
                {
                    found = u.GroupName;
                }
                else if (!string.Equals(found, u.GroupName, StringComparison.OrdinalIgnoreCase))
                {
                    return "MIXED GROUPS";
                }
            }
            if (found == null) return "UNASSIGNED";
            return hasUnassigned ? "MIXED GROUPS" : found;
        }

        public static string DescribeEnclosureGroupState(MsrUnitSnapshot enclosure)
        {
            if (enclosure == null || enclosure.Blades == null || enclosure.SeatedBladeCount == 0)
                return "EMPTY";
            string found = null;
            bool hasUnassigned = false;
            for (int b = 0; b < enclosure.Blades.Length; b++)
            {
                MsrUnitSnapshot bs = enclosure.Blades[b];
                if (bs == null) continue;
                if (string.IsNullOrEmpty(bs.GroupName)) hasUnassigned = true;
                else if (found == null) found = bs.GroupName;
                else if (!string.Equals(found, bs.GroupName, StringComparison.OrdinalIgnoreCase)) return "MIXED GROUPS";
            }
            if (found == null) return "UNASSIGNED";
            return hasUnassigned ? "MIXED GROUPS" : found;
        }

        public static string FormatUNum(int zeroBasedU) => $"U{zeroBasedU + 1:00}";

        public static string FormatUnitURange(MsrUnitSnapshot u, string sep = "–")
        {
            if (u == null) return string.Empty;
            string uSpan = u.SpanU >= 2
                ? $"U{u.BottomU + 1:00}{sep}U{u.BottomU + u.SpanU:00}"
                : $"U{u.BottomU + 1:00}";
            return (u.Kind == MsrUnitKind.BladeCompute && u.BladeBayIndex >= 0)
                ? $"{uSpan} · B{u.BladeBayIndex + 1}"
                : uSpan;
        }

        public static string FormatMemberCompactSpecs(MsrUnitSnapshot u)
        {
            if (u.IsCompute)
            {
                MsrHostVmStats st = GetHostVmStats(u.ReferenceId);
                if (st.VmCount > 0)
                {
                    string gpuUse = u.Specs.GpuCores > 0
                        ? $" · {st.AllocVgpu}/{u.Specs.GpuCores} pGPU"
                        : string.Empty;
                    return $"{st.VmCount} VM · {MsrHardwareSpecs.FormatCapacityGb(st.AllocRamGb)}/{MsrHardwareSpecs.FormatCapacityGb(u.Specs.RamGb)}{gpuUse}";
                }
                string gpu = u.Specs.GpuCores > 0 ? $" · {MsrHardwareSpecs.FormatGpuCoresAndClock(u.Specs.GpuCores, u.Specs.GpuMhz, u.Specs.GpuVramGb)}" : string.Empty;
                return $"{u.Specs.CpuCores} pCPU ({MsrHardwareSpecs.FormatCpuFreqMhz(u.Specs.CpuMhz)}) · {MsrHardwareSpecs.FormatCapacityGb(u.Specs.RamGb)}{gpu}";
            }
            if (u.Kind == MsrUnitKind.Storage2U)
                return $"{MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)} · {u.Specs.StorageThroughputGbps:F1} GB/s ({u.SsdCount}/8 SSD)";
            return FormatUnitShortSummary(u);
        }

        public static string FormatRackServerSummary(MsrRackSnapshot rack)
        {
            int c = 0, s = 0, n = 0;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (u.Kind == MsrUnitKind.BladeChassis4U) c += u.SeatedBladeCount;
                else if (u.IsCompute) c++;
                else if (u.Kind == MsrUnitKind.Storage2U) s++;
                else if (u.Kind == MsrUnitKind.Network1U) n++;
            }
            if (c == 0 && s == 0 && n == 0) return "Empty";
            return $"{c} Compute · {s} Storage · {n} Net";
        }

        public static string FormatBladeTypeCode(BladeModelKind kind)
        {
            return kind == BladeModelKind.Heavy ? "H2"
                 : kind == BladeModelKind.Gpu   ? "G1"
                 : "S1";
        }

        public static string FormatUnitShortSummary(MsrUnitSnapshot u)
        {
            switch (u.Kind)
            {
                case MsrUnitKind.Compute2U: return $"{u.CpuCount}C · {u.RamCount}R · {u.GpuCount}G";
                case MsrUnitKind.Compute1U: return $"{u.CpuCount}C · {u.RamCount}R";
                case MsrUnitKind.BladeChassis4U: return $"{u.SeatedBladeCount}/8 Blades";
                case MsrUnitKind.BladeCompute:
                    return u.GpuSlotCount > 0
                        ? $"[{FormatBladeTypeCode(u.BladeKind)}] {u.CpuCount}C · {u.RamCount}R · {u.GpuCount}G"
                        : $"[{FormatBladeTypeCode(u.BladeKind)}] {u.CpuCount}C · {u.RamCount}R";
                case MsrUnitKind.Storage2U: return $"{u.SsdCount}/8 SSDs";
                case MsrUnitKind.Network1U:
                    return u.FirewallCount > 0
                        ? $"{u.LanCount} LAN · {u.WanCount} WAN · {u.FirewallCount} FW"
                        : $"{u.LanCount} LAN · {u.WanCount} WAN";
                case MsrUnitKind.Blanking1U: return "Blanking";
                default: return "Unit";
            }
        }

        public static string FormatPartWithSpecs(MsrSlotSnapshot ss)
        {
            string baseName = FormatCompactPart(ss);
            string spec = MsrHardwareSpecs.FormatComponentSpecBadge(ss.InstalledKind, ss.InstalledTier);
            return string.IsNullOrEmpty(spec) ? baseName : $"{baseName}  ·  {spec}";
        }

        public static string FormatCompactPart(MsrSlotSnapshot ss)
        {
            switch (ss.InstalledKind)
            {
                case MsrComponentKind.Cpu: return "Server CPU";
                case MsrComponentKind.Ram: return "ECC RAM";
                case MsrComponentKind.Gpu: return "Compute GPU";
                case MsrComponentKind.Drive: return "Enterprise SSD";
                case MsrComponentKind.LanModule: return "LAN Switch Module";
                case MsrComponentKind.WanModule: return "WAN Uplink Module";
                case MsrComponentKind.FirewallModule: return "Firewall & Mgmt";
                default: return ss.InstalledName ?? "Part";
            }
        }

        public static void GetComponentWatts(MsrComponentKind kind, int tier, out float idleW, out float loadW)
        {
            switch (kind)
            {
                case MsrComponentKind.Cpu:
                    MsrCpuSpec cpu = MsrHardwareSpecs.GetCpu(tier);
                    idleW = cpu.IdleWatts; loadW = cpu.LoadWatts; return;
                case MsrComponentKind.Ram:
                    MsrRamSpec ram = MsrHardwareSpecs.GetRam(tier);
                    idleW = ram.IdleWatts; loadW = ram.LoadWatts; return;
                case MsrComponentKind.Gpu:
                    MsrGpuSpec gpu = MsrHardwareSpecs.GetGpu(tier);
                    idleW = gpu.IdleWatts; loadW = gpu.LoadWatts; return;
                case MsrComponentKind.Drive:
                    MsrDriveSpec drv = MsrHardwareSpecs.GetDrive(tier);
                    idleW = drv.IdleWatts; loadW = drv.LoadWatts; return;
                case MsrComponentKind.LanModule:
                    MsrLanSpec lan = MsrHardwareSpecs.GetLan(tier);
                    idleW = lan.IdleWatts; loadW = lan.LoadWatts; return;
                case MsrComponentKind.WanModule:
                    MsrWanSpec wan = MsrHardwareSpecs.GetWan(tier);
                    idleW = wan.IdleWatts; loadW = wan.LoadWatts; return;
                case MsrComponentKind.FirewallModule:
                    idleW = MsrHardwareSpecs.FirewallIdleWatts; loadW = MsrHardwareSpecs.FirewallLoadWatts; return;
                default:
                    idleW = 0f; loadW = 0f; return;
            }
        }

        public static (string text, Vector4 color) GetContractPhaseBadge(MsrActiveContract c)
        {
            switch (c.Phase)
            {
                case MsrContractPhase.Downloading: return ("DOWNLOADING", MsrImGuiStyle.AccentCyan);
                case MsrContractPhase.Migrating:   return ("MIGRATING", MsrImGuiStyle.AccentOrange);
                case MsrContractPhase.Uploading:   return ("UPLOADING", MsrImGuiStyle.StatusOk);
                case MsrContractPhase.Terminating:
                    if (c.IsInOffboardNotice)
                    {
                        if (c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth)
                            return (c.SlaHealth < 50f ? "SLA BREACH" : "SLA RISK", MsrImGuiStyle.StatusErr);
                        if (c.IsDedicatedFloorBreached)
                            return ("FLOOR BREACH", MsrImGuiStyle.StatusErr);
                        return ("NOTICE", MsrImGuiStyle.StatusWarn);
                    }
                    return ("OFFBOARDING", MsrImGuiStyle.AccentOrange);
                case MsrContractPhase.Running:
                {
                    if (c.Mode == MsrWorkloadMode.SlaContinuous && c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth)
                        return (c.SlaHealth < 50f ? "SLA BREACH" : "SLA RISK", MsrImGuiStyle.StatusErr);
                    if (c.IsDedicatedFloorBreached)
                        return ("FLOOR BREACH", MsrImGuiStyle.StatusErr);
                    bool anyIssue = false;
                    bool anyProvisioning = false;
                    for (int i = 0; i < c.Vms.Count; i++)
                    {
                        MsrVmStatus st = c.Vms[i].Status;
                        if (st == MsrVmStatus.Offline || st == MsrVmStatus.Degraded) anyIssue = true;
                        else if (st == MsrVmStatus.Provisioning || st == MsrVmStatus.Downloading) anyProvisioning = true;
                    }
                    if (anyIssue) return ("DEGRADED", MsrImGuiStyle.StatusWarn);
                    if (anyProvisioning) return ("DEPLOYING", MsrImGuiStyle.AccentCyan);
                    return ("RUNNING", MsrImGuiStyle.StatusOk);
                }
                default: return ("ENDED", MsrImGuiStyle.StatusOff);
            }
        }

        public static (string text, Vector4 color, string tooltip) GetDiurnalBadge(MsrDiurnalProfile profile)
        {
            switch (profile)
            {
                case MsrDiurnalProfile.DayPeak:
                    return ("DAY", MsrImGuiStyle.StatusWarn,
                        "Daytime load profile (0.55x–1.15x): peaks around midday, dips overnight. Pair with NIGHT workloads on shared groups.");
                case MsrDiurnalProfile.OffPeak:
                    return ("NIGHT", MsrImGuiStyle.AccentCyan,
                        "Off-peak night profile (0.55x–1.15x): peaks overnight, quiet during the day. Pair with DAY workloads on shared groups.");
                default:
                    return ("24/7", MsrImGuiStyle.TextSecondary,
                        "Steady 24/7 workload (1.00x): consistent round-the-clock demand across day and night.");
            }
        }

        public static void DrawDiurnalBadge(MsrDiurnalProfile profile)
        {
            (string txt, Vector4 col, string tip) = GetDiurnalBadge(profile);
            MsrImGuiWidgets.Badge(txt, col);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.ShowTooltip(tip);
        }

        public static (string text, Vector4 color) GetVmStatusBadge(MsrVmStatus st)
        {
            switch (st)
            {
                case MsrVmStatus.Downloading:  return ("DOWNLOADING", MsrImGuiStyle.AccentCyan);
                case MsrVmStatus.Provisioning: return ("CLONING", MsrImGuiStyle.AccentCyan);
                case MsrVmStatus.Running:      return ("RUNNING", MsrImGuiStyle.StatusOk);
                case MsrVmStatus.Migrating:    return ("MIGRATING", MsrImGuiStyle.AccentOrange);
                case MsrVmStatus.Degraded:     return ("DEGRADED", MsrImGuiStyle.StatusWarn);
                case MsrVmStatus.ShuttingDown: return ("STOPPING", MsrImGuiStyle.StatusWarn);
                default:                       return ("OFFLINE", MsrImGuiStyle.StatusErr);
            }
        }

        public static Vector4 GetVmClassColor(MsrVmClass cls)
        {
            switch (cls)
            {
                case MsrVmClass.Control:     return MsrImGuiStyle.TextMuted;
                case MsrVmClass.Memory:      return new Vector4(0.68f, 0.50f, 0.96f, 1f);
                case MsrVmClass.Storage:     return MsrImGuiStyle.UnitStorage;
                case MsrVmClass.EdgeNet:     return MsrImGuiStyle.UnitNetwork;
                case MsrVmClass.Compute:     return MsrImGuiStyle.AccentOrange;
                case MsrVmClass.Accelerator: return MsrImGuiStyle.GetTierVec(4);
                default:                     return MsrImGuiStyle.UnitCompute;
            }
        }

        public static (string text, Vector4 color, string tooltip) GetArchetypeBadge(MsrWorkloadArchetype archetype)
        {
            switch (archetype)
            {
                case MsrWorkloadArchetype.LatencyCritical:
                    return ("LATENCY-CRIT", MsrImGuiStyle.StatusErr, "Strict scheduling delay <= 12-15 ms, sensitive to co-stop, SAN wait, and clock mismatch.");
                case MsrWorkloadArchetype.ThroughputBatch:
                    return ("BATCH / HPC", MsrImGuiStyle.AccentCyan, "Throughput-driven soak campaign (95-99% duty). Ignores jitter; driven by physical GHz and SAN checkpoints.");
                case MsrWorkloadArchetype.StorageArchival:
                    return ("ARCHIVAL I/O", MsrImGuiStyle.UnitStorage, "SAN-bound cold archival & indexing; tolerates high CPU overcommit (<= 45 ms host delay).");
                default:
                    return ("INTERACTIVE", MsrImGuiStyle.AccentOrange, "Dynamic interactive tier (22-55 ms delay window); high delay throttles customer traffic & Cr/hr.");
            }
        }

        public static Vector4 GetDelayColor(MsrWorkloadArchetype archetype, float delayMs)
        {
            if (delayMs <= 0.1f) return MsrImGuiStyle.StatusOk;
            switch (archetype)
            {
                case MsrWorkloadArchetype.LatencyCritical:
                    return delayMs <= 12f ? MsrImGuiStyle.StatusOk : (delayMs <= 22f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusErr);
                case MsrWorkloadArchetype.StorageArchival:
                    return delayMs <= 18f ? MsrImGuiStyle.StatusOk : (delayMs <= 45f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusErr);
                default:
                    return delayMs <= 22f ? MsrImGuiStyle.StatusOk : (delayMs <= 55f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusErr);
            }
        }

        public static (string text, Vector4 color, string fullLabel) GetVmClassBadge(MsrVmInstance vm)
        {
            if (vm == null) return ("APP", MsrImGuiStyle.UnitCompute, "App / Service");
            if (vm.VmId < 0) return ("R&D", MsrImGuiStyle.AccentOrange, "Preemptible R&D Worker");
            MsrVmClass cls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores);
            return (MsrContractGenerator.GetVmClassTag(cls), GetVmClassColor(cls), MsrContractGenerator.GetVmClassFullName(cls));
        }

        public static string FormatVmFootprint(MsrVmInstance vm, bool includeLiveMhz = true)
        {
            string cpu = (includeLiveMhz && vm.LiveCpuMhz > 1f)
                ? $"{vm.CpuCores}v ({MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveCpuMhz)})"
                : $"{vm.CpuCores} vCPU";
            string ram = (includeLiveMhz && vm.LiveRamGb > 0.05f)
                ? $"{vm.LiveRamGb:F0}/{MsrHardwareSpecs.FormatCapacityGb(vm.RamGb)}"
                : MsrHardwareSpecs.FormatCapacityGb(vm.RamGb);
            string gpu = vm.GpuCores > 0
                ? ((includeLiveMhz && vm.LiveGpuMhz > 1f)
                    ? $" · {vm.GpuCores}g ({MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveGpuMhz)})"
                    : $" · {vm.GpuCores} vGPU ({vm.GpuVramGb}G)")
                : string.Empty;
            string stor = vm.StorageTb > 0.01f
                ? ((includeLiveMhz && vm.LiveStorageTb > 0.01f)
                    ? $" · {vm.LiveStorageTb:F1}/{MsrHardwareSpecs.FormatStorageTb(vm.StorageTb)}"
                    : $" · {MsrHardwareSpecs.FormatStorageTb(vm.StorageTb)}")
                : (vm.VmId < 0 ? " · Shared SAN" : string.Empty);
            return $"{cpu} · {ram}{gpu}{stor}";
        }

        public static string FormatVmComputeAndMemory(MsrVmInstance vm, bool includeLive = true)
        {
            if (vm == null) return string.Empty;
            string cpu = (includeLive && vm.LiveCpuMhz > 1f)
                ? $"{vm.CpuCores}v ({MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveCpuMhz)})"
                : $"{vm.CpuCores} vCPU";
            string ram = (includeLive && vm.LiveRamGb > 0.05f)
                ? $"{vm.LiveRamGb:F0}/{MsrHardwareSpecs.FormatCapacityGb(vm.RamGb)}"
                : MsrHardwareSpecs.FormatCapacityGb(vm.RamGb);
            string gpu = vm.GpuCores > 0
                ? ((includeLive && vm.LiveGpuMhz > 1f)
                    ? $" · {vm.GpuCores}g ({MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveGpuMhz)})"
                    : $" · {vm.GpuCores} vGPU")
                : string.Empty;
            return $"{cpu} · {ram}{gpu}";
        }

        public static string FormatVmDiskAndNic(MsrVmInstance vm)
        {
            if (vm == null) return string.Empty;
            if (vm.VmId < 0)
            {
                string rdDisk = vm.LiveStorageIoGbps > 0.01f
                    ? $"R&D SAN ({vm.LiveStorageIoGbps:F1}G IO)"
                    : "Shared R&D SAN";
                string rdNic = vm.LiveWanGbps > 0.01f
                    ? $"{vm.LiveWanGbps:F1}G WAN · {vm.LiveLanGbps:F1}G LAN"
                    : $"{vm.LiveLanGbps:F1}G LAN";
                return $"{rdDisk} · {rdNic}";
            }

            string disk = vm.StorageTb > 0.01f
                ? $"{vm.LiveStorageTb:F1}/{MsrHardwareSpecs.FormatStorageTb(vm.StorageTb)} ({vm.LiveStorageIoGbps:F1}G IO)"
                : "No vDisk";
            string nic = vm.WanGbps > 0.01f
                ? $"{vm.LiveWanGbps:F2}/{vm.WanGbps:F1}G WAN"
                : $"{vm.LiveLanGbps:F1}G LAN";
            return $"{disk} · {nic}";
        }

        public static void DrawVmDevicesTooltip(MsrVmInstance vm)
        {
            if (vm == null || !MsrUiRuntime.CursorVisible) return;
            ImGui.BeginTooltip();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"{vm.Name} — Virtual Hardware Telemetry");
            ImGui.Separator();

            string cpuTxt = $"vCPU: {vm.CpuCores} cores · Live {MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveCpuMhz)} ({vm.LiveCpuDuty * 100f:F0}% busy"
                + (vm.ContentionPct > 0.5f ? $", {vm.ContentionPct:F0}% contended" : string.Empty) + ")";
            MsrImGuiWidgets.TextColored(vm.ContentionPct > 8f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute, cpuTxt);

            float minOs = MsrLivingVmSim.ComputeMinGuestOsRamGb(vm.RamGb);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan,
                $"vRAM: {vm.LiveRamGb:F1} / {MsrHardwareSpecs.FormatCapacityGb(vm.RamGb)} (Min Guest OS {minOs:F1} GB)");

            if (vm.GpuCores > 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange,
                    $"vGPU: {vm.GpuCores} cores · Live {MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveGpuMhz)} ({vm.LiveGpuDuty * 100f:F0}% {vm.GpuLoadProfile}) · {vm.GpuVramGb} GB VRAM");
            }
            if (vm.EffectiveDelayMs > 0.1f || vm.IsCpuClockCapped || vm.IsGpuClockCapped)
            {
                string pinStr = vm.IsHostPinned ? " [PINNED]" : string.Empty;
                string capStr = (vm.IsCpuClockCapped || vm.IsGpuClockCapped) ? " · CLOCK CAP" : string.Empty;
                MsrImGuiWidgets.TextColored(
                    vm.EffectiveDelayMs > 22f || !string.IsNullOrEmpty(capStr) ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary,
                    $"Sched/SAN Delay: {vm.EffectiveDelayMs:F1} ms{capStr}{pinStr}");
            }

            if (vm.VmId < 0)
            {
                string rdIo = vm.LiveStorageIoGbps > 0.005f ? $" · Live I/O {vm.LiveStorageIoGbps:F2} GB/s" : string.Empty;
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.UnitStorage, $"vDisk: Ephemeral R&D Workspace (Shared Group SAN){rdIo}");
                string rdNic = vm.LiveWanGbps > 0.005f
                    ? $"vNIC: WAN {vm.LiveWanGbps:F2} Gbps · East-West LAN {vm.LiveLanGbps:F2} Gbps"
                    : $"vNIC: East-West LAN {vm.LiveLanGbps:F2} Gbps";
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.UnitNetwork, rdNic);
            }
            else
            {
                string compStr = vm.CompactionBurstRemainingSec > 0f ? " · COMPACTING" : string.Empty;
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.UnitStorage,
                    $"vDisk: {vm.LiveStorageTb:F2} / {MsrHardwareSpecs.FormatStorageTb(vm.StorageTb)} · I/O {vm.LiveStorageIoGbps:F2} / {vm.StorageIoGbps:F1} GB/s{compStr}");
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.UnitNetwork,
                    $"vNIC: WAN {vm.LiveWanGbps:F2} / {vm.WanGbps:F2} Gbps · LAN {vm.LiveLanGbps:F2} Gbps");
            }
            ImGui.EndTooltip();
        }

        public static string FormatTimeShort(float seconds)
        {
            if (seconds <= 0.5f) return "<1s";
            int s = Mathf.CeilToInt(seconds);
            if (s < 60) return $"{s}s";
            int m = s / 60;
            int rem = s % 60;
            return $"{m}m {rem:00}s";
        }

        public static string FormatEta(float remainingGb, float rateGBps)
        {
            if (remainingGb <= 0.01f) return "0s";
            if (rateGBps <= 0.001f) return "Paused";
            return FormatTimeShort(remainingGb / rateGBps);
        }

        public static string FormatResearchEta(double remainingRp, float rpPerSec)
        {
            if (remainingRp <= 0.1) return "Done";
            if (rpPerSec <= 0.01f) return "0 RP/s (Enable R&D)";
            double sec = remainingRp / rpPerSec;
            double days = sec / 1200.0; // Standard Stationeers 20-minute day
            if (sec < 60.0) return $"{sec:F0}s";
            if (sec < 3600.0)
            {
                int m = (int)(sec / 60.0);
                int s = (int)(sec % 60.0);
                return days >= 0.5 ? $"{m}m {s:00}s (~{days:F1}d)" : $"{m}m {s:00}s";
            }
            if (sec < 86400.0)
            {
                int h = (int)(sec / 3600.0);
                int m = (int)((sec % 3600.0) / 60.0);
                return $"{h}h {m:00}m (~{days:F0}d)";
            }
            double hrs = sec / 3600.0;
            return $"{hrs:F0}h (~{days:F0} days)";
        }

        public static void DrawRackHoverTooltip(MsrRackSnapshot rack)
        {
            if (rack == null || !MsrUiRuntime.CursorVisible) return;
            ImGui.BeginTooltip();
            (string stTxt, Vector4 stCol) = GetRackStatus(rack);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, rack.DisplayName);
            ImGui.SameLine();
            MsrImGuiWidgets.TextColored(stCol, $"[{stTxt}]");
            ImGui.Separator();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                $"Slots: {rack.UsedU}/12 U   ·   Temp: {rack.ChassisTempC:F1}°C   ·   Power: {MsrHardwareSpecs.FormatPower(rack.Watts)} (Peak {MsrHardwareSpecs.FormatPower(rack.PeakWatts)})");
            if (rack.Units.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No units mounted.");
            }
            else
            {
                for (int i = 0; i < rack.Units.Count; i++)
                {
                    MsrUnitSnapshot u = rack.Units[i];
                    string uPos = u.SpanU >= 2 ? FormatUnitURange(u, "-") : $"{FormatUNum(u.BottomU)}   ";
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.GetUnitVec(u.Kind), $"{uPos}  {u.DisplayName}");
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"({FormatUnitShortSummary(u)})");
                    if (!string.IsNullOrEmpty(u.GroupName))
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"[{u.GroupName}]");
                    }
                }
            }
            ImGui.EndTooltip();
        }

        public static void DrawUnitHoverTooltip(MsrUnitSnapshot unit, int highlightSlotIdx = -1)
        {
            if (unit == null || !MsrUiRuntime.CursorVisible) return;
            ImGui.BeginTooltip();
            Vector4 accent = unit.Kind == MsrUnitKind.BladeCompute
                ? MsrImGuiStyle.GetBladeKindVec(unit.BladeKind)
                : MsrImGuiStyle.GetUnitVec(unit.Kind);
            string posStr = FormatUnitURange(unit);
            string header = unit.Kind == MsrUnitKind.BladeCompute
                ? $"{unit.DisplayName}  [{FormatBladeTypeCode(unit.BladeKind)} @ {posStr}]"
                : $"{unit.DisplayName}  ({unit.SpanU}U @ {posStr})";
            MsrImGuiWidgets.TextColored(accent, header);
            if (!string.IsNullOrEmpty(unit.GroupName))
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"Server Group: {unit.GroupName}");
            if (unit.IsCompute)
            {
                MsrHostVmStats hs = GetHostVmStats(unit.ReferenceId);
                string vmInfo = hs.VmCount > 0
                    ? $"Hosted VMs: {hs.VmCount} VM(s) · Load {hs.UnitLoad * 100f:F0}%"
                    : "Hosted VMs: 0 (Idle)";
                Vector4 vmCol = hs.AnyDegradedVm ? MsrImGuiStyle.StatusErr
                              : hs.VmCount > 0 ? MsrImGuiStyle.StatusOk
                              : MsrImGuiStyle.TextMuted;
                MsrImGuiWidgets.TextColored(vmCol, vmInfo);
            }
            ImGui.Separator();

            if (unit.Kind == MsrUnitKind.BladeChassis4U)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"{unit.SeatedBladeCount}/8 Blades Seated · {unit.LanPortDemand} LAN Port(s) · {unit.Specs.CpuCores} pCPU · {MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb)}");
            }
            else if (unit.TotalSlots == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Passive airflow blanking plate.");
            }
            else
            {
                int shown = 0;
                for (int i = 0; i < unit.Slots.Count; i++)
                {
                    MsrSlotSnapshot ss = unit.Slots[i];
                    bool isHighlighted = i == highlightSlotIdx;
                    if (!ss.IsOccupied && !isHighlighted) continue;
                    shown++;

                    if (highlightSlotIdx >= 0)
                    {
                        string lbl = isHighlighted ? $"> {ss.SlotLabel}" : $"  {ss.SlotLabel}";
                        MsrImGuiWidgets.TextColored(isHighlighted ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted, $"{lbl,-11}");
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"{ss.SlotLabel,-9}");
                    }
                    ImGui.SameLine();

                    if (!ss.IsOccupied)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "— Empty —");
                    }
                    else if (ss.InstalledKind == MsrComponentKind.FirewallModule)
                    {
                        string fwId = ss.FirewallRef != null ? ss.FirewallRef.MgmtNetworkId : "Firewall";
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"[FW] Firewall & Mgmt ({fwId})");
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.GetTierVec(ss.InstalledTier), $"[T{ss.InstalledTier}] {FormatPartWithSpecs(ss)}");
                    }
                }
                if (shown == 0)
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"All {unit.TotalSlots} slot(s) currently empty.");
            }
            ImGui.EndTooltip();
        }
    }
}
