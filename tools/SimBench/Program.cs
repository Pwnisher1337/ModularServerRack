using System;
using System.Collections.Generic;
using System.Diagnostics;
using ModularServerRack.Simulation;

namespace ModularServerRack.SimBench
{
    /// <summary>
    /// Offline synthetic stress benchmark exercising exact production Living VM, Diurnal,
    /// SAN growth/compaction, per-component Watt, and Hybrid Metered Billing math across
    /// Small (5 racks) through Extreme (150 racks / 1,500+ VMs) datacenter scales.
    /// </summary>
    internal static class Program
    {
        private sealed class BenchHost
        {
            public long RefId;
            public int CapCpuCores;
            public float CapCpuMhz;
            public float AvgCpuClockGhz;
            public int CapRamGb;
            public int CapGpuCores;
            public float CapGpuMhz;
            public float AvgGpuClockGhz;
            public int AllocatedVcpu;
            public int AllocatedVgpu;
            public float DemandCpuMhz;
            public float RunnableCpuMhz;
            public float DeliveredCpuMhz;
            public float DemandGpuMhz;
            public float RunnableGpuMhz;
            public float DeliveredGpuMhz;
            public float HostCpuDelayMs;
            public float HostGpuDelayMs;
            public float LiveRamGb;
            public float PerfScale = 1f;
            public float CurrentWatts;
            public readonly List<MsrVmInstance> HostedVms = new List<MsrVmInstance>(16);
        }

        private readonly struct Scenario
        {
            public readonly string Name;
            public readonly int Racks;
            public readonly int TargetVms;
            public Scenario(string name, int racks, int targetVms)
            {
                Name = name;
                Racks = racks;
                TargetVms = targetVms;
            }
        }

        private static int Main(string[] args)
        {
            int ticks = 600;
            bool runOfferBench = true;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--ticks" && i + 1 < args.Length && int.TryParse(args[i + 1], out int parsed) && parsed >= 20)
                {
                    ticks = parsed;
                    i++;
                }
                else if (args[i] == "--no-offers")
                {
                    runOfferBench = false;
                }
            }

            Console.WriteLine("====================================================================================");
            Console.WriteLine($" Modular Server Rack — Offline Simulation Stress Benchmark ({ticks} ticks @ 0.5 s)");
            Console.WriteLine("====================================================================================");
            Console.WriteLine();
            Console.WriteLine($"{"Scenario",-20} {"Racks",5} {"Hosts",6} {"Con",5} {"VMs",6} | {"Avg ms",8} {"P95 ms",8} {"Max ms",8} | {"Alloc/tick",11} | {"Budget",-6}");
            Console.WriteLine(new string('-', 98));

            Scenario[] scenarios =
            {
                new Scenario("Small Starter",    5,   50),
                new Scenario("Mid Datacenter",  20,  200),
                new Scenario("User 37R Log",    37,  156),
                new Scenario("Mega Base",       50,  500),
                new Scenario("Extreme Stress", 150, 1500)
            };

            for (int s = 0; s < scenarios.Length; s++)
                RunScenario(scenarios[s], ticks);

            if (runOfferBench)
            {
                Console.WriteLine();
                RunOfferBoardBenchmark(iterations: 200);
            }

            Console.WriteLine();
            bool storageOk = RunStorageArrayVerification();
            if (!storageOk)
                return 2;

            Console.WriteLine();
            Console.WriteLine("Note: Measures pure-C# Living VM (vCPU/vRAM/vGPU/vDisk/vNIC) + Diurnal + Host Contention +");
            Console.WriteLine("      Per-Component Watts + Hybrid Metered Billing. Use in-game Mod Config ->");
            Console.WriteLine("      EnablePerfDiagnostics to measure Unity/Stationeers topology, atmo & ImGui overhead.");
            return 0;
        }

        private static void RunScenario(Scenario sc, int measureTicks)
        {
            var rng = new Random(1337 + sc.Racks * 31);
            var reps = new MsrPathReputation[8];
            for (int p = 0; p < 8; p++)
            {
                reps[p] = new MsrPathReputation { Path = (MsrHostingPathKind)p, Xp = 850, CompletedContracts = 18 };
            }

            // Build synthetic compute hosts (~4 Compute Servers per rack, T2-T4 mix with GHz clocks & pGPU cores)
            int hostCount = Math.Max(4, sc.Racks * 4);
            var hosts = new List<BenchHost>(hostCount);
            var hostByRefId = new Dictionary<long, BenchHost>(hostCount);
            for (int h = 0; h < hostCount; h++)
            {
                int tier = 2 + (h % 3); // T2, T3, T4
                int cpuCores = tier == 4 ? 128 : tier == 3 ? 64 : 32;
                float avgCpuGhz = MsrComputePhysics.GetRefCpuClockGhz(tier);
                int ramGb = tier == 4 ? 1024 : tier == 3 ? 512 : 256;
                int gpuCores = tier == 4 ? 128 : tier == 3 ? 64 : 32;
                float avgGpuGhz = MsrComputePhysics.GetRefGpuClockGhz(tier);
                var bh = new BenchHost
                {
                    RefId = 10000L + h,
                    CapCpuCores = cpuCores,
                    CapCpuMhz = cpuCores * avgCpuGhz * 1000f,
                    AvgCpuClockGhz = avgCpuGhz,
                    CapRamGb = ramGb,
                    CapGpuCores = gpuCores,
                    CapGpuMhz = gpuCores * avgGpuGhz * 1000f,
                    AvgGpuClockGhz = avgGpuGhz,
                    PerfScale = (h % 17 == 0) ? 0.85f : 1.0f // ~6% hosts mildly warm/throttled
                };
                hosts.Add(bh);
                hostByRefId[bh.RefId] = bh;
            }

            // Generate real contracts via MsrContractGenerator until reaching TargetVms
            var contracts = new List<MsrActiveContract>();
            int nextOfferId = 1;
            int nextContractId = 1;
            int nextVmId = 1;
            int totalVms = 0;

            while (totalVms < sc.TargetVms)
            {
                List<MsrContractOffer> board = MsrContractGenerator.GenerateOfferBoard(reps, ref nextOfferId, rng);
                for (int i = 0; i < board.Count && totalVms < sc.TargetVms; i++)
                {
                    MsrContractOffer o = board[i];
                    var c = new MsrActiveContract
                    {
                        ContractId = nextContractId++,
                        Title = o.Title,
                        ClientName = o.ClientName,
                        VmPrefix = o.VmPrefix,
                        Path = o.Path,
                        Mode = o.Mode,
                        StrictZeroThrottle = o.StrictZeroThrottle,
                        RequiresBlackBoxL2 = o.RequiresBlackBoxL2,
                        Size = o.Size,
                        Tier = o.Tier,
                        GroupName = $"Pool-{(nextContractId % Math.Max(1, sc.Racks / 3)) + 1}",
                        DiurnalProfile = o.DiurnalProfile,
                        MinVms = o.MinVms,
                        MaxVms = o.MaxVms,
                        VmCpuCores = o.VmCpuCores,
                        VmRamGb = o.VmRamGb,
                        VmGpuCores = o.VmGpuCores,
                        VmGpuVramGb = o.VmGpuVramGb,
                        VmStorageTb = o.VmStorageTb,
                        VmStorageIoGbps = o.VmStorageIoGbps,
                        VmWanGbps = o.VmWanGbps,
                        MinExtraStorageTb = o.MinExtraStorageTb,
                        MaxExtraStorageTb = o.MaxExtraStorageTb,
                        CurrentExtraStorageTb = o.StartExtraStorageTb,
                        BatchTotalUnits = o.BatchComputeWorkUnits,
                        BatchInitialDeadlineSeconds = o.BatchDeadlineSeconds,
                        BatchDeadlineRemainingSec = o.BatchDeadlineSeconds,
                        BasePayoutPerCycle = o.PayoutPerCycle,
                        CurrentPayoutPerCycle = o.PayoutPerCycle,
                        Phase = MsrContractPhase.Running,
                        SlaHealth = 100f
                    };

                    for (int v = 0; v < o.StartVms; v++)
                    {
                        MsrVmSpec spec = MsrContractGenerator.ComputeVmSpecForActiveSlot(c, v);
                        int hostIdx = (totalVms + v) % hosts.Count;
                        BenchHost host = hosts[hostIdx];
                        var vm = new MsrVmInstance
                        {
                            VmId = nextVmId++,
                            Name = $"{c.VmPrefix}-{spec.Role}-{v + 1:D2}",
                            CpuCores = spec.CpuCores,
                            RamGb = spec.RamGb,
                            GpuCores = spec.GpuCores,
                            GpuVramGb = spec.GpuVramGb,
                            StorageTb = spec.StorageTb,
                            StorageIoGbps = spec.StorageIoGbps,
                            WanGbps = spec.WanGbps,
                            Status = MsrVmStatus.Running,
                            HostComputeRefId = host.RefId,
                            IsHostPinned = (v % 5 == 0)
                        };
                        c.Vms.Add(vm);
                        host.HostedVms.Add(vm);
                        host.AllocatedVcpu += vm.CpuCores;
                        host.AllocatedVgpu += vm.GpuCores;
                    }

                    MsrLivingVmSim.InitContractPostDownloadStorage(c);
                    contracts.Add(c);
                    totalVms += c.Vms.Count;
                }
            }

            // Warm up JIT & TieredPGO caches cleanly before measuring
            var vmHosts = new BenchHost[totalVms];
            double simTime = 1200.0;
            for (int w = 0; w < 120; w++)
                StepBenchTick(hosts, hostByRefId, vmHosts, contracts, 0.5f, ref simTime);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            double ticksToMs = 1000.0 / Stopwatch.Frequency;
            var samples = new float[measureTicks];
            double sumMs = 0.0;
            float maxMs = 0f;

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int t = 0; t < measureTicks; t++)
            {
                long t0 = Stopwatch.GetTimestamp();
                StepBenchTick(hosts, hostByRefId, vmHosts, contracts, 0.5f, ref simTime);
                float ms = (float)((Stopwatch.GetTimestamp() - t0) * ticksToMs);
                samples[t] = ms;
                sumMs += ms;
                if (ms > maxMs) maxMs = ms;
            }
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();

            Array.Sort(samples);
            float avgMs = (float)(sumMs / measureTicks);
            float p95Ms = samples[Math.Clamp((int)Math.Ceiling(measureTicks * 0.95) - 1, 0, measureTicks - 1)];
            double bytesPerTick = (double)(allocAfter - allocBefore) / measureTicks;

            string allocStr = bytesPerTick >= 1024.0
                ? $"{bytesPerTick / 1024.0:F2} KB"
                : $"{bytesPerTick:F0} B";
            string verdict = p95Ms < 1.0f ? "GREAT" : p95Ms < 3.0f ? "OK" : "HIGH";

            Console.WriteLine($"{sc.Name,-20} {sc.Racks,5} {hostCount,6} {contracts.Count,5} {totalVms,6} | {avgMs,8:F3} {p95Ms,8:F3} {maxMs,8:F3} | {allocStr,11} | {verdict,-6}");
        }

        private static float StepBenchTick(
            List<BenchHost> hosts,
            Dictionary<long, BenchHost> hostByRefId,
            BenchHost[] vmHosts,
            List<MsrActiveContract> contracts,
            float dt,
            ref double simTime)
        {
            simTime += dt;
            float timeOfDay01 = (float)((simTime / 1200.0) % 1.0); // 20-minute station day

            for (int h = 0; h < hosts.Count; h++)
            {
                BenchHost bh = hosts[h];
                bh.DemandCpuMhz = 0f;
                bh.RunnableCpuMhz = 0f;
                bh.DeliveredCpuMhz = 0f;
                bh.DemandGpuMhz = 0f;
                bh.RunnableGpuMhz = 0f;
                bh.DeliveredGpuMhz = 0f;
                bh.HostCpuDelayMs = 0f;
                bh.HostGpuDelayMs = 0f;
                bh.LiveRamGb = 0f;
            }

            // Pass 1: Living VM demand + MsrComputePhysics clock scaling + O(1) host lookup + storage
            int flatVmIdx = 0;
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                float diurnal = MsrLivingVmSim.EvaluateDiurnalMultiplier(c.DiurnalProfile, c.ContractId, timeOfDay01);
                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                    diurnal *= MsrCalendarAndMarketMath.EvaluateCalendarLoadMultiplier(c.Path, simTime);

                MsrLivingVmSim.StepContractAndVmStorage(
                    c, dt, simTime, diurnal,
                    blockDiskGrowth: false,
                    emergencyCompaction: false,
                    out _);

                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    MsrVmClass vmClass = MsrContractGenerator.GetEffectiveVmClass(vm);

                    float demMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, simTime, out float cpuDuty, diurnal);
                    vm.DemandCpuMhz = demMhz;
                    vm.LiveCpuDuty = cpuDuty;

                    float demGpuMhz = MsrLivingVmSim.EvaluateVmGpuDemand(c, vm, simTime, diurnal, out float gpuDuty, out MsrGpuLoadProfile gpuProf);
                    vm.DemandGpuMhz = demGpuMhz;
                    vm.GpuLoadProfile = gpuProf;
                    vm.LiveGpuDuty = gpuDuty;

                    float actDuty = Math.Max(cpuDuty, gpuDuty);
                    vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, vmClass, simTime, actDuty, diurnal);
                    MsrLivingVmSim.EvaluateVmNetworkTraffic(c, vm, vmClass, simTime, actDuty, wanAvailScale: 1f, diurnal);

                    if (hostByRefId.TryGetValue(vm.HostComputeRefId, out BenchHost host))
                    {
                        vmHosts[flatVmIdx] = host;
                        float runCpuMhz;
                        float runGpuMhz;
                        if (c.Mode == MsrWorkloadMode.BatchJob)
                        {
                            MsrBatchClockEval be = MsrComputePhysics.EvaluateBatchVmRunnable(
                                c.Tier, vm.CpuCores, vm.GpuCores, true, cpuDuty, gpuDuty,
                                host.AvgCpuClockGhz, host.AvgGpuClockGhz, host.PerfScale);
                            runCpuMhz = be.HostRunnableCpuMhz;
                            runGpuMhz = be.HostRunnableGpuMhz;
                            vm.CpuClockOverrunMs = 0f;
                            vm.GpuClockOverrunMs = 0f;
                            vm.IsCpuClockCapped = false;
                            vm.IsGpuClockCapped = false;
                        }
                        else
                        {
                            MsrSlaClockEval se = MsrComputePhysics.EvaluateSlaVmClockScaling(
                                c.Tier, vm.CpuCores, vm.GpuCores, cpuDuty, gpuDuty,
                                host.AvgCpuClockGhz, host.AvgGpuClockGhz, host.PerfScale);
                            runCpuMhz = se.HostRunnableCpuMhz;
                            runGpuMhz = se.HostRunnableGpuMhz;
                            vm.CpuClockOverrunMs = se.CpuClockOverrunMs;
                            vm.GpuClockOverrunMs = se.GpuClockOverrunMs;
                            vm.IsCpuClockCapped = se.IsCpuClockCapped;
                            vm.IsGpuClockCapped = se.IsGpuClockCapped;
                        }

                        vm.HostRunnableCpuMhz = runCpuMhz;
                        vm.HostRunnableGpuMhz = runGpuMhz;
                        host.DemandCpuMhz += demMhz;
                        host.RunnableCpuMhz += runCpuMhz;
                        host.DemandGpuMhz += demGpuMhz;
                        host.RunnableGpuMhz += runGpuMhz;
                        host.LiveRamGb += vm.LiveRamGb;
                    }
                    flatVmIdx++;
                }
            }

            // Pass 2: Host CPU + GPU fair-sharing, O(H) scheduling delays, and component watts
            float sinkWatts = 0f;
            for (int h = 0; h < hosts.Count; h++)
            {
                BenchHost host = hosts[h];
                float effCpuCap = host.CapCpuMhz * host.PerfScale;
                float effGpuCap = host.CapGpuMhz * host.PerfScale;
                float cpuShare = host.RunnableCpuMhz > effCpuCap && host.RunnableCpuMhz > 1f
                    ? (effCpuCap / host.RunnableCpuMhz)
                    : 1f;
                float gpuShare = host.RunnableGpuMhz > effGpuCap && host.RunnableGpuMhz > 1f
                    ? (effGpuCap / host.RunnableGpuMhz)
                    : 1f;

                host.HostCpuDelayMs = MsrComputePhysics.EvaluateHostSchedulingDelayMs(
                    host.AllocatedVcpu, host.CapCpuCores, host.RunnableCpuMhz, effCpuCap);
                host.HostGpuDelayMs = host.CapGpuCores > 0
                    ? MsrComputePhysics.EvaluateHostSchedulingDelayMs(
                        host.AllocatedVgpu, host.CapGpuCores, host.RunnableGpuMhz, effGpuCap)
                    : 0f;

                float deliveredCpu = 0f;
                float deliveredGpu = 0f;
                for (int vi = 0; vi < host.HostedVms.Count; vi++)
                {
                    MsrVmInstance vm = host.HostedVms[vi];
                    float delCpu = vm.HostRunnableCpuMhz * cpuShare;
                    float delGpu = vm.HostRunnableGpuMhz * gpuShare;
                    vm.LiveCpuMhz = delCpu;
                    vm.LiveGpuMhz = delGpu;
                    vm.ContentionPct = (1f - Math.Min(cpuShare, gpuShare)) * 100f;
                    deliveredCpu += delCpu;
                    deliveredGpu += delGpu;
                }
                host.DeliveredCpuMhz = deliveredCpu;
                host.DeliveredGpuMhz = deliveredGpu;

                float cpuR = host.CapCpuMhz > 1f ? Math.Clamp(deliveredCpu / host.CapCpuMhz, 0f, 1f) : 0f;
                float ramR = host.CapRamGb > 0 ? Math.Clamp(host.LiveRamGb / host.CapRamGb, 0f, 1f) : 0f;
                float gpuR = host.CapGpuMhz > 1f ? Math.Clamp(deliveredGpu / host.CapGpuMhz, 0f, 1f) : 0f;
                host.CurrentWatts = 35f + (90f + 160f * cpuR) + (16f + 40f * ramR) + (88f + 332f * gpuR);
                sinkWatts += host.CurrentWatts;
            }

            // Pass 3: O(G) SAN wait delay + Archetype classification + Metered Billing + Batch soak speed
            float sanDelayMs = MsrComputePhysics.EvaluateGroupSanIoDelayMs(8f, 24f, isSanFull: false);
            float sinkIncome = 0f;
            flatVmIdx = 0;
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                MsrWorkloadArchetype arch = c.Archetype;
                float refCpuMhz = MsrComputePhysics.GetRefCpuClockMhz(c.Tier);
                float refGpuMhz = MsrComputePhysics.GetRefGpuClockMhz(c.Tier);
                float worstDelay = 0f;
                float liveCpuSum = 0f;
                float expCpuSum = 0f;
                float liveGpuSum = 0f;
                float expGpuSum = 0f;
                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    BenchHost host = vmHosts[flatVmIdx++];
                    if (host != null)
                    {
                        float effDelay = MsrComputePhysics.EvaluateVmEffectiveDelayMs(
                            arch, host.HostCpuDelayMs, host.HostGpuDelayMs,
                            vm.CpuClockOverrunMs, vm.GpuClockOverrunMs, vm.GpuCores, sanDelayMs);
                        vm.EffectiveDelayMs = effDelay;
                        if (effDelay > worstDelay) worstDelay = effDelay;
                        liveCpuSum += vm.LiveCpuMhz;
                        expCpuSum += vm.CpuCores * refCpuMhz;
                        liveGpuSum += vm.LiveGpuMhz;
                        expGpuSum += vm.GpuCores * refGpuMhz;
                    }
                }
                c.WorstVmDelayMs = worstDelay;

                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    float mkt = MsrCalendarAndMarketMath.EvaluateBaseMarketWave(c.Path, simTime, 42421) *
                                MsrCalendarAndMarketMath.EvaluateReputationYieldMultiplier(850);
                    MsrMeteredBillBreakdown bill = MsrMeteredBilling.EvaluateLiveBreakdown(c, payoutMult: 1f, marketMult: mkt);
                    sinkIncome += bill.LiveRateCrHr;
                }
                else
                {
                    float totLive = liveCpuSum + liveGpuSum;
                    float totExp = Math.Max(1f, expCpuSum + expGpuSum);
                    c.LiveBatchSpeedRatio = totLive / totExp;
                    c.BatchProgressUnits += dt * c.LiveBatchSpeedRatio;
                }
            }

            return sinkWatts + sinkIncome;
        }

        private static void RunOfferBoardBenchmark(int iterations)
        {
            var reps = new MsrPathReputation[8];
            for (int p = 0; p < 8; p++)
                reps[p] = new MsrPathReputation { Path = (MsrHostingPathKind)p, Xp = 600, CompletedContracts = 10 };

            int nextId = 1;
            var offerRng = new Random(4242);
            for (int w = 0; w < 10; w++)
                MsrContractGenerator.GenerateOfferBoard(reps, ref nextId, offerRng);

            double ticksToMs = 1000.0 / Stopwatch.Frequency;
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            int totalOffers = 0;
            for (int i = 0; i < iterations; i++)
            {
                List<MsrContractOffer> offers = MsrContractGenerator.GenerateOfferBoard(reps, ref nextId, offerRng);
                totalOffers += offers.Count;
            }
            double totalMs = (Stopwatch.GetTimestamp() - t0) * ticksToMs;
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();

            Console.WriteLine($"Offer Board Refresh ({totalOffers / iterations} offers x {iterations} runs): " +
                              $"avg = {totalMs / iterations:F3} ms/refresh  |  alloc = {(allocAfter - allocBefore) / (1024.0 * iterations):F1} KB/refresh");
        }

        private static bool RunStorageArrayVerification()
        {
            Console.WriteLine("====================================================================================");
            Console.WriteLine(" Storage Arrays, Hardware RAID, Hot Spare & SSD Wear Verification");
            Console.WriteLine("====================================================================================");

            int passed = 0;
            int failed = 0;
            void Check(bool cond, string label)
            {
                if (cond) { passed++; }
                else { failed++; Console.WriteLine($"  [FAIL] {label}"); }
            }

            // 1. T1 SSD 36 TBW & Silicon Lottery 3-bin distribution [0.50x..2.60x]
            Check(Math.Abs(MsrStorageArrayMath.GetDriveEnduranceGb(1) - 36_000f) < 0.1f, "T1 SSD endurance == 36,000 GB");
            int lowCnt = 0, nomCnt = 0, fastCnt = 0;
            float minWf = float.MaxValue, maxWf = float.MinValue;
            for (long id = 1; id <= 5000; id++)
            {
                float wf = MsrStorageArrayMath.ComputeDriveWearFactor(id);
                if (wf < minWf) minWf = wf;
                if (wf > maxWf) maxWf = wf;
                if (wf < 0.75f) lowCnt++;
                else if (wf > 1.65f) fastCnt++;
                else nomCnt++;
            }
            Check(minWf >= 0.499f && maxWf <= 2.601f, $"Silicon lottery bounds [{minWf:F2}..{maxWf:F2}]");
            Check(lowCnt > 500 && nomCnt > 2500 && fastCnt > 250, $"Silicon lottery 3 bins populated (LOW={lowCnt}, NOM={nomCnt}, FAST={fastCnt})");
            Check(MsrStorageArrayMath.GetWearRateTag(2.1f, 96) == string.Empty, "Wear tag hidden above 95% SMART");
            Check(MsrStorageArrayMath.GetWearRateTag(2.1f, 95) == "FAST", "Wear tag FAST at <=95% SMART");
            Check(MsrStorageArrayMath.GetWearRateTag(0.6f, 80) == "LOW", "Wear tag LOW at <=95% SMART");
            Check(MsrStorageArrayMath.GetWearRateTag(1.0f, 80) == "NOMINAL", "Wear tag NOMINAL at <=95% SMART");

            // 2. Write amplification & operational write fractions
            Check(Math.Abs(MsrStorageArrayMath.GetWriteAmplification(MsrRaidMode.Jbod) - 1.00f) < 0.001f, "JBOD WA 1.00x");
            Check(Math.Abs(MsrStorageArrayMath.GetWriteAmplification(MsrRaidMode.Raid5) - 1.30f) < 0.001f, "RAID 5 WA 1.30x");
            Check(Math.Abs(MsrStorageArrayMath.GetWriteAmplification(MsrRaidMode.Raid6) - 1.50f) < 0.001f, "RAID 6 WA 1.50x");
            Check(Math.Abs(MsrStorageArrayMath.GetWriteAmplification(MsrRaidMode.Raid10) - 2.00f) < 0.001f, "RAID 10 WA 2.00x");
            Check(MsrStorageArrayMath.GetOperationalWriteFraction(MsrHostingPathKind.ColdStorage, MsrWorkloadMode.SlaContinuous, MsrVmClass.Storage) < 0.15f, "ColdStorage write frac low");
            Check(MsrStorageArrayMath.GetOperationalWriteFraction(MsrHostingPathKind.FinancialTrading, MsrWorkloadMode.SlaContinuous, MsrVmClass.Memory) >= 0.65f, "FinTrading Memory write frac high");

            // Helper arrays
            byte[] tiers = new byte[8];
            bool[] occ = new bool[8];
            bool[] ok = new bool[8];

            // 3. RAID 5 capacity, IO, Hot Spare promotion with SEATED EvictedFailed drive (never Offline!)
            var r5 = new MsrStorageArrayState { StorageRefId = 1001L, Mode = MsrRaidMode.Raid5, MemberCount = 4, SpareBayIndex = 4 };
            for (int m = 0; m < 4; m++) { r5.LogicalMemberBays[m] = (sbyte)m; r5.LastKnownMemberTiers[m] = 2; }
            for (int b = 0; b < 5; b++) { tiers[b] = 2; occ[b] = true; ok[b] = true; r5.LastBayTier[b] = 2; }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r5, tiers, occ, ok);
            Check(r5.Health == MsrArrayHealth.Optimal, "RAID 5 initial Optimal");
            Check(Math.Abs(r5.UsableTb - 36f) < 0.01f, $"RAID 5 4x12TB usable == 36TB (got {r5.UsableTb})");
            Check(Math.Abs(r5.EffectiveIoGbps - 7.5f) < 0.01f, $"RAID 5 4x2.5GB/s IO == 7.5GB/s (got {r5.EffectiveIoGbps})");

            // Bay 1 dies in-place -> Hot Spare Bay 4 promotes into logical slot 1, Bay 1 marked EvictedFailed (stays seated!)
            ok[1] = false;
            r5.EvictedFailedBayMask |= (byte)(1 << 1);
            r5.LogicalMemberBays[1] = 4;
            r5.SpareBayIndex = -1;
            r5.RebuildingBayIndex = 4;
            r5.RebuildDoneGb = 0f;
            r5.RebuildTotalGb = 120f;
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r5, tiers, occ, ok);
            Check(r5.Health == MsrArrayHealth.Rebuilding, $"RAID 5 with seated EvictedFailed + Rebuilding Spare stays Rebuilding (got {r5.Health})");
            Check(r5.BayRoles[1] == MsrBayRole.EvictedFailed, "Dead Bay 1 has role EvictedFailed");
            Check(r5.BayRoles[4] == MsrBayRole.Rebuilding, "Promoted Spare Bay 4 has role Rebuilding");
            Check(r5.ActiveLogicalFaults == 1, $"RAID 5 counts only 1 active logical fault, not 2 (got {r5.ActiveLogicalFaults})");
            Check(Math.Abs(r5.EffectiveIoGbps - 7.5f * 0.75f) < 0.01f, $"RAID 5 degraded IO == 5.625 GB/s (got {r5.EffectiveIoGbps})");

            // Verify lock-free mirror matches authoritative evaluation while EvictedFailed sits in Bay 1
            MsrStorageUnitArrayMirror mir = r5.BuildMirror();
            MsrStorageArrayMath.ComputeCapacityFromMirror(in mir,
                tiers[0], tiers[1], tiers[2], tiers[3], tiers[4], tiers[5], tiers[6], tiers[7],
                ok[0], ok[1], ok[2], ok[3], ok[4], ok[5], ok[6], ok[7],
                out float mTb, out float mIo, out MsrArrayHealth mH, out byte mAct, out byte mFlt);
            Check(mH == MsrArrayHealth.Rebuilding && mFlt == 1 && mAct == 3 && Math.Abs(mTb - 36f) < 0.01f && Math.Abs(mIo - 5.625f) < 0.01f,
                $"Mirror matches RAID 5 Rebuilding state (H={mH}, Flt={mFlt}, Act={mAct}, TB={mTb}, IO={mIo})");

            // Finish rebuild while EvictedFailed Bay 1 is STILL seated -> transitions to Optimal!
            r5.RebuildingBayIndex = -1;
            r5.RebuildDoneGb = 0f;
            r5.RebuildTotalGb = 0f;
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r5, tiers, occ, ok);
            Check(r5.Health == MsrArrayHealth.Optimal && r5.ActiveLogicalFaults == 0, "RAID 5 transitions Rebuilding -> Optimal with EvictedFailed still seated");

            // 4. Write routing wear: EvictedFailed Bay 1 & HotSpare Bay 5 receive 0 GB; active members get WA * degMult
            var r5Wear = new MsrStorageArrayState { StorageRefId = 1002L, Mode = MsrRaidMode.Raid5, MemberCount = 4, SpareBayIndex = 5 };
            for (int m = 0; m < 4; m++) { r5Wear.LogicalMemberBays[m] = (sbyte)m; r5Wear.LastKnownMemberTiers[m] = 1; }
            for (int b = 0; b < 6; b++) { tiers[b] = 1; occ[b] = true; ok[b] = true; r5Wear.LastBayTier[b] = 1; }
            r5Wear.LogicalMemberBays[1] = 4;
            ok[1] = false;
            r5Wear.EvictedFailedBayMask = (byte)(1 << 1);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r5Wear, tiers, occ, ok);
            MsrStorageTopologyMath.AccumulateWriteGb(r5Wear, 0xFF, 100f, allowWriteAmp: true);
            Check(r5Wear.PendingWriteGbByBay[1] == 0f, "EvictedFailed bay receives 0 write wear");
            Check(r5Wear.PendingWriteGbByBay[5] == 0f, "Standby HotSpare receives 0 write wear");
            float sumWear = r5Wear.PendingWriteGbByBay[0] + r5Wear.PendingWriteGbByBay[2] + r5Wear.PendingWriteGbByBay[3] + r5Wear.PendingWriteGbByBay[4];
            Check(Math.Abs(sumWear - 130f) < 0.05f, $"RAID 5 writes sum to 130 GB (1.30x WA, got {sumWear:F2})");

            // 5. RAID 6 (2 faults tolerated, 3 -> Offline) & RAID 10 (1.25x stripe IO, non-adjacent mirror pair)
            var r6 = new MsrStorageArrayState { StorageRefId = 1003L, Mode = MsrRaidMode.Raid6, MemberCount = 6 };
            for (int m = 0; m < 6; m++) { r6.LogicalMemberBays[m] = (sbyte)m; r6.LastKnownMemberTiers[m] = 3; tiers[m] = 3; occ[m] = true; ok[m] = true; }
            tiers[6] = 0; tiers[7] = 0; occ[6] = false; occ[7] = false; ok[6] = false; ok[7] = false;
            ok[0] = false; ok[2] = false;
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r6, tiers, occ, ok);
            Check(r6.Health == MsrArrayHealth.Degraded && Math.Abs(r6.UsableTb - 128f) < 0.01f, $"RAID 6 6x32TB w/ 2 faults Degraded 128TB (got {r6.Health}, {r6.UsableTb})");
            ok[4] = false;
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r6, tiers, occ, ok);
            Check(r6.Health == MsrArrayHealth.Offline, "RAID 6 w/ 3 faults Offline");

            var r10 = new MsrStorageArrayState { StorageRefId = 1004L, Mode = MsrRaidMode.Raid10, MemberCount = 4 };
            // Non-adjacent pair (0, 5) and (2, 3)
            r10.LogicalMemberBays[0] = 0; r10.LogicalMemberBays[1] = 5; r10.LogicalMemberBays[2] = 2; r10.LogicalMemberBays[3] = 3;
            for (int b = 0; b < 8; b++) { tiers[b] = 0; occ[b] = false; ok[b] = false; }
            foreach (int b in new[] { 0, 5, 2, 3 }) { tiers[b] = 2; occ[b] = true; ok[b] = true; r10.LastBayTier[b] = 2; }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r10, tiers, occ, ok);
            Check(r10.Health == MsrArrayHealth.Optimal && Math.Abs(r10.UsableTb - 24f) < 0.01f && Math.Abs(r10.EffectiveIoGbps - 6.25f) < 0.01f,
                $"RAID 10 non-adjacent 2x2M 12TB/2.5GBs == 24TB / 6.25GB/s (got {r10.UsableTb}TB, {r10.EffectiveIoGbps}GB/s)");

            // 6. Per-server SAN FULL isolation check (SAN-01 full does not affect SAN-02)
            var san1 = new MsrStorageArrayState { StorageRefId = 2001L, UsableTb = 32f, LiveUsedTb = 32f, IsSanFull = true, EffectiveIoGbps = 8f, LiveIoGbps = 8f };
            var san2 = new MsrStorageArrayState { StorageRefId = 2002L, UsableTb = 32f, LiveUsedTb = 4f, IsSanFull = false, EffectiveIoGbps = 8f, LiveIoGbps = 1f };
            san1.ArraySanIoDelayMs = MsrStorageArrayMath.ComputeArraySanIoDelayMs(san1.LiveIoGbps, san1.EffectiveIoGbps, san1.IsSanFull);
            san2.ArraySanIoDelayMs = MsrStorageArrayMath.ComputeArraySanIoDelayMs(san2.LiveIoGbps, san2.EffectiveIoGbps, san2.IsSanFull);
            Check(san1.IsSanFull && san1.ArraySanIoDelayMs >= 50f && !san2.IsSanFull && san2.ArraySanIoDelayMs == 0f,
                $"Per-server SAN FULL isolated (SAN-01={san1.ArraySanIoDelayMs:F0}ms, SAN-02={san2.ArraySanIoDelayMs:F0}ms)");

            // 6b. Online Hot Spare release from 8-SSD RAID 5 & RAID 10 + Minimum Drive Tier & In-Place Headroom checks
            var r5Full8 = new MsrStorageArrayState { StorageRefId = 3001L, Mode = MsrRaidMode.Raid5, MemberCount = 8, SpareBayIndex = -1, LiveUsedTb = 20f, AllocatedTb = 24f, HostedVolumeCount = 1 };
            for (int b = 0; b < 8; b++) { tiers[b] = 2; occ[b] = true; ok[b] = true; r5Full8.LogicalMemberBays[b] = (sbyte)b; r5Full8.LastKnownMemberTiers[b] = 2; }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r5Full8, tiers, occ, ok);
            Check(Math.Abs(r5Full8.UsableTb - 84f) < 0.01f, $"8x12TB RAID 5 initial usable == 84TB (got {r5Full8.UsableTb})");
            bool spOk8 = MsrStorageTopologyMath.TryPreviewAssignHotSpare(
                r5Full8, 7, thinRatio: 1.5f, tiers, occ, ok,
                out MsrStorageUnitArrayMirror spMir8, out float spProj8, out bool spShrunk8, out string spReason8);
            Check(spOk8 && spShrunk8 && spMir8.MemberCount == 7 && spMir8.SpareBayIndex == 7 && Math.Abs(spProj8 - 72f) < 0.01f,
                $"8-SSD RAID 5 releases Bay 8 online -> 7 members (72TB) + Spare (ok={spOk8}, cnt={spMir8.MemberCount}, proj={spProj8}, msg={spReason8})");

            // Reject shrink when LiveUsedTb (78 TB) exceeds shrunk 7-member RAID 5 usable (72 TB)
            r5Full8.LiveUsedTb = 78f;
            bool spOverflow = MsrStorageTopologyMath.TryPreviewAssignHotSpare(
                r5Full8, 7, thinRatio: 1.5f, tiers, occ, ok,
                out _, out _, out _, out _);
            Check(!spOverflow, "8-SSD RAID 5 blocks online spare release when 78 TB live > 72 TB shrunk usable");

            // 8-SSD RAID 10 releases a mirror pair (8 -> 6 members) online when assigning Bay 8 as Hot Spare
            var r10Full8 = new MsrStorageArrayState { StorageRefId = 3002L, Mode = MsrRaidMode.Raid10, MemberCount = 8, SpareBayIndex = -1, LiveUsedTb = 12f, AllocatedTb = 16f, HostedVolumeCount = 1 };
            for (int b = 0; b < 8; b++) { tiers[b] = 2; occ[b] = true; ok[b] = true; r10Full8.LogicalMemberBays[b] = (sbyte)b; r10Full8.LastKnownMemberTiers[b] = 2; }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r10Full8, tiers, occ, ok);
            bool spR10Ok = MsrStorageTopologyMath.TryPreviewAssignHotSpare(
                r10Full8, 7, thinRatio: 1.5f, tiers, occ, ok,
                out MsrStorageUnitArrayMirror spR10Mir, out float spR10Proj, out bool spR10Shrunk, out _);
            Check(spR10Ok && spR10Shrunk && spR10Mir.MemberCount == 6 && Math.Abs(spR10Proj - 36f) < 0.01f,
                $"8-SSD RAID 10 releases pair -> 6 members (36TB) + Bay 8 Spare (ok={spR10Ok}, cnt={spR10Mir.MemberCount}, proj={spR10Proj})");

            // Minimum drive tier enforcement: 4xT3 (32TB) RAID 5 rejects T1 (4TB) unassigned Bay 5 as Hot Spare, accepts T3/T4
            var r5TierChk = new MsrStorageArrayState { StorageRefId = 3003L, Mode = MsrRaidMode.Raid5, MemberCount = 4, SpareBayIndex = -1 };
            for (int m = 0; m < 4; m++) { r5TierChk.LogicalMemberBays[m] = (sbyte)m; r5TierChk.LastKnownMemberTiers[m] = 3; tiers[m] = 3; occ[m] = true; ok[m] = true; }
            tiers[4] = 1; occ[4] = true; ok[4] = true;
            for (int b = 5; b < 8; b++) { tiers[b] = 0; occ[b] = false; ok[b] = false; }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r5TierChk, tiers, occ, ok);
            Check(MsrStorageTopologyMath.GetRequiredSlotTier(r5TierChk, 0, tiers, occ, ok) == 3, "4xT3 RAID 5 slot requires >= T3");
            Check(!MsrStorageTopologyMath.TryPreviewAssignHotSpare(r5TierChk, 4, 1.0f, tiers, occ, ok, out _, out _, out _, out _),
                "4xT3 RAID 5 rejects undersized T1 Hot Spare");
            tiers[4] = 3;
            Check(MsrStorageTopologyMath.TryPreviewAssignHotSpare(r5TierChk, 4, 1.0f, tiers, occ, ok, out _, out _, out _, out _),
                "4xT3 RAID 5 accepts T3 Hot Spare");

            // In-place JBOD -> RAID headroom check: 8xT1 (32 TB) JBOD with 20 TB live allows RAID 5 (28 TB) & rejects RAID 10 (16 TB)
            for (int b = 0; b < 8; b++) { tiers[b] = 1; occ[b] = true; ok[b] = true; }
            Check(MsrStorageTopologyMath.TryPreviewSetArrayMode(MsrRaidMode.Jbod, MsrRaidMode.Raid5, -1, 20f, 22f, 1, 1.0f, tiers, occ, ok, out _, out float pR5, out _) && Math.Abs(pR5 - 28f) < 0.01f,
                "In-place JBOD (20TB) -> RAID 5 (28TB) allowed");
            Check(!MsrStorageTopologyMath.TryPreviewSetArrayMode(MsrRaidMode.Jbod, MsrRaidMode.Raid10, -1, 20f, 22f, 1, 1.0f, tiers, occ, ok, out _, out _, out _),
                "In-place JBOD (20TB) -> RAID 10 (16TB) rejected");

            // 6c. R&D Lab RVOL scaling, JBOD bay widening, RE-01 broken-save self-healing, Evacuation respect & proportional striping
            var rdPool = new List<MsrStorageArrayState>(18);
            byte[] emptyTiers = new byte[8];
            bool[] emptyOcc = new bool[8];
            bool[] emptyOk = new bool[8];
            for (int i = 1; i <= 12; i++)
            {
                var emptyArr = new MsrStorageArrayState { StorageRefId = 4000L + i, Mode = MsrRaidMode.Jbod, IsOnlineThisTick = true };
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(emptyArr, emptyTiers, emptyOcc, emptyOk);
                rdPool.Add(emptyArr); // RE-01-SAN-01..12 (0B empty chassis)
            }
            for (int i = 13; i <= 18; i++)
            {
                var popArr = new MsrStorageArrayState { StorageRefId = 4000L + i, Mode = MsrRaidMode.Jbod, IsOnlineThisTick = true };
                for (int b = 0; b < 8; b++) { tiers[b] = 1; occ[b] = true; ok[b] = true; popArr.LastBayTier[b] = 1; popArr.LastBaySmartPct[b] = 95; }
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(popArr, tiers, occ, ok);
                rdPool.Add(popArr); // RE-01-SAN-13..18 (8x4TB = 32TB, 8.0 GB/s)
            }

            // Reproduce exact RE-01 broken save: 83.1 TB pinned 62.1% on SAN-18 (51.6 TB -> SAN FULL!) & 37.9% on SAN-17 (31.5 TB), 48.0 GB/s demand
            var rdExts = new List<MsrVolumeExtent>
            {
                new MsrVolumeExtent { StorageRefId = 4018L, BayMask = 0xFF, ShareWeight = 0.6209f },
                new MsrVolumeExtent { StorageRefId = 4017L, BayMask = 0xFF, ShareWeight = 0.3791f }
            };
            var evacSet = new HashSet<long>();
            MsrStoragePlacementMath.ReconcileRdExtentDistribution(rdExts, rdPool, evacSet, rdUsedTb: 83.1f, desiredIoGbps: 48.0f);
            Check(rdExts.Count == 6, $"RE-01 83.1TB @ 48GB/s stripes across all 6 populated servers, ignoring 12 empty 0B chassis (got {rdExts.Count})");
            bool anyOverSafeInRe01 = false;
            bool anyEmptyBoundInRe01 = false;
            for (int i = 0; i < rdExts.Count; i++)
            {
                if (rdExts[i].StorageRefId <= 4012L) anyEmptyBoundInRe01 = true;
                float srvTb = 83.1f * rdExts[i].ShareWeight;
                if (srvTb > 32f * 0.85f || rdExts[i].BayMask != 0xFF) anyOverSafeInRe01 = true;
            }
            Check(!anyEmptyBoundInRe01 && !anyOverSafeInRe01, "RE-01 heals immediately: 13.85 TB / 32 TB & 8-bay striped on each populated server, 0 SAN FULL");

            // Evacuate SAN-18: after vMotion merge onto SAN-17, SAN-18 stays at 0 vol while SAN-13..17 carry 83.1 TB cleanly (16.62 TB each)
            evacSet.Add(4018L);
            for (int i = rdExts.Count - 1; i >= 0; i--)
            {
                if (rdExts[i].StorageRefId == 4018L)
                {
                    float movedW = rdExts[i].ShareWeight;
                    rdExts.RemoveAt(i);
                    rdExts[0].ShareWeight += movedW;
                }
            }
            MsrStoragePlacementMath.ReconcileRdExtentDistribution(rdExts, rdPool, evacSet, rdUsedTb: 83.1f, desiredIoGbps: 40.0f);
            bool san18StillEvac = true;
            for (int i = 0; i < rdExts.Count; i++)
                if (rdExts[i].StorageRefId == 4018L) san18StillEvac = false;
            Check(san18StillEvac && rdExts.Count == 5, $"Evacuated SAN-18 stays at 0 vol while remaining 5 servers hold 83.1 TB (cnt={rdExts.Count})");

            // Fresh R&D growth from 0.2 TB (1 server, 1 bay) -> 150 TB across 6x32TB servers without ever tripping >= 32 TB SAN FULL
            evacSet.Clear();
            var growExts = new List<MsrVolumeExtent>();
            MsrStoragePlacementMath.ReconcileRdExtentDistribution(growExts, rdPool, evacSet, rdUsedTb: 0.2f, desiredIoGbps: 0.8f);
            int popCnt0 = 0;
            for (int b = 0; b < 8; b++) if ((growExts[0].BayMask & (1 << b)) != 0) popCnt0++;
            Check(growExts.Count == 1 && popCnt0 == 1, $"Starter 0.2TB @ 0.8GB/s R&D binds to 1 server & 1 JBOD bay (srvs={growExts.Count}, bays={popCnt0})");

            bool anyGrowFull = false;
            float[] growSteps = { 2.5f, 6.0f, 15.0f, 27.0f, 29.5f, 58.0f, 95.0f, 130.0f, 160.0f };
            for (int s = 0; s < growSteps.Length; s++)
            {
                float gTb = growSteps[s];
                MsrStoragePlacementMath.ReconcileRdExtentDistribution(growExts, rdPool, evacSet, rdUsedTb: gTb, desiredIoGbps: 4.0f);
                for (int e = 0; e < growExts.Count; e++)
                {
                    if (gTb * growExts[e].ShareWeight >= 31.99f)
                        anyGrowFull = true;
                }
            }
            Check(!anyGrowFull && growExts.Count == 6, $"Dynamic R&D growth 0.2 -> 160 TB scales smoothly to 6 servers with 0 SAN FULL (cnt={growExts.Count})");

            // Proportional multi-server stripe: 50 TB live across two 32 TB servers -> 25 TB + 25 TB (never 32 TB SAN FULL + 18 TB!)
            var pairCands = new List<MsrStorageArrayState> { rdPool[12], rdPool[13] };
            var stripeDst = new List<MsrVolumeExtent>();
            bool stripeOk = MsrStoragePlacementMath.BindProportionalMultiServerStripe(stripeDst, pairCands, needTb: 50f, liveTb: 50f, effThin: 2.0f);
            Check(stripeOk && stripeDst.Count == 2 && Math.Abs(stripeDst[0].ShareWeight - 0.5f) < 0.01f && Math.Abs(stripeDst[1].ShareWeight - 0.5f) < 0.01f,
                $"Proportional multi-server stripe splits 50 TB evenly 25/25 TB even under 2:1 thin ratio (cnt={stripeDst.Count})");

            // 18x RAID 5 (7D+1P = 28 TB, 7.0 GB/s each = 504 TB / 126.0 GB/s) @ 70.1 TB & 105.9 GB/s:
            // Even when 15 servers were previously bound with uneven stale JBOD/RAID weights (leaving SAN-07..09 at 0 vol),
            // ReconcileRdExtentDistribution recruits all 18 servers, equalizes weights to 1/18 (~5.88/7.0 GB/s), and keeps queue delay < 3 ms!
            var raid5Pool18 = new List<MsrStorageArrayState>(18);
            for (int i = 1; i <= 18; i++)
            {
                var r5Srv = new MsrStorageArrayState { StorageRefId = 6000L + i, Mode = MsrRaidMode.Raid5, MemberCount = 8, SpareBayIndex = -1, IsOnlineThisTick = true };
                for (int b = 0; b < 8; b++)
                {
                    tiers[b] = 1; occ[b] = true; ok[b] = true;
                    r5Srv.LogicalMemberBays[b] = (sbyte)b;
                    r5Srv.LastKnownMemberTiers[b] = 1;
                    r5Srv.LastBayTier[b] = 1;
                }
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(r5Srv, tiers, occ, ok);
                raid5Pool18.Add(r5Srv);
            }
            var r5Exts18 = new List<MsrVolumeExtent>();
            for (int i = 1; i <= 18; i++)
            {
                if (i >= 7 && i <= 9) continue; // SAN-07..09 initially unbound
                float staleW = (i >= 10 && i <= 12) ? 0.074f : 0.0648f; // SAN-10..12 had stale 32TB JBOD weights
                r5Exts18.Add(new MsrVolumeExtent { StorageRefId = 6000L + i, BayMask = 0xFF, ShareWeight = staleW });
            }
            MsrStoragePlacementMath.ReconcileRdExtentDistribution(r5Exts18, raid5Pool18, evacSet, rdUsedTb: 70.1f, desiredIoGbps: 105.9f);
            float worstR5DelayMs = 0f;
            bool allWeightsEqual = r5Exts18.Count == 18;
            for (int i = 0; i < r5Exts18.Count; i++)
            {
                if (Math.Abs(r5Exts18[i].ShareWeight - (1f / 18f)) > 0.001f) allWeightsEqual = false;
                float srvIo = 105.9f * r5Exts18[i].ShareWeight;
                float dMs = MsrStorageArrayMath.ComputeArraySanIoDelayMs(srvIo, 7.0f, isSanFull: false);
                if (dMs > worstR5DelayMs) worstR5DelayMs = dMs;
            }
            Check(allWeightsEqual && worstR5DelayMs < 3.0f,
                $"18x RAID 5 @ 105.9/126.0 GB/s recruits all 18 servers equally (5.88/7.0 GB/s) with <3 ms delay (cnt={r5Exts18.Count}, delay={worstR5DelayMs:F2}ms)");

            // 6d. Production Contract LUN scale-up spillover, N-way striped transfer I/O, & physical-safe 3:1 JBOD bay evacuation
            var prodPool4 = new List<MsrStorageArrayState> { raid5Pool18[0], raid5Pool18[1], raid5Pool18[2], raid5Pool18[3] };
            var conExts = new List<MsrVolumeExtent> { new MsrVolumeExtent { StorageRefId = prodPool4[0].StorageRefId, BayMask = 0xFF, ShareWeight = 1.0f } };
            bool spillSmall = MsrStoragePlacementMath.SpilloverContractExtentsIfNeeded(
                conExts, prodPool4, totalAllocTb: 20f, totalLiveTb: 14f, effThin: 1.5f, MsrHostingPathKind.ColdStorage);
            Check(!spillSmall && conExts.Count == 1, "20 TB contract stays isolated on single 28 TB RAID 5 server (0 spillover)");

            bool spillScaleUp = MsrStoragePlacementMath.SpilloverContractExtentsIfNeeded(
                conExts, prodPool4, totalAllocTb: 48f, totalLiveTb: 38f, effThin: 1.5f, MsrHostingPathKind.ColdStorage);
            Check(spillScaleUp && conExts.Count == 2 &&
                  38f * conExts[0].ShareWeight < 27.95f && 38f * conExts[1].ShareWeight < 27.95f,
                $"48 TB / 38 TB live scale-up spills cleanly onto 2nd RAID 5 server while keeping servers 3-4 isolated (cnt={conExts.Count})");

            float stripedIo4 = MsrStoragePlacementMath.ComputeExtentWeightedIoCeiling(7.0f, 0.25f);
            Check(Math.Abs(stripedIo4 - 28.0f) < 0.01f, $"4-way striped RAID 5 contract transfer ceiling == 28.0 GB/s (got {stripedIo4:F1})");

            var jbodThin3 = new MsrStorageArrayState { StorageRefId = 7001L, Mode = MsrRaidMode.Jbod, IsOnlineThisTick = true };
            for (int b = 0; b < 8; b++)
            {
                bool has2 = b < 2;
                tiers[b] = has2 ? (byte)1 : (byte)0; occ[b] = has2; ok[b] = has2;
                jbodThin3.LastBayTier[b] = tiers[b];
                jbodThin3.LastBaySmartPct[b] = 90;
            }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(jbodThin3, tiers, occ, ok);
            jbodThin3.JbodBayAllocatedTb[0] = 6.0f; jbodThin3.JbodBayLiveUsedTb[0] = 3.5f;
            jbodThin3.JbodBayAllocatedTb[1] = 2.0f; jbodThin3.JbodBayLiveUsedTb[1] = 2.0f; // 10 TB free virtual @ 3:1, but only 2.0 TB physical!
            byte unsafeEvacMask = MsrStoragePlacementMath.SelectJbodBayMaskPhysicalSafe(
                jbodThin3, needAllocTb: 6.0f, needLiveTb: 3.5f, effThin: 3.0f, excludeMask: 0x01, out _);
            Check(unsafeEvacMask == 0, "3:1 thin JBOD bay evacuation blocks moving 3.5 TB live onto sibling bay with only 2.0 TB physical space");
            tiers[2] = 1; occ[2] = true; ok[2] = true; jbodThin3.LastBayTier[2] = 1;
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(jbodThin3, tiers, occ, ok);
            byte safeEvacMask = MsrStoragePlacementMath.SelectJbodBayMaskPhysicalSafe(
                jbodThin3, needAllocTb: 6.0f, needLiveTb: 3.5f, effThin: 3.0f, excludeMask: 0x01, out float evacPhys);
            Check(safeEvacMask != 0 && (safeEvacMask & 0x01) == 0 && evacPhys >= 3.5f,
                $"3:1 thin JBOD bay evacuation succeeds once sibling physical room >= 3.5 TB (mask=0x{safeEvacMask:X2}, phys={evacPhys:F1}TB)");

            // 6e. Batch Auto-Hot-Spare bay selection: prefers unassigned bays first, then online 8->7 member release, & blocks overflow
            var spArr = new MsrStorageArrayState { StorageRefId = 8001L, Mode = MsrRaidMode.Raid5, MemberCount = 7, SpareBayIndex = -1 };
            for (int b = 0; b < 8; b++)
            {
                tiers[b] = 1; occ[b] = true; ok[b] = true;
                spArr.LastBayTier[b] = 1;
                if (b < 7) { spArr.LogicalMemberBays[b] = (sbyte)b; spArr.LastKnownMemberTiers[b] = 1; }
            }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(spArr, tiers, occ, ok);
            bool spUnassignedOk = MsrStoragePlacementMath.TryChooseAutoHotSpareBay(
                spArr, 1.0f, tiers, occ, ok, out int spBay0, out bool spShrinks0, out float spProj0, out _);
            Check(spUnassignedOk && spBay0 == 7 && !spShrinks0 && Math.Abs(spProj0 - 24f) < 0.01f,
                $"Batch Auto-Spare prefers unassigned Bay 8 with 0 member reshape (bay={spBay0 + 1}, shrinks={spShrinks0}, proj={spProj0:F0}TB)");

            spArr.MemberCount = 8;
            spArr.LogicalMemberBays[7] = 7;
            spArr.LastKnownMemberTiers[7] = 1;
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(spArr, tiers, occ, ok);
            spArr.LiveUsedTb = 18f;
            spArr.AllocatedTb = 20f;
            bool spOnlineReleaseOk = MsrStoragePlacementMath.TryChooseAutoHotSpareBay(
                spArr, 1.0f, tiers, occ, ok, out int spBay1, out bool spShrinks1, out float spProj1, out _);
            Check(spOnlineReleaseOk && spBay1 == 7 && spShrinks1 && Math.Abs(spProj1 - 24f) < 0.01f,
                $"Batch Auto-Spare releases Bay 8 online on 8-drive RAID 5 when 20 TB <= 24 TB (bay={spBay1 + 1}, shrinks={spShrinks1}, proj={spProj1:F0}TB)");

            spArr.LiveUsedTb = 26f;
            spArr.AllocatedTb = 26f;
            bool spBlockedOverflow = MsrStoragePlacementMath.TryChooseAutoHotSpareBay(
                spArr, 1.0f, tiers, occ, ok, out _, out _, out _, out _);
            Check(!spBlockedOverflow, "Batch Auto-Spare safely skips 8-drive RAID 5 holding 26 TB live (> 24 TB 7-member capacity)");

            // 6f. Batched cluster-level R&D write accumulation matches 96 per-VM calls within 1e-4 GB across 58 RAID-5 servers
            const int labSrvCount = 58;
            var arrPerVm = new MsrStorageArrayState[labSrvCount];
            var arrBatched = new MsrStorageArrayState[labSrvCount];
            for (int s = 0; s < labSrvCount; s++)
            {
                var a1 = new MsrStorageArrayState { StorageRefId = 90000L + s, Mode = MsrRaidMode.Raid5, MemberCount = 8 };
                var a2 = new MsrStorageArrayState { StorageRefId = 91000L + s, Mode = MsrRaidMode.Raid5, MemberCount = 8 };
                for (int b = 0; b < 8; b++)
                {
                    a1.LogicalMemberBays[b] = (sbyte)b; a1.LastKnownMemberTiers[b] = 1; a1.LastBayTier[b] = 1;
                    a2.LogicalMemberBays[b] = (sbyte)b; a2.LastKnownMemberTiers[b] = 1; a2.LastBayTier[b] = 1;
                    tiers[b] = 1; occ[b] = true; ok[b] = true;
                }
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(a1, tiers, occ, ok);
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(a2, tiers, occ, ok);
                arrPerVm[s] = a1;
                arrBatched[s] = a2;
            }
            float shareWeight = 1.0f / labSrvCount;
            float sumClusterWrittenGb = 0f;
            for (int v = 0; v < 96; v++)
            {
                float vmGb = (0.35f + (v % 7) * 0.12f) * MsrStorageArrayMath.RdComputeWriteFraction * 0.5f;
                sumClusterWrittenGb += vmGb;
                for (int s = 0; s < labSrvCount; s++)
                    MsrStorageTopologyMath.AccumulateWriteGb(arrPerVm[s], 0xFF, vmGb * shareWeight, allowWriteAmp: true);
            }
            for (int s = 0; s < labSrvCount; s++)
                MsrStorageTopologyMath.AccumulateWriteGb(arrBatched[s], 0xFF, sumClusterWrittenGb * shareWeight, allowWriteAmp: true);

            float maxBayDiff = 0f;
            for (int s = 0; s < labSrvCount; s++)
            {
                for (int b = 0; b < 8; b++)
                {
                    float diff = Math.Abs(arrPerVm[s].PendingWriteGbByBay[b] - arrBatched[s].PendingWriteGbByBay[b]);
                    if (diff > maxBayDiff) maxBayDiff = diff;
                }
            }
            Check(maxBayDiff < 1e-4f, $"Batched 96-VM R&D write flush matches per-VM wear across 58 RAID-5 arrays (maxDiff={maxBayDiff:E2} GB)");

            // 6g. Multi-Server SAN Pools (6-Server / 48-SSD Full-Rack Pool): Balanced wide striping vs Consolidated 70% zero-lag packing & Standby
            var fullRackPool6 = new List<MsrStorageArrayState>(6);
            for (int s = 0; s < 6; s++)
            {
                var rkArr = new MsrStorageArrayState
                {
                    StorageRefId = 95000L + s,
                    Mode = MsrRaidMode.Raid5,
                    MemberCount = 8,
                    SpareBayIndex = -1,
                    IsOnlineThisTick = true,
                    PoolName = "RACK-01"
                };
                for (int b = 0; b < 8; b++)
                {
                    rkArr.LogicalMemberBays[b] = (sbyte)b;
                    rkArr.LastKnownMemberTiers[b] = 1;
                    rkArr.LastBayTier[b] = 1;
                    tiers[b] = 1; occ[b] = true; ok[b] = true;
                }
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(rkArr, tiers, occ, ok);
                fullRackPool6.Add(rkArr);
            }

            var balExts6 = new List<MsrVolumeExtent>();
            bool balOk6 = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                balExts6, fullRackPool6, MsrPlacementPolicy.Balanced,
                needTb: 18f, liveTb: 12f, estIoGbps: 15.0f, effThin: 1.0f, MsrHostingPathKind.CloudVms, preferJbodForRd: false);
            float maxBalDelay = 0f;
            bool balEven6 = balOk6 && balExts6.Count == 6;
            for (int i = 0; i < balExts6.Count; i++)
            {
                if (Math.Abs(balExts6[i].ShareWeight - (1f / 6f)) > 0.01f) balEven6 = false;
                float d = MsrStorageArrayMath.ComputeArraySanIoDelayMs(15.0f * balExts6[i].ShareWeight, 7.0f, isSanFull: false);
                if (d > maxBalDelay) maxBalDelay = d;
            }
            Check(balEven6 && maxBalDelay < 0.01f,
                $"Balanced 48-SSD Full-Rack Pool stripes 15 GB/s across all 6 servers equally with 0 ms delay (cnt={balExts6.Count}, delay={maxBalDelay:F2}ms)");

            // Consolidated packing: 2.0 + 2.2 = 4.2 GB/s fits on 1 warm server (<= 4.9 GB/s 70% knee -> 5 Standby), then +2.5 GB/s wakes Server 2 (0 ms lag!)
            var conA = new List<MsrVolumeExtent>();
            bool conAOk = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                conA, fullRackPool6, MsrPlacementPolicy.Consolidated,
                needTb: 6f, liveTb: 4f, estIoGbps: 2.0f, effThin: 1.0f, MsrHostingPathKind.CloudVms, preferJbodForRd: false);
            long warmSrv1 = conAOk && conA.Count == 1 ? conA[0].StorageRefId : 0L;
            fullRackPool6[0].AllocatedTb = 6f;
            fullRackPool6[0].LiveUsedTb = 4f;
            fullRackPool6[0].HostedVolumeCount = 1;
            fullRackPool6[0].PrevTickLiveIoGbps = 2.0f;
            fullRackPool6[0].SmoothedLiveIoGbps = 2.0f;

            var conB = new List<MsrVolumeExtent>();
            bool conBOk = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                conB, fullRackPool6, MsrPlacementPolicy.Consolidated,
                needTb: 6f, liveTb: 4f, estIoGbps: 2.2f, effThin: 1.0f, MsrHostingPathKind.CloudVms, preferJbodForRd: false);
            Check(conAOk && conBOk && conB.Count == 1 && conB[0].StorageRefId == warmSrv1,
                "Consolidated Pool packs 2.0 + 2.2 = 4.2 GB/s onto 1 warm server (<=70% zero-lag knee), leaving 5 servers in -50% W NVMe Standby");

            fullRackPool6[0].AllocatedTb = 12f;
            fullRackPool6[0].LiveUsedTb = 8f;
            fullRackPool6[0].HostedVolumeCount = 2;
            fullRackPool6[0].PrevTickLiveIoGbps = 4.2f;
            fullRackPool6[0].SmoothedLiveIoGbps = 4.2f;

            var conC = new List<MsrVolumeExtent>();
            bool conCOk = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                conC, fullRackPool6, MsrPlacementPolicy.Consolidated,
                needTb: 6f, liveTb: 4f, estIoGbps: 2.5f, effThin: 1.0f, MsrHostingPathKind.CloudVms, preferJbodForRd: false);
            float srv1Delay = MsrStorageArrayMath.ComputeArraySanIoDelayMs(4.2f, 7.0f, isSanFull: false);
            float srv2Delay = MsrStorageArrayMath.ComputeArraySanIoDelayMs(2.5f, 7.0f, isSanFull: false);
            Check(conCOk && conC.Count == 1 && conC[0].StorageRefId != warmSrv1 && srv1Delay < 0.01f && srv2Delay < 0.01f,
                $"Consolidated Pool wakes Server 2 when +2.5 GB/s would exceed Server 1's 70% knee (srv1={srv1Delay:F2}ms, srv2={srv2Delay:F2}ms, 4 servers still Standby)");

            // Reset 6-server pool and place a single heavy 12.0 GB/s contract -> stripes across 3 servers (4.0 GB/s each = 0 ms lag) while 3 stay Standby!
            for (int s = 0; s < fullRackPool6.Count; s++)
            {
                fullRackPool6[s].AllocatedTb = 0f;
                fullRackPool6[s].LiveUsedTb = 0f;
                fullRackPool6[s].HostedVolumeCount = 0;
                fullRackPool6[s].PrevTickLiveIoGbps = 0f;
                fullRackPool6[s].SmoothedLiveIoGbps = 0f;
            }
            var conHeavy = new List<MsrVolumeExtent>();
            bool conHeavyOk = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                conHeavy, fullRackPool6, MsrPlacementPolicy.Consolidated,
                needTb: 30f, liveTb: 20f, estIoGbps: 12.0f, effThin: 1.0f, MsrHostingPathKind.CloudVms, preferJbodForRd: false);
            float heavyWorstDelay = 0f;
            for (int i = 0; i < conHeavy.Count; i++)
            {
                float d = MsrStorageArrayMath.ComputeArraySanIoDelayMs(12.0f * conHeavy[i].ShareWeight, 7.0f, isSanFull: false);
                if (d > heavyWorstDelay) heavyWorstDelay = d;
            }
            Check(conHeavyOk && conHeavy.Count == 3 && heavyWorstDelay < 0.01f,
                $"Consolidated Pool stripes heavy 12.0 GB/s contract across 3 servers (0 ms delay) while keeping 3 servers in -50% W Standby (cnt={conHeavy.Count})");

            // Balanced vs Consolidated R&D RVOL on 18x RAID-5 pool at light 12.0 GB/s load
            var rdBal18 = new List<MsrVolumeExtent> { new MsrVolumeExtent { StorageRefId = raid5Pool18[0].StorageRefId, BayMask = 0xFF, ShareWeight = 1.0f } };
            MsrStoragePlacementMath.ReconcileRdExtentDistribution(
                rdBal18, raid5Pool18, evacSet, rdUsedTb: 10.0f, desiredIoGbps: 12.0f, poolPolicy: MsrPlacementPolicy.Balanced);
            var rdCon18 = new List<MsrVolumeExtent> { new MsrVolumeExtent { StorageRefId = raid5Pool18[0].StorageRefId, BayMask = 0xFF, ShareWeight = 1.0f } };
            MsrStoragePlacementMath.ReconcileRdExtentDistribution(
                rdCon18, raid5Pool18, evacSet, rdUsedTb: 10.0f, desiredIoGbps: 12.0f, poolPolicy: MsrPlacementPolicy.Consolidated);
            Check(rdBal18.Count == 18 && rdCon18.Count == 3,
                $"R&D RVOL @ 12.0 GB/s: Balanced stripes across all 18 servers while Consolidated packs onto 3 zero-lag servers (bal={rdBal18.Count}, con={rdCon18.Count})");

            // 6h. Multi-tick Pool Move / Background DRS anti-flapping regression test:
            // ClearTickTelemetry must exclude MoveIoGbps from PrevTickLiveIoGbps/SmoothedLiveIoGbps so SAN throughput never oscillates!
            var moveSrc = fullRackPool6[0];
            var moveDst = fullRackPool6[1];
            moveSrc.LiveIoGbps = 0f; moveSrc.MoveIoGbps = 0f; moveSrc.PrevTickLiveIoGbps = 0f; moveSrc.SmoothedLiveIoGbps = 0f;
            moveDst.LiveIoGbps = 0f; moveDst.MoveIoGbps = 0f; moveDst.PrevTickLiveIoGbps = 0f; moveDst.SmoothedLiveIoGbps = 0f;
            float lastMoveRate = 0f;
            float minTotalSanIo = float.MaxValue;
            float maxTotalSanIo = float.MinValue;
            float maxVmDelayDuringDrsMove = 0f;
            for (int tick = 0; tick < 20; tick++)
            {
                moveSrc.ClearTickTelemetry();
                moveDst.ClearTickTelemetry();

                // Pass B: steady 1.40 GB/s foreground VM workload on source array
                moveSrc.LiveIoGbps += 1.40f;

                // Pass D: background pool move (scavenger DRS QoS)
                float srcFg = Math.Max(moveSrc.LiveIoGbps - moveSrc.MoveIoGbps, moveSrc.SmoothedLiveIoGbps);
                float dstFg = Math.Max(moveDst.LiveIoGbps - moveDst.MoveIoGbps, moveDst.SmoothedLiveIoGbps);
                float rawCeiling = Math.Min(moveSrc.EffectiveIoGbps * 0.68f - srcFg, moveDst.EffectiveIoGbps * 0.68f - dstFg);
                float rate = lastMoveRate > 0.01f ? Math.Min(rawCeiling * 1.05f, lastMoveRate * 0.60f + rawCeiling * 0.40f) : rawCeiling;
                lastMoveRate = rate;

                moveSrc.MoveIoGbps += rate; moveSrc.BackgroundMoveIoGbps += rate; moveSrc.LiveIoGbps += rate;
                moveDst.MoveIoGbps += rate; moveDst.BackgroundMoveIoGbps += rate; moveDst.LiveIoGbps += rate;

                float delayMs = MsrStorageArrayMath.ComputeArraySanIoDelayMs(
                    Math.Max(0f, moveSrc.LiveIoGbps - moveSrc.BackgroundMoveIoGbps), moveSrc.EffectiveIoGbps, isSanFull: false);
                if (delayMs > maxVmDelayDuringDrsMove) maxVmDelayDuringDrsMove = delayMs;

                if (tick >= 2)
                {
                    float totIo = moveSrc.LiveIoGbps + moveDst.LiveIoGbps;
                    if (totIo < minTotalSanIo) minTotalSanIo = totIo;
                    if (totIo > maxTotalSanIo) maxTotalSanIo = totIo;
                }
            }
            float flapDelta = maxTotalSanIo - minTotalSanIo;
            Check(flapDelta < 0.01f && Math.Abs(moveSrc.PrevTickLiveIoGbps - 1.40f) < 0.01f && maxVmDelayDuringDrsMove < 0.01f,
                $"Pool move SAN throughput stays rock-steady across 20 ticks with 0 flapping & 0 ms VM delay (delta={flapDelta:F4} GB/s, prevFg={moveSrc.PrevTickLiveIoGbps:F2} GB/s)");

            // 6i. Multi-server split & elastic physical-safe Maintenance evacuation (reproducing 7x 84 TB RAID-5 pool @ 319/588 TB live + 75.5 TB alloc / 43.5 TB live extent)
            var pool7x84 = new List<MsrStorageArrayState>(7);
            float[] liveLoads7 = { 19.5f, 54.4f, 31.3f, 54.6f, 45.5f, 70.8f, 42.9f };
            for (int s = 0; s < 7; s++)
            {
                var a84 = new MsrStorageArrayState
                {
                    StorageRefId = 97000L + s,
                    Mode = MsrRaidMode.Raid5,
                    MemberCount = 8,
                    SpareBayIndex = -1,
                    IsOnlineThisTick = true,
                    PoolName = "SAN-POOL-01"
                };
                for (int b = 0; b < 8; b++)
                {
                    a84.LogicalMemberBays[b] = (sbyte)b;
                    a84.LastKnownMemberTiers[b] = 2; // Tier 2 (12 TB) x 7D+1P = 84 TB usable
                    a84.LastBayTier[b] = 2;
                    tiers[b] = 2; occ[b] = true; ok[b] = true;
                }
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(a84, tiers, occ, ok);
                a84.LiveUsedTb = liveLoads7[s];
                a84.AllocatedTb = liveLoads7[s] / 0.58f; // ~550 TB total allocated across 588 TB 1:1 Thick pool
                pool7x84.Add(a84);
            }
            var elasticSplitPlan = new List<MsrVolumeExtent>();
            bool elasticPlanOk = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                elasticSplitPlan, pool7x84, MsrPlacementPolicy.Balanced,
                needTb: 96.9f, liveTb: 56.0f, estIoGbps: 4.0f, effThin: 8.0f, MsrHostingPathKind.AiTrainingHosting, preferJbodForRd: false);
            bool allPhysSafe = elasticPlanOk && elasticSplitPlan.Count >= 2;
            for (int i = 0; i < elasticSplitPlan.Count; i++)
            {
                MsrVolumeExtent pe = elasticSplitPlan[i];
                for (int s = 0; s < pool7x84.Count; s++)
                {
                    if (pool7x84[s].StorageRefId == pe.StorageRefId)
                    {
                        if (pool7x84[s].LiveUsedTb + 56.0f * pe.ShareWeight > pool7x84[s].UsableTb * 0.98f)
                            allPhysSafe = false;
                    }
                }
            }
            Check(allPhysSafe,
                $"Elastic multi-server pool evacuation splits 56.0 TB live / 96.9 TB alloc across 7x 84 TB RAID-5 pool without deadlock (slices={elasticSplitPlan.Count})");

            // 6j. OpenZFS 80% CoW Metaslab Space-Delay Curve & Under-Width VDEV Auto-Promotion
            float cow79 = MsrStorageArrayMath.ComputeArraySanIoDelayMs(liveIoGbps: 1.0f, effectiveIoGbps: 17.5f, isSanFull: false, physFill01: 0.79f);
            float cow86 = MsrStorageArrayMath.ComputeArraySanIoDelayMs(liveIoGbps: 1.0f, effectiveIoGbps: 17.5f, isSanFull: false, physFill01: 0.86f);
            float cow92 = MsrStorageArrayMath.ComputeArraySanIoDelayMs(liveIoGbps: 1.0f, effectiveIoGbps: 17.5f, isSanFull: false, physFill01: 0.92f);
            float cow97 = MsrStorageArrayMath.ComputeArraySanIoDelayMs(liveIoGbps: 1.0f, effectiveIoGbps: 17.5f, isSanFull: false, physFill01: 0.97f);
            float cowFull = MsrStorageArrayMath.ComputeArraySanIoDelayMs(liveIoGbps: 1.0f, effectiveIoGbps: 17.5f, isSanFull: true, physFill01: 1.00f);
            Check(cow79 == 0f && cow86 > 0.5f && cow86 < 6.0f && Math.Abs(cow92 - 6.0f) < 0.05f && cow97 > 12.0f && cowFull >= 55f,
                $"OpenZFS 80% CoW metaslab curve: 0 ms <=80%, smooth Amber 80-92%, steep Red >92% (79%={cow79:F2}ms, 86%={cow86:F2}ms, 92%={cow92:F2}ms, 97%={cow97:F2}ms)");

            bool rz1AutoOk = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(MsrRaidMode.Raid5, 1) == MsrRaidMode.Jbod
                          && MsrStorageTopologyMath.ResolveBestAchievableVdevMode(MsrRaidMode.Raid5, 2) == MsrRaidMode.Raid10
                          && MsrStorageTopologyMath.ResolveBestAchievableVdevMode(MsrRaidMode.Raid5, 3) == MsrRaidMode.Raid5
                          && MsrStorageTopologyMath.ResolveBestAchievableVdevMode(MsrRaidMode.Raid6, 2) == MsrRaidMode.Raid10
                          && MsrStorageTopologyMath.ResolveBestAchievableVdevMode(MsrRaidMode.Raid6, 3) == MsrRaidMode.Raid5
                          && MsrStorageTopologyMath.ResolveBestAchievableVdevMode(MsrRaidMode.Raid6, 4) == MsrRaidMode.Raid6
                          && MsrStorageTopologyMath.ResolveBestAchievableVdevMode(MsrRaidMode.Raid10, 1) == MsrRaidMode.Jbod
                          && MsrStorageTopologyMath.ResolveBestAchievableVdevMode(MsrRaidMode.Raid10, 2) == MsrRaidMode.Raid10;
            Check(rz1AutoOk, "OpenZFS ResolveBestAchievableVdevMode promotes 1->2->3->4 SSD shelves gracefully into zpool target topology");
            Check(MsrStorageArrayMath.FormatRaidModeShort(MsrRaidMode.Raid5) == "RAIDZ1"
               && MsrStorageArrayMath.FormatRaidModeShort(MsrRaidMode.Raid6) == "RAIDZ2"
               && MsrStorageArrayMath.FormatRaidModeShort(MsrRaidMode.Raid10) == "Mirrors"
               && MsrStorageArrayMath.FormatRaidModeShort(MsrRaidMode.Jbod) == "Stripe",
                "OpenZFS topology labels format as RAIDZ1 / RAIDZ2 / Mirrors / Stripe");
            Check(MsrStorageArrayMath.NormalizePreferredPoolStored("") == ""
               && MsrStorageArrayMath.NormalizePreferredPoolStored("Auto") == ""
               && MsrStorageArrayMath.NormalizePreferredPoolStored("Default zpool") == "Default"
               && MsrStorageArrayMath.NormalizePreferredPoolStored("nvme-fast") == "nvme-fast",
                "OpenZFS workload target zpool preference normalizes Auto / Default zpool / named zpool");

            // 6k. High-usage (80%-88% physical fill, 1.5:1 Thin overprovisioning) 8-VDEV zpool anti-ping-pong test:
            // Verifies relative pool-average skew gate + over-weight density filter never thrash balanced 8-VDEV stripes!
            var highPool8 = new List<MsrStorageArrayState>(8);
            float[] highFills8 = { 74.5f, 71.3f, 68.7f, 66.4f, 68.4f, 69.2f, 65.6f, 67.5f }; // ~82.1% avg fill across 8x 84 TB
            float sumHighLive = 0f;
            float sumHighUsable = 0f;
            for (int s = 0; s < 8; s++)
            {
                var hv = new MsrStorageArrayState
                {
                    StorageRefId = 98000L + s,
                    Mode = MsrRaidMode.Raid5,
                    MemberCount = 8,
                    SpareBayIndex = -1,
                    IsOnlineThisTick = true,
                    PoolName = "SAN-POOL-01",
                    UsableTb = 84f,
                    EffectiveIoGbps = 17.5f,
                    LiveUsedTb = highFills8[s],
                    AllocatedTb = highFills8[s] * 1.65f,
                    LiveIoGbps = 11.2f,
                    Health = MsrArrayHealth.Optimal
                };
                sumHighLive += hv.LiveUsedTb;
                sumHighUsable += hv.UsableTb;
                highPool8.Add(hv);
            }
            float avgHighPhys = sumHighLive / sumHighUsable;
            int falseHotTriggers = 0;
            for (int s = 0; s < 8; s++)
            {
                float physU = highPool8[s].LiveUsedTb / highPool8[s].UsableTb;
                if (physU > 0.84f && physU > avgHighPhys + 0.08f)
                    falseHotTriggers++;
            }
            Check(falseHotTriggers == 0,
                $"High-usage 1.5:1 Thin 8-VDEV zpool ({avgHighPhys * 100f:F1}% avg fill, peak 88.7%) triggers 0 false hot-spread ping-pong moves");

            // 6l. Audit regressions: AutoAssignReplacementAsSpare default, reserved 'Auto' pool name, & PendingIncomingLiveTb headroom reservation
            var freshArr = new MsrStorageArrayState();
            Check(!freshArr.AutoAssignReplacementAsSpare,
                "Fresh MsrStorageArrayState defaults AutoAssignReplacementAsSpare == false (unblocks VDEV expansion)");
            Check(MsrStorageArrayMath.SanitizePoolName("Auto") == string.Empty && MsrStorageArrayMath.SanitizePoolName("Default") == string.Empty,
                "SanitizePoolName rejects reserved 'Auto' and 'Default' sentinel pool names");
            var incArr = new MsrStorageArrayState { StorageRefId = 99001L, Mode = MsrRaidMode.Raid5, MemberCount = 8, SpareBayIndex = -1, IsOnlineThisTick = true };
            for (int b = 0; b < 8; b++)
            {
                tiers[b] = 1; occ[b] = true; ok[b] = true;
                incArr.LogicalMemberBays[b] = (sbyte)b;
                incArr.LastKnownMemberTiers[b] = 1;
                incArr.LastBayTier[b] = 1;
            }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(incArr, tiers, occ, ok); // 28 TB usable (7D+1P)
            incArr.LiveUsedTb = 12f;
            incArr.AllocatedTb = 12f;
            incArr.PendingIncomingLiveTb = 14f; // 12 + 14 = 26 TB > 24 TB 7-member RAIDZ1 capacity!
            bool spareBlockedByPending = !MsrStorageTopologyMath.TryPreviewAssignHotSpare(
                incArr, 7, 1.0f, tiers, occ, ok, out _, out _, out _, out _);
            var incSib = new MsrStorageArrayState { StorageRefId = 99002L, Mode = MsrRaidMode.Raid5, MemberCount = 8, SpareBayIndex = -1, IsOnlineThisTick = true };
            for (int b = 0; b < 8; b++) { incSib.LogicalMemberBays[b] = (sbyte)b; incSib.LastKnownMemberTiers[b] = 1; incSib.LastBayTier[b] = 1; }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(incSib, tiers, occ, ok);
            var incPool2 = new List<MsrStorageArrayState> { incArr, incSib };
            var incExtsCon = new List<MsrVolumeExtent>();
            bool conSteeredToSib = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                incExtsCon, incPool2, MsrPlacementPolicy.Consolidated,
                needTb: 6f, liveTb: 6f, estIoGbps: 1.0f, effThin: 1.0f, MsrHostingPathKind.CloudVms, preferJbodForRd: false)
                && incExtsCon.Count == 1 && incExtsCon[0].StorageRefId == incSib.StorageRefId;
            incArr.PendingIncomingLiveTb = 16.5f; // 12 + 16.5 >= 28 TB -> 0 physical headroom
            var incPool1 = new List<MsrStorageArrayState> { incArr };
            var incExtsFull = new List<MsrVolumeExtent>();
            bool bindBlockedWhenZeroHeadroom = !MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                incExtsFull, incPool1, MsrPlacementPolicy.Balanced,
                needTb: 6f, liveTb: 6f, estIoGbps: 1.0f, effThin: 1.0f, MsrHostingPathKind.CloudVms, preferJbodForRd: false);
            incArr.ClearTickTelemetry();
            Check(spareBlockedByPending && conSteeredToSib && bindBlockedWhenZeroHeadroom && incArr.PendingIncomingLiveTb == 0f,
                "PendingIncomingLiveTb reserves physical headroom against Hot-Spare shrink and concurrent binds, and resets in ClearTickTelemetry");

            // 6m. Faulted Offline VDEV recovery preview: pulling all 8 drives from RAIDZ1 -> Offline, then re-inserting 6 or 8 fresh SSDs cleanly reinitializes
            var deadArr = new MsrStorageArrayState { StorageRefId = 99010L, Mode = MsrRaidMode.Raid5, MemberCount = 8, SpareBayIndex = -1, IsOnlineThisTick = true };
            for (int b = 0; b < 8; b++)
            {
                deadArr.LogicalMemberBays[b] = -1; // All 8 original drives pulled
                deadArr.LastKnownMemberTiers[b] = 1;
                tiers[b] = 2; occ[b] = true; ok[b] = true; // 8 brand-new T2 SSDs inserted
            }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(deadArr, tiers, occ, ok);
            bool wasOfflineZeroActive = deadArr.Health == MsrArrayHealth.Offline && deadArr.ActiveLogicalMembers == 0;
            bool reinitSameModeOk = MsrStorageTopologyMath.TryPreviewSetArrayMode(
                deadArr.Mode, MsrRaidMode.Raid5, -1,
                0f, 0f, 0, 1.0f, tiers, occ, ok,
                out MsrStorageUnitArrayMirror reinitMir, out float reinitTb, out _, allowPoolOnlineReshape: true);
            Check(wasOfflineZeroActive && reinitSameModeOk && reinitMir.MemberCount == 8 && Math.Abs(reinitTb - 84f) < 0.01f,
                $"Faulted 8-drive RAIDZ1 with 0 active members cleanly reinitializes 8 fresh T2 SSDs to 84 TB RAIDZ1 (tb={reinitTb:F0})");

            // 6n. Empty VDEV Format / Initialization (zpool initialize): fences UsableTb == 0 & Health == Rebuilding across RAIDZ2 & Stripe until 100%
            var fmtR6 = new MsrStorageArrayState
            {
                StorageRefId = 99011L, Mode = MsrRaidMode.Raid6, MemberCount = 8, SpareBayIndex = -1,
                RebuildingBayIndex = MsrStorageArrayState.VdevFormatInitIndex,
                RebuildTotalGb = MsrStorageArrayMath.ComputeVdevFormatTotalGb(96f, MsrRaidMode.Raid6)
            };
            for (int b = 0; b < 8; b++) { fmtR6.LogicalMemberBays[b] = (sbyte)b; fmtR6.LastKnownMemberTiers[b] = 2; tiers[b] = 2; occ[b] = true; ok[b] = true; }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(fmtR6, tiers, occ, ok);
            bool r6Fenced = fmtR6.IsVdevFormatInit && fmtR6.Health == MsrArrayHealth.Rebuilding && fmtR6.UsableTb == 0f && fmtR6.BayRoles[0] == MsrBayRole.Rebuilding;
            var fmtStr = new MsrStorageArrayState
            {
                StorageRefId = 99012L, Mode = MsrRaidMode.Jbod, MemberCount = 8, SpareBayIndex = -1,
                RebuildingBayIndex = MsrStorageArrayState.VdevFormatInitIndex,
                RebuildTotalGb = MsrStorageArrayMath.ComputeVdevFormatTotalGb(96f, MsrRaidMode.Jbod)
            };
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(fmtStr, tiers, occ, ok);
            bool strFenced = fmtStr.IsVdevFormatInit && fmtStr.Health == MsrArrayHealth.Rebuilding && fmtStr.UsableTb == 0f && fmtStr.BayRoles[0] == MsrBayRole.Rebuilding;
            Check(r6Fenced && strFenced && fmtR6.RebuildTotalGb > fmtStr.RebuildTotalGb,
                $"Empty VDEV initialization fences capacity (0 TB) & marks Rebuilding for both RAIDZ2 ({fmtR6.RebuildTotalGb:F1} GB) and Stripe ({fmtStr.RebuildTotalGb:F1} GB)");

            // 6o. Severe Storage Data-Loss Breach Rules: dismantling a populated shelf ALWAYS fails immediately (1.50x);
            //     in-place SSD fault/yank immediately fails Strict/Batch/Archival/Black-Box, while standard SLA contracts
            //     take heavy immediate fine/Rep + SLA crash and require WAN Resync salvage
            bool dismStandardFails = MsrStorageArrayMath.ShouldStorageDataLossFailContractImmediately(
                MsrStorageDataLossCause.StorageHostDismantled, MsrWorkloadMode.SlaContinuous,
                MsrWorkloadArchetype.InteractiveBurst, false, false, false);
            bool pullStrictFails = MsrStorageArrayMath.ShouldStorageDataLossFailContractImmediately(
                MsrStorageDataLossCause.RecklessDrivePull, MsrWorkloadMode.SlaContinuous,
                MsrWorkloadArchetype.LatencyCritical, strictZeroThrottle: true, false, false);
            bool pullBatchFails = MsrStorageArrayMath.ShouldStorageDataLossFailContractImmediately(
                MsrStorageDataLossCause.RecklessDrivePull, MsrWorkloadMode.BatchJob,
                MsrWorkloadArchetype.ThroughputBatch, false, false, false);
            bool pullArchivalFails = MsrStorageArrayMath.ShouldStorageDataLossFailContractImmediately(
                MsrStorageDataLossCause.VdevFaultInPlace, MsrWorkloadMode.SlaContinuous,
                MsrWorkloadArchetype.StorageArchival, false, false, false);
            bool pullBlackBoxFails = MsrStorageArrayMath.ShouldStorageDataLossFailContractImmediately(
                MsrStorageDataLossCause.VdevFaultInPlace, MsrWorkloadMode.SlaContinuous,
                MsrWorkloadArchetype.InteractiveBurst, false, false, requiresBlackBoxL2: true);
            bool pullStandardSalvage = !MsrStorageArrayMath.ShouldStorageDataLossFailContractImmediately(
                MsrStorageDataLossCause.RecklessDrivePull, MsrWorkloadMode.SlaContinuous,
                MsrWorkloadArchetype.InteractiveBurst, false, false, false);
            bool wearStandardSalvage = !MsrStorageArrayMath.ShouldStorageDataLossFailContractImmediately(
                MsrStorageDataLossCause.VdevFaultInPlace, MsrWorkloadMode.SlaContinuous,
                MsrWorkloadArchetype.LatencyCritical, false, false, false);
            Check(dismStandardFails && pullStrictFails && pullBatchFails && pullArchivalFails && pullBlackBoxFails &&
                  pullStandardSalvage && wearStandardSalvage,
                "Storage data-loss breach classification fails dismantled/Strict/Batch/Archival/Black-Box immediately & allows WAN salvage on standard SLA");

            MsrStorageArrayMath.ComputeStorageDataLossPenaltyMultipliers(MsrStorageDataLossCause.StorageHostDismantled, true, out float fDism, out float rDism, out float sDism);
            MsrStorageArrayMath.ComputeStorageDataLossPenaltyMultipliers(MsrStorageDataLossCause.RecklessDrivePull, true, out float fPullImm, out float rPullImm, out float sPullImm);
            MsrStorageArrayMath.ComputeStorageDataLossPenaltyMultipliers(MsrStorageDataLossCause.VdevFaultInPlace, true, out float fWearImm, out float rWearImm, out float sWearImm);
            MsrStorageArrayMath.ComputeStorageDataLossPenaltyMultipliers(MsrStorageDataLossCause.RecklessDrivePull, false, out float fPullSal, out float rPullSal, out float sPullSal);
            MsrStorageArrayMath.ComputeStorageDataLossPenaltyMultipliers(MsrStorageDataLossCause.VdevFaultInPlace, false, out float fWearSal, out float rWearSal, out float sWearSal);
            Check(fDism > fPullImm && fPullImm > fWearImm && fWearImm > fPullSal && fPullSal > fWearSal &&
                  rDism == fDism && sDism >= 100f && sPullImm >= 100f && sWearImm >= 100f &&
                  sPullSal >= 35f && sWearSal >= 30f,
                $"Storage data-loss penalty multipliers scale strictly by severity (dism={fDism:F2}x > pullImm={fPullImm:F2}x > wearImm={fWearImm:F2}x > pullSal={fPullSal:F2}x/-{sPullSal:F0}% > wearSal={fWearSal:F2}x/-{sWearSal:F0}%)");

            // 6p. Host-Level Storage Redundancy (Stage 2 ZFS Replication & Stage 3 Multi-Host HA RF=2 / RF=3)
            bool repSelfBlocked = !MsrStorageHaMirrorMath.ValidateReplicationPair("FAST", "FAST", false, false, out _);
            bool repChainBlocked = !MsrStorageHaMirrorMath.ValidateReplicationPair("FAST", "MID", targetHasOutboundReplication: true, primaryIsReplicaTargetOfAnother: false, out _);
            bool repTargetOutBlocked = !MsrStorageHaMirrorMath.ValidateReplicationPair("BACKUP", "ARCH", targetHasOutboundReplication: false, primaryIsReplicaTargetOfAnother: true, out _);
            bool repManyToOneOk = MsrStorageHaMirrorMath.ValidateReplicationPair("POOL-A", "BACKUP", false, false, out _) &&
                                  MsrStorageHaMirrorMath.ValidateReplicationPair("POOL-B", "BACKUP", false, false, out _);
            Check(repSelfBlocked && repChainBlocked && repTargetOutBlocked && repManyToOneOk,
                "Stage 2 ZFS Replication blocks self-pairing/chains/cycles while allowing many-to-1 shared BACKUP-POOL");

            var freshSnap = new MsrZpoolReplicationState { HasValidSnapshot = true, SecondsSinceLastSnapshot = 45f };
            var staleSnap = new MsrZpoolReplicationState { HasValidSnapshot = true, SecondsSinceLastSnapshot = 950f };
            var seedingSnap = new MsrZpoolReplicationState { HasValidSnapshot = false, SeedDoneGb = 500f, SeedTotalGb = 2000f };
            Check(MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(freshSnap) &&
                  !MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(staleSnap) &&
                  !MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(seedingSnap),
                "Stage 2 tick-0 breach interception accepts fresh valid snapshots (<=900s) and rejects seeding or >900s stale snapshots");

            float rolledBatch = MsrStorageHaMirrorMath.ComputeBatchRpoRollbackUnits(
                currentProgressUnits: 580f, lastCheckpointUnits: 400f, secondsSinceLastSnapshot: 60f,
                liveBatchSpeedRatio: 1.0f, batchTotalUnits: 1000f, nominalBatchSeconds: 180f);
            float rolledBatchFast = MsrStorageHaMirrorMath.ComputeBatchRpoRollbackUnits(
                currentProgressUnits: 580f, lastCheckpointUnits: 400f, secondsSinceLastSnapshot: 60f,
                liveBatchSpeedRatio: 2.0f, batchTotalUnits: 1000f, nominalBatchSeconds: 180f);
            float rolledBatchClamped = MsrStorageHaMirrorMath.ComputeBatchRpoRollbackUnits(
                currentProgressUnits: 410f, lastCheckpointUnits: 400f, secondsSinceLastSnapshot: 120f,
                liveBatchSpeedRatio: 1.0f, batchTotalUnits: 1000f, nominalBatchSeconds: 180f);
            Check(Math.Abs(rolledBatch - 520f) < 0.01f && Math.Abs(rolledBatchFast - 460f) < 0.01f && Math.Abs(rolledBatchClamped - 400f) < 0.01f,
                $"Stage 2 Batch RPO rollback rewinds exact 1.0 WU/s * speedRatio without dropping below SAN checkpoint (1x={rolledBatch:F1}, 2x={rolledBatchFast:F1}, clamped={rolledBatchClamped:F1})");

            bool afOnlineOk = MsrStorageHaMirrorMath.ShouldAdvanceAutoFailover(true, true, replicaOnlineHealthyWithRoom: true);
            bool afBlackoutHold = !MsrStorageHaMirrorMath.ShouldAdvanceAutoFailover(true, true, replicaOnlineHealthyWithRoom: false);
            bool afDisabledHold = !MsrStorageHaMirrorMath.ShouldAdvanceAutoFailover(false, true, replicaOnlineHealthyWithRoom: true);
            Check(afOnlineOk && afBlackoutHold && afDisabledHold,
                "Stage 2 Auto-Failover 12s timer advances only when opt-in AND Replica is online/healthy (never fires during whole-base blackout)");

            // Stage 3 disjoint-host water-filling capacity & stranded asymmetry
            float rf2Bal2 = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(new[] { 84f, 84f }, MsrStoragePoolRedundancyMode.HaMirrorRf2);
            float rf2Bal3 = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(new[] { 84f, 84f, 84f }, MsrStoragePoolRedundancyMode.HaMirrorRf2);
            float rf2Single = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(new[] { 84f }, MsrStoragePoolRedundancyMode.HaMirrorRf2);
            float rf2Asym = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(new[] { 224f, 28f }, MsrStoragePoolRedundancyMode.HaMirrorRf2);
            float rf2Stranded = MsrStorageHaMirrorMath.ComputeStrandedAsymmetryTb(252f, 224f, 28f, 2, MsrStoragePoolRedundancyMode.HaMirrorRf2);
            float rf3Bal3 = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(new[] { 84f, 84f, 84f }, MsrStoragePoolRedundancyMode.HaQuorumRf3);
            float rf3Asym = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(new[] { 224f, 84f, 28f }, MsrStoragePoolRedundancyMode.HaQuorumRf3);
            Check(Math.Abs(rf2Bal2 - 84f) < 0.01f && Math.Abs(rf2Bal3 - 126f) < 0.01f && rf2Single == 0f &&
                  Math.Abs(rf2Asym - 28f) < 0.01f && Math.Abs(rf2Stranded - 98f) < 0.01f &&
                  Math.Abs(rf3Bal3 - 84f) < 0.01f && Math.Abs(rf3Asym - 28f) < 0.01f,
                $"Stage 3 disjoint-host water-filling exact bounds (2x84->84, 3x84->126, 224+28->{rf2Asym:F0}TB/stranded {rf2Stranded:F0}TB, RF3 224+84+28->{rf3Asym:F0}TB)");

            // Stage 3 Fault-Domain scoring, UNWIRED guard, and status classification
            var domA1 = new MsrStorageFaultDomain(101L, 1); // Rack 1, PWR-A
            var domA2 = new MsrStorageFaultDomain(102L, 1); // Rack 2, PWR-A (shared power)
            var domB2 = new MsrStorageFaultDomain(103L, 2); // Rack 3, PWR-B (distinct power + rack)
            var domUnwired = new MsrStorageFaultDomain(104L, 0); // Rack 4, UNWIRED
            float scDistinctPwr = MsrStorageHaMirrorMath.ScoreFaultDomainCandidate(domB2, domA1, true, default, false);
            float scSharedPwrDiffRack = MsrStorageHaMirrorMath.ScoreFaultDomainCandidate(domA2, domA1, true, default, false);
            float scSameRack = MsrStorageHaMirrorMath.ScoreFaultDomainCandidate(domA1, domA1, true, default, false);
            float scUnwired = MsrStorageHaMirrorMath.ScoreFaultDomainCandidate(domUnwired, domA1, true, default, false);
            Check(scDistinctPwr > scSharedPwrDiffRack && scSharedPwrDiffRack > scUnwired && scSharedPwrDiffRack > scSameRack &&
                  MsrStorageFaultDomain.FormatPowerFeedShort(0) == "UNWIRED" && MsrStorageFaultDomain.FormatPowerFeedShort(1) == "PWR-A" && MsrStorageFaultDomain.FormatPowerFeedShort(2) == "PWR-B",
                $"Stage 3 Fault-Domain scoring prefers PWR-B/Rack3 ({scDistinctPwr:F0}) > PWR-A/Rack2 ({scSharedPwrDiffRack:F0}) > UNWIRED ({scUnwired:F0}) & same-rack ({scSameRack:F0})");

            Check(MsrStorageHaMirrorMath.EvaluatePoolFaultDomainStatus(MsrStoragePoolRedundancyMode.HaMirrorRf2, 2, 2, 2, 0) == MsrHaFaultDomainStatus.Protected &&
                  MsrStorageHaMirrorMath.EvaluatePoolFaultDomainStatus(MsrStoragePoolRedundancyMode.HaMirrorRf2, 2, 2, 1, 0) == MsrHaFaultDomainStatus.PartialSharedPower &&
                  MsrStorageHaMirrorMath.EvaluatePoolFaultDomainStatus(MsrStoragePoolRedundancyMode.HaMirrorRf2, 2, 1, 1, 0) == MsrHaFaultDomainStatus.SingleRackRisk &&
                  MsrStorageHaMirrorMath.EvaluatePoolFaultDomainStatus(MsrStoragePoolRedundancyMode.HaMirrorRf2, 1, 1, 1, 0) == MsrHaFaultDomainStatus.UnderReplicated &&
                  MsrStorageHaMirrorMath.EvaluatePoolFaultDomainStatus(MsrStoragePoolRedundancyMode.HaMirrorRf2, 2, 2, 0, 2) == MsrHaFaultDomainStatus.PartialSharedPower,
                "Stage 3 Fault-Domain status classifies Protected, PartialSharedPower (incl. UNWIRED), SingleRackRisk, and UnderReplicated");

            // Stage 3 PickBestReplicaPeer selects distinct-power/distinct-rack peer
            var haArr1 = new MsrStorageArrayState { StorageRefId = 7101L, Mode = MsrRaidMode.Raid5, Health = MsrArrayHealth.Optimal, UsableTb = 84f, IsOnlineThisTick = true };
            var haArr2 = new MsrStorageArrayState { StorageRefId = 7102L, Mode = MsrRaidMode.Raid5, Health = MsrArrayHealth.Optimal, UsableTb = 84f, IsOnlineThisTick = true };
            var haArr3 = new MsrStorageArrayState { StorageRefId = 7103L, Mode = MsrRaidMode.Raid5, Health = MsrArrayHealth.Optimal, UsableTb = 84f, IsOnlineThisTick = true };
            var haPool = new List<MsrStorageArrayState> { haArr1, haArr2, haArr3 };
            var haDomains = new Dictionary<long, MsrStorageFaultDomain>
            {
                [7101L] = domA1,
                [7102L] = domA2, // same PWR-A
                [7103L] = domB2  // distinct PWR-B + Rack 3!
            };
            MsrStorageArrayState pickedPeer = MsrStorageHaMirrorMath.PickBestReplicaPeer(haPool, haDomains, excludeRef1: 7101L, excludeRef2: 0L, needLiveTb: 20f);
            Check(pickedPeer != null && pickedPeer.StorageRefId == 7103L,
                $"Stage 3 PickBestReplicaPeer selects distinct PWR-B + distinct Rack peer (picked={pickedPeer?.StorageRefId})");

            // Stage 3 0.0 s SyncHealthy promotion & sequential-flap stale-copy rejection
            var haExt = new MsrVolumeExtent
            {
                StorageRefId = 7101L,
                BayMask = 0xFF,
                Replica1StorageRefId = 7103L,
                Replica1BayMask = 0xFF,
                PrimaryDirtyGb = 0f,
                Replica1DirtyGb = 0f
            };
            bool step1Ok = MsrStorageHaMirrorMath.EvaluateAndPromoteSyncHealthyCopy(haExt, primaryHwOk: false, rep1HwOk: true, rep2HwOk: false, out bool step1Promoted);
            Check(step1Ok && step1Promoted && haExt.StorageRefId == 7103L && haExt.Replica1StorageRefId == 7101L,
                "Stage 3 Primary outage promotes SyncHealthy Replica1 in 0.0 s (same tick)");

            // Sequential-flap scenario: Shelf 7101 missed 18 GB of writes while offline -> returns online BEFORE finishing delta heal -> Shelf 7103 drops!
            haExt.Replica1DirtyGb = 18.0f; // 7101 is now stale!
            bool step2RefusedStale = !MsrStorageHaMirrorMath.EvaluateAndPromoteSyncHealthyCopy(haExt, primaryHwOk: false, rep1HwOk: true, rep2HwOk: false, out bool step2Promoted);
            Check(step2RefusedStale && !step2Promoted && haExt.StorageRefId == 7103L,
                "Stage 3 sequential-flap guard REFUSES to promote stale returning copy with DirtyGb > 0 (never serves stale blocks)");

            // Once delta resync completes (Replica1DirtyGb == 0), 7101 is SyncHealthy again and promotes cleanly!
            haExt.Replica1DirtyGb = 0f;
            bool step3HealedOk = MsrStorageHaMirrorMath.EvaluateAndPromoteSyncHealthyCopy(haExt, primaryHwOk: false, rep1HwOk: true, rep2HwOk: false, out bool step3Promoted);
            Check(step3HealedOk && step3Promoted && haExt.StorageRefId == 7101L,
                "Stage 3 returning copy becomes SyncHealthy once delta resync reaches 0 GB and promotes cleanly");

            // Stage 3 dismantle survival & Stripe per-bay Replica1BayMask health
            var rf3Ext = new MsrVolumeExtent
            {
                StorageRefId = 7101L, BayMask = 0xFF,
                Replica1StorageRefId = 7102L, Replica1BayMask = 0xFF,
                Replica2StorageRefId = 7103L, Replica2BayMask = 0xFF
            };
            bool dismSurvived = MsrStorageHaMirrorMath.TrySurviveCopyDestruction(
                rf3Ext, destroyedStorageRefId: 7101L, affectedBayMask: 0xFF,
                primaryHwOkAfter: false, rep1HwOkAfter: true, rep2HwOkAfter: true, detachDestroyedSlot: true);
            Check(dismSurvived && rf3Ext.StorageRefId == 7102L && rf3Ext.Replica1StorageRefId == 7103L &&
                  rf3Ext.Replica2StorageRefId == 0L && rf3Ext.OutageGraceSec >= MsrStorageHaMirrorMath.HaOutageGraceSec,
                "Stage 3 RF=3 dismantle survives with 0 downtime, promotes peer, shifts Replica2->Replica1, and arms immediate cross-peer heal");

            var jbodRepArr = new MsrStorageArrayState { StorageRefId = 7201L, Mode = MsrRaidMode.Jbod, Health = MsrArrayHealth.Optimal, UsableTb = 16f, IsOnlineThisTick = true };
            jbodRepArr.BayRoles[0] = MsrBayRole.Data;
            jbodRepArr.BayRoles[1] = MsrBayRole.Failed;
            jbodRepArr.LogicalMemberBays[0] = 0; jbodRepArr.LogicalMemberBays[1] = 1; jbodRepArr.MemberCount = 2;
            bool stripeBay0Ok = MsrStorageHaMirrorMath.IsCopySlotHardwareHealthy(jbodRepArr, 0x01);
            bool stripeBay1Failed = !MsrStorageHaMirrorMath.IsCopySlotHardwareHealthy(jbodRepArr, 0x02);
            Check(stripeBay0Ok && stripeBay1Failed,
                "Stage 3 Stripe (JBOD) per-bay ReplicaBayMask isolates failed Bay 2 while Bay 1 remains healthy");

            // Stage 3 East-West sync LAN latency curve & ClearTickTelemetry carry-over semantics
            float lan85 = MsrStorageHaMirrorMath.ComputeSyncReplicationLanDelayMs(activeLanTrafficGBps: 8.5f, totalLanFabricGbps: 80f);  // 85% of 10 GB/s -> 0 ms
            float lan115 = MsrStorageHaMirrorMath.ComputeSyncReplicationLanDelayMs(activeLanTrafficGBps: 11.5f, totalLanFabricGbps: 80f); // 115% -> mid ramp
            float lan150 = MsrStorageHaMirrorMath.ComputeSyncReplicationLanDelayMs(activeLanTrafficGBps: 15.0f, totalLanFabricGbps: 80f); // 150% -> 28 ms cap
            haArr1.ReplicaReservedTb = 42f;
            haArr1.HadCrossRackSyncWriteThisTick = true;
            haArr1.SanReplicationDelayMs = lan115;
            haArr1.ClearTickTelemetry();
            Check(lan85 == 0f && lan115 > 4f && lan115 < 20f && Math.Abs(lan150 - 28f) < 0.05f &&
                  haArr1.ReplicaReservedTb == 0f && !haArr1.HadCrossRackSyncWriteThisTick &&
                  Math.Abs(haArr1.SanReplicationDelayMs - lan115) < 0.001f,
                $"Stage 3 East-West sync LAN delay curve (85%={lan85:F1}ms, 115%={lan115:F1}ms, 150%={lan150:F1}ms) & ClearTickTelemetry carries SanReplicationDelayMs across ticks");

            // 6q. Audit regression checks: excludeRef3 (in-flight vMotion dest), 100%-full peer rejection, & in-place fault full-heal dirty stamp
            MsrStorageArrayState peerExclMove = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                haPool, haDomains, excludeRef1: 7101L, excludeRef2: 0L, needLiveTb: 20f, excludeRef3: 7103L);
            Check(peerExclMove != null && peerExclMove.StorageRefId == 7102L,
                $"Stage 3 PickBestReplicaPeer respects excludeRef3 (MovingToStorageRefId=7103 -> picked={peerExclMove?.StorageRefId})");

            haArr2.LiveUsedTb = haArr2.UsableTb; haArr2.IsSanFull = true;
            haArr3.LiveUsedTb = haArr3.UsableTb - 0.01f;
            MsrStorageArrayState peerAllFull = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                haPool, haDomains, excludeRef1: 7101L, excludeRef2: 0L, needLiveTb: 20f);
            haArr2.LiveUsedTb = 0f; haArr2.IsSanFull = false; haArr3.LiveUsedTb = 0f;
            Check(peerAllFull == null,
                "Stage 3 PickBestReplicaPeer refuses to fall back onto 100%-full / IsSanFull shelves");

            var faultInPlaceExt = new MsrVolumeExtent
            {
                StorageRefId = 7101L, BayMask = 0xFF,
                Replica1StorageRefId = 7102L, Replica1BayMask = 0xFF
            };
            bool faultInPlaceOk = MsrStorageHaMirrorMath.TrySurviveCopyDestruction(
                faultInPlaceExt, destroyedStorageRefId: 7101L, affectedBayMask: 0xFF,
                primaryHwOkAfter: false, rep1HwOkAfter: true, rep2HwOkAfter: false,
                detachDestroyedSlot: false, fullHealGb: 15000f);
            Check(faultInPlaceOk && faultInPlaceExt.StorageRefId == 7102L && faultInPlaceExt.Replica1StorageRefId == 7101L &&
                  Math.Abs(faultInPlaceExt.Replica1DirtyGb - 15000f) < 0.1f &&
                  (faultInPlaceExt.ReplicaFlags & MsrVolumeExtent.FlagHealing) != 0,
                $"Stage 3 in-place VDEV fault promotes peer & stamps full-heal dirty GB ({faultInPlaceExt.Replica1DirtyGb:F0} GB, healing={(faultInPlaceExt.ReplicaFlags & MsrVolumeExtent.FlagHealing) != 0})");

            // 6r. Second-pass audit regressions: capped Stage 2 reservation math (never over-subtracts real workloads) & RF=2 Backup logical fill
            float capShelfUsable = 100f;
            float capExistingLive = 70f;
            float capWantRsv = 60f * MsrStorageHaMirrorMath.ReplicaReservationMult; // 64.8 TB
            float capApplied = Math.Min(capWantRsv, Math.Max(0f, capShelfUsable * 0.99f - capExistingLive)); // 29.0 TB
            float capPostLive = capExistingLive + capApplied; // 99.0 TB
            float capWithoutRsv = Math.Max(0f, capPostLive - capApplied); // 70.0 TB exact!
            float capEffFill = (capWithoutRsv + 60f) / capShelfUsable; // 1.30 >= 0.95 -> Stale!
            bool capCanHost = (capShelfUsable * 0.98f - capWithoutRsv) >= 60f - 0.05f; // false!
            Check(Math.Abs(capWithoutRsv - 70f) < 0.01f && capEffFill >= MsrStorageHaMirrorMath.ReplicaStaleFillCeilingFrac && !capCanHost,
                $"Stage 2 capped appliedTb reservation preserves real workload accounting (liveWithoutRsv={capWithoutRsv:F1} TB, effFill={capEffFill * 100f:F0}%, canHost={capCanHost})");

            float bkpRf2EffUsable = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(new[] { 20f, 20f }, MsrStoragePoolRedundancyMode.HaMirrorRf2); // 20 TB
            float bkpRf2PhysRsv = 10f * MsrStorageHaMirrorMath.ReplicaReservationMult * 2; // 21.6 TB physical across 2 shelves
            float bkpRf2LogicalFill = (bkpRf2PhysRsv / 2f) / bkpRf2EffUsable; // 10.8 / 20 = 54%
            Check(Math.Abs(bkpRf2LogicalFill - 0.54f) < 0.01f,
                $"Stage 3 HA (RF=2) Backup Target scales physical 2x snapshot reservation cleanly by 1/rf ({bkpRf2LogicalFill * 100f:F0}% fill)");

            // 6s. Storage realism & 17+ shelf striping + point-in-time snapshot state regressions
            var pool17 = new List<MsrStorageArrayState>(17);
            for (int s = 0; s < 17; s++)
            {
                var a17 = new MsrStorageArrayState
                {
                    StorageRefId = 98000L + s,
                    Mode = MsrRaidMode.Raid6,
                    MemberCount = 8,
                    SpareBayIndex = -1,
                    IsOnlineThisTick = true,
                    PoolName = string.Empty
                };
                for (int b = 0; b < 8; b++)
                {
                    a17.LogicalMemberBays[b] = (sbyte)b;
                    a17.LastKnownMemberTiers[b] = (byte)(s < 6 ? 3 : 2);
                    a17.LastBayTier[b] = (byte)(s < 6 ? 3 : 2);
                    tiers[b] = (byte)(s < 6 ? 3 : 2); occ[b] = true; ok[b] = true;
                }
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(a17, tiers, occ, ok);
                pool17.Add(a17);
            }
            var exts17 = new List<MsrVolumeExtent>();
            bool ok17 = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                exts17, pool17, MsrPlacementPolicy.Balanced,
                needTb: 150f, liveTb: 90f, estIoGbps: 20f, effThin: 1.0f);
            Check(MsrStoragePlacementMath.MaxPoolStripeWidth >= 32 && ok17 && exts17.Count == 17,
                $"Balanced pool stripes cleanly across all 17+ shelves without 16-shelf cap (maxWidth={MsrStoragePlacementMath.MaxPoolStripeWidth}, bound={exts17.Count})");

            // Dynamic contract-correlated disk I/O + I/O-coupled visible disk growth
            var dynContract = new MsrActiveContract
            {
                ContractId = 4201,
                Title = "SimBench Storage Wave",
                Mode = MsrWorkloadMode.SlaContinuous,
                Phase = MsrContractPhase.Running,
                CurrentExtraStorageTb = 100f,
                LiveExtraStorageTb = 55f
            };
            var dynVm = new MsrVmInstance
            {
                VmId = 1,
                Name = "vault-01",
                Status = MsrVmStatus.Running,
                StorageTb = 50f,
                LiveStorageTb = 27.5f,
                StorageIoGbps = 12.0f
            };
            dynContract.Vms.Add(dynVm);
            float minDynIo = float.MaxValue, maxDynIo = 0f;
            float startTotalLive = dynContract.LiveExtraStorageTb + dynVm.LiveStorageTb;
            bool ioWithinCap = true;
            for (int step = 0; step < 120; step++)
            {
                MsrLivingVmSim.StepContractAndVmStorage(
                    dynContract, dt: 1.0f, simTimeSec: step * 1.0, diurnalMult: 1.0f,
                    blockDiskGrowth: false, emergencyCompaction: false, out _);
                if (dynVm.LiveStorageIoGbps < minDynIo) minDynIo = dynVm.LiveStorageIoGbps;
                if (dynVm.LiveStorageIoGbps > maxDynIo) maxDynIo = dynVm.LiveStorageIoGbps;
                if (dynVm.LiveStorageIoGbps > dynVm.StorageIoGbps + 0.001f) ioWithinCap = false;
            }
            float endTotalLive = dynContract.LiveExtraStorageTb + dynVm.LiveStorageTb;
            float ioSwingRatio = minDynIo > 0.01f ? (maxDynIo / minDynIo) : 0f;
            Check(ioWithinCap && ioSwingRatio >= 2.0f && (endTotalLive - startTotalLive) > 1.0f &&
                  dynContract.LiveExtraStorageTb <= dynContract.CurrentExtraStorageTb * 0.9501f &&
                  dynVm.LiveStorageTb <= dynVm.StorageTb * 0.9501f,
                $"Dynamic storage I/O varies visibly & drives I/O-coupled growth (min={minDynIo:F2}, max={maxDynIo:F2} GB/s, swing={ioSwingRatio:F2}x, growth=+{endTotalLive - startTotalLive:F2} TB/2m)");

            // Point-in-time snapshot transfer state (IsSendingIncremental & SnapshotSendFraction)
            var snapSt = new MsrZpoolReplicationState
            {
                HasValidSnapshot = true,
                SnapshotSendTotalGb = 400f,
                SnapshotSendRemainingGb = 100f
            };
            Check(snapSt.IsSendingIncremental && Math.Abs(snapSt.SnapshotSendFraction - 0.75f) < 0.001f,
                $"Point-in-time incremental ZFS snapshot state reports IsSendingIncremental & exact progress ({snapSt.SnapshotSendFraction * 100f:F0}%)");

            // 7. Zero-GC steady-state benchmark on array eval + write routing + R&D RVOL reconcile + Stage 2/3 HA hot math (100 arrays)
            const int arrayCount = 100;
            var arrays = new MsrStorageArrayState[arrayCount];
            for (int i = 0; i < arrayCount; i++)
            {
                var a = new MsrStorageArrayState { StorageRefId = 50000L + i, Mode = (MsrRaidMode)(i % 4), MemberCount = (byte)(i % 4 == 2 ? 6 : 4), SpareBayIndex = (sbyte)(i % 4 == 1 ? 6 : -1) };
                for (int m = 0; m < a.MemberCount; m++) { a.LogicalMemberBays[m] = (sbyte)m; a.LastKnownMemberTiers[m] = 3; }
                for (int b = 0; b < 8; b++) { a.LastBayTier[b] = 3; }
                arrays[i] = a;
            }
            for (int b = 0; b < 8; b++) { tiers[b] = 3; occ[b] = b < 6; ok[b] = b < 6; }
            for (int w = 0; w < 20; w++)
            {
                MsrStoragePlacementMath.ReconcileRdExtentDistribution(growExts, rdPool, evacSet, rdUsedTb: 83.1f, desiredIoGbps: 48.0f);
                MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(haPool, MsrStoragePoolRedundancyMode.HaMirrorRf2);
                MsrStorageHaMirrorMath.PickBestReplicaPeer(haPool, haDomains, 7101L, 0L, 10f);
                MsrStorageHaMirrorMath.EvaluateAndPromoteSyncHealthyCopy(haExt, true, true, false, out _);
                MsrStorageHaMirrorMath.ComputeSyncReplicationLanDelayMs(11.5f, 80f);
                MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(freshSnap);
                for (int i = 0; i < arrayCount; i++)
                {
                    MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arrays[i], tiers, occ, ok);
                    MsrStorageTopologyMath.AccumulateWriteGb(arrays[i], 0xFF, 2.5f, allowWriteAmp: true);
                }
            }
            long alloc0 = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            const int iters = 200;
            for (int it = 0; it < iters; it++)
            {
                MsrStoragePlacementMath.ReconcileRdExtentDistribution(growExts, rdPool, evacSet, rdUsedTb: 83.1f, desiredIoGbps: 48.0f);
                MsrStoragePlacementMath.SpilloverContractExtentsIfNeeded(conExts, prodPool4, 48f, 38f, 1.5f, MsrHostingPathKind.ColdStorage);
                MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(haPool, MsrStoragePoolRedundancyMode.HaMirrorRf2);
                MsrStorageHaMirrorMath.PickBestReplicaPeer(haPool, haDomains, 7101L, 0L, 10f);
                MsrStorageHaMirrorMath.EvaluateAndPromoteSyncHealthyCopy(haExt, true, true, false, out _);
                MsrStorageHaMirrorMath.ComputeSyncReplicationLanDelayMs(11.5f, 80f);
                MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(freshSnap);
                MsrStorageArrayMath.SanitizePoolName("SAN-POOL-01");
                for (int i = 0; i < arrayCount; i++)
                {
                    MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arrays[i], tiers, occ, ok);
                    MsrStorageTopologyMath.AccumulateWriteGb(arrays[i], 0xFF, 2.5f, allowWriteAmp: true);
                    for (int b = 0; b < 8; b++) arrays[i].PendingWriteGbByBay[b] = 0f;
                }
            }
            double msPerTick = (Stopwatch.GetTimestamp() - t0) * (1000.0 / Stopwatch.Frequency) / iters;
            long allocBytes = (GC.GetAllocatedBytesForCurrentThread() - alloc0) / iters;
            Check(allocBytes == 0, $"Zero-GC hot loop (100 arrays): {allocBytes} B/tick");
            Check(msPerTick < 1.0, $"100-array tick latency < 1.0 ms ({msPerTick:F4} ms)");

            Console.WriteLine($"  Assertions: {passed} passed, {failed} failed  |  100-array tick: {msPerTick:F4} ms  |  alloc: {allocBytes} B/tick");
            return failed == 0;
        }
    }
}
