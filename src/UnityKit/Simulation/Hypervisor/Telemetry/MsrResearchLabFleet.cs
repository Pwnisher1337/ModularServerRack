using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    internal enum MsrLabRpFormula : byte
    {
        Cpu     = 0,
        Gpu     = 1,
        Storage = 2
    }

    internal readonly struct MsrLabVmBlueprint
    {
        public readonly string SlotKey;
        public readonly string RolePrefix;
        public readonly MsrResearchRoleKind RoleKind;
        public readonly MsrVmClass VmClass;
        public readonly MsrWorkloadArchetype Archetype;
        public readonly int CpuCores;
        public readonly int RamGb;
        public readonly int GpuCores;
        public readonly int GpuVramGb;
        public readonly float StorageTb;
        public readonly float StorageIoGbps;
        public readonly int SpawnStage; // 0 = Stage A (0-25%), 1 = Stage B (25%+)
        public readonly MsrLabRpFormula RpFormula;

        public MsrLabVmBlueprint(
            string slotKey,
            string rolePrefix,
            MsrResearchRoleKind roleKind,
            MsrVmClass vmClass,
            MsrWorkloadArchetype archetype,
            int cpuCores,
            int ramGb,
            int gpuCores,
            int gpuVramGb,
            float storageTb,
            float storageIoGbps,
            int spawnStage,
            MsrLabRpFormula rpFormula)
        {
            SlotKey = slotKey;
            RolePrefix = rolePrefix;
            RoleKind = roleKind;
            VmClass = vmClass;
            Archetype = archetype;
            CpuCores = cpuCores;
            RamGb = ramGb;
            GpuCores = gpuCores;
            GpuVramGb = gpuVramGb;
            StorageTb = storageTb;
            StorageIoGbps = storageIoGbps;
            SpawnStage = spawnStage;
            RpFormula = rpFormula;
        }
    }

    /// <summary>
    /// Zero-allocation Core Lab Fleet blueprints &amp; scale-out sweep specs for all 17 Research nodes.
    /// Every Lab VM uses real physical CPU/GPU Cores, strict 1:1 RAM/VRAM, and workload archetypes
    /// so Research labs naturally teach horizontal scale-out, host pinning, and contention management.
    /// </summary>
    internal static class MsrResearchLabFleet
    {
        public const int MaxLabVmsPerProject = 96;

        // Reusable short helpers matching RoleKind tags
        private static MsrLabVmBlueprint Ctrl(string slot, int cpu, int ram, int stage = 0) =>
            new MsrLabVmBlueprint(slot, "rd-ctrl", MsrResearchRoleKind.Control, MsrVmClass.Control, MsrWorkloadArchetype.InteractiveBurst, cpu, ram, 0, 0, 0.2f, 0.1f, stage, MsrLabRpFormula.Cpu);

        private static MsrLabVmBlueprint Db(string slot, int cpu, int ram, int stage = 0) =>
            new MsrLabVmBlueprint(slot, "rd-db", MsrResearchRoleKind.Database, MsrVmClass.Memory, MsrWorkloadArchetype.StorageArchival, cpu, ram, 0, 0, 1.0f, 0.4f, stage, MsrLabRpFormula.Storage);

        private static MsrLabVmBlueprint Sim(string slot, int cpu, int ram, int stage) =>
            new MsrLabVmBlueprint(slot, "rd-sim", MsrResearchRoleKind.CpuSim, MsrVmClass.Compute, MsrWorkloadArchetype.ThroughputBatch, cpu, ram, 0, 0, 0.5f, 0.3f, stage, MsrLabRpFormula.Cpu);

        private static MsrLabVmBlueprint Gpu(string slot, int cpu, int ram, int gpu, int vram, int stage) =>
            new MsrLabVmBlueprint(slot, "rd-gpu", MsrResearchRoleKind.GpuAccel, MsrVmClass.Accelerator, MsrWorkloadArchetype.ThroughputBatch, cpu, ram, gpu, vram, 1.0f, 0.5f, stage, MsrLabRpFormula.Gpu);

        private static MsrLabVmBlueprint Bench(string slot, int cpu, int ram, float ioGbps, int stage) =>
            new MsrLabVmBlueprint(slot, "rd-bench", MsrResearchRoleKind.SanBench, MsrVmClass.Storage, MsrWorkloadArchetype.StorageArchival, cpu, ram, 0, 0, 2.0f, ioGbps, stage, MsrLabRpFormula.Storage);

        private static MsrLabVmBlueprint Meta(string slot, int cpu, int ram, float ioGbps, int stage) =>
            new MsrLabVmBlueprint(slot, "rd-meta", MsrResearchRoleKind.SanMeta, MsrVmClass.Memory, MsrWorkloadArchetype.InteractiveBurst, cpu, ram, 0, 0, 1.5f, ioGbps, stage, MsrLabRpFormula.Storage);

        private static MsrLabVmBlueprint Pkt(string slot, int cpu, int ram, int stage) =>
            new MsrLabVmBlueprint(slot, "rd-pkt", MsrResearchRoleKind.NetPacket, MsrVmClass.EdgeNet, MsrWorkloadArchetype.InteractiveBurst, cpu, ram, 0, 0, 0.3f, 0.2f, stage, MsrLabRpFormula.Cpu);

        private static MsrLabVmBlueprint Lat(string slot, int cpu, int ram, int stage) =>
            new MsrLabVmBlueprint(slot, "rd-lat", MsrResearchRoleKind.LatencyProbe, MsrVmClass.Control, MsrWorkloadArchetype.LatencyCritical, cpu, ram, 0, 0, 0.2f, 0.1f, stage, MsrLabRpFormula.Cpu);

        private static MsrLabVmBlueprint Therm(string slot, int cpu, int ram, int stage) =>
            new MsrLabVmBlueprint(slot, "rd-therm", MsrResearchRoleKind.ThermalSim, MsrVmClass.Compute, MsrWorkloadArchetype.ThroughputBatch, cpu, ram, 0, 0, 0.4f, 0.2f, stage, MsrLabRpFormula.Cpu);

        private static MsrLabVmBlueprint Mem(string slot, int cpu, int ram, int stage) =>
            new MsrLabVmBlueprint(slot, "rd-mem", MsrResearchRoleKind.HeavyMem, MsrVmClass.Memory, MsrWorkloadArchetype.InteractiveBurst, cpu, ram, 0, 0, 0.8f, 0.4f, stage, MsrLabRpFormula.Cpu);

        // Pre-allocated Core Fleet Tables (0 B/tick GC!)
        private static readonly MsrLabVmBlueprint[] SiliconCpuT2Fleet =
        {
            Ctrl("c1", 2, 4, 0), Db("d1", 4, 16, 0), Sim("s1", 8, 32, 0),
            Sim("s2", 8, 32, 1), Sim("s3", 8, 32, 1), Meta("m1", 4, 24, 0.8f, 1)
        };

        private static readonly MsrLabVmBlueprint[] SiliconGpuT2Fleet =
        {
            Ctrl("c1", 2, 4, 0), Db("d1", 4, 16, 0), Sim("s1", 8, 32, 0), Gpu("g1", 4, 16, 8, 12, 0),
            Gpu("g2", 4, 16, 8, 12, 1), Gpu("g3", 4, 16, 8, 12, 1)
        };

        private static readonly MsrLabVmBlueprint[] SiliconT3Fleet =
        {
            Ctrl("c1", 4, 8, 0), Db("d1", 8, 48, 0), Sim("s1", 16, 64, 0), Gpu("g1", 8, 32, 16, 24, 0),
            Sim("s2", 16, 64, 1), Sim("s3", 16, 64, 1), Gpu("g2", 8, 32, 16, 24, 1), Gpu("g3", 8, 32, 16, 24, 1)
        };

        private static readonly MsrLabVmBlueprint[] SiliconT4Fleet =
        {
            Ctrl("c1", 8, 16, 0), Db("d1", 16, 128, 0), Sim("s1", 32, 128, 0), Gpu("g1", 16, 64, 32, 48, 0),
            Sim("s2", 32, 128, 1), Sim("s3", 32, 128, 1), Gpu("g2", 16, 64, 32, 48, 1), Gpu("g3", 16, 64, 32, 48, 1)
        };

        private static readonly MsrLabVmBlueprint[] BladesT2Fleet =
        {
            Ctrl("c1", 2, 4, 0), Db("d1", 4, 16, 0), Therm("t1", 6, 16, 0),
            Sim("s1", 8, 32, 1), Therm("t2", 6, 16, 1)
        };

        private static readonly MsrLabVmBlueprint[] BladeGpuT2Fleet =
        {
            Ctrl("c1", 2, 4, 0), Db("d1", 4, 16, 0), Gpu("g1", 4, 16, 8, 12, 0),
            Therm("t1", 6, 16, 1), Gpu("g2", 4, 16, 8, 12, 1)
        };

        private static readonly MsrLabVmBlueprint[] BladeHeavyT3Fleet =
        {
            Ctrl("c1", 4, 8, 0), Db("d1", 8, 48, 0), Mem("m1", 8, 64, 0),
            Sim("s1", 16, 64, 1), Mem("m2", 8, 64, 1), Sim("s2", 16, 64, 1)
        };

        private static readonly MsrLabVmBlueprint[] StorageT2Fleet =
        {
            Ctrl("c1", 2, 4, 0), Bench("b1", 4, 16, 1.5f, 0), Meta("m1", 4, 24, 1.0f, 0),
            Bench("b2", 4, 16, 1.5f, 1), Bench("b3", 4, 16, 1.5f, 1)
        };

        private static readonly MsrLabVmBlueprint[] StorageT3Fleet =
        {
            Ctrl("c1", 4, 8, 0), Bench("b1", 8, 32, 4.0f, 0), Meta("m1", 8, 64, 2.5f, 0),
            Bench("b2", 8, 32, 4.0f, 1), Bench("b3", 8, 32, 4.0f, 1), Meta("m2", 8, 64, 2.5f, 1)
        };

        private static readonly MsrLabVmBlueprint[] StorageT4Fleet =
        {
            Ctrl("c1", 8, 16, 0), Bench("b1", 16, 64, 9.0f, 0), Meta("m1", 16, 128, 5.0f, 0),
            Bench("b2", 16, 64, 9.0f, 1), Bench("b3", 16, 64, 9.0f, 1), Meta("m2", 16, 128, 5.0f, 1)
        };

        private static readonly MsrLabVmBlueprint[] NetworkT2Fleet =
        {
            Ctrl("c1", 2, 4, 0), Pkt("p1", 6, 16, 0), Lat("l1", 4, 8, 0),
            Pkt("p2", 6, 16, 1), Lat("l2", 4, 8, 1)
        };

        private static readonly MsrLabVmBlueprint[] NetworkT3Fleet =
        {
            Ctrl("c1", 4, 8, 0), Pkt("p1", 12, 32, 0), Lat("l1", 8, 16, 0),
            Pkt("p2", 12, 32, 1), Pkt("p3", 12, 32, 1), Lat("l2", 8, 16, 1)
        };

        private static readonly MsrLabVmBlueprint[] NetworkT4Fleet =
        {
            Ctrl("c1", 8, 16, 0), Pkt("p1", 24, 64, 0), Lat("l1", 16, 32, 0),
            Pkt("p2", 24, 64, 1), Pkt("p3", 24, 64, 1), Lat("l2", 16, 32, 1)
        };

        private static readonly MsrLabVmBlueprint[] AutoDrsFleet =
        {
            Ctrl("c1", 2, 4, 0), Db("d1", 2, 8, 0), Lat("l1", 2, 8, 1)
        };

        private static readonly MsrLabVmBlueprint[] SanDedupT2Fleet =
        {
            Ctrl("c1", 2, 4, 0), Meta("m1", 4, 24, 1.0f, 0), Bench("b1", 4, 16, 1.2f, 1)
        };

        private static readonly MsrLabVmBlueprint[] SchedTuningT3Fleet =
        {
            Ctrl("c1", 4, 8, 0), Lat("l1", 8, 16, 0), Lat("l2", 8, 16, 1), Sim("s1", 8, 32, 1)
        };

        private static readonly MsrLabVmBlueprint[] TunnelCompT4Fleet =
        {
            Ctrl("c1", 8, 16, 0), Pkt("p1", 16, 32, 0), Lat("l1", 16, 32, 0),
            Pkt("p2", 16, 32, 1), Lat("l2", 16, 32, 1)
        };

        private static readonly MsrLabVmBlueprint[] ZfsReplicationT2Fleet =
        {
            Ctrl("c1", 2, 4, 0), Meta("m1", 4, 24, 1.0f, 0), Bench("b1", 4, 16, 1.4f, 0),
            Bench("b2", 4, 16, 1.4f, 1)
        };

        private static readonly MsrLabVmBlueprint[] HaDistributedSanT3Fleet =
        {
            Ctrl("c1", 4, 8, 0), Bench("b1", 8, 32, 3.5f, 0), Pkt("p1", 12, 32, 0),
            Bench("b2", 8, 32, 3.5f, 1), Lat("l1", 8, 16, 1)
        };

        public static MsrLabVmBlueprint[] GetCoreBlueprint(MsrResearchNodeId id)
        {
            switch (id)
            {
                case MsrResearchNodeId.SiliconCpuT2:  return SiliconCpuT2Fleet;
                case MsrResearchNodeId.SiliconGpuT2:  return SiliconGpuT2Fleet;
                case MsrResearchNodeId.SiliconT3:     return SiliconT3Fleet;
                case MsrResearchNodeId.SiliconT4:     return SiliconT4Fleet;
                case MsrResearchNodeId.BladesT2:      return BladesT2Fleet;
                case MsrResearchNodeId.BladeGpuT2:    return BladeGpuT2Fleet;
                case MsrResearchNodeId.BladeHeavyT3:  return BladeHeavyT3Fleet;
                case MsrResearchNodeId.StorageT2:     return StorageT2Fleet;
                case MsrResearchNodeId.StorageT3:     return StorageT3Fleet;
                case MsrResearchNodeId.StorageT4:     return StorageT4Fleet;
                case MsrResearchNodeId.NetworkT2:     return NetworkT2Fleet;
                case MsrResearchNodeId.NetworkT3:     return NetworkT3Fleet;
                case MsrResearchNodeId.NetworkT4:     return NetworkT4Fleet;
                case MsrResearchNodeId.AutoDrs:            return AutoDrsFleet;
                case MsrResearchNodeId.SanDedupT2:         return SanDedupT2Fleet;
                case MsrResearchNodeId.SchedTuningT3:      return SchedTuningT3Fleet;
                case MsrResearchNodeId.TunnelCompT4:       return TunnelCompT4Fleet;
                case MsrResearchNodeId.ZfsReplicationT2:   return ZfsReplicationT2Fleet;
                case MsrResearchNodeId.HaDistributedSanT3: return HaDistributedSanT3Fleet;
                default:                                   return Array.Empty<MsrLabVmBlueprint>();
            }
        }

        public static MsrLabVmBlueprint GetSweepWorkerBlueprint(MsrResearchNode node)
        {
            if (node == null) return Sim("ext", 8, 32, 1);
            int t = Mathf.Clamp(node.TargetTier, 2, 4);

            if (node.Id == MsrResearchNodeId.SiliconGpuT2 ||
                node.Id == MsrResearchNodeId.BladeGpuT2 ||
                node.Id == MsrResearchNodeId.SiliconT3 ||
                node.Id == MsrResearchNodeId.SiliconT4)
            {
                return t == 2 ? new MsrLabVmBlueprint("ext", "rd-gpu-ext", MsrResearchRoleKind.GpuAccel, MsrVmClass.Accelerator, MsrWorkloadArchetype.ThroughputBatch, 4, 16, 8, 12, 0.8f, 0.4f, 1, MsrLabRpFormula.Gpu)
                     : t == 3 ? new MsrLabVmBlueprint("ext", "rd-gpu-ext", MsrResearchRoleKind.GpuAccel, MsrVmClass.Accelerator, MsrWorkloadArchetype.ThroughputBatch, 8, 32, 16, 24, 1.0f, 0.5f, 1, MsrLabRpFormula.Gpu)
                              : new MsrLabVmBlueprint("ext", "rd-gpu-ext", MsrResearchRoleKind.GpuAccel, MsrVmClass.Accelerator, MsrWorkloadArchetype.ThroughputBatch, 16, 64, 32, 48, 1.5f, 0.8f, 1, MsrLabRpFormula.Gpu);
            }

            if (node.Id == MsrResearchNodeId.StorageT2 ||
                node.Id == MsrResearchNodeId.StorageT3 ||
                node.Id == MsrResearchNodeId.StorageT4 ||
                node.Id == MsrResearchNodeId.SanDedupT2 ||
                node.Id == MsrResearchNodeId.ZfsReplicationT2 ||
                node.Id == MsrResearchNodeId.HaDistributedSanT3)
            {
                return t == 2 ? new MsrLabVmBlueprint("ext", "rd-bench-ext", MsrResearchRoleKind.SanBench, MsrVmClass.Storage, MsrWorkloadArchetype.StorageArchival, 4, 16, 0, 0, 1.5f, 1.5f, 1, MsrLabRpFormula.Storage)
                     : t == 3 ? new MsrLabVmBlueprint("ext", "rd-bench-ext", MsrResearchRoleKind.SanBench, MsrVmClass.Storage, MsrWorkloadArchetype.StorageArchival, 8, 32, 0, 0, 2.0f, 3.5f, 1, MsrLabRpFormula.Storage)
                              : new MsrLabVmBlueprint("ext", "rd-bench-ext", MsrResearchRoleKind.SanBench, MsrVmClass.Storage, MsrWorkloadArchetype.StorageArchival, 16, 64, 0, 0, 3.0f, 7.5f, 1, MsrLabRpFormula.Storage);
            }

            if (node.Id == MsrResearchNodeId.NetworkT2 ||
                node.Id == MsrResearchNodeId.NetworkT3 ||
                node.Id == MsrResearchNodeId.NetworkT4 ||
                node.Id == MsrResearchNodeId.TunnelCompT4)
            {
                return t == 2 ? new MsrLabVmBlueprint("ext", "rd-pkt-ext", MsrResearchRoleKind.NetPacket, MsrVmClass.EdgeNet, MsrWorkloadArchetype.InteractiveBurst, 6, 16, 0, 0, 0.3f, 0.2f, 1, MsrLabRpFormula.Cpu)
                     : t == 3 ? new MsrLabVmBlueprint("ext", "rd-pkt-ext", MsrResearchRoleKind.NetPacket, MsrVmClass.EdgeNet, MsrWorkloadArchetype.InteractiveBurst, 12, 32, 0, 0, 0.3f, 0.2f, 1, MsrLabRpFormula.Cpu)
                              : new MsrLabVmBlueprint("ext", "rd-pkt-ext", MsrResearchRoleKind.NetPacket, MsrVmClass.EdgeNet, MsrWorkloadArchetype.InteractiveBurst, 24, 64, 0, 0, 0.3f, 0.2f, 1, MsrLabRpFormula.Cpu);
            }

            return t == 2 ? new MsrLabVmBlueprint("ext", "rd-sim-ext", MsrResearchRoleKind.CpuSim, MsrVmClass.Compute, MsrWorkloadArchetype.ThroughputBatch, 8, 32, 0, 0, 0.5f, 0.3f, 1, MsrLabRpFormula.Cpu)
                 : t == 3 ? new MsrLabVmBlueprint("ext", "rd-sim-ext", MsrResearchRoleKind.CpuSim, MsrVmClass.Compute, MsrWorkloadArchetype.ThroughputBatch, 16, 64, 0, 0, 0.6f, 0.4f, 1, MsrLabRpFormula.Cpu)
                          : new MsrLabVmBlueprint("ext", "rd-sim-ext", MsrResearchRoleKind.CpuSim, MsrVmClass.Compute, MsrWorkloadArchetype.ThroughputBatch, 32, 128, 0, 0, 0.8f, 0.5f, 1, MsrLabRpFormula.Cpu);
        }

        public static MsrLabVmBlueprint GetScaleCoordinatorBlueprint(MsrResearchNode node, string slotKey)
        {
            int t = node != null ? Mathf.Clamp(node.TargetTier, 2, 4) : 2;
            int cpu = t == 2 ? 2 : (t == 3 ? 4 : 6);
            int ram = t == 2 ? 4 : (t == 3 ? 8 : 16);
            MsrWorkloadArchetype arch = t >= 3 ? MsrWorkloadArchetype.LatencyCritical : MsrWorkloadArchetype.InteractiveBurst;
            float storTb = t == 2 ? 0.2f : (t == 3 ? 0.25f : 0.3f);
            float storIo = t == 2 ? 0.1f : (t == 3 ? 0.15f : 0.2f);
            return new MsrLabVmBlueprint(
                slotKey, "rd-ctrl-ext", MsrResearchRoleKind.Control, MsrVmClass.Control,
                arch, cpu, ram, 0, 0, storTb, storIo, 1, MsrLabRpFormula.Cpu);
        }

        public static MsrLabVmBlueprint GetScaleDataShardBlueprint(MsrResearchNode node, string slotKey)
        {
            int t = node != null ? Mathf.Clamp(node.TargetTier, 2, 4) : 2;
            int cpu = t == 2 ? 4 : (t == 3 ? 8 : 12);
            int ram = t == 2 ? 16 : (t == 3 ? 32 : 64);
            float storTb = t == 2 ? 1.0f : (t == 3 ? 1.5f : 2.0f);
            float storIo = t == 2 ? 0.6f : (t == 3 ? 1.0f : 1.5f);
            return new MsrLabVmBlueprint(
                slotKey, "rd-db-ext", MsrResearchRoleKind.Database, MsrVmClass.Memory,
                MsrWorkloadArchetype.StorageArchival, cpu, ram, 0, 0, storTb, storIo, 1, MsrLabRpFormula.Storage);
        }

        public static string GetShortNodePrefix(MsrResearchNode node)
        {
            if (node == null) return "t2";
            switch (node.Id)
            {
                case MsrResearchNodeId.SiliconCpuT2:  return "t2cpu";
                case MsrResearchNodeId.SiliconGpuT2:  return "t2gpu";
                case MsrResearchNodeId.SiliconT3:     return "t3sil";
                case MsrResearchNodeId.SiliconT4:     return "t4sil";
                case MsrResearchNodeId.BladesT2:      return "t2bld";
                case MsrResearchNodeId.BladeGpuT2:    return "t2bg";
                case MsrResearchNodeId.BladeHeavyT3:  return "t3h2";
                case MsrResearchNodeId.StorageT2:     return "t2san";
                case MsrResearchNodeId.StorageT3:     return "t3san";
                case MsrResearchNodeId.StorageT4:     return "t4san";
                case MsrResearchNodeId.NetworkT2:     return "t2net";
                case MsrResearchNodeId.NetworkT3:     return "t3net";
                case MsrResearchNodeId.NetworkT4:     return "t4net";
                case MsrResearchNodeId.AutoDrs:            return "drs";
                case MsrResearchNodeId.SanDedupT2:         return "dedup";
                case MsrResearchNodeId.SchedTuningT3:      return "kern";
                case MsrResearchNodeId.TunnelCompT4:       return "tun";
                case MsrResearchNodeId.ZfsReplicationT2:   return "zrep";
                case MsrResearchNodeId.HaDistributedSanT3: return "hasan";
                default:                                   return "rd";
            }
        }

        public static string BuildScaleOutAdvice(MsrResearchNode node, bool anyLabGpuHostOnline)
        {
            if (node == null) return string.Empty;

            if (node.QueuedVms.Count > 0)
            {
                node.InvalidateAdviceCache();
                int qGpu = 0;
                int qCpu = 0;
                int needGpu = 0, needVram = 0, needCpu = 0, needRam = 0;
                for (int i = 0; i < node.QueuedVms.Count; i++)
                {
                    MsrResearchQueuedVm qv = node.QueuedVms[i];
                    if (qv.GpuCores > 0 || qv.GpuVramGb > 0)
                    {
                        qGpu++;
                        needGpu = Math.Max(needGpu, qv.GpuCores);
                        needVram = Math.Max(needVram, qv.GpuVramGb);
                    }
                    else
                    {
                        qCpu++;
                        needCpu = Math.Max(needCpu, qv.CpuCores);
                        needRam = Math.Max(needRam, qv.RamGb);
                    }
                }

                if (qGpu > 0 && !anyLabGpuHostOnline)
                    return $"{qGpu}x rd-gpu queued — add a GPU host ({needGpu} pGPU / {needVram} GB VRAM) to your R&D Lab for major GPU RP/s boost!";
                if (qGpu > 0)
                    return $"{qGpu}x rd-gpu queued ({needGpu} pGPU / {needVram} GB VRAM each) — add GPU Compute Hosts or raise Lab capacity.";
                return $"{qCpu}x Lab VM queued (up to {needCpu} vCPU / {needRam} GB RAM) — add Compute Hosts or ECC RAM to R&D Lab!";
            }

            int ctrlDelayInt = Mathf.RoundToInt(node.CtrlDbAvgDelayMs);
            int avgDelayInt = Mathf.RoundToInt(node.AvgLabHostDelayMs);
            bool ctrlHot = node.CtrlDbAvgDelayMs >= 18f;
            bool avgHot = node.AvgLabHostDelayMs >= 18f;
            int ctrlKey = ctrlHot ? ctrlDelayInt : -1;
            int avgKey = avgHot ? avgDelayInt : (node.SweepWorkerCount == 0 ? avgDelayInt : -1);

            if (node._hasAdviceCache &&
                node._cachedAdvCtrlDelay == ctrlKey &&
                node._cachedAdvContended == node.ContendedVmCount &&
                node._cachedAdvAvgDelay == avgKey &&
                node._cachedAdvClockCap == node.ClockCappedVmCount &&
                node._cachedAdvSweep == node.SweepWorkerCount &&
                node._cachedAdvCoreRun == node.CoreFleetRunning &&
                node._cachedAdvCoreTot == node.CoreFleetTotal &&
                node._cachedAdvAnyGpu == anyLabGpuHostOnline &&
                !string.IsNullOrEmpty(node.ScaleOutAdvice))
            {
                return node.ScaleOutAdvice;
            }

            string built;
            if (ctrlHot)
                built = $"COORD / DB DELAY ({node.CtrlDbAvgDelayMs:F0} ms avg) — tag dedicated 'Ctrl/LAT' & 'Data/DB' hosts in MSR-VE -> Compute Nodes to relieve coordination overhead!";
            else if (node.ContendedVmCount > 0 || avgHot)
                built = $"HOST CONTENTION ({node.ContendedVmCount} VM(s) contended, {node.AvgLabHostDelayMs:F0} ms avg delay) — spread VMs across more R&D Lab hosts (or lower overcommit) to keep +20% Clean Lab Rebate!";
            else if (node.ClockCappedVmCount > 0)
                built = $"{node.ClockCappedVmCount} Lab VM(s) below T{node.ExpectedLabSiliconTier} silicon ref — upgrade R&D Lab CPUs/GPUs to T{node.ExpectedLabSiliconTier}+ for full RP/s.";
            else if (node.SweepWorkerCount > 0)
                built = $"Optimal scale-out + {node.SweepWorkerCount} elastic Sweep Worker(s) boosting throughput!";
            else
                built = node.CoreFleetRunning > 0
                    ? $"Optimal Lab scale-out ({node.CoreFleetRunning}/{node.CoreFleetTotal} Core VMs running, {node.AvgLabHostDelayMs:F0} ms delay)."
                    : "Spinning up Lab VM fleet...";

            node._hasAdviceCache = true;
            node._cachedAdvCtrlDelay = ctrlKey;
            node._cachedAdvContended = node.ContendedVmCount;
            node._cachedAdvAvgDelay = avgKey;
            node._cachedAdvClockCap = node.ClockCappedVmCount;
            node._cachedAdvSweep = node.SweepWorkerCount;
            node._cachedAdvCoreRun = node.CoreFleetRunning;
            node._cachedAdvCoreTot = node.CoreFleetTotal;
            node._cachedAdvAnyGpu = anyLabGpuHostOnline;
            return built;
        }
    }
}
