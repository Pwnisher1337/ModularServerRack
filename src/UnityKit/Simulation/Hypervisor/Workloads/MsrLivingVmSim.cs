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

            if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                liveGpuDuty = Clamp(0.965f + 0.020f * vm.VmComputeJitter, 0.95f, 0.99f);
                return tierGpuMhz * liveGpuDuty;
            }

            float baseDuty, burstAmp;
            switch (profile)
            {
                case MsrGpuLoadProfile.Light:
                    baseDuty = 0.25f;
                    burstAmp = 0.20f;
                    break;
                case MsrGpuLoadProfile.Heavy:
                    baseDuty = 0.915f;
                    burstAmp = 0.03f;
                    break;
                default: // Medium
                    baseDuty = 0.575f;
                    burstAmp = 0.15f;
                    break;
            }

            // Burst-inclusive baseline matches MsrMeteredBilling.AccumulateVmExpected
            float baseMeanDuty = Clamp(baseDuty + 0.1284f * burstAmp, 0.04f, 0.99f);
            float gpuMult = MsrWorkloadDirector.GetEffectiveGpuMult(c, vm, profile);
            liveGpuDuty = Clamp(baseMeanDuty * gpuMult * diurnalMult, 0.04f, 0.99f);
            return tierGpuMhz * liveGpuDuty;
        }

        public static float EvaluateLiveRamGb(
            MsrActiveContract c,
            MsrVmInstance vm,
            MsrVmClass vmClass,
            double simTimeSec,
            float activityDuty01,
            float diurnalMult = 1.0f,
            float dt = 0.5f)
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

            // Stateful sticky Linux page-cache & working-set RAM: fast climb (tau=4s), slow retention (tau=60s), crisp Housekeeping drop (tau=6s)
            float targetBlend = Clamp01(0.325f + Clamp01(activityDuty01) * 0.35f + vm.VmComputeJitter * 0.07f);
            float cacheWarmMult = vm.VmMicroEvent == MsrWorkloadDirector.MicroEventCacheWarm ? 1.12f : 1.0f;
            float targetRam = Clamp(vm.RamGb * Lerp(minFrac, maxFrac, targetBlend) * c.EnvRamMult * cacheWarmMult * diurnalMult, minOs, vm.RamGb);

            if (vm.LiveRamGb <= 0.001f || dt <= 0f)
                return targetRam;

            bool isReclaiming = c.WorkloadPhase == MsrWorkloadPhase.Housekeeping
                             || vm.CompactionBurstRemainingSec > 0.01f
                             || c.ExtraCompactionBurstRemainingSec > 0.01f;
            float tauSec = targetRam > vm.LiveRamGb
                ? 4.0f
                : (isReclaiming ? 6.0f : 60.0f);
            float alpha = 1.0f - (float)Math.Exp(-dt / tauSec);
            return Clamp(vm.LiveRamGb + (targetRam - vm.LiveRamGb) * alpha, minOs, vm.RamGb);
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
            StepContractAndVmStorage(
                c, dt, simTimeSec, diurnalMult, blockDiskGrowth, emergencyCompaction,
                out extraCompactionIoGBps, out _, diskGrowthMult, compactionSpeedMult);
        }

        public static void StepContractAndVmStorage(
            MsrActiveContract c,
            float dt,
            double simTimeSec,
            float diurnalMult,
            bool blockDiskGrowth,
            bool emergencyCompaction,
            out float extraCompactionIoGBps,
            out float contractDeltaLiveTb,
            float diskGrowthMult = 1.0f,
            float compactionSpeedMult = 1.0f)
        {
            extraCompactionIoGBps = 0f;
            contractDeltaLiveTb = 0f;
            if (c == null) return;
            c.LiveExtraStorageIoGbps = 0f;
            c.LiveExtraStorageReadGBps = 0f;
            c.LiveExtraStorageWriteGBps = 0f;

            if (c.Phase == MsrContractPhase.Downloading)
            {
                float dlFrac = Clamp01(c.TransferFraction);
                c.LiveExtraStorageTb = c.CurrentExtraStorageTb * ComputeTargetInitialFillFrac(c.Mode, c.ContractId, 0) * dlFrac;
                for (int i = 0; i < c.Vms.Count; i++)
                {
                    MsrVmInstance vm = c.Vms[i];
                    vm.LiveStorageTb = vm.StorageTb * ComputeTargetInitialFillFrac(c.Mode, c.ContractId, vm.VmId) * dlFrac;
                    vm.LiveStorageReadGBps = 0f;
                    vm.LiveStorageWriteGBps = 0f;
                    vm.LiveStorageIoGbps = 0f;
                }
                c.TotalLiveReadGBps = 0f;
                c.TotalLiveWriteGBps = 0f;
                return;
            }

            float legacyFill = c.Mode == MsrWorkloadMode.BatchJob ? 0.70f : 0.55f;

            // Initialize legacy missing fills BEFORE measuring preGrowthLiveTb so a save load never looks like organic growth
            for (int i = 0; i < c.Vms.Count; i++)
            {
                MsrVmInstance vm = c.Vms[i];
                if (vm.StorageTb > 0.001f && !vm.IsDownloadingExpansion && vm.LiveStorageTb <= 0.0001f)
                    vm.LiveStorageTb = vm.StorageTb * legacyFill;
            }
            if (c.CurrentExtraStorageTb > 0.001f && c.LiveExtraStorageTb <= 0.0001f)
                c.LiveExtraStorageTb = c.CurrentExtraStorageTb * legacyFill;

            float preGrowthLiveTb = c.TotalLiveStorageTb;

            bool isHousekeeping = c.WorkloadPhase == MsrWorkloadPhase.Housekeeping;
            float appendRatio = MsrWorkloadDirector.GetPathAppendRatio(c.Path, c.WorkloadPhase);
            float appendScale = appendRatio <= 0.0001f ? 0f : (0.25f + 1.85f * appendRatio);
            float safeCompSpeed = compactionSpeedMult > 0.1f ? compactionSpeedMult : 1.0f;
            float houseDur = Math.Max(6.0f, c.WorkloadPhaseDurationSec > 0.5f ? c.WorkloadPhaseDurationSec : 14.0f);

            // 1. Per-VM micro-dynamics, split R/W SAN I/O, and quota-normalized write-driven vDisk growth / Housekeeping reclaim
            float sumLiveVmWriteIo = 0f;
            float sumMaxVmIo = 0f;
            float totalReadGBps = 0f;
            float totalWriteGBps = 0f;

            for (int i = 0; i < c.Vms.Count; i++)
            {
                MsrVmInstance vm = c.Vms[i];
                MsrVmClass vmClass = MsrContractGenerator.GetEffectiveVmClass(vm);

                bool isActiveVm = vm.Status == MsrVmStatus.Running
                               || vm.Status == MsrVmStatus.Degraded
                               || vm.Status == MsrVmStatus.Migrating;
                if (isActiveVm)
                    MsrWorkloadDirector.StepVmMicroDynamics(c, vm, vmClass, dt);

                EvaluateVmStorageReadWriteGbps(c, vm, vmClass, diurnalMult, out float rGBps, out float wGBps);
                vm.LiveStorageReadGBps = rGBps;
                vm.LiveStorageWriteGBps = wGBps;
                vm.LiveStorageIoGbps = rGBps + wGBps;

                totalReadGBps += rGBps;
                totalWriteGBps += wGBps;

                if (vm.StorageIoGbps > 0.001f)
                {
                    sumLiveVmWriteIo += wGBps;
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
                    vm.CompactionBurstRemainingSec = 0f;
                }
                else if (isActiveVm)
                {
                    if (isHousekeeping)
                    {
                        float floorTb = vm.StorageTb * (emergencyCompaction ? 0.30f : 0.48f);
                        if (vm.LiveStorageTb > floorTb)
                        {
                            float reclaimFrac = emergencyCompaction ? 0.26f : 0.22f;
                            float drainPerSec = (vm.LiveStorageTb * reclaimFrac) / houseDur;
                            vm.LiveStorageTb = Math.Max(floorTb, vm.LiveStorageTb - drainPerSec * dt * safeCompSpeed);
                            vm.CompactionBurstRemainingSec = Math.Max(0.5f, c.WorkloadPhaseRemainingSec);
                        }
                        else
                        {
                            vm.CompactionBurstRemainingSec = 0f;
                        }
                    }
                    else
                    {
                        vm.CompactionBurstRemainingSec = 0f;
                        // Strictly write-driven quota-normalized growth: 0 GB/s write == 0.0 TB growth!
                        if (!blockDiskGrowth && appendScale > 0.0001f && wGBps > 0.0001f && vm.LiveStorageTb < vm.StorageTb * 0.95f)
                        {
                            float writeIntensity01 = vm.StorageIoGbps > 0.05f ? Clamp01(wGBps / vm.StorageIoGbps) : 0f;
                            float growthRatePerMin = GetBaseQuotaWriteGrowthPerMin(vmClass) * writeIntensity01 * appendScale * diskGrowthMult;
                            vm.LiveStorageTb = Math.Min(vm.StorageTb * 0.95f, vm.LiveStorageTb + vm.StorageTb * growthRatePerMin * (dt / 60f));
                        }
                    }
                }
                else
                {
                    vm.CompactionBurstRemainingSec = 0f;
                }
            }

            // 2. Shared contract-level SAN volume (strictly write-driven by aggregate contract write intensity)
            if (c.CurrentExtraStorageTb > 0.001f)
            {
                if (c.Phase != MsrContractPhase.Uploading && c.Phase != MsrContractPhase.Terminating)
                {
                    if (isHousekeeping)
                    {
                        float floorTb = c.CurrentExtraStorageTb * (emergencyCompaction ? 0.30f : 0.48f);
                        if (c.LiveExtraStorageTb > floorTb)
                        {
                            float reclaimFrac = emergencyCompaction ? 0.28f : 0.24f;
                            float drainPerSec = (c.LiveExtraStorageTb * reclaimFrac) / houseDur;
                            c.LiveExtraStorageTb = Math.Max(floorTb, c.LiveExtraStorageTb - drainPerSec * dt * safeCompSpeed);
                            c.ExtraCompactionBurstRemainingSec = Math.Max(0.5f, c.WorkloadPhaseRemainingSec);
                        }
                        else
                        {
                            c.ExtraCompactionBurstRemainingSec = 0f;
                        }
                    }
                    else
                    {
                        c.ExtraCompactionBurstRemainingSec = 0f;
                        if (!blockDiskGrowth && appendScale > 0.0001f && sumLiveVmWriteIo > 0.0001f && c.LiveExtraStorageTb < c.CurrentExtraStorageTb * 0.95f)
                        {
                            float contractWriteIntensity01 = sumMaxVmIo > 0.05f ? Clamp01(sumLiveVmWriteIo / sumMaxVmIo) : 0f;
                            float extraGrowthRatePerMin = 0.060f * contractWriteIntensity01 * appendScale * diskGrowthMult;
                            c.LiveExtraStorageTb = Math.Min(
                                c.CurrentExtraStorageTb * 0.95f,
                                c.LiveExtraStorageTb + c.CurrentExtraStorageTb * extraGrowthRatePerMin * (dt / 60f));
                        }
                    }
                }
                else
                {
                    c.ExtraCompactionBurstRemainingSec = 0f;
                }

                if (c.ExtraCompactionBurstRemainingSec > 0f)
                {
                    extraCompactionIoGBps = Math.Min(4.5f, Math.Max(0.45f, c.CurrentExtraStorageTb * 0.025f));
                    c.LiveExtraStorageReadGBps = extraCompactionIoGBps * 0.55f;
                    c.LiveExtraStorageWriteGBps = extraCompactionIoGBps * 0.45f;
                    c.LiveExtraStorageIoGbps = extraCompactionIoGBps;
                    totalReadGBps += c.LiveExtraStorageReadGBps;
                    totalWriteGBps += c.LiveExtraStorageWriteGBps;
                }
            }
            else
            {
                c.LiveExtraStorageTb = 0f;
                c.ExtraCompactionBurstRemainingSec = 0f;
            }

            c.TotalLiveReadGBps = totalReadGBps;
            c.TotalLiveWriteGBps = totalWriteGBps;
            contractDeltaLiveTb = c.TotalLiveStorageTb - preGrowthLiveTb;
        }

        private static float GetBaseQuotaWriteGrowthPerMin(MsrVmClass vmClass)
        {
            switch (vmClass)
            {
                case MsrVmClass.Storage:
                case MsrVmClass.Memory:
                    return 0.058f;
                case MsrVmClass.Accelerator:
                case MsrVmClass.Compute:
                    return 0.062f;
                case MsrVmClass.Control:
                    return 0.050f;
                default: // App, EdgeNet
                    return 0.065f;
            }
        }

        private static void EvaluateVmStorageReadWriteGbps(
            MsrActiveContract c,
            MsrVmInstance vm,
            MsrVmClass vmClass,
            float diurnalMult,
            out float readGBps,
            out float writeGBps)
        {
            readGBps = 0f;
            writeGBps = 0f;
            if (vm.StorageIoGbps <= 0.001f) return;
            if (vm.Status == MsrVmStatus.Downloading || vm.Status == MsrVmStatus.Offline || vm.IsDownloadingExpansion)
                return;

            if (vm.Status == MsrVmStatus.Provisioning)
            {
                if (vm.LifecycleProgress <= 0.001f) return;
                float bootIo = vm.LifecycleProgress < 0.75f ? 0.85f : 0.45f;
                float tot = Clamp(vm.StorageIoGbps * bootIo * diurnalMult, 0f, vm.StorageIoGbps);
                readGBps = tot * 0.78f;
                writeGBps = tot * 0.22f;
                return;
            }

            if (vm.Status == MsrVmStatus.ShuttingDown)
            {
                float tot = Clamp(vm.StorageIoGbps * 0.25f * (1f - Clamp01(vm.LifecycleProgress)), 0f, vm.StorageIoGbps);
                readGBps = tot * 0.25f;
                writeGBps = tot * 0.75f;
                return;
            }

            // Burst-inclusive class midpoint matching MsrMeteredBilling.AccumulateVmExpected
            float ioMidFrac;
            switch (vmClass)
            {
                case MsrVmClass.Storage:
                case MsrVmClass.Memory:      ioMidFrac = 0.525f; break;
                case MsrVmClass.Accelerator:
                case MsrVmClass.Compute:     ioMidFrac = 0.325f; break;
                case MsrVmClass.Control:     ioMidFrac = 0.100f; break;
                default:                     ioMidFrac = 0.200f; break;
            }
            float baseDuty = ioMidFrac + 0.015f;

            MsrWorkloadDirector.GetEffectiveStorageIoMultipliers(
                c, vm, vmClass, out float readFrac, out float readMult, out float writeMult);
            float writeFrac = 1.0f - readFrac;
            float arcBypassMult = MsrWorkloadDirector.GetArcMissMultiplier(c.WorkloadPhase, vm.Status);

            float rawRead  = vm.StorageIoGbps * baseDuty * readFrac  * readMult  * arcBypassMult * diurnalMult;
            float rawWrite = vm.StorageIoGbps * baseDuty * writeFrac * writeMult * diurnalMult;

            float rawTotal = rawRead + rawWrite;
            if (rawTotal > vm.StorageIoGbps && rawTotal > 0.0001f)
            {
                float s = vm.StorageIoGbps / rawTotal;
                rawRead  *= s;
                rawWrite *= s;
            }

            readGBps  = rawRead;
            writeGBps = rawWrite;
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
                    vm.DemandWanGbps = 0f;
                    vm.LiveWanGbps = 0f;
                    vm.LiveLanGbps = 0f;
                }
                return;
            }

            if (vm.Status == MsrVmStatus.Provisioning)
            {
                vm.DemandWanGbps = 0f;
                vm.LiveWanGbps = 0f;
                vm.LiveLanGbps = vm.LifecycleProgress <= 0.001f ? 0f : vm.LiveStorageIoGbps * 1.5f;
                return;
            }

            float avail = Clamp01(wanAvailScale);
            if (vm.Status == MsrVmStatus.ShuttingDown)
            {
                float rawDrainWan = Clamp(vm.WanGbps * 0.15f * (1f - Clamp01(vm.LifecycleProgress)), 0f, vm.WanGbps);
                vm.DemandWanGbps = rawDrainWan;
                float drainWan = rawDrainWan * avail;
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

                // Burst-inclusive baseline matches MsrMeteredBilling.AccumulateVmExpected
                float meanBlend = Clamp01(0.325f + Clamp01(activityDuty01) * 0.35f);
                float baseWanRatio = Clamp01(Lerp(minFrac, maxFrac, meanBlend) + 0.1520f * burstAmp);
                float wanMult = MsrWorkloadDirector.GetEffectiveWanMult(c, vm, vmClass);
                wanRatio = baseWanRatio * wanMult;
            }

            float rawWan = Clamp(vm.WanGbps * wanRatio * diurnalMult, 0f, vm.WanGbps);
            vm.DemandWanGbps = rawWan;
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
            vm.LiveStorageReadGBps = 0f;
            vm.LiveStorageWriteGBps = 0f;
            vm.LiveStorageIoGbps = 0f;
            vm.DemandWanGbps = 0f;
            vm.LiveWanGbps = 0f;
            vm.LiveLanGbps = 0f;
            vm.LiveIoWaitFrac = 0f;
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
