using System;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Pure-math simulation of the 5 living VM virtual devices (vCPU helper, vRAM, vGPU,
    /// vDisk + Contract Shared SAN growth/compaction &amp; I/O, and vNIC LAN/WAN throughput).
    /// Contains zero UnityEngine scene dependencies so it remains deterministic and offline-testable.
    /// </summary>
    internal static class MsrLivingVmSim
    {
        private const float TwoPi = 6.2831853f;

        /// <summary>
        /// Internal ±2h (in day fraction) colony timezone offset derived deterministically per ContractId.
        /// Kept internal-only (never surfaced in UI) to stagger customer midday/midnight waves slightly.
        /// </summary>
        public static float ComputeTimezoneOffsetDays(int contractId)
        {
            return (DeterministicHash01(contractId, 313) * 2f - 1f) * (2f / 24f);
        }

        public static float GetDiurnalMeanMultiplier(MsrDiurnalProfile profile)
        {
            return profile == MsrDiurnalProfile.AlwaysOn ? 1.00f : 0.85f;
        }

        public static float GetDiurnalPeakMultiplier(MsrDiurnalProfile profile)
        {
            return profile == MsrDiurnalProfile.AlwaysOn ? 1.00f : 1.15f;
        }

        /// <summary>
        /// Evaluates the Stage 2 diurnal multiplier from normalized Stationeers timeOfDay01 [0..1):
        /// 0.00 = Sunrise, 0.25 = Solar Noon, 0.50 = Sunset, 0.75 = Midnight.
        /// Guarantees exact [0.55x, 1.15x] range and 0.850x mean for DayPeak/OffPeak, and 1.00x for AlwaysOn.
        /// </summary>
        public static float EvaluateDiurnalMultiplier(MsrDiurnalProfile profile, int contractId, float timeOfDay01)
        {
            if (profile == MsrDiurnalProfile.AlwaysOn)
                return 1.00f;

            float tzOffset = ComputeTimezoneOffsetDays(contractId);
            float peakPhaseOffset = (profile == MsrDiurnalProfile.OffPeak ? 0.5f : 0.0f) + tzOffset;
            float mult = 0.85f + 0.30f * Sin(TwoPi * (timeOfDay01 - peakPhaseOffset));
            return Clamp(mult, 0.55f, 1.15f);
        }

        public static float EvaluateDedicatedTargetLoadFrac(
            MsrDiurnalProfile profile, int contractId, float timeOfDay01, float jitter)
        {
            if (profile == MsrDiurnalProfile.AlwaysOn)
            {
                float tz = ComputeTimezoneOffsetDays(contractId);
                float steadyWave = 0.58f + 0.14f * Sin(TwoPi * (timeOfDay01 * 2f - tz));
                return Clamp(steadyWave + jitter * 0.75f, 0.38f, 0.82f);
            }

            float mult = EvaluateDiurnalMultiplier(profile, contractId, timeOfDay01);
            float wave01 = Clamp01((mult - 0.55f) / 0.60f);
            return Clamp(0.28f + wave01 * 0.56f + jitter, 0.20f, 0.94f);
        }

        public static MsrDiurnalProfile PickDiurnalProfileFromRoll(
            MsrHostingPathKind path, MsrWorkloadMode mode, float roll01)
        {
            if (mode == MsrWorkloadMode.BatchJob)
                return MsrDiurnalProfile.AlwaysOn;

            float r = Clamp01(roll01);
            switch (path)
            {
                case MsrHostingPathKind.CloudVms:
                    return r < 0.58f ? MsrDiurnalProfile.DayPeak : (r < 0.80f ? MsrDiurnalProfile.OffPeak : MsrDiurnalProfile.AlwaysOn);
                case MsrHostingPathKind.ScientificSims:
                    return r < 0.20f ? MsrDiurnalProfile.DayPeak : (r < 0.50f ? MsrDiurnalProfile.OffPeak : MsrDiurnalProfile.AlwaysOn);
                case MsrHostingPathKind.ColdStorage:
                    return r < 0.15f ? MsrDiurnalProfile.DayPeak : (r < 0.75f ? MsrDiurnalProfile.OffPeak : MsrDiurnalProfile.AlwaysOn);
                case MsrHostingPathKind.AiTrainingHosting:
                    return r < 0.40f ? MsrDiurnalProfile.DayPeak : (r < 0.75f ? MsrDiurnalProfile.OffPeak : MsrDiurnalProfile.AlwaysOn);
                case MsrHostingPathKind.FinancialTrading:
                    return r < 0.65f ? MsrDiurnalProfile.DayPeak : (r < 0.85f ? MsrDiurnalProfile.OffPeak : MsrDiurnalProfile.AlwaysOn);
                case MsrHostingPathKind.MediaEntertainment:
                    return r < 0.20f ? MsrDiurnalProfile.DayPeak : (r < 0.80f ? MsrDiurnalProfile.OffPeak : MsrDiurnalProfile.AlwaysOn);
                case MsrHostingPathKind.CadRendering:
                    return r < 0.65f ? MsrDiurnalProfile.DayPeak : (r < 0.85f ? MsrDiurnalProfile.OffPeak : MsrDiurnalProfile.AlwaysOn);
                case MsrHostingPathKind.BlackBoxDefense:
                    return r < 0.20f ? MsrDiurnalProfile.DayPeak : (r < 0.45f ? MsrDiurnalProfile.OffPeak : MsrDiurnalProfile.AlwaysOn);
                default:
                    return MsrDiurnalProfile.AlwaysOn;
            }
        }

        public static MsrDiurnalProfile InferDefaultDiurnalProfile(
            MsrHostingPathKind path, MsrWorkloadMode mode, int seedId)
        {
            return PickDiurnalProfileFromRoll(path, mode, DeterministicHash01(seedId, (int)path + 509));
        }

        public static float ComputeMinGuestOsRamGb(int vmRamGb)
        {
            if (vmRamGb <= 0) return 0f;
            return Math.Min(vmRamGb, vmRamGb <= 4 ? 1.5f : 2.0f);
        }

        public static MsrGpuLoadProfile ResolveGpuLoadProfile(
            string vmName, MsrHostingPathKind path, MsrWorkloadMode mode, int gpuCores)
        {
            if (gpuCores <= 0)
                return MsrGpuLoadProfile.None;

            if (mode == MsrWorkloadMode.BatchJob)
                return MsrGpuLoadProfile.Heavy;

            string role = MsrContractGenerator.ExtractRoleFromVmName(vmName);
            switch (role)
            {
                case "trn":
                case "rl":
                case "diff":
                case "rnd":
                case "rt":
                case "bake":
                case "fold":
                case "mhd":
                case "plasma":
                case "mag":
                case "fea":
                case "sim":
                    return MsrGpuLoadProfile.Heavy;

                case "cad":
                case "vis":
                case "hvac":
                case "den":
                case "vlm":
                case "tts":
                case "qnt":
                    return MsrGpuLoadProfile.Light;

                default:
                    return MsrGpuLoadProfile.Medium;
            }
        }

        public static float EvaluateVmGpuDemand(
            MsrActiveContract c,
            MsrVmInstance vm,
            double simTimeSec,
            float diurnalMult,
            out float liveGpuDuty,
            out MsrGpuLoadProfile profile)
        {
            if (c == null || vm == null || vm.GpuCores <= 0)
            {
                profile = MsrGpuLoadProfile.None;
                liveGpuDuty = 0f;
                return 0f;
            }

            float tierGpuMhz = vm.GpuCores * MsrComputePhysics.GetRefGpuClockMhz(c.Tier);
            profile = ResolveGpuLoadProfile(vm.Name, c.Path, c.Mode, vm.GpuCores);
            if (vm.Status == MsrVmStatus.Downloading || vm.Status == MsrVmStatus.Offline)
            {
                liveGpuDuty = 0f;
                return 0f;
            }

            if (vm.Status == MsrVmStatus.Provisioning)
            {
                liveGpuDuty = vm.LifecycleProgress <= 0.001f ? 0f : (vm.LifecycleProgress < 0.75f ? 0.05f : 0.18f);
                return tierGpuMhz * liveGpuDuty;
            }

            if (vm.Status == MsrVmStatus.ShuttingDown)
            {
                liveGpuDuty = Lerp(0.18f, 0f, Clamp01(vm.LifecycleProgress));
                return tierGpuMhz * liveGpuDuty;
            }

            float cPhase = (c.ContractId * 1.6180339f) % 6.283185f;
            float vPhase = (vm.VmId * 2.3999632f) % 6.283185f;

            if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                float workerWave = Sin((float)((simTimeSec / 110f) * 6.283185f + vPhase));
                liveGpuDuty = Clamp(0.965f + 0.025f * workerWave, 0.95f, 0.99f);
                return tierGpuMhz * liveGpuDuty;
            }

            float baseDuty, waveAmp, burstAmp, wavePeriod, burstPeriod;
            switch (profile)
            {
                case MsrGpuLoadProfile.Light:
                    baseDuty = 0.25f;
                    waveAmp = 0.10f;
                    burstAmp = 0.20f;
                    wavePeriod = 95f;
                    burstPeriod = 140f;
                    break;
                case MsrGpuLoadProfile.Heavy:
                    baseDuty = 0.915f;
                    waveAmp = 0.055f;
                    burstAmp = 0.03f;
                    wavePeriod = 120f;
                    burstPeriod = 175f;
                    break;
                default: // Medium
                    baseDuty = 0.575f;
                    waveAmp = 0.125f;
                    burstAmp = 0.15f;
                    wavePeriod = 105f;
                    burstPeriod = 155f;
                    break;
            }

            float slowWave = Sin((float)((simTimeSec / wavePeriod) * 6.283185f + cPhase));
            float fastRipple = Sin((float)((simTimeSec / (wavePeriod * 0.41f)) * 6.283185f + vPhase)) * 0.30f;
            float burstWave = Sin((float)((simTimeSec / burstPeriod) * 6.283185f + cPhase * 1.4f + vPhase * 0.6f));
            float burst = burstWave > 0.72f ? Pow((burstWave - 0.72f) / 0.28f, 2f) * burstAmp : 0f;

            float rawDuty = Clamp(baseDuty + slowWave * waveAmp + fastRipple * waveAmp * 0.35f + burst, 0.04f, 0.99f);
            liveGpuDuty = Clamp(rawDuty * diurnalMult, 0.04f, 0.99f);
            return tierGpuMhz * liveGpuDuty;
        }

        public static float EvaluateLiveRamGb(
            MsrActiveContract c,
            MsrVmInstance vm,
            MsrVmClass vmClass,
            double simTimeSec,
            float activityDuty01,
            float diurnalMult = 1.0f)
        {
            if (c == null || vm == null || vm.RamGb <= 0)
                return 0f;

            if (vm.Status == MsrVmStatus.Downloading || vm.Status == MsrVmStatus.Offline)
                return 0f;

            float minOs = ComputeMinGuestOsRamGb(vm.RamGb);
            if (vm.Status == MsrVmStatus.Provisioning)
            {
                if (vm.LifecycleProgress <= 0.001f) return 0f;
                return Clamp(Lerp(minOs * 0.5f, Math.Min(vm.RamGb, minOs * 1.35f), Clamp01(vm.LifecycleProgress)), 0f, vm.RamGb);
            }
            if (vm.Status == MsrVmStatus.ShuttingDown)
            {
                return Clamp(Lerp(Math.Min(vm.RamGb, minOs * 1.25f), 0f, Clamp01(vm.LifecycleProgress)), 0f, vm.RamGb);
            }

            float minFrac, maxFrac;
            switch (vmClass)
            {
                case MsrVmClass.Memory:
                    minFrac = 0.70f;
                    maxFrac = 0.95f;
                    break;
                case MsrVmClass.Accelerator:
                case MsrVmClass.Compute:
                    minFrac = 0.55f;
                    maxFrac = 0.90f;
                    break;
                case MsrVmClass.Control:
                    minFrac = Math.Min(0.35f, minOs / vm.RamGb);
                    maxFrac = 0.35f;
                    break;
                default: // App, EdgeNet, Storage
                    minFrac = 0.30f;
                    maxFrac = 0.70f;
                    break;
            }

            float slowWave = 0.5f + 0.5f * Sin((float)((simTimeSec / 135.0) * 6.283185f + c.ContractId * 1.37f + vm.VmId * 0.71f));
            float blend = Clamp01(slowWave * 0.65f + Clamp01(activityDuty01) * 0.35f);
            float rawRam = vm.RamGb * Lerp(minFrac, maxFrac, blend);
            return Clamp(rawRam * diurnalMult, minOs, vm.RamGb);
        }

        public static float ComputeTargetInitialFillFrac(MsrWorkloadMode mode, int contractId, int salt)
        {
            float h = DeterministicHash01(contractId, salt + 41);
            return mode == MsrWorkloadMode.BatchJob
                ? Lerp(0.65f, 0.80f, h)
                : Lerp(0.35f, 0.55f, h);
        }

        public static void InitContractPostDownloadStorage(MsrActiveContract c)
        {
            if (c == null) return;
            c.LiveExtraStorageTb = c.CurrentExtraStorageTb * ComputeTargetInitialFillFrac(c.Mode, c.ContractId, 0);
            for (int i = 0; i < c.Vms.Count; i++)
            {
                MsrVmInstance vm = c.Vms[i];
                vm.LiveStorageTb = vm.StorageTb * ComputeTargetInitialFillFrac(c.Mode, c.ContractId, vm.VmId);
            }
        }

        public static void InitSpawnedVmStorage(MsrActiveContract c, MsrVmInstance vm)
        {
            if (c == null || vm == null || vm.StorageTb <= 0.001f) return;
            vm.LiveStorageTb = vm.StorageTb * ComputeTargetInitialFillFrac(c.Mode, c.ContractId, vm.VmId);
        }

        public static void OnExtraStorageChanged(MsrActiveContract c, float previousExtraTb)
        {
            if (c == null) return;
            float softCap = c.CurrentExtraStorageTb * 0.95f;
            float delta = c.CurrentExtraStorageTb - previousExtraTb;
            if (delta > 0.001f)
            {
                float fill = ComputeTargetInitialFillFrac(c.Mode, c.ContractId, c.ExtraCompactionCycleCount + 7);
                c.LiveExtraStorageTb = Clamp(c.LiveExtraStorageTb + delta * fill, 0f, softCap);
            }
            else if (delta < -0.001f)
            {
                c.LiveExtraStorageTb = Clamp(c.LiveExtraStorageTb, 0f, softCap);
            }
        }

        public static void StepContractAndVmStorage(
            MsrActiveContract c,
            float dt,
            double simTimeSec,
            float diurnalMult,
            bool blockDiskGrowth,
            bool emergencyCompaction,
            out float extraCompactionIoGBps,
            float diskGrowthMult = 1.0f,
            float compactionSpeedMult = 1.0f)
        {
            extraCompactionIoGBps = 0f;
            if (c == null) return;
            c.LiveExtraStorageIoGbps = 0f;

            if (c.Phase == MsrContractPhase.Downloading)
            {
                float dlFrac = Clamp01(c.TransferFraction);
                c.LiveExtraStorageTb = c.CurrentExtraStorageTb * ComputeTargetInitialFillFrac(c.Mode, c.ContractId, 0) * dlFrac;
                for (int i = 0; i < c.Vms.Count; i++)
                {
                    MsrVmInstance vm = c.Vms[i];
                    vm.LiveStorageTb = vm.StorageTb * ComputeTargetInitialFillFrac(c.Mode, c.ContractId, vm.VmId) * dlFrac;
                    vm.LiveStorageIoGbps = 0f;
                }
                return;
            }

            float legacyFill = c.Mode == MsrWorkloadMode.BatchJob ? 0.70f : 0.55f;

            // 1. Per-VM live SAN I/O FIRST, then I/O-coupled vDisk growth & compaction
            float sumLiveVmIo = 0f;
            float sumMaxVmIo = 0f;
            for (int i = 0; i < c.Vms.Count; i++)
            {
                MsrVmInstance vm = c.Vms[i];

                // Evaluate live disk I/O first so disk growth scales directly with live workload writes & TXG bursts
                vm.LiveStorageIoGbps = EvaluateVmStorageIoGbps(c, vm, simTimeSec, diurnalMult);
                if (vm.StorageIoGbps > 0.001f)
                {
                    sumLiveVmIo += vm.LiveStorageIoGbps;
                    sumMaxVmIo += vm.StorageIoGbps;
                }

                if (vm.StorageTb <= 0.001f)
                {
                    vm.LiveStorageTb = 0f;
                    vm.CompactionBurstRemainingSec = 0f;
                }
                else if (vm.IsDownloadingExpansion)
                {
                    vm.LiveStorageTb = vm.StorageTb * ComputeTargetInitialFillFrac(c.Mode, c.ContractId, vm.VmId) * Clamp01(vm.DownloadFraction);
                }
                else
                {
                    if (vm.LiveStorageTb <= 0.0001f)
                        vm.LiveStorageTb = vm.StorageTb * legacyFill;

                    if (vm.Status == MsrVmStatus.Running || vm.Status == MsrVmStatus.Degraded || vm.Status == MsrVmStatus.Migrating)
                    {
                        MsrVmClass vmClass = MsrContractGenerator.GetEffectiveVmClass(vm);
                        float vmIoUtil01 = vm.StorageIoGbps > 0.05f ? Clamp01(vm.LiveStorageIoGbps / vm.StorageIoGbps) : 0.35f;
                        // Quiet troughs grow gently (0.35x); heavy write & TXG commit bursts noticeably climb (up to 2.20x)
                        float ioGrowthMult = 0.35f + 1.85f * vmIoUtil01;
                        float growthRate = GetDiskGrowthRatePerMin(vmClass) * diskGrowthMult * ioGrowthMult;
                        StepVolumeGrowthAndCompaction(
                            vm.StorageTb,
                            ref vm.LiveStorageTb,
                            ref vm.CompactionTimerSec,
                            ref vm.CompactionBurstRemainingSec,
                            ref vm.CompactionDrainTbPerSec,
                            ref vm.CompactionCycleCount,
                            growthRate,
                            dt,
                            c.ContractId,
                            vm.VmId,
                            blockDiskGrowth,
                            emergencyCompaction,
                            compactionSpeedMult);
                    }
                }
            }

            // 2. Shared contract-level SAN volume (coupled to contract's live aggregate I/O activity)
            if (c.CurrentExtraStorageTb > 0.001f)
            {
                if (c.LiveExtraStorageTb <= 0.0001f)
                    c.LiveExtraStorageTb = c.CurrentExtraStorageTb * legacyFill;

                if (c.Phase != MsrContractPhase.Uploading && c.Phase != MsrContractPhase.Terminating)
                {
                    float contractIoActivity01 = sumMaxVmIo > 0.05f ? Clamp01(sumLiveVmIo / sumMaxVmIo) : 0.40f;
                    float contractIoGrowthMult = 0.40f + 1.80f * contractIoActivity01;
                    StepVolumeGrowthAndCompaction(
                        c.CurrentExtraStorageTb,
                        ref c.LiveExtraStorageTb,
                        ref c.ExtraCompactionTimerSec,
                        ref c.ExtraCompactionBurstRemainingSec,
                        ref c.ExtraCompactionDrainTbPerSec,
                        ref c.ExtraCompactionCycleCount,
                        growthRatePerMin: 0.016f * diskGrowthMult * contractIoGrowthMult,
                        dt,
                        c.ContractId,
                        salt: 0,
                        blockDiskGrowth,
                        emergencyCompaction,
                        compactionSpeedMult);
                }

                if (c.ExtraCompactionBurstRemainingSec > 0f)
                {
                    extraCompactionIoGBps = Math.Min(4.5f, Math.Max(0.45f, c.CurrentExtraStorageTb * 0.025f));
                    c.LiveExtraStorageIoGbps = extraCompactionIoGBps;
                }
            }
            else
            {
                c.LiveExtraStorageTb = 0f;
                c.ExtraCompactionBurstRemainingSec = 0f;
            }
        }

        private static float GetDiskGrowthRatePerMin(MsrVmClass vmClass)
        {
            switch (vmClass)
            {
                case MsrVmClass.Storage:
                case MsrVmClass.Memory:
                    return 0.016f;
                case MsrVmClass.Accelerator:
                case MsrVmClass.Compute:
                    return 0.013f;
                case MsrVmClass.Control:
                    return 0.006f;
                default: // App, EdgeNet
                    return 0.009f;
            }
        }

        private static void StepVolumeGrowthAndCompaction(
            float quotaTb,
            ref float liveTb,
            ref float compactionTimerSec,
            ref float burstRemainingSec,
            ref float drainTbPerSec,
            ref int cycleCount,
            float growthRatePerMin,
            float dt,
            int contractId,
            int salt,
            bool blockDiskGrowth,
            bool emergencyCompaction,
            float compactionSpeedMult = 1.0f)
        {
            float softCapTb = quotaTb * 0.95f;
            float minFloorTb = quotaTb * 0.30f;
            float safeCompSpeed = compactionSpeedMult > 0.1f ? compactionSpeedMult : 1.0f;

            if (!blockDiskGrowth && liveTb < softCapTb)
                liveTb = Math.Min(softCapTb, liveTb + quotaTb * growthRatePerMin * (dt / 60f));

            if (burstRemainingSec > 0f)
            {
                float stepDt = Math.Min(dt * safeCompSpeed, burstRemainingSec);
                burstRemainingSec -= stepDt;
                liveTb = Math.Max(minFloorTb, liveTb - drainTbPerSec * stepDt);
                return;
            }

            if (liveTb > quotaTb * 0.70f)
            {
                if (compactionTimerSec <= 0f)
                    compactionTimerSec = NextCompactionIntervalSec(emergencyCompaction, contractId, salt, cycleCount);

                compactionTimerSec -= dt * safeCompSpeed;
                if (compactionTimerSec <= 0f)
                {
                    cycleCount++;
                    const float sweepSec = 12f;
                    float freeFrac = Lerp(0.14f, 0.24f, DeterministicHash01(contractId ^ cycleCount, salt + 19));
                    float targetFreeTb = Math.Max(0f, Math.Min(liveTb * freeFrac, liveTb - minFloorTb));
                    if (targetFreeTb > 0.0001f)
                    {
                        burstRemainingSec = sweepSec;
                        drainTbPerSec = targetFreeTb / sweepSec;
                    }
                    compactionTimerSec = NextCompactionIntervalSec(emergencyCompaction, contractId, salt, cycleCount);
                }
            }
            else
            {
                compactionTimerSec = 0f;
            }
        }

        private static float NextCompactionIntervalSec(bool emergencyCompaction, int contractId, int salt, int cycleCount)
        {
            // Coordinate compaction cadence primarily per contract (like a real log-rotation / DB vacuum cron)
            // with mild per-VM jitter (±8s) so contract ZVOLs show clean, cohesive compaction sweeps.
            float contractRoll = DeterministicHash01(contractId + cycleCount * 31, 97);
            float vmJitter = (DeterministicHash01(contractId + cycleCount * 17, salt + 43) * 2f - 1f) * 8f;
            float baseSec = emergencyCompaction ? Lerp(35f, 60f, contractRoll) : Lerp(55f, 100f, contractRoll);
            return Math.Max(20f, baseSec + vmJitter);
        }

        private static float EvaluateVmStorageIoGbps(
            MsrActiveContract c, MsrVmInstance vm, double simTimeSec, float diurnalMult)
        {
            if (vm.StorageIoGbps <= 0.001f) return 0f;
            if (vm.Status == MsrVmStatus.Downloading || vm.Status == MsrVmStatus.Offline || vm.IsDownloadingExpansion)
                return 0f;

            if (vm.Status == MsrVmStatus.Provisioning)
            {
                if (vm.LifecycleProgress <= 0.001f) return 0f;
                float bootIo = vm.LifecycleProgress < 0.75f ? 0.85f : 0.45f;
                return Clamp(vm.StorageIoGbps * bootIo * diurnalMult, 0f, vm.StorageIoGbps);
            }

            if (vm.Status == MsrVmStatus.ShuttingDown)
                return Clamp(vm.StorageIoGbps * 0.25f * (1f - Clamp01(vm.LifecycleProgress)), 0f, vm.StorageIoGbps);

            MsrVmClass vmClass = MsrContractGenerator.GetEffectiveVmClass(vm);
            float minFrac, maxFrac, txgAmp, burstAmp;
            switch (vmClass)
            {
                case MsrVmClass.Storage:
                case MsrVmClass.Memory:
                    minFrac = 0.16f;
                    maxFrac = 0.68f;
                    txgAmp = 0.24f;
                    burstAmp = 0.28f;
                    break;
                case MsrVmClass.Accelerator:
                case MsrVmClass.Compute:
                    minFrac = 0.08f;
                    maxFrac = 0.44f;
                    txgAmp = 0.18f;
                    burstAmp = 0.24f;
                    break;
                case MsrVmClass.Control:
                    minFrac = 0.02f;
                    maxFrac = 0.14f;
                    txgAmp = 0.08f;
                    burstAmp = 0.10f;
                    break;
                default: // App, EdgeNet
                    minFrac = 0.05f;
                    maxFrac = 0.27f;
                    txgAmp = 0.13f;
                    burstAmp = 0.18f;
                    break;
            }

            // Multi-scale contract-correlated I/O dynamics (preserves long-term mean while eliminating CLT flatness):
            //  1) Contract workload wave (48..76s) shared across a contract's VM tier (75%) + gentle per-VM ripple (25%)
            //  2) ZFS TXG commit pulse (7.5..13.5s) producing sharp periodic write-flush crests every few seconds
            //  3) Contract checkpoint/ingestion burst (75..125s) driving temporary 10-20s surge spikes
            float cSeedA = DeterministicHash01(c.ContractId, 701);
            float cSeedB = DeterministicHash01(c.ContractId, 823);
            float cSeedC = DeterministicHash01(c.ContractId, 947);

            double wavePeriod = 48.0 + cSeedA * 28.0;
            float contractWave = 0.5f + 0.5f * Sin((float)((simTimeSec / wavePeriod) * TwoPi + cSeedB * TwoPi));
            float vmRipple = 0.5f + 0.5f * Sin((float)((simTimeSec / 29.0) * TwoPi + c.ContractId * 1.13f + vm.VmId * 1.91f));
            float blendedWave = contractWave * 0.75f + vmRipple * 0.25f;

            double txgPeriod = 7.5 + cSeedB * 6.0;
            float txgSin = Sin((float)((simTimeSec / txgPeriod) * TwoPi + cSeedC * TwoPi + vm.VmId * 0.12f));
            float txgPulse = 0f;
            if (txgSin > 0.60f)
            {
                float txgNorm = (txgSin - 0.60f) / 0.40f;
                txgPulse = txgNorm * txgNorm * txgAmp;
            }

            double burstPeriod = 75.0 + cSeedC * 50.0;
            float burstSin = Sin((float)((simTimeSec / burstPeriod) * TwoPi + cSeedA * TwoPi));
            float burstPulse = 0f;
            if (burstSin > 0.62f)
            {
                float burstNorm = (burstSin - 0.62f) / 0.38f;
                burstPulse = burstNorm * burstNorm * burstAmp;
            }

            float ioFrac = Lerp(minFrac, maxFrac, blendedWave) + txgPulse + burstPulse;
            if (vm.CompactionBurstRemainingSec > 0f)
                ioFrac += 0.35f;
            else if (c.ExtraCompactionBurstRemainingSec > 0f)
                ioFrac += 0.18f;

            return Clamp(vm.StorageIoGbps * ioFrac * diurnalMult, 0f, vm.StorageIoGbps);
        }

        public static void EvaluateVmNetworkTraffic(
            MsrActiveContract c,
            MsrVmInstance vm,
            MsrVmClass vmClass,
            double simTimeSec,
            float activityDuty01,
            float wanAvailScale,
            float diurnalMult = 1.0f)
        {
            if (c == null || vm == null ||
                vm.Status == MsrVmStatus.Downloading ||
                vm.Status == MsrVmStatus.Offline ||
                vm.IsDownloadingExpansion)
            {
                if (vm != null)
                {
                    vm.LiveWanGbps = 0f;
                    vm.LiveLanGbps = 0f;
                }
                return;
            }

            if (vm.Status == MsrVmStatus.Provisioning)
            {
                vm.LiveWanGbps = 0f;
                vm.LiveLanGbps = vm.LifecycleProgress <= 0.001f ? 0f : vm.LiveStorageIoGbps * 1.5f;
                return;
            }

            float avail = Clamp01(wanAvailScale);
            if (vm.Status == MsrVmStatus.ShuttingDown)
            {
                float drainWan = Clamp(vm.WanGbps * 0.15f * (1f - Clamp01(vm.LifecycleProgress)), 0f, vm.WanGbps) * avail;
                vm.LiveWanGbps = drainWan;
                vm.LiveLanGbps = drainWan + vm.LiveStorageIoGbps * 1.5f;
                return;
            }

            float wanRatio = 0f;
            if (vm.WanGbps > 0.001f)
            {
                float minFrac, maxFrac, burstAmp;
                switch (vmClass)
                {
                    case MsrVmClass.EdgeNet:
                        minFrac = 0.45f;
                        maxFrac = 0.85f;
                        burstAmp = 0.12f;
                        break;
                    case MsrVmClass.App:
                        minFrac = 0.30f;
                        maxFrac = 0.70f;
                        burstAmp = 0.15f;
                        break;
                    case MsrVmClass.Control:
                        minFrac = 0.25f;
                        maxFrac = 0.55f;
                        burstAmp = 0.06f;
                        break;
                    default: // Accelerator, Compute, Storage, Memory
                        minFrac = 0.15f;
                        maxFrac = 0.45f;
                        burstAmp = 0.08f;
                        break;
                }

                float wave = 0.5f + 0.5f * Sin((float)((simTimeSec / 95.0) * 6.283185f + c.ContractId * 1.79f + vm.VmId * 1.43f));
                float burstWave = Sin((float)((simTimeSec / 145.0) * 6.283185f + c.ContractId * 2.1f + vm.VmId * 0.55f));
                float burst = burstWave > 0.75f ? ((burstWave - 0.75f) / 0.25f) * burstAmp : 0f;
                float blend = Clamp01(wave * 0.65f + Clamp01(activityDuty01) * 0.35f);
                wanRatio = Clamp01(Lerp(minFrac, maxFrac, blend) + burst);
            }

            float rawWan = Clamp(vm.WanGbps * wanRatio * diurnalMult, 0f, vm.WanGbps);
            vm.LiveWanGbps = rawWan * avail;

            bool heavyEastWest = vmClass == MsrVmClass.Memory ||
                                 vmClass == MsrVmClass.Storage ||
                                 vmClass == MsrVmClass.Accelerator ||
                                 vmClass == MsrVmClass.Compute;
            float eastWestRpcGbps = (heavyEastWest ? 0.22f : 0.12f) * Math.Max(1, c.Tier) * Clamp01(0.35f + activityDuty01 * 0.65f) * diurnalMult;
            vm.LiveLanGbps = vm.LiveWanGbps + vm.LiveStorageIoGbps * 2.5f + eastWestRpcGbps;
        }

        public static void ZeroVmLiveTelemetry(MsrVmInstance vm)
        {
            if (vm == null) return;
            vm.DemandCpuMhz = 0f;
            vm.LiveCpuMhz = 0f;
            vm.LiveCpuDuty = 0f;
            vm.ContentionPct = 0f;
            vm.LiveRamGb = 0f;
            vm.DemandGpuMhz = 0f;
            vm.LiveGpuMhz = 0f;
            vm.LiveGpuDuty = 0f;
            vm.HostRunnableCpuMhz = 0f;
            vm.HostRunnableGpuMhz = 0f;
            vm.EffectiveDelayMs = 0f;
            vm.CpuClockOverrunMs = 0f;
            vm.GpuClockOverrunMs = 0f;
            vm.IsCpuClockCapped = false;
            vm.IsGpuClockCapped = false;
            vm.LiveStorageIoGbps = 0f;
            vm.LiveWanGbps = 0f;
            vm.LiveLanGbps = 0f;
        }

        public static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }

        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

        private static float Sin(float rad) => (float)Math.Sin(rad);
        private static float Pow(float x, float y) => (float)Math.Pow(x, y);

        public static float DeterministicHash01(int a, int b)
        {
            unchecked
            {
                uint x = (uint)((a * 73856093) ^ (b * 19349663) ^ 0x27d4eb2d);
                x ^= x >> 16;
                x *= 0x85ebca6bU;
                x ^= x >> 13;
                return (x & 0x00FFFFFFU) / 16777215f;
            }
        }
    }
}
