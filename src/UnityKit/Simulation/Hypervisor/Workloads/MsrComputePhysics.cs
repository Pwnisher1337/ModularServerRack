using System;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Operational personality classification determining how host scheduling delay,
    /// clock scaling, and SAN I/O contention affect SLA, metered load, and batch deadlines.
    /// </summary>
    public enum MsrWorkloadArchetype : byte
    {
        LatencyCritical = 0,
        InteractiveBurst = 1,
        ThroughputBatch = 2,
        StorageArchival = 3
    }

    public readonly struct MsrSlaClockEval
    {
        public readonly float DemandCpuMhz;
        public readonly float DemandGpuMhz;
        public readonly float HostRunnableCpuMhz;
        public readonly float HostRunnableGpuMhz;
        public readonly float CpuClockOverrunMs;
        public readonly float GpuClockOverrunMs;
        public readonly bool IsCpuClockCapped;
        public readonly bool IsGpuClockCapped;
        public readonly float CpuClipFraction;
        public readonly float GpuClipFraction;

        public MsrSlaClockEval(
            float demandCpuMhz,
            float demandGpuMhz,
            float hostRunnableCpuMhz,
            float hostRunnableGpuMhz,
            float cpuClockOverrunMs,
            float gpuClockOverrunMs,
            bool isCpuClockCapped,
            bool isGpuClockCapped,
            float cpuClipFraction,
            float gpuClipFraction)
        {
            DemandCpuMhz = demandCpuMhz;
            DemandGpuMhz = demandGpuMhz;
            HostRunnableCpuMhz = hostRunnableCpuMhz;
            HostRunnableGpuMhz = hostRunnableGpuMhz;
            CpuClockOverrunMs = cpuClockOverrunMs;
            GpuClockOverrunMs = gpuClockOverrunMs;
            IsCpuClockCapped = isCpuClockCapped;
            IsGpuClockCapped = isGpuClockCapped;
            CpuClipFraction = cpuClipFraction;
            GpuClipFraction = gpuClipFraction;
        }
    }

    public readonly struct MsrBatchClockEval
    {
        public readonly float DemandCpuMhz;
        public readonly float DemandGpuMhz;
        public readonly float HostRunnableCpuMhz;
        public readonly float HostRunnableGpuMhz;
        public readonly bool IsCpuClockCapped;
        public readonly bool IsGpuClockCapped;

        public MsrBatchClockEval(
            float demandCpuMhz,
            float demandGpuMhz,
            float hostRunnableCpuMhz,
            float hostRunnableGpuMhz,
            bool isCpuClockCapped,
            bool isGpuClockCapped)
        {
            DemandCpuMhz = demandCpuMhz;
            DemandGpuMhz = demandGpuMhz;
            HostRunnableCpuMhz = hostRunnableCpuMhz;
            HostRunnableGpuMhz = hostRunnableGpuMhz;
            IsCpuClockCapped = isCpuClockCapped;
            IsGpuClockCapped = isGpuClockCapped;
        }
    }

    public readonly struct MsrArchetypeHealthResult
    {
        /// <summary>0 = Nominal (Green), 1 = MildTrouble (85% Floor), 2 = SevereFault (0 Cr/hr, Drains SLA).</summary>
        public readonly int Severity;
        public readonly bool IsClockBottleneck;

        public MsrArchetypeHealthResult(int severity, bool isClockBottleneck)
        {
            Severity = severity;
            IsClockBottleneck = isClockBottleneck;
        }
    }

    public readonly struct MsrBatchDeadlineBreakdown
    {
        public readonly int RefWanTier;
        public readonly float RefWanGbps;
        public readonly float EffRefXferGBps;
        public readonly float MinWanIngestSec;
        public readonly float IdealComputeSec;
        public readonly float MinWanUploadSec;
        public readonly float IdealTotalSec;
        public readonly float DeadlineMargin;
        public readonly float CalibratedDeadlineSec;

        public MsrBatchDeadlineBreakdown(
            int refWanTier,
            float refWanGbps,
            float effRefXferGBps,
            float minWanIngestSec,
            float idealComputeSec,
            float minWanUploadSec,
            float idealTotalSec,
            float deadlineMargin,
            float calibratedDeadlineSec)
        {
            RefWanTier = refWanTier;
            RefWanGbps = refWanGbps;
            EffRefXferGBps = effRefXferGBps;
            MinWanIngestSec = minWanIngestSec;
            IdealComputeSec = idealComputeSec;
            MinWanUploadSec = minWanUploadSec;
            IdealTotalSec = idealTotalSec;
            DeadlineMargin = deadlineMargin;
            CalibratedDeadlineSec = calibratedDeadlineSec;
        }
    }

    /// <summary>
    /// Pure-C# silicon clock physics, closed-form O(H) host scheduling delay,
    /// workload archetype classification, and WAN-calibrated batch deadline math.
    /// Zero UnityEngine dependencies so offline benchmarks link it directly.
    /// </summary>
    public static class MsrComputePhysics
    {
        public static float GetRefCpuClockGhz(int tier)
        {
            switch (ClampTier(tier))
            {
                case 1: return 2.4f;
                case 2: return 3.0f;
                case 3: return 3.7f;
                default: return 4.4f;
            }
        }

        public static float GetRefCpuClockMhz(int tier) => GetRefCpuClockGhz(tier) * 1000f;

        public static float GetRefGpuClockGhz(int tier)
        {
            switch (ClampTier(tier))
            {
                case 1: return 1.5f;
                case 2: return 2.2f;
                case 3: return 3.0f;
                default: return 3.8f;
            }
        }

        public static float GetRefGpuClockMhz(int tier) => GetRefGpuClockGhz(tier) * 1000f;

        public static float GetRefWanBandwidthGbps(int tier)
        {
            switch (ClampTier(tier))
            {
                case 1: return 1f;
                case 2: return 5f;
                case 3: return 20f;
                default: return 80f;
            }
        }

        public static MsrWorkloadArchetype ResolveWorkloadArchetype(
            MsrHostingPathKind path,
            MsrWorkloadMode mode,
            bool strictZeroThrottle)
        {
            if (mode == MsrWorkloadMode.BatchJob)
                return MsrWorkloadArchetype.ThroughputBatch;
            if (path == MsrHostingPathKind.ColdStorage)
                return MsrWorkloadArchetype.StorageArchival;
            if (path == MsrHostingPathKind.FinancialTrading ||
                path == MsrHostingPathKind.BlackBoxDefense ||
                strictZeroThrottle)
                return MsrWorkloadArchetype.LatencyCritical;
            return MsrWorkloadArchetype.InteractiveBurst;
        }

        public static string GetArchetypeBadgeText(MsrWorkloadArchetype archetype)
        {
            switch (archetype)
            {
                case MsrWorkloadArchetype.LatencyCritical: return "LATENCY-CRIT";
                case MsrWorkloadArchetype.ThroughputBatch: return "BATCH / HPC";
                case MsrWorkloadArchetype.StorageArchival: return "ARCHIVAL I/O";
                default: return "INTERACTIVE";
            }
        }

        public static string GetArchetypeShortTag(MsrWorkloadArchetype archetype)
        {
            switch (archetype)
            {
                case MsrWorkloadArchetype.LatencyCritical: return "LAT";
                case MsrWorkloadArchetype.ThroughputBatch: return "BAT";
                case MsrWorkloadArchetype.StorageArchival: return "ARC";
                default: return "INT";
            }
        }

        public static MsrSlaClockEval EvaluateSlaVmClockScaling(
            int contractTier,
            int vmCpuCores,
            int vmGpuCores,
            float rawCpuDuty,
            float rawGpuDuty,
            float hostCpuGhz,
            float hostGpuGhz,
            float hostPerformanceScale)
        {
            float perf = Clamp01(hostPerformanceScale);
            float refCpuGhz = GetRefCpuClockGhz(contractTier);
            float refGpuGhz = GetRefGpuClockGhz(contractTier);
            float demandCpuMhz = Math.Max(0, vmCpuCores) * (refCpuGhz * 1000f) * Clamp01(rawCpuDuty);
            float demandGpuMhz = vmGpuCores > 0 ? vmGpuCores * (refGpuGhz * 1000f) * Clamp01(rawGpuDuty) : 0f;

            float cpuSpeedRatio = refCpuGhz > 0.01f ? (hostCpuGhz * perf) / refCpuGhz : 1f;
            float gpuSpeedRatio = (vmGpuCores > 0 && refGpuGhz > 0.01f) ? (hostGpuGhz * perf) / refGpuGhz : 1f;

            float cpuOverrunMs = cpuSpeedRatio < 0.995f
                ? 10.0f * ((1.0f / Max(0.15f, cpuSpeedRatio)) - 1.0f) * Clamp(0.45f + rawCpuDuty * 0.85f, 0.50f, 1.30f)
                : 0f;
            float gpuOverrunMs = (vmGpuCores > 0 && gpuSpeedRatio < 0.995f)
                ? 10.0f * ((1.0f / Max(0.15f, gpuSpeedRatio)) - 1.0f) * Clamp(0.45f + rawGpuDuty * 0.85f, 0.50f, 1.30f)
                : 0f;

            float vmMaxPhysicalCpuMhz = Math.Max(0, vmCpuCores) * (Max(0f, hostCpuGhz) * 1000f) * perf;
            float vmMaxPhysicalGpuMhz = vmGpuCores > 0 ? vmGpuCores * (Max(0f, hostGpuGhz) * 1000f) * perf : 0f;

            float hostRunnableCpuMhz = Min(demandCpuMhz, vmMaxPhysicalCpuMhz);
            float hostRunnableGpuMhz = Min(demandGpuMhz, vmMaxPhysicalGpuMhz);

            bool isCpuCapped = demandCpuMhz > vmMaxPhysicalCpuMhz * 1.01f && demandCpuMhz > 1f;
            bool isGpuCapped = vmGpuCores > 0 && demandGpuMhz > vmMaxPhysicalGpuMhz * 1.01f && demandGpuMhz > 1f;

            float cpuClipFrac = (demandCpuMhz > 1f && demandCpuMhz > vmMaxPhysicalCpuMhz)
                ? Clamp01((demandCpuMhz - vmMaxPhysicalCpuMhz) / demandCpuMhz)
                : 0f;
            float gpuClipFrac = (vmGpuCores > 0 && demandGpuMhz > 1f && demandGpuMhz > vmMaxPhysicalGpuMhz)
                ? Clamp01((demandGpuMhz - vmMaxPhysicalGpuMhz) / demandGpuMhz)
                : 0f;

            return new MsrSlaClockEval(
                demandCpuMhz,
                demandGpuMhz,
                hostRunnableCpuMhz,
                hostRunnableGpuMhz,
                cpuOverrunMs,
                gpuOverrunMs,
                isCpuCapped,
                isGpuCapped,
                cpuClipFrac,
                gpuClipFrac);
        }

        public static MsrBatchClockEval EvaluateBatchVmRunnable(
            int contractTier,
            int vmCpuCores,
            int vmGpuCores,
            bool isWorker,
            float activeBatchCpuDuty,
            float activeBatchGpuDuty,
            float hostCpuGhz,
            float hostGpuGhz,
            float hostPerformanceScale)
        {
            float perf = Clamp01(hostPerformanceScale);
            float refCpuMhz = GetRefCpuClockMhz(contractTier);
            float refGpuMhz = GetRefGpuClockMhz(contractTier);
            float cpuDuty = Clamp01(activeBatchCpuDuty);
            float gpuDuty = Clamp01(activeBatchGpuDuty);

            float demandCpuMhz = Math.Max(0, vmCpuCores) * refCpuMhz * cpuDuty;
            float demandGpuMhz = vmGpuCores > 0 ? vmGpuCores * refGpuMhz * gpuDuty : 0f;

            float hostRunnableCpuMhz = Math.Max(0, vmCpuCores) * (Max(0f, hostCpuGhz) * 1000f) * perf * cpuDuty;
            float hostRunnableGpuMhz = vmGpuCores > 0 ? vmGpuCores * (Max(0f, hostGpuGhz) * 1000f) * perf * gpuDuty : 0f;

            bool isCpuCapped = isWorker && (hostCpuGhz * perf) < GetRefCpuClockGhz(contractTier) * 0.98f;
            bool isGpuCapped = isWorker && vmGpuCores > 0 && (hostGpuGhz * perf) < GetRefGpuClockGhz(contractTier) * 0.98f;

            return new MsrBatchClockEval(
                demandCpuMhz,
                demandGpuMhz,
                hostRunnableCpuMhz,
                hostRunnableGpuMhz,
                isCpuCapped,
                isGpuCapped);
        }

        public static float EvaluateHostSchedulingDelayMs(
            int allocatedVirtualCores,
            int physicalCores,
            float runnableCustomerMhz,
            float effectivePhysicalCapMhz)
        {
            if (physicalCores <= 0 || allocatedVirtualCores <= 0) return 0f;
            if (effectivePhysicalCapMhz <= 1f) return 250f;

            float u = runnableCustomerMhz / effectivePhysicalCapMhz;

            // 1:1 Dedicated / unovercommitted cores have zero hypervisor co-stop / ready-queue wait.
            if (allocatedVirtualCores <= physicalCores && u <= 1.001f)
                return 0f;

            float overcommitScale = Clamp01(((float)allocatedVirtualCores / physicalCores - 1.0f) / 3.0f);
            float qSub = (allocatedVirtualCores > physicalCores && u > 0.45f)
                ? Square(Min(1.0f, (u - 0.45f) / 0.55f))
                : 0f;
            float subSatMs = 18.0f * qSub * (0.45f + 0.55f * overcommitScale);
            float overSatMs = u > 1.0f
                ? 65.0f * (u - 1.0f) + 40.0f * Square(Min(2.0f, u - 1.0f))
                : 0f;

            return Clamp(subSatMs + overSatMs, 0f, 250f);
        }

        public static float EvaluateGroupSanIoDelayMs(float activeIoGBps, float onlineCapIoGBps, bool isSanFull)
        {
            if (isSanFull) return 250f;
            if (activeIoGBps <= 0.001f) return 0f;
            if (onlineCapIoGBps <= 0.01f) return 250f;

            float u = activeIoGBps / onlineCapIoGBps;
            if (u <= 0.70f) return 1.5f * (u / 0.70f);
            float knee = Square(Min(1.0f, (u - 0.70f) / 0.30f));
            float over = u > 1.0f ? 70.0f * (u - 1.0f) : 0f;
            return Clamp(1.5f + 12.5f * knee + over, 0f, 250f);
        }

        public static float EvaluateVmEffectiveDelayMs(
            MsrWorkloadArchetype archetype,
            float hostCpuDelayMs,
            float hostGpuDelayMs,
            float cpuClockOverrunMs,
            float gpuClockOverrunMs,
            int vmGpuCores,
            float sanDelayMs)
        {
            float vmCpuDelayMs = Max(0f, hostCpuDelayMs) + Max(0f, cpuClockOverrunMs);
            float vmGpuDelayMs = vmGpuCores > 0 ? (Max(0f, hostGpuDelayMs) + Max(0f, gpuClockOverrunMs)) : 0f;
            float vmComputeDelayMs = Max(vmCpuDelayMs, vmGpuDelayMs);

            switch (archetype)
            {
                case MsrWorkloadArchetype.LatencyCritical:
                    return vmComputeDelayMs + 0.35f * Max(0f, sanDelayMs);
                case MsrWorkloadArchetype.InteractiveBurst:
                    return vmComputeDelayMs + 0.50f * Max(0f, sanDelayMs);
                case MsrWorkloadArchetype.StorageArchival:
                    return Max(0f, sanDelayMs) + 0.20f * vmCpuDelayMs;
                default:
                    // ThroughputBatch cares about MHz throughput & SAN checkpoints rather than latency jitter.
                    return 0f;
            }
        }

        public static float EvaluateInteractiveTrafficFactor(float effectiveDelayMs)
        {
            if (effectiveDelayMs <= 18.0f) return 1.0f;
            if (effectiveDelayMs >= 60.0f) return 0.62f;
            float t = (effectiveDelayMs - 18.0f) / 42.0f;
            return 1.0f + (0.62f - 1.0f) * t;
        }

        public static MsrArchetypeHealthResult ClassifyVmArchetypeHealth(
            MsrWorkloadArchetype archetype,
            float effectiveDelayMs,
            bool strictZeroThrottle,
            bool isThermallyThrottled,
            bool isCpuClockCapped,
            bool isGpuClockCapped,
            float maxClipFraction,
            bool isSanFull,
            bool isWorker,
            float batchSpeedRatio)
        {
            bool anyClockCap = isCpuClockCapped || isGpuClockCapped;

            switch (archetype)
            {
                case MsrWorkloadArchetype.LatencyCritical:
                {
                    if (strictZeroThrottle)
                    {
                        if (effectiveDelayMs > 15.0f || isThermallyThrottled || anyClockCap || isSanFull)
                            return new MsrArchetypeHealthResult(2, anyClockCap);
                        return new MsrArchetypeHealthResult(0, false);
                    }

                    if (effectiveDelayMs > 22.0f || (anyClockCap && maxClipFraction > 0.25f) || isSanFull)
                        return new MsrArchetypeHealthResult(2, anyClockCap && maxClipFraction > 0.25f);
                    if (effectiveDelayMs > 12.0f || anyClockCap)
                        return new MsrArchetypeHealthResult(1, anyClockCap);
                    return new MsrArchetypeHealthResult(0, false);
                }

                case MsrWorkloadArchetype.InteractiveBurst:
                {
                    if (effectiveDelayMs > 55.0f || maxClipFraction > 0.25f || isSanFull)
                        return new MsrArchetypeHealthResult(2, maxClipFraction > 0.25f);
                    if (effectiveDelayMs > 22.0f || anyClockCap)
                        return new MsrArchetypeHealthResult(1, anyClockCap);
                    return new MsrArchetypeHealthResult(0, false);
                }

                case MsrWorkloadArchetype.StorageArchival:
                {
                    if (isSanFull || effectiveDelayMs > 45.0f)
                        return new MsrArchetypeHealthResult(2, false);
                    if (effectiveDelayMs > 18.0f)
                        return new MsrArchetypeHealthResult(1, false);
                    return new MsrArchetypeHealthResult(0, false);
                }

                default: // ThroughputBatch
                {
                    if (isSanFull)
                        return new MsrArchetypeHealthResult(2, false);
                    if (isWorker && batchSpeedRatio < 0.85f)
                        return new MsrArchetypeHealthResult(1, anyClockCap);
                    return new MsrArchetypeHealthResult(0, false);
                }
            }
        }

        public static MsrBatchDeadlineBreakdown ComputeBatchDeadlineBreakdown(
            int contractTier,
            int minWanTier,
            float initialDownloadGb,
            float batchComputeWorkUnits,
            float uploadResultGb,
            float startStorageIoGbps,
            float deadlineMargin)
        {
            int refWanTier = Math.Max(1, minWanTier > 0 ? minWanTier : contractTier);
            float refWanGbps = GetRefWanBandwidthGbps(refWanTier);
            float refWanGBps = refWanGbps / 8.0f;
            float refSanIoGBps = Max(1.0f, startStorageIoGbps);
            float effRefXferGBps = Max(0.01f, Min(refWanGBps, refSanIoGBps));

            float minWanIngestSec = Max(0f, initialDownloadGb) / effRefXferGBps;
            float idealComputeSec = Max(1f, batchComputeWorkUnits);
            float minWanUploadSec = Max(0f, uploadResultGb) / effRefXferGBps;
            float idealTotalSec = minWanIngestSec + idealComputeSec + minWanUploadSec;
            float margin = Max(1.05f, deadlineMargin);
            float deadlineSec = (float)Math.Round(idealTotalSec * margin);

            return new MsrBatchDeadlineBreakdown(
                refWanTier,
                refWanGbps,
                effRefXferGBps,
                minWanIngestSec,
                idealComputeSec,
                minWanUploadSec,
                idealTotalSec,
                margin,
                deadlineSec);
        }

        public static float EstimateBatchSpeedRatioOnSilicon(
            int contractTier,
            int cpuCores,
            int gpuCores,
            float avgCpuClockGhz,
            float avgGpuClockGhz)
        {
            float refCpuMhz = GetRefCpuClockMhz(contractTier);
            float refGpuMhz = GetRefGpuClockMhz(contractTier);
            float actCpuMhz = avgCpuClockGhz > 0.01f ? avgCpuClockGhz * 1000f : refCpuMhz;
            float actGpuMhz = avgGpuClockGhz > 0.01f ? avgGpuClockGhz * 1000f : refGpuMhz;

            double refWork = Math.Max(1, cpuCores) * (double)refCpuMhz + (gpuCores > 0 ? gpuCores * (double)refGpuMhz : 0.0);
            double actWork = Math.Max(1, cpuCores) * (double)actCpuMhz + (gpuCores > 0 ? gpuCores * (double)actGpuMhz : 0.0);
            if (refWork <= 1.0) return 1f;
            return Clamp((float)(actWork / refWork), 0.05f, 4.0f);
        }

        public static float EstimateBatchEtaOnCluster(
            int contractTier,
            float initialDownloadGb,
            float downloadProgressGb,
            float batchTotalUnits,
            float batchProgressUnits,
            float uploadResultGb,
            float uploadProgressGb,
            MsrContractPhase phase,
            int cpuCores,
            int gpuCores,
            float avgCpuClockGhz,
            float avgGpuClockGhz,
            float liveBatchSpeedRatio,
            float onlineWanGbps,
            float onlineLanGbps,
            float onlineStorageIoGBps)
        {
            float wanGBps = Max(0f, onlineWanGbps) / 8.0f;
            float lanGBps = onlineLanGbps > 0.01f ? (onlineLanGbps / 8.0f) : wanGBps;
            float xferGBps = Min(wanGBps, Min(lanGBps, Max(0.05f, onlineStorageIoGBps)));

            float remIngestGb = phase <= MsrContractPhase.Downloading
                ? Max(0f, initialDownloadGb - downloadProgressGb)
                : 0f;
            float remComputeUnits = phase <= MsrContractPhase.Running
                ? Max(0f, batchTotalUnits - batchProgressUnits)
                : 0f;
            float remUploadGb = phase <= MsrContractPhase.Uploading
                ? Max(0f, uploadResultGb - uploadProgressGb)
                : 0f;

            float eta = 0f;
            if (remIngestGb > 0.01f || remUploadGb > 0.01f)
            {
                if (xferGBps <= 0.001f) return float.PositiveInfinity;
                eta += (remIngestGb + remUploadGb) / xferGBps;
            }

            if (remComputeUnits > 0.01f)
            {
                float speed = (phase == MsrContractPhase.Running && liveBatchSpeedRatio > 0.01f)
                    ? liveBatchSpeedRatio
                    : EstimateBatchSpeedRatioOnSilicon(contractTier, cpuCores, gpuCores, avgCpuClockGhz, avgGpuClockGhz);
                if (speed <= 0.01f) return float.PositiveInfinity;
                eta += remComputeUnits / speed;
            }

            return eta;
        }

        private static int ClampTier(int tier)
        {
            if (tier < 1) return 1;
            if (tier > 4) return 4;
            return tier;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static float Min(float a, float b) => a < b ? a : b;
        private static float Max(float a, float b) => a > b ? a : b;
        private static float Square(float v) => v * v;
    }
}
