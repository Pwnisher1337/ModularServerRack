using System;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Complete Stage 4 Hybrid Metered SLA bill breakdown shared between 60-second settlement
    /// billing and the Contracts Console UI (guarantees Line1..Line5 sum to LiveRateCrHr).
    /// </summary>
    public struct MsrMeteredBillBreakdown
    {
        public float NominalCrHr;
        public float DisplayNominalCrHr;
        public float MarketRateMultiplier;
        public float LockedMarketMultiplier;
        public float ReputationYieldMultiplier;
        public float PayoutMultiplier;
        public float SlaFactor;
        public float CommonMultiplier;

        public float RawUsageIndex;
        public float UsageIndex;
        public float DemandUsageIndex;
        public float DeliveryEfficiency01;
        public float LostCrHrToBottlenecks;
        public float LiveRateCrHr;

        // 5-line metered bill (exact continuous floats; sum == LiveRateCrHr)
        public float ReservedLineCrHr; // Line 1: 20% Fixed Reserved Capacity
        public float ComputeLineCrHr;  // Line 2: Compute (vCPU + vRAM)
        public float GpuLineCrHr;      // Line 3: GPU Accelerators
        public float SanLineCrHr;      // Line 4: SAN Storage & I/O
        public float NetworkLineCrHr;  // Line 5: Network (vNIC WAN)

        // Normalized active path weights (sum == 1.0 across active resources)
        public float NormCpuWeight;
        public float NormRamWeight;
        public float NormGpuWeight;
        public float NormSanWeight;
        public float NormWanWeight;
        public bool HasGpu;

        // Live actual vs burst-inclusive diurnal-normalized Expected baselines
        public float ActualCpuMhz;
        public float ExpectedCpuMhz;
        public float CpuRatio;

        public float ActualRamGb;
        public float ExpectedRamGb;
        public float RamRatio;

        public float ActualGpuMhz;
        public float ExpectedGpuMhz;
        public float GpuRatio;

        public float ActualSanTb;
        public float ExpectedSanTb;
        public float ActualSanIoGbps;
        public float ExpectedSanIoGbps;
        public float SanRatio;

        public float ActualWanGbps;
        public float ExpectedWanGbps;
        public float WanRatio;

        /// <summary>
        /// Rounds the 5 bill lines and total to 0.1 Cr/hr for display while absorbing any rounding
        /// remainder onto the largest non-zero line so the 5 printed lines ALWAYS sum to total.
        /// </summary>
        public void GetDisplayLinesTenths(
            out float reserved,
            out float compute,
            out float gpu,
            out float san,
            out float network,
            out float total)
        {
            total = RoundTenth(LiveRateCrHr);
            if (total <= 0f)
            {
                reserved = 0f;
                compute = 0f;
                gpu = 0f;
                san = 0f;
                network = 0f;
                return;
            }

            reserved = RoundTenth(ReservedLineCrHr);
            compute = RoundTenth(ComputeLineCrHr);
            gpu = HasGpu ? RoundTenth(GpuLineCrHr) : 0f;
            san = RoundTenth(SanLineCrHr);
            network = RoundTenth(NetworkLineCrHr);

            float diff = RoundTenth(total - (reserved + compute + gpu + san + network));
            if (Math.Abs(diff) < 0.05f)
                return;

            // Absorb the +/-0.1 Cr/hr rounding residual into the largest non-zero active line
            int maxIdx = 0;
            float maxVal = reserved;
            if (compute > maxVal) { maxVal = compute; maxIdx = 1; }
            if (HasGpu && gpu > maxVal) { maxVal = gpu; maxIdx = 2; }
            if (san > maxVal) { maxVal = san; maxIdx = 3; }
            if (network > maxVal) { maxVal = network; maxIdx = 4; }

            switch (maxIdx)
            {
                case 1: compute = Math.Max(0f, RoundTenth(compute + diff)); break;
                case 2: gpu = Math.Max(0f, RoundTenth(gpu + diff)); break;
                case 3: san = Math.Max(0f, RoundTenth(san + diff)); break;
                case 4: network = Math.Max(0f, RoundTenth(network + diff)); break;
                default: reserved = Math.Max(0f, RoundTenth(reserved + diff)); break;
            }
        }

        private static float RoundTenth(float v) => (float)Math.Round(Math.Max(0f, v), 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Pure-math Stage 4 Hybrid Metered Billing engine (20% Reserved Capacity + 80% UsageIndex).
    /// Contains zero UnityEngine or scene dependencies so both billing settlement and Console UI
    /// share deterministic, offline-testable math.
    /// </summary>
    internal static class MsrMeteredBilling
    {
        public const float DefaultMarketRateMultiplier = 1.0f;
        public const float ReservedShare = 0.20f;
        public const float UsageShare = 0.80f;
        public const float MinUsageIndex = 0.25f;
        public const float MaxUsageIndex = 1.30f;

        // Analytical duty means for sin(theta) burst curves:
        // - Quadratic burst (>0.72): (1/2pi) * integral ((sin - 0.72)/0.28)^2 = 0.1284
        // - Linear burst (>0.75):    (1/2pi) * integral ((sin - 0.75)/0.25)   = 0.1520
        private const float QuadraticBurstMeanFactor = 0.1284f;
        private const float LinearBurstMeanFactor = 0.1520f;

        public static float ClampUsageIndex(float rawUsageIndex)
        {
            return Clamp(rawUsageIndex, MinUsageIndex, MaxUsageIndex);
        }

        public static void GetBasePathWeights(
            MsrHostingPathKind path,
            out float cpuW,
            out float ramW,
            out float gpuW,
            out float sanW,
            out float wanW)
        {
            switch (path)
            {
                case MsrHostingPathKind.CloudVms:
                    cpuW = 0.45f; ramW = 0.20f; gpuW = 0.00f; sanW = 0.20f; wanW = 0.15f; return;
                case MsrHostingPathKind.ScientificSims:
                    cpuW = 0.50f; ramW = 0.20f; gpuW = 0.10f; sanW = 0.15f; wanW = 0.05f; return;
                case MsrHostingPathKind.ColdStorage:
                    cpuW = 0.10f; ramW = 0.05f; gpuW = 0.00f; sanW = 0.75f; wanW = 0.10f; return;
                case MsrHostingPathKind.AiTrainingHosting:
                    cpuW = 0.20f; ramW = 0.15f; gpuW = 0.45f; sanW = 0.15f; wanW = 0.05f; return;
                case MsrHostingPathKind.FinancialTrading:
                    cpuW = 0.45f; ramW = 0.20f; gpuW = 0.00f; sanW = 0.10f; wanW = 0.25f; return;
                case MsrHostingPathKind.MediaEntertainment:
                    cpuW = 0.15f; ramW = 0.10f; gpuW = 0.20f; sanW = 0.25f; wanW = 0.30f; return;
                case MsrHostingPathKind.CadRendering:
                    cpuW = 0.25f; ramW = 0.15f; gpuW = 0.45f; sanW = 0.10f; wanW = 0.05f; return;
                case MsrHostingPathKind.BlackBoxDefense:
                default:
                    cpuW = 0.35f; ramW = 0.20f; gpuW = 0.10f; sanW = 0.20f; wanW = 0.15f; return;
            }
        }

        public static float EvaluateSlaFactor(MsrActiveContract c)
        {
            if (c == null || c.Mode != MsrWorkloadMode.SlaContinuous)
                return 0f;
            if (c.Phase != MsrContractPhase.Running && c.Phase != MsrContractPhase.Migrating && !c.IsInOffboardNotice)
                return 0f;
            if (c.IsSlaPayoutSuspended || c.IsDeployingInitialCluster)
                return 0f;

            return Clamp(c.SlaHealth / 100f, MsrHypervisorEngine.SlaPayoutMinHealth / 100f, 1.0f);
        }

        public static MsrMeteredBillBreakdown EvaluateLiveBreakdown(
            MsrActiveContract c,
            float payoutMult,
            float marketMult = DefaultMarketRateMultiplier)
        {
            return EvaluateLiveBreakdown(c, payoutMult, marketMult, repYieldMult: 1.0f);
        }

        public static MsrMeteredBillBreakdown EvaluateLiveBreakdown(
            MsrActiveContract c,
            float payoutMult,
            float lockedMarketMult,
            float repYieldMult)
        {
            float effLocked = lockedMarketMult > 0.01f ? lockedMarketMult : DefaultMarketRateMultiplier;
            float effRep = repYieldMult >= 1.0f ? repYieldMult : 1.0f;
            float combinedMarket = MsrCalendarAndMarketMath.CombineRateMultipliers(effLocked, effRep);
            var b = new MsrMeteredBillBreakdown
            {
                UsageIndex = 1f,
                RawUsageIndex = 1f,
                DemandUsageIndex = 1f,
                DeliveryEfficiency01 = 1f,
                LostCrHrToBottlenecks = 0f,
                LockedMarketMultiplier = effLocked,
                ReputationYieldMultiplier = effRep,
                MarketRateMultiplier = combinedMarket,
                PayoutMultiplier = payoutMult >= 0f ? payoutMult : 1f
            };
            if (c == null) return b;

            b.NominalCrHr = Math.Max(0, c.CurrentPayoutPerCycle);
            b.DisplayNominalCrHr = b.NominalCrHr * b.MarketRateMultiplier * b.PayoutMultiplier;
            b.SlaFactor = EvaluateSlaFactor(c);
            b.CommonMultiplier = b.NominalCrHr * b.MarketRateMultiplier * b.SlaFactor * b.PayoutMultiplier;

            // 1. Live actual telemetry
            b.ActualCpuMhz = Math.Max(0f, c.TotalLiveCpuMhz);
            b.ActualRamGb = Math.Max(0f, c.TotalLiveRamGb);
            b.ActualGpuMhz = Math.Max(0f, c.TotalLiveGpuMhz);
            b.ActualSanTb = Math.Max(0f, c.TotalLiveStorageTb);
            b.ActualSanIoGbps = Math.Max(0f, c.TotalLiveStorageIoGbps);
            b.ActualWanGbps = Math.Max(0f, c.TotalLiveWanGbps);

            // 2. Burst-inclusive & diurnal-mean-normalized Expected baselines
            ComputeExpectedBaselines(
                c,
                out b.ExpectedCpuMhz,
                out b.ExpectedRamGb,
                out b.ExpectedGpuMhz,
                out b.ExpectedSanTb,
                out b.ExpectedSanIoGbps,
                out b.ExpectedWanGbps);

            // 3. Per-resource dimensionless ratios (never adding MHz to TB!)
            b.CpuRatio = b.ExpectedCpuMhz > 0.01f ? Clamp(b.ActualCpuMhz / b.ExpectedCpuMhz, 0f, 3f) : 0f;
            b.RamRatio = b.ExpectedRamGb > 0.01f ? Clamp(b.ActualRamGb / b.ExpectedRamGb, 0f, 3f) : 0f;
            b.GpuRatio = b.ExpectedGpuMhz > 0.01f ? Clamp(b.ActualGpuMhz / b.ExpectedGpuMhz, 0f, 3f) : 0f;
            b.SanRatio = ComputeInternalSanRatio(b.ActualSanTb, b.ExpectedSanTb, b.ActualSanIoGbps, b.ExpectedSanIoGbps);
            b.WanRatio = b.ExpectedWanGbps > 0.001f ? Clamp(b.ActualWanGbps / b.ExpectedWanGbps, 0f, 3f) : 0f;

            // 4. All-8-path active weight normalization (omit Expected_k == 0 and re-normalize to 1.0)
            GetBasePathWeights(c.Path, out float wCpu, out float wRam, out float wGpu, out float wSan, out float wWan);
            if (b.ExpectedGpuMhz > 0.01f && wGpu <= 0.0001f)
                wGpu = 0.15f; // Preserve GPU visibility on CloudVms GPU blueprints (e.g. Digital-Twin SaaS)

            if (b.ExpectedCpuMhz <= 0.01f) wCpu = 0f;
            if (b.ExpectedRamGb <= 0.01f) wRam = 0f;
            if (b.ExpectedGpuMhz <= 0.01f) wGpu = 0f;
            if (b.ExpectedSanTb <= 0.001f && b.ExpectedSanIoGbps <= 0.001f) wSan = 0f;
            if (b.ExpectedWanGbps <= 0.001f) wWan = 0f;

            float weightSum = wCpu + wRam + wGpu + wSan + wWan;
            if (weightSum <= 0.0001f)
            {
                wCpu = 1f;
                weightSum = 1f;
            }

            b.NormCpuWeight = wCpu / weightSum;
            b.NormRamWeight = wRam / weightSum;
            b.NormGpuWeight = wGpu / weightSum;
            b.NormSanWeight = wSan / weightSum;
            b.NormWanWeight = wWan / weightSum;
            b.HasGpu = b.NormGpuWeight > 0.0001f || b.ActualGpuMhz > 0.01f;

            // 5. Weighted dimensionless UsageIndex & 5-line exact identity
            float cpuTerm = b.NormCpuWeight * b.CpuRatio;
            float ramTerm = b.NormRamWeight * b.RamRatio;
            float gpuTerm = b.NormGpuWeight * b.GpuRatio;
            float sanTerm = b.NormSanWeight * b.SanRatio;
            float wanTerm = b.NormWanWeight * b.WanRatio;

            b.RawUsageIndex = cpuTerm + ramTerm + gpuTerm + sanTerm + wanTerm;
            b.UsageIndex = ClampUsageIndex(b.RawUsageIndex);

            // 5b. Unconstrained client demand attribution (separates quiet client lulls from hardware bottlenecks)
            float demandCpuMhz = c.TotalDemandCpuMhz > b.ActualCpuMhz ? c.TotalDemandCpuMhz : b.ActualCpuMhz;
            float demandGpuMhz = c.TotalDemandGpuMhz > b.ActualGpuMhz ? c.TotalDemandGpuMhz : b.ActualGpuMhz;
            float demandWanGbps = c.TotalDemandWanGbps;
            if (demandWanGbps <= 0.001f && c.Vms != null)
            {
                for (int vi = 0; vi < c.Vms.Count; vi++)
                    demandWanGbps += Math.Max(0f, c.Vms[vi].DemandWanGbps);
            }
            if (demandWanGbps < b.ActualWanGbps)
                demandWanGbps = b.ActualWanGbps;

            float demCpuRatio = b.ExpectedCpuMhz > 0.01f ? Clamp(demandCpuMhz / b.ExpectedCpuMhz, 0f, 3f) : 0f;
            float demGpuRatio = b.ExpectedGpuMhz > 0.01f ? Clamp(demandGpuMhz / b.ExpectedGpuMhz, 0f, 3f) : 0f;
            float demWanRatio = b.ExpectedWanGbps > 0.001f ? Clamp(demandWanGbps / b.ExpectedWanGbps, 0f, 3f) : 0f;
            float rawDemandUsage = b.NormCpuWeight * demCpuRatio
                                 + b.NormRamWeight * b.RamRatio
                                 + b.NormGpuWeight * demGpuRatio
                                 + b.NormSanWeight * b.SanRatio
                                 + b.NormWanWeight * demWanRatio;
            b.DemandUsageIndex = ClampUsageIndex(Math.Max(b.RawUsageIndex, rawDemandUsage));
            b.DeliveryEfficiency01 = b.DemandUsageIndex > 0.001f
                ? Clamp(b.UsageIndex / b.DemandUsageIndex, 0f, 1f)
                : 1f;

            if (b.CommonMultiplier <= 0.00001f)
            {
                b.LiveRateCrHr = 0f;
                b.LostCrHrToBottlenecks = 0f;
                b.ReservedLineCrHr = 0f;
                b.ComputeLineCrHr = 0f;
                b.GpuLineCrHr = 0f;
                b.SanLineCrHr = 0f;
                b.NetworkLineCrHr = 0f;
                return b;
            }

            b.ReservedLineCrHr = b.CommonMultiplier * ReservedShare;
            b.LiveRateCrHr = b.CommonMultiplier * (ReservedShare + UsageShare * b.UsageIndex);
            float demandRateCrHr = b.CommonMultiplier * (ReservedShare + UsageShare * b.DemandUsageIndex);
            b.LostCrHrToBottlenecks = Math.Max(0f, demandRateCrHr - b.LiveRateCrHr);

            float usagePool = b.CommonMultiplier * UsageShare;
            if (b.RawUsageIndex > 0.0001f)
            {
                float clampScale = b.UsageIndex / b.RawUsageIndex;
                b.ComputeLineCrHr = usagePool * clampScale * (cpuTerm + ramTerm);
                b.GpuLineCrHr = usagePool * clampScale * gpuTerm;
                b.SanLineCrHr = usagePool * clampScale * sanTerm;
                b.NetworkLineCrHr = usagePool * clampScale * wanTerm;
            }
            else
            {
                float minFloorPool = usagePool * b.UsageIndex;
                b.ComputeLineCrHr = minFloorPool * (b.NormCpuWeight + b.NormRamWeight);
                b.GpuLineCrHr = minFloorPool * b.NormGpuWeight;
                b.SanLineCrHr = minFloorPool * b.NormSanWeight;
                b.NetworkLineCrHr = minFloorPool * b.NormWanWeight;
            }

            return b;
        }

        public static float EvaluateSettledRateCrHr(
            MsrActiveContract c,
            float avgUsageIndex,
            float payoutMult,
            float marketMult = DefaultMarketRateMultiplier,
            float avgSlaPayFactor = -1f)
        {
            if (c == null || c.Mode != MsrWorkloadMode.SlaContinuous)
                return 0f;
            if (c.Phase != MsrContractPhase.Running && c.Phase != MsrContractPhase.Migrating && !c.IsInOffboardNotice)
                return 0f;

            float slaFactor = avgSlaPayFactor >= 0f ? Clamp(avgSlaPayFactor, 0f, 1f) : EvaluateSlaFactor(c);
            if (slaFactor <= 0.0001f)
                return 0f;

            float effMarket = marketMult > 0.01f ? marketMult : DefaultMarketRateMultiplier;
            float effPayMult = payoutMult >= 0f ? payoutMult : 1f;
            float common = Math.Max(0, c.CurrentPayoutPerCycle) * effMarket * slaFactor * effPayMult;
            return common * (ReservedShare + UsageShare * ClampUsageIndex(avgUsageIndex));
        }

        public static int GetDisplayLiveSlaRateInt(
            MsrActiveContract c,
            float payoutMult,
            float marketMult = DefaultMarketRateMultiplier)
        {
            if (c == null || c.Mode != MsrWorkloadMode.SlaContinuous)
                return 0;
            if (c.Phase != MsrContractPhase.Running && c.Phase != MsrContractPhase.Migrating && !c.IsInOffboardNotice)
                return 0;
            if (c.IsSlaPayoutSuspended || c.IsDeployingInitialCluster)
                return 0;

            float rate = c.LiveRateCrHr > 0.001f
                ? c.LiveRateCrHr
                : EvaluateLiveBreakdown(c, payoutMult, marketMult).LiveRateCrHr;
            return rate > 0.001f ? Math.Max(1, (int)Math.Round(rate, MidpointRounding.AwayFromZero)) : 0;
        }

        private static float ComputeInternalSanRatio(
            float actualTb, float expectedTb, float actualIo, float expectedIo)
        {
            bool hasTb = expectedTb > 0.001f;
            bool hasIo = expectedIo > 0.001f;
            if (!hasTb && !hasIo) return 0f;

            float wTb = hasTb ? 0.70f : 0f;
            float wIo = hasIo ? 0.30f : 0f;
            float wSum = wTb + wIo;
            float rTb = hasTb ? Clamp(actualTb / expectedTb, 0f, 3f) : 0f;
            float rIo = hasIo ? Clamp(actualIo / expectedIo, 0f, 3f) : 0f;
            return (wTb * rTb + wIo * rIo) / wSum;
        }

        private static void ComputeExpectedBaselines(
            MsrActiveContract c,
            out float expCpuMhz,
            out float expRamGb,
            out float expGpuMhz,
            out float expSanTb,
            out float expSanIo,
            out float expWanGbps)
        {
            expCpuMhz = 0f;
            expRamGb = 0f;
            expGpuMhz = 0f;
            expSanTb = 0f;
            expSanIo = 0f;
            expWanGbps = 0f;

            float diurnalMean = MsrLivingVmSim.GetDiurnalMeanMultiplier(c.DiurnalProfile);
            float tierClockMhz = MsrComputePhysics.GetRefCpuClockMhz(c.Tier);
            float tierGpuClockMhz = MsrComputePhysics.GetRefGpuClockMhz(c.Tier);
            float diskStorageTb = 0f;

            if (c.IsDedicatedGroup)
            {
                // Dedicated leases use the midpoint fleet (Min..Max) so autonomous scaling genuinely rises/dips pay
                float midVms = 0.5f * (Math.Max(1, c.MinVms) + Math.Max(c.MinVms, c.MaxVms));
                int slotCount = (int)Math.Ceiling(midVms - 0.0001f);
                if (slotCount < 1) slotCount = 1;

                for (int i = 0; i < slotCount; i++)
                {
                    float slotWeight = (i == slotCount - 1) ? Math.Min(1f, midVms - i) : 1f;
                    if (slotWeight <= 0.0001f) continue;

                    MsrVmSpec spec = MsrContractGenerator.ComputeVmSpecForActiveSlot(c, i);
                    AccumulateVmExpected(
                        c,
                        spec.Role,
                        spec.Class,
                        spec.CpuCores,
                        spec.RamGb,
                        spec.GpuCores,
                        spec.StorageTb,
                        spec.StorageIoGbps,
                        spec.WanGbps,
                        diurnalMean,
                        tierClockMhz,
                        tierGpuClockMhz,
                        slotWeight,
                        ref expCpuMhz,
                        ref expRamGb,
                        ref expGpuMhz,
                        ref diskStorageTb,
                        ref expSanIo,
                        ref expWanGbps);
                }

                float midExtraTb = 0.5f * (Math.Max(0f, c.MinExtraStorageTb) + Math.Max(c.MinExtraStorageTb, c.MaxExtraStorageTb));
                diskStorageTb += midExtraTb;
                if (midExtraTb > 0.001f)
                    expSanIo += Math.Min(2.0f, Math.Max(0.25f, midExtraTb * 0.015f)) * 0.0055f;
            }
            else
            {
                bool anyNonStopping = false;
                for (int i = 0; i < c.Vms.Count; i++)
                {
                    if (c.Vms[i].Status != MsrVmStatus.ShuttingDown)
                    {
                        anyNonStopping = true;
                        break;
                    }
                }

                for (int i = 0; i < c.Vms.Count; i++)
                {
                    MsrVmInstance vm = c.Vms[i];
                    if (anyNonStopping && vm.Status == MsrVmStatus.ShuttingDown) continue;

                    MsrVmClass vmCls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores);
                    AccumulateVmExpected(
                        c,
                        vm.Name,
                        vmCls,
                        vm.CpuCores,
                        vm.RamGb,
                        vm.GpuCores,
                        vm.StorageTb,
                        vm.StorageIoGbps,
                        vm.WanGbps,
                        diurnalMean,
                        tierClockMhz,
                        tierGpuClockMhz,
                        1f,
                        ref expCpuMhz,
                        ref expRamGb,
                        ref expGpuMhz,
                        ref diskStorageTb,
                        ref expSanIo,
                        ref expWanGbps);
                }

                float extraTb = Math.Max(0f, c.CurrentExtraStorageTb);
                diskStorageTb += extraTb;
                if (extraTb > 0.001f)
                    expSanIo += Math.Min(2.0f, Math.Max(0.25f, extraTb * 0.015f)) * 0.0055f;
            }

            if (c.Phase == MsrContractPhase.Terminating)
                diskStorageTb *= Math.Max(0f, 1f - c.TransferFraction);

            // Stored TB stays steady at ~0.55x committed quota (independent of diurnal waves)
            expSanTb = diskStorageTb * 0.55f;
        }

        private static void AccumulateVmExpected(
            MsrActiveContract c,
            string roleOrName,
            MsrVmClass vmClass,
            int cpuCores,
            int ramGb,
            int gpuCores,
            float storageTb,
            float storageIoGbps,
            float wanGbps,
            float diurnalMean,
            float tierClockMhz,
            float tierGpuClockMhz,
            float weight,
            ref float expCpuMhz,
            ref float expRamGb,
            ref float expGpuMhz,
            ref float diskStorageTb,
            ref float expSanIo,
            ref float expWanGbps)
        {
            float expCpuDuty = 0f;
            if (cpuCores > 0)
            {
                MsrContractGenerator.MsrVmRoleProfile prof = MsrContractGenerator.GetRoleWorkloadProfile(roleOrName, c.Path);
                float rawCpuDuty = prof.BaseDuty + QuadraticBurstMeanFactor * prof.BurstAmp;
                expCpuDuty = Clamp(rawCpuDuty * diurnalMean, 0.04f, 0.99f);
                expCpuMhz += cpuCores * tierClockMhz * expCpuDuty * weight;
            }

            float expGpuDuty = 0f;
            if (gpuCores > 0)
            {
                MsrGpuLoadProfile gProf = MsrLivingVmSim.ResolveGpuLoadProfile(roleOrName, c.Path, c.Mode, gpuCores);
                float baseGpu, burstGpu;
                switch (gProf)
                {
                    case MsrGpuLoadProfile.Light:  baseGpu = 0.25f; burstGpu = 0.20f; break;
                    case MsrGpuLoadProfile.Heavy:  baseGpu = 0.915f; burstGpu = 0.03f; break;
                    default:                       baseGpu = 0.575f; burstGpu = 0.15f; break;
                }
                float rawGpuDuty = Clamp(baseGpu + QuadraticBurstMeanFactor * burstGpu, 0.04f, 0.99f);
                expGpuDuty = Clamp(rawGpuDuty * diurnalMean, 0.04f, 0.99f);
                expGpuMhz += gpuCores * tierGpuClockMhz * expGpuDuty * weight;
            }

            float actDuty = Math.Max(expCpuDuty, expGpuDuty);
            float meanBlend = Clamp(0.5f * 0.65f + Clamp(actDuty, 0f, 1f) * 0.35f, 0f, 1f);

            if (ramGb > 0)
            {
                float minOs = MsrLivingVmSim.ComputeMinGuestOsRamGb(ramGb);
                float minFrac, maxFrac;
                switch (vmClass)
                {
                    case MsrVmClass.Memory:
                        minFrac = 0.70f; maxFrac = 0.95f; break;
                    case MsrVmClass.Accelerator:
                    case MsrVmClass.Compute:
                        minFrac = 0.55f; maxFrac = 0.90f; break;
                    case MsrVmClass.Control:
                        minFrac = Math.Min(0.35f, minOs / ramGb); maxFrac = 0.35f; break;
                    default:
                        minFrac = 0.30f; maxFrac = 0.70f; break;
                }
                float rawRam = ramGb * Lerp(minFrac, maxFrac, meanBlend);
                expRamGb += Clamp(rawRam * diurnalMean, minOs, ramGb) * weight;
            }

            diskStorageTb += Math.Max(0f, storageTb) * weight;

            if (storageIoGbps > 0.001f)
            {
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
                expSanIo += Clamp(storageIoGbps * (ioMidFrac + 0.015f) * diurnalMean, 0f, storageIoGbps) * weight;
            }

            if (wanGbps > 0.001f)
            {
                float minWan, maxWan, burstWan;
                switch (vmClass)
                {
                    case MsrVmClass.EdgeNet: minWan = 0.45f; maxWan = 0.85f; burstWan = 0.12f; break;
                    case MsrVmClass.App:     minWan = 0.30f; maxWan = 0.70f; burstWan = 0.15f; break;
                    case MsrVmClass.Control: minWan = 0.25f; maxWan = 0.55f; burstWan = 0.06f; break;
                    default:                 minWan = 0.15f; maxWan = 0.45f; burstWan = 0.08f; break;
                }
                float wanRatio = Clamp(Lerp(minWan, maxWan, meanBlend) + LinearBurstMeanFactor * burstWan, 0f, 1f);
                expWanGbps += Clamp(wanGbps * wanRatio * diurnalMean, 0f, wanGbps) * weight;
            }
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static float ClampMin(float value, float min) => value < min ? min : value;

        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);
    }
}
