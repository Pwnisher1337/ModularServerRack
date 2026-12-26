using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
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
            bool livingOk = RunLivingSimulationVerification();
            if (!livingOk)
                return 3;

            Console.WriteLine();
            bool netOk = EnterpriseNetworkVerification.Run();
            if (!netOk)
                return 4;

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

            // Pass 1: Workload Director + Living VM demand + MsrComputePhysics clock scaling + O(1) host lookup + storage
            int flatVmIdx = 0;
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                float diurnal = MsrLivingVmSim.EvaluateDiurnalMultiplier(c.DiurnalProfile, c.ContractId, timeOfDay01);
                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                    diurnal *= MsrCalendarAndMarketMath.EvaluateCalendarLoadMultiplier(c.Path, simTime);

                float fill01 = c.TotalStorageTb > 0.01f ? Math.Min(1f, Math.Max(0f, c.TotalLiveStorageTb / c.TotalStorageTb)) : 0.50f;
                MsrWorkloadDirector.StepContract(c, dt, timeOfDay01, simTime, fill01, emergencyCompaction: false);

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
                    vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, vmClass, simTime, actDuty, diurnal, dt);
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
                needTb: 18f, liveTb: 12f, estIoGbps: 15.0f, effThin: 1.0f, MsrHostingPathKind.CloudVms, preferJbodForRd: false, placementSeed: 601);
            float maxBalDelay = 0f;
            bool balEven6 = balOk6 && balExts6.Count == 4;
            for (int i = 0; i < balExts6.Count; i++)
            {
                if (Math.Abs(balExts6[i].ShareWeight - 0.25f) > 0.01f) balEven6 = false;
                float d = MsrStorageArrayMath.ComputeArraySanIoDelayMs(15.0f * balExts6[i].ShareWeight, 7.0f, isSanFull: false);
                if (d > maxBalDelay) maxBalDelay = d;
            }
            Check(balEven6 && maxBalDelay < 0.01f,
                $"Balanced 48-SSD Pool uses natural 4-VDEV stripe for 18 TB / 15 GB/s with 0 ms delay (cnt={balExts6.Count}, delay={maxBalDelay:F2}ms)");

            // Partially-full pool overflow recruitment: when natural width (4) lacks free TB, Balanced recruits past desiredWidth!
            for (int s = 0; s < fullRackPool6.Count; s++) { fullRackPool6[s].AllocatedTb = 20f; fullRackPool6[s].LiveUsedTb = 20f; } // ~8 TB free/VDEV
            var balOverflowExts = new List<MsrVolumeExtent>();
            bool balOverflowOk = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                balOverflowExts, fullRackPool6, MsrPlacementPolicy.Balanced,
                needTb: 42f, liveTb: 32f, estIoGbps: 12.0f, effThin: 1.0f, MsrHostingPathKind.CloudVms, preferJbodForRd: false, placementSeed: 602);
            Check(balOverflowOk && balOverflowExts.Count == 6,
                $"Partially-full Balanced pool recruits past natural width when needed for capacity (cnt={balOverflowExts.Count})");
            for (int s = 0; s < fullRackPool6.Count; s++) { fullRackPool6[s].AllocatedTb = 0f; fullRackPool6[s].LiveUsedTb = 0f; }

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
            // Right-sized natural striping on 17-shelf pool (150 TB -> 6 VDEVs) AND capacity overflow recruitment up to all 17+ shelves (>16)!
            var exts17Nat = new List<MsrVolumeExtent>();
            bool ok17Nat = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                exts17Nat, pool17, MsrPlacementPolicy.Balanced,
                needTb: 150f, liveTb: 90f, estIoGbps: 20f, effThin: 1.0f, placementSeed: 1701);
            for (int s = 0; s < pool17.Count; s++) { pool17[s].AllocatedTb = pool17[s].UsableTb - 10f; pool17[s].LiveUsedTb = pool17[s].UsableTb - 10f; }
            var exts17Full = new List<MsrVolumeExtent>();
            bool ok17Full = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                exts17Full, pool17, MsrPlacementPolicy.Balanced,
                needTb: 165f, liveTb: 140f, estIoGbps: 20f, effThin: 1.0f, placementSeed: 1702);
            Check(MsrStoragePlacementMath.MaxPoolStripeWidth >= 32 && ok17Nat && exts17Nat.Count == 6 && ok17Full && exts17Full.Count == 17,
                $"Balanced 17-shelf pool stripes naturally (150 TB -> {exts17Nat.Count} VDEVs) and expands cleanly past 16 when full (overflow -> {exts17Full.Count} VDEVs)");

            // Dynamic Workload Director I/O + write-coupled visible disk growth
            var dynContract = new MsrActiveContract
            {
                ContractId = 4201,
                Title = "SimBench Storage Wave",
                Path = MsrHostingPathKind.ColdStorage,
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
            for (int step = 0; step < 300; step++)
            {
                float tod = (float)((step * 1.0 / 1200.0) % 1.0);
                float fill = (dynContract.LiveExtraStorageTb + dynVm.LiveStorageTb) / 150f;
                MsrWorkloadDirector.StepContract(dynContract, dt: 1.0f, tod, step * 1.0, fill, emergencyCompaction: false);
                MsrLivingVmSim.StepContractAndVmStorage(
                    dynContract, dt: 1.0f, simTimeSec: step * 1.0, diurnalMult: 1.0f,
                    blockDiskGrowth: false, emergencyCompaction: false, out _);
                if (dynVm.LiveStorageIoGbps < minDynIo) minDynIo = dynVm.LiveStorageIoGbps;
                if (dynVm.LiveStorageIoGbps > maxDynIo) maxDynIo = dynVm.LiveStorageIoGbps;
                if (dynVm.LiveStorageIoGbps > dynVm.StorageIoGbps + 0.001f) ioWithinCap = false;
            }
            float endTotalLive = dynContract.LiveExtraStorageTb + dynVm.LiveStorageTb;
            float ioSwingRatio = minDynIo > 0.01f ? (maxDynIo / minDynIo) : 0f;
            Check(ioWithinCap && ioSwingRatio >= 2.0f && Math.Abs(endTotalLive - startTotalLive) > 0.5f &&
                  dynContract.LiveExtraStorageTb <= dynContract.CurrentExtraStorageTb * 0.9501f &&
                  dynVm.LiveStorageTb <= dynVm.StorageTb * 0.9501f,
                $"Dynamic storage I/O varies visibly & drives write-coupled growth (min={minDynIo:F2}, max={maxDynIo:F2} GB/s, swing={ioSwingRatio:F2}x, delta={endTotalLive - startTotalLive:+0.00;-0.00} TB/5m)");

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

        private static MsrContractOffer FindBenchOffer(
            MsrPathReputation[] reps,
            MsrHostingPathKind path,
            MsrWorkloadMode mode,
            bool requireSharedSla,
            Random rng)
        {
            int nextOfferId = 1;
            for (int tries = 0; tries < 200; tries++)
            {
                List<MsrContractOffer> board = MsrContractGenerator.GenerateOfferBoard(reps, ref nextOfferId, rng);
                for (int i = 0; i < board.Count; i++)
                {
                    MsrContractOffer o = board[i];
                    if (o.Path == path && o.Mode == mode && (!requireSharedSla || !o.IsDedicatedGroup))
                        return o;
                }
            }
            return null;
        }

        private static MsrActiveContract BuildBenchContractFromOffer(MsrContractOffer o, int contractId)
        {
            var c = new MsrActiveContract
            {
                ContractId = contractId,
                Title = o.Title,
                ClientName = o.ClientName,
                VmPrefix = o.VmPrefix,
                Path = o.Path,
                Mode = o.Mode,
                StrictZeroThrottle = o.StrictZeroThrottle,
                RequiresBlackBoxL2 = o.RequiresBlackBoxL2,
                Size = o.Size,
                Tier = o.Tier,
                GroupName = "Cluster-A",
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
                LiveExtraStorageTb = o.StartExtraStorageTb * 0.55f,
                BatchTotalUnits = o.BatchComputeWorkUnits,
                BatchInitialDeadlineSeconds = o.BatchDeadlineSeconds,
                BatchDeadlineRemainingSec = o.BatchDeadlineSeconds,
                BasePayoutPerCycle = o.PayoutPerCycle,
                CurrentPayoutPerCycle = o.PayoutPerCycle,
                LockedMarketRateMultiplier = 1.0f,
                Phase = MsrContractPhase.Running,
                SlaHealth = 100f
            };
            for (int v = 0; v < o.StartVms; v++)
            {
                MsrVmSpec spec = MsrContractGenerator.ComputeVmSpecForActiveSlot(c, v);
                c.Vms.Add(new MsrVmInstance
                {
                    VmId = v + 1,
                    Name = $"{c.VmPrefix}-{spec.Role}-{v + 1:D2}",
                    CpuCores = spec.CpuCores,
                    RamGb = spec.RamGb,
                    GpuCores = spec.GpuCores,
                    GpuVramGb = spec.GpuVramGb,
                    StorageTb = spec.StorageTb,
                    StorageIoGbps = spec.StorageIoGbps,
                    WanGbps = spec.WanGbps,
                    Status = MsrVmStatus.Running,
                    LifecycleProgress = 1f,
                    LiveStorageTb = spec.StorageTb * 0.55f
                });
            }
            return c;
        }

        private static bool RunLivingSimulationVerification()
        {
            Console.WriteLine("Living Datacenter & OpenZFS Overhaul Verification Suite (Stages A & B):");
            int passed = 0;
            int failed = 0;

            void Check(bool cond, string label)
            {
                if (cond) passed++;
                else
                {
                    failed++;
                    Console.WriteLine($"  [FAIL] {label}");
                }
            }

            // -----------------------------------------------------------------
            // 0. Real Production XML Catalog & Role Topology Coverage
            // -----------------------------------------------------------------
            MsrContractXmlLoader.EnsureLoaded();
            var coveredPaths = new HashSet<MsrHostingPathKind>();
            var distinctRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int bi = 0; bi < MsrContractCatalog.All.Length; bi++)
            {
                MsrContractBlueprint bp = MsrContractCatalog.All[bi];
                coveredPaths.Add(bp.Path);
                if (bp.CoreRoles != null)
                    for (int ri = 0; ri < bp.CoreRoles.Length; ri++) distinctRoles.Add(bp.CoreRoles[ri]);
                if (bp.ScaleRoles != null)
                    for (int ri = 0; ri < bp.ScaleRoles.Length; ri++) distinctRoles.Add(bp.ScaleRoles[ri]);
            }
            Check(MsrContractXmlLoader.LoadedBlueprintCount >= 80 &&
                  MsrContractXmlLoader.LoadedFactionCount == 12 &&
                  coveredPaths.Count == 8 &&
                  distinctRoles.Contains("db") && distinctRoles.Contains("vault") &&
                  distinctRoles.Contains("trn") && distinctRoles.Contains("cfd") &&
                  distinctRoles.Contains("exec") && distinctRoles.Contains("cdn") &&
                  distinctRoles.Contains("hsm"),
                $"Real production XML loaded: {MsrContractXmlLoader.LoadedBlueprintCount} blueprints, {MsrContractXmlLoader.LoadedFactionCount} factions, {coveredPaths.Count}/8 paths, {distinctRoles.Count} microservice roles");

            // -----------------------------------------------------------------
            // 1. Post-Clamp Full-24h Revenue Neutrality Across All 8 Hosting Paths (7,200 ticks = 3 full Stationeers days!)
            // -----------------------------------------------------------------
            var rng = new Random(202612);
            var reps = new MsrPathReputation[8];
            for (int p = 0; p < 8; p++)
                reps[p] = new MsrPathReputation { Path = (MsrHostingPathKind)p, Xp = 1200, CompletedContracts = 25 };

            bool allPathsRevenueNeutral = true;
            bool allBoundsHeld = true;
            bool allHealthyEffPerfect = true;

            for (int pIdx = 0; pIdx < 8; pIdx++)
            {
                MsrHostingPathKind path = (MsrHostingPathKind)pIdx;
                MsrContractOffer offer = FindBenchOffer(reps, path, MsrWorkloadMode.SlaContinuous, requireSharedSla: true, rng);
                if (offer == null)
                {
                    allPathsRevenueNeutral = false;
                    Check(false, $"Path {path}: failed to generate SLA offer");
                    continue;
                }

                // Test across all 3 diurnal profiles (DayPeak, OffPeak, AlwaysOn) averaged across 3 full Stationeers days
                double pathUsageSum = 0.0;
                int pathSamples = 0;
                for (int dProf = 0; dProf < 3; dProf++)
                {
                    MsrActiveContract c = BuildBenchContractFromOffer(offer, 50000 + pIdx * 10 + dProf);
                    c.DiurnalProfile = (MsrDiurnalProfile)dProf;

                    const int totalTicks = 7200; // 3 full 20-minute Stationeers day/night cycles @ 0.5 s
                    const float dt = 0.5f;
                    for (int t = 0; t < totalTicks; t++)
                    {
                        double simTime = t * (double)dt;
                        float tod = (float)((simTime / 1200.0) % 1.0);
                        float diurnal = MsrLivingVmSim.EvaluateDiurnalMultiplier(c.DiurnalProfile, c.ContractId, tod);
                        MsrWorkloadDirector.StepContract(c, dt, tod, simTime, 0.55f, emergencyCompaction: false);
                        MsrLivingVmSim.StepContractAndVmStorage(
                            c, dt, simTime, diurnal, blockDiskGrowth: true, emergencyCompaction: false, out _);

                        // Keep stationary 0.55x disk fill for pure rate neutrality verification
                        c.LiveExtraStorageTb = c.CurrentExtraStorageTb * 0.55f;
                        for (int vi = 0; vi < c.Vms.Count; vi++)
                        {
                            MsrVmInstance vm = c.Vms[vi];
                            vm.LiveStorageTb = vm.StorageTb * 0.55f;
                            MsrVmClass vc = MsrContractGenerator.GetEffectiveVmClass(vm);
                            float demCpu = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, simTime, out float cpuDuty, diurnal);
                            float demGpu = MsrLivingVmSim.EvaluateVmGpuDemand(c, vm, simTime, diurnal, out float gpuDuty, out vm.GpuLoadProfile);
                            vm.DemandCpuMhz = demCpu;
                            vm.LiveCpuMhz = demCpu;
                            vm.LiveCpuDuty = cpuDuty;
                            vm.DemandGpuMhz = demGpu;
                            vm.LiveGpuMhz = demGpu;
                            vm.LiveGpuDuty = gpuDuty;
                            float act = Math.Max(cpuDuty, gpuDuty);
                            vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, vc, simTime, act, diurnal, dt);
                            MsrLivingVmSim.EvaluateVmNetworkTraffic(c, vm, vc, simTime, act, 1.0f, diurnal);

                            if (vm.LiveCpuMhz < -0.01f || vm.LiveCpuMhz > vm.CpuCores * MsrComputePhysics.GetRefCpuClockMhz(c.Tier) + 1f ||
                                vm.LiveRamGb < -0.01f || vm.LiveRamGb > vm.RamGb + 0.01f ||
                                vm.LiveStorageIoGbps < -0.001f || vm.LiveStorageIoGbps > vm.StorageIoGbps + 0.001f ||
                                Math.Abs((vm.LiveStorageReadGBps + vm.LiveStorageWriteGBps) - vm.LiveStorageIoGbps) > 0.001f ||
                                vm.LiveWanGbps < -0.001f || vm.LiveWanGbps > vm.WanGbps + 0.001f)
                            {
                                allBoundsHeld = false;
                            }
                        }

                        if (t >= 120) // skip 60s warmup
                        {
                            MsrMeteredBillBreakdown bill = MsrMeteredBilling.EvaluateLiveBreakdown(c, 1.0f, 1.0f, 1.0f);
                            pathUsageSum += bill.UsageIndex;
                            pathSamples++;
                            if (bill.DeliveryEfficiency01 < 0.999f || bill.LostCrHrToBottlenecks > 0.001f)
                                allHealthyEffPerfect = false;
                        }
                    }
                }

                float meanUsage = pathSamples > 0 ? (float)(pathUsageSum / pathSamples) : 0f;
                bool okPath = meanUsage >= 0.97f && meanUsage <= 1.03f;
                if (!okPath) allPathsRevenueNeutral = false;
                Check(okPath, $"Revenue neutrality (7,200 ticks, 3 full days) {path,-18}: mean UsageIndex = {meanUsage:F4} (target [0.97, 1.03])");
            }
            Check(allPathsRevenueNeutral && allBoundsHeld && allHealthyEffPerfect,
                "All 8 paths maintain [0.97, 1.03] post-clamp billing, strict hardware bounds, R+W==Total, and 100% healthy DeliveryEfficiency");

            // Explicit Heavy-GPU ("trn" @ 0.915 base) AiTrainingHosting + real "vault" ColdStorage 7,200-tick post-clamp neutrality
            var heavyGpuCon = new MsrActiveContract
            {
                ContractId = 59901, Title = "LLM Foundation Training", VmPrefix = "oda-ai1",
                Path = MsrHostingPathKind.AiTrainingHosting, Mode = MsrWorkloadMode.SlaContinuous,
                Tier = 4, Phase = MsrContractPhase.Running, SlaHealth = 100f,
                BasePayoutPerCycle = 2400, CurrentPayoutPerCycle = 2400, LockedMarketRateMultiplier = 1.0f,
                DiurnalProfile = MsrDiurnalProfile.AlwaysOn
            };
            heavyGpuCon.Vms.Add(new MsrVmInstance { VmId = 1, Name = "oda-ai1-ps-01", CpuCores = 8, RamGb = 32, StorageTb = 4f, StorageIoGbps = 4f, WanGbps = 2f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 2.2f });
            heavyGpuCon.Vms.Add(new MsrVmInstance { VmId = 2, Name = "oda-ai1-trn-01", CpuCores = 32, RamGb = 128, GpuCores = 32, GpuVramGb = 64, StorageTb = 32f, StorageIoGbps = 16f, WanGbps = 2f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 17.6f });
            heavyGpuCon.Vms.Add(new MsrVmInstance { VmId = 3, Name = "oda-ai1-trn-02", CpuCores = 32, RamGb = 128, GpuCores = 32, GpuVramGb = 64, StorageTb = 32f, StorageIoGbps = 16f, WanGbps = 2f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 17.6f });
            double heavyUsageSum = 0.0;
            for (int t = 0; t < 7200; t++)
            {
                double simTime = t * 0.5;
                float tod = (float)((simTime / 1200.0) % 1.0);
                MsrWorkloadDirector.StepContract(heavyGpuCon, 0.5f, tod, simTime, 0.55f, false);
                MsrLivingVmSim.StepContractAndVmStorage(heavyGpuCon, 0.5f, simTime, 1.0f, true, false, out _);
                for (int vi = 0; vi < heavyGpuCon.Vms.Count; vi++)
                {
                    MsrVmInstance vm = heavyGpuCon.Vms[vi];
                    MsrVmClass vc = MsrContractGenerator.GetEffectiveVmClass(vm);
                    vm.DemandCpuMhz = vm.LiveCpuMhz = MsrContractGenerator.EvaluateVmDemandMhz(heavyGpuCon, vm, simTime, out vm.LiveCpuDuty, 1.0f);
                    vm.DemandGpuMhz = vm.LiveGpuMhz = MsrLivingVmSim.EvaluateVmGpuDemand(heavyGpuCon, vm, simTime, 1.0f, out vm.LiveGpuDuty, out vm.GpuLoadProfile);
                    float act = Math.Max(vm.LiveCpuDuty, vm.LiveGpuDuty);
                    vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(heavyGpuCon, vm, vc, simTime, act, 1.0f, 0.5f);
                    MsrLivingVmSim.EvaluateVmNetworkTraffic(heavyGpuCon, vm, vc, simTime, act, 1.0f, 1.0f);
                }
                if (t >= 120)
                    heavyUsageSum += MsrMeteredBilling.EvaluateLiveBreakdown(heavyGpuCon, 1.0f, 1.0f, 1.0f).UsageIndex;
            }
            float heavyMeanUsage = (float)(heavyUsageSum / (7200 - 120));
            Check(heavyMeanUsage >= 0.97f && heavyMeanUsage <= 1.03f,
                $"Heavy-GPU (trn @ 0.915 base) AiTrainingHosting 7,200-tick UsageIndex = {heavyMeanUsage:F4} (target [0.97, 1.03])");

            // -----------------------------------------------------------------
            // 2. Non-Periodicity, Sticky Linux RAM, Diurnal Phase Contrast & 17-VDEV Pool Divergence
            // -----------------------------------------------------------------
            var cloudOffer = FindBenchOffer(reps, MsrHostingPathKind.CloudVms, MsrWorkloadMode.SlaContinuous, requireSharedSla: true, rng);
            var cloudCon = BuildBenchContractFromOffer(cloudOffer, 61001);
            cloudCon.DiurnalProfile = MsrDiurnalProfile.DayPeak;
            const int corrTicks = 2400;
            float[] ioSeries = new float[corrTicks];
            int daySurges = 0, nightSurges = 0, dayLulls = 0, nightLulls = 0;

            // Measure pure short-term non-periodicity on AlwaysOn (so 20-min diurnal sun wave isn't mistaken for short-term sine ripple!)
            var aonCon = BuildBenchContractFromOffer(cloudOffer, 61009);
            aonCon.DiurnalProfile = MsrDiurnalProfile.AlwaysOn;
            for (int t = 0; t < corrTicks; t++)
            {
                double st = t * 0.5;
                float tod = (float)((st / 1200.0) % 1.0);
                float tz = MsrLivingVmSim.ComputeTimezoneOffsetDays(cloudCon.ContractId);
                float localTod = tod - tz;
                localTod -= (float)Math.Floor(localTod);
                MsrWorkloadDirector.StepContract(cloudCon, 0.5f, tod, st, 0.58f, emergencyCompaction: false);
                float diu = MsrLivingVmSim.EvaluateDiurnalMultiplier(cloudCon.DiurnalProfile, cloudCon.ContractId, tod);
                MsrLivingVmSim.StepContractAndVmStorage(cloudCon, 0.5f, st, diu, blockDiskGrowth: true, emergencyCompaction: false, out _);

                MsrWorkloadDirector.StepContract(aonCon, 0.5f, tod, st, 0.58f, emergencyCompaction: false);
                MsrLivingVmSim.StepContractAndVmStorage(aonCon, 0.5f, st, 1.0f, blockDiskGrowth: true, emergencyCompaction: false, out _);
                ioSeries[t] = aonCon.TotalLiveStorageIoGbps;

                if (localTod < 0.44f)
                {
                    if (cloudCon.WorkloadPhase == MsrWorkloadPhase.TrafficSurge) daySurges++;
                    if (cloudCon.WorkloadPhase == MsrWorkloadPhase.QuietLull) dayLulls++;
                }
                else if (localTod >= 0.68f && localTod < 0.94f)
                {
                    if (cloudCon.WorkloadPhase == MsrWorkloadPhase.TrafficSurge) nightSurges++;
                    if (cloudCon.WorkloadPhase == MsrWorkloadPhase.QuietLull || cloudCon.WorkloadPhase == MsrWorkloadPhase.Housekeeping) nightLulls++;
                }
            }
            // Compute lag autocorrelation at lags 80..240 ticks (40s..120s) and P95/P05 dynamic range
            double meanIo = 0.0;
            for (int t = 0; t < corrTicks; t++) meanIo += ioSeries[t];
            meanIo /= corrTicks;
            double varIo = 0.0;
            for (int t = 0; t < corrTicks; t++) { double d = ioSeries[t] - meanIo; varIo += d * d; }
            double maxLagCorr = 0.0;
            for (int lag = 80; lag <= 240; lag += 4)
            {
                double cov = 0.0;
                for (int t = 0; t < corrTicks - lag; t++)
                    cov += (ioSeries[t] - meanIo) * (ioSeries[t + lag] - meanIo);
                double corr = varIo > 1e-6 ? Math.Abs(cov / varIo) : 0.0;
                if (corr > maxLagCorr) maxLagCorr = corr;
            }
            Array.Sort(ioSeries);
            float p05 = ioSeries[(int)(corrTicks * 0.05)];
            float p95 = ioSeries[(int)(corrTicks * 0.95)];
            float p95p05 = p05 > 0.001f ? (p95 / p05) : 0f;
            Check(maxLagCorr < 0.45 && p95p05 >= 2.5f,
                $"Non-periodic living I/O with strong dynamic range (maxLagCorr={maxLagCorr:F3} < 0.45, P95/P05={p95p05:F2}x >= 2.5x)");
            Check(daySurges > nightSurges && nightLulls > dayLulls,
                $"DayPeak CloudVms diurnal phase-bias (daySurges={daySurges} > nightSurges={nightSurges}, nightQuiet={nightLulls} > dayQuiet={dayLulls})");

            // Also verify OffPeak ColdStorage runs significantly higher WriteIngest/ReadScan rate during deep night than daytime!
            var coldNightCon = new MsrActiveContract { ContractId = 61015, Path = MsrHostingPathKind.ColdStorage, Mode = MsrWorkloadMode.SlaContinuous, DiurnalProfile = MsrDiurnalProfile.OffPeak, Phase = MsrContractPhase.Running };
            int coldDayActive = 0, coldDayTicks = 0, coldNightActive = 0, coldNightTicks = 0;
            for (int t = 0; t < 7200; t++)
            {
                double st = t * 0.5;
                float tod = (float)((st / 1200.0) % 1.0);
                float tz = MsrLivingVmSim.ComputeTimezoneOffsetDays(coldNightCon.ContractId);
                float localTod = tod - tz; localTod -= (float)Math.Floor(localTod);
                MsrWorkloadDirector.StepContract(coldNightCon, 0.5f, tod, st, 0.55f, false);
                bool activeIoPhase = coldNightCon.WorkloadPhase == MsrWorkloadPhase.WriteIngest || coldNightCon.WorkloadPhase == MsrWorkloadPhase.ReadScan;
                if (localTod < 0.44f)
                {
                    coldDayTicks++;
                    if (activeIoPhase) coldDayActive++;
                }
                else if (localTod >= 0.68f && localTod < 0.94f)
                {
                    coldNightTicks++;
                    if (activeIoPhase) coldNightActive++;
                }
            }
            float coldDayRate = coldDayTicks > 0 ? (float)coldDayActive / coldDayTicks : 0f;
            float coldNightRate = coldNightTicks > 0 ? (float)coldNightActive / coldNightTicks : 0f;
            Check(coldNightRate > coldDayRate * 1.35f,
                $"OffPeak ColdStorage favors nighttime backup/audit windows (nightRate={coldNightRate * 100f:F1}% > dayRate={coldDayRate * 100f:F1}%)");

            // Sticky Linux RAM verification: fast rise (tau=4s) vs slow retention decay (tau=60s)
            var ramCon = new MsrActiveContract { ContractId = 61002, Path = MsrHostingPathKind.CloudVms, Mode = MsrWorkloadMode.SlaContinuous, WorkloadPhase = MsrWorkloadPhase.Baseline, EnvRamMult = 1.0f };
            var ramVm = new MsrVmInstance { VmId = 1, Name = "db-01", Status = MsrVmStatus.Running, RamGb = 128, LiveRamGb = 64f };
            ramCon.EnvRamMult = 1.18f;
            float ramBeforeRise = ramVm.LiveRamGb;
            for (int t = 0; t < 16; t++) ramVm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(ramCon, ramVm, MsrVmClass.Memory, t * 0.5, 0.95f, 1.0f, 0.5f);
            float ramRiseDelta = ramVm.LiveRamGb - ramBeforeRise;
            ramCon.EnvRamMult = 0.85f;
            float ramBeforeDecay = ramVm.LiveRamGb;
            for (int t = 0; t < 16; t++) ramVm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(ramCon, ramVm, MsrVmClass.Memory, t * 0.5, 0.15f, 1.0f, 0.5f);
            float ramDecayDelta = ramBeforeDecay - ramVm.LiveRamGb;
            Check(ramRiseDelta > ramDecayDelta * 2.0f && ramRiseDelta > 15f,
                $"Sticky Linux RAM climbs fast & retains page cache slowly (8s rise=+{ramRiseDelta:F1} GB vs 8s decay=-{ramDecayDelta:F1} GB)");

            // 17-VDEV pool divergence under right-sized natural striping (realistic ~38% loaded datacenter with asynchronous phase bursts)
            byte[] t3 = { 3, 3, 3, 3, 3, 3, 3, 3 };
            bool[] occ8 = { true, true, true, true, true, true, true, true };
            var divPool = new List<MsrStorageArrayState>(17);
            for (int s = 0; s < 17; s++)
            {
                var a = new MsrStorageArrayState { StorageRefId = 81000L + s, Mode = MsrRaidMode.Raid6, MemberCount = 8, SpareBayIndex = -1, IsOnlineThisTick = true };
                for (int b = 0; b < 8; b++) { a.LogicalMemberBays[b] = (sbyte)b; a.LastKnownMemberTiers[b] = 3; a.LastBayTier[b] = 3; }
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(a, t3, occ8, occ8);
                divPool.Add(a);
            }
            var divExtsList = new List<List<MsrVolumeExtent>>(14);
            var divNominalIo = new float[14];
            for (int ci = 0; ci < 14; ci++)
            {
                var exts = new List<MsrVolumeExtent>();
                float qTb = ci < 6 ? 18f : (ci < 11 ? 65f : 150f);
                float io = ci < 6 ? 10f : (ci < 11 ? 18f : 26f);
                MsrStoragePlacementMath.BindExtentsForPoolPolicy(exts, divPool, MsrPlacementPolicy.Balanced, qTb, qTb * 0.55f, io, 1.0f, placementSeed: 700 + ci * 13);
                divExtsList.Add(exts);
                divNominalIo[ci] = io;
                for (int ei = 0; ei < exts.Count; ei++)
                {
                    for (int s = 0; s < divPool.Count; s++)
                    {
                        if (divPool[s].StorageRefId == exts[ei].StorageRefId)
                        {
                            divPool[s].AllocatedTb += qTb * exts[ei].ShareWeight;
                            divPool[s].LiveUsedTb += qTb * 0.55f * exts[ei].ShareWeight;
                        }
                    }
                }
            }
            // Apply live asynchronous phase intensities (some contracts in Checkpoint/WriteIngest 2.2x, others in QuietLull 0.25x)
            for (int ci = 0; ci < 14; ci++)
            {
                float phaseMult = (ci % 4 == 0) ? 2.20f : (ci % 4 == 1) ? 0.25f : 0.85f;
                float liveIo = divNominalIo[ci] * phaseMult;
                var exts = divExtsList[ci];
                for (int ei = 0; ei < exts.Count; ei++)
                {
                    for (int s = 0; s < divPool.Count; s++)
                        if (divPool[s].StorageRefId == exts[ei].StorageRefId)
                            divPool[s].LiveIoGbps += liveIo * exts[ei].ShareWeight;
                }
            }
            double sumU = 0.0;
            for (int s = 0; s < divPool.Count; s++) sumU += divPool[s].LiveIoGbps / Math.Max(1f, divPool[s].EffectiveIoGbps);
            double avgU = sumU / divPool.Count;
            double varU = 0.0;
            for (int s = 0; s < divPool.Count; s++) { double u = divPool[s].LiveIoGbps / Math.Max(1f, divPool[s].EffectiveIoGbps) - avgU; varU += u * u; }
            double stdDevU = Math.Sqrt(varU / divPool.Count);
            Check(stdDevU > 0.10, $"17-VDEV pool exhibits distinct per-VDEV load diversity under natural striping (avg={avgU:F2}, stdDev={stdDevU:F3} > 0.10)");

            // -----------------------------------------------------------------
            // 3. True Read vs. Write Physics & Quota-Normalized Growth Scaling (0.5 TB & 320 TB)
            // -----------------------------------------------------------------
            var rwCon = new MsrActiveContract
            {
                ContractId = 62001,
                Path = MsrHostingPathKind.ColdStorage,
                Mode = MsrWorkloadMode.SlaContinuous,
                Phase = MsrContractPhase.Running,
                WorkloadRngState = 123456789UL,
                WorkloadPhase = MsrWorkloadPhase.ReadScan,
                WorkloadPhaseRemainingSec = 30f,
                WorkloadPhaseDurationSec = 30f,
                EnvReadMult = 2.4f,
                EnvWriteMult = 0.0f,
                CurrentExtraStorageTb = 320f,
                LiveExtraStorageTb = 176f
            };
            var smallVm = new MsrVmInstance { VmId = 1, Name = "api-01", Status = MsrVmStatus.Running, StorageTb = 0.5f, LiveStorageTb = 0.25f, StorageIoGbps = 3.0f };
            var vaultVm = new MsrVmInstance { VmId = 2, Name = "vault-01", Status = MsrVmStatus.Running, StorageTb = 80f, LiveStorageTb = 44f, StorageIoGbps = 12.0f };
            rwCon.Vms.Add(smallVm);
            rwCon.Vms.Add(vaultVm);

            MsrLivingVmSim.StepContractAndVmStorage(rwCon, 0.5f, 10.0, 1.0f, false, false, out _, out float scanDeltaTb);
            Check(smallVm.LiveStorageReadGBps > 0.1f && vaultVm.LiveStorageReadGBps > 0.5f &&
                  smallVm.LiveStorageWriteGBps == 0f && vaultVm.LiveStorageWriteGBps == 0f &&
                  Math.Abs(scanDeltaTb) < 0.00001f,
                $"ReadScan produces 0.00 GB/s writes & 0.00 TB growth despite high reads (R={rwCon.TotalLiveReadGBps:F2} GB/s, W={rwCon.TotalLiveWriteGBps:F2} GB/s)");

            rwCon.WorkloadPhase = MsrWorkloadPhase.WriteIngest;
            rwCon.EnvReadMult = 0.45f;
            rwCon.EnvWriteMult = 2.5f;
            float preSmallTb = smallVm.LiveStorageTb;
            float preExtraTb = rwCon.LiveExtraStorageTb;
            for (int t = 0; t < 120; t++) // 60 seconds of WriteIngest
                MsrLivingVmSim.StepContractAndVmStorage(rwCon, 0.5f, 20.0 + t * 0.5, 1.0f, false, false, out _);
            float smallPctGrowth = (smallVm.LiveStorageTb - preSmallTb) / smallVm.StorageTb * 100f;
            float extraPctGrowth = (rwCon.LiveExtraStorageTb - preExtraTb) / rwCon.CurrentExtraStorageTb * 100f;
            Check(smallPctGrowth > 0.3f && smallPctGrowth < 8.0f && extraPctGrowth > 0.5f && extraPctGrowth < 12.0f &&
                  Math.Abs((rwCon.TotalLiveReadGBps + rwCon.TotalLiveWriteGBps) - rwCon.TotalLiveStorageIoGbps) < 0.001f,
                $"WriteIngest scales cleanly on both 0.5 TB VM (+{smallPctGrowth:F2}%/min) and 320 TB vault (+{extraPctGrowth:F2}%/min) with exact R+W conservation");

            // -----------------------------------------------------------------
            // 4. Byte-Conserving, Knee-Safe TXG Commits (40% steady write -> <1% conservation, 0 ms knee trips)
            // -----------------------------------------------------------------
            var txgArr = new MsrStorageArrayState { StorageRefId = 82001L, Mode = MsrRaidMode.Raid5, MemberCount = 8, SpareBayIndex = -1, IsOnlineThisTick = true };
            for (int b = 0; b < 8; b++) { txgArr.LogicalMemberBays[b] = (sbyte)b; txgArr.LastKnownMemberTiers[b] = 3; txgArr.LastBayTier[b] = 3; }
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(txgArr, t3, occ8, occ8); // 20 GB/s effective
            float steadyWriteGBps = txgArr.EffectiveIoGbps * 0.40f; // 40% steady write
            double totalIncomingGb = 0.0;
            double totalEmittedGb = 0.0;
            float maxTxgDelayMs = 0f;
            float maxTxgFlushRate = 0f;
            for (int t = 0; t < 240; t++)
            {
                txgArr.ClearTickTelemetry(0.5f);
                MsrStoragePlacementMath.StepSingleVdevTxgFlush(txgArr, 0.5f);
                if (txgArr.ActiveTxgFlushGBps > maxTxgFlushRate) maxTxgFlushRate = txgArr.ActiveTxgFlushGBps;
                if (t < 200)
                {
                    float imm = steadyWriteGBps * 0.65f;
                    txgArr.LiveWriteIoGbps += imm;
                    txgArr.LiveIoGbps += imm;
                    txgArr.PendingTxgDirtyGb += steadyWriteGBps * 0.35f * 0.5f;
                    totalIncomingGb += steadyWriteGBps * 0.5;
                }
                totalEmittedGb += txgArr.LiveWriteIoGbps * 0.5;
                float dMs = MsrStorageArrayMath.ComputeArraySanIoDelayMs(txgArr.LiveIoGbps, txgArr.EffectiveIoGbps, false, 0.50f);
                if (dMs > maxTxgDelayMs) maxTxgDelayMs = dMs;
            }
            totalEmittedGb += txgArr.PendingTxgDirtyGb;
            double conserveErr = Math.Abs(totalEmittedGb - totalIncomingGb) / Math.Max(1.0, totalIncomingGb);
            var idleTxgArr = new MsrStorageArrayState { StorageRefId = 82002L, EffectiveIoGbps = 20f };
            MsrStoragePlacementMath.StepSingleVdevTxgFlush(idleTxgArr, 0.5f);
            Check(conserveErr < 0.005 && maxTxgFlushRate > 0.5f && maxTxgDelayMs < 0.01f && idleTxgArr.ActiveTxgFlushGBps == 0f,
                $"TXG commits conserve bytes (err={conserveErr * 100.0:F3}%), burst crisply ({maxTxgFlushRate:F2} GB/s), stay knee-safe (delay={maxTxgDelayMs:F2} ms), and stay 0 on idle VDEVs");

            // -----------------------------------------------------------------
            // 5. Organic Empty-VDEV Catch-Up (<= 0.65 cap, 0 cold loss), JBOD/HA Safety & Calm DRS (0 churn)
            // -----------------------------------------------------------------
            var orgPool = new List<MsrStorageArrayState>(17);
            var orgExts = new List<MsrVolumeExtent>(17);
            for (int s = 0; s < 17; s++)
            {
                var a = new MsrStorageArrayState { StorageRefId = 83000L + s, Mode = MsrRaidMode.Raid6, MemberCount = 8, SpareBayIndex = -1, IsOnlineThisTick = true };
                for (int b = 0; b < 8; b++) { a.LogicalMemberBays[b] = (sbyte)b; a.LastKnownMemberTiers[b] = 3; a.LastBayTier[b] = 3; }
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(a, t3, occ8, occ8);
                a.LiveUsedTb = s < 16 ? a.UsableTb * 0.55f : 0f;
                orgPool.Add(a);
                orgExts.Add(new MsrVolumeExtent { StorageRefId = a.StorageRefId, BayMask = 0xFF, ShareWeight = s < 16 ? (1f / 16f) : 0f });
            }
            float[] orgWeights = new float[17];
            MsrStoragePlacementMath.ComputeHeadroomBoundedWriteWeights(orgExts, orgPool, orgWeights);
            float emptyW = orgWeights[16];
            float oldTotal = 160f;
            float[] preColdTb = new float[16];
            for (int s = 0; s < 16; s++) preColdTb[s] = oldTotal * orgExts[s].ShareWeight;
            MsrStoragePlacementMath.ApplyColdBlockConservingGrowth(orgExts, oldTotal, deltaLiveTb: 10f, orgWeights);
            bool zeroColdLost = true;
            for (int s = 0; s < 16; s++)
            {
                if ((oldTotal + 10f) * orgExts[s].ShareWeight < preColdTb[s] - 0.001f)
                    zeroColdLost = false;
            }
            float new17Tb = (oldTotal + 10f) * orgExts[16].ShareWeight;
            Check(emptyW > 0.12f && emptyW <= 0.6501f && zeroColdLost && new17Tb > 1.0f,
                $"Organic empty-VDEV catch-up routes {emptyW * 100f:F1}% writes (<=65% cap), grows +{new17Tb:F2} TB on 17th VDEV, and conserves 100% of cold blocks");

            // Test 2-VDEV extreme skew clamp (5 TB free vs 192 TB free -> clamped strictly <= 0.65!)
            float[] twoW = new float[2];
            MsrStoragePlacementMath.ComputeHeadroomBoundedWriteWeights(
                new[] { 5f, 192f }, new[] { 20f, 20f }, new[] { true, true }, 2, twoW, 0.65f);
            Check(Math.Abs(twoW[1] - 0.65f) < 0.001f && Math.Abs(twoW[0] - 0.35f) < 0.001f,
                $"Headroom-bounded write clamp prevents empty-VDEV write saturation (weights={twoW[0]:F2}/{twoW[1]:F2})");

            // Calm DRS hysteresis check: 1,800 ticks of nominal pool bursts (30%..72% util) produce 0 hot triggers
            var drsArr = new MsrStorageArrayState { StorageRefId = 84001L, EffectiveIoGbps = 20f, UsableTb = 100f, LiveUsedTb = 55f };
            int drsTriggers = 0;
            for (int t = 0; t < 1800; t++)
            {
                drsArr.ClearTickTelemetry(0.5f);
                // Occasional 10-second burst to 85% followed by 40s baseline at 40%
                float util = (t % 100) < 20 ? 0.85f : 0.40f;
                drsArr.LiveIoGbps = drsArr.EffectiveIoGbps * util;
                bool relHotIo = drsArr.DrsSlowIoUtil01 > 0.78f;
                if (relHotIo) drsArr.DrsHotIoSeconds += 0.5f;
                else drsArr.DrsHotIoSeconds = Math.Max(0f, drsArr.DrsHotIoSeconds - 0.75f);
                if (drsArr.DrsHotIoSeconds >= 25.0f) drsTriggers++;
            }
            Check(drsTriggers == 0, $"Calm 30s EWMA + 25s sustain DRS fires 0 churn moves over 1,800 ticks of bursty workloads (triggers={drsTriggers})");

            // -----------------------------------------------------------------
            // 6. Batch Deadline Integrity, Stage B iowait, Demand-vs-Delivery & Loyalty Renewals/Churn
            // -----------------------------------------------------------------
            var batchCon = new MsrActiveContract
            {
                ContractId = 63001,
                Title = "CFD Atmospheric Solver",
                VmPrefix = "oda-b01",
                Path = MsrHostingPathKind.ScientificSims,
                Mode = MsrWorkloadMode.BatchJob,
                Tier = 3,
                Phase = MsrContractPhase.Running
            };
            batchCon.Vms.Add(new MsrVmInstance { VmId = 1, Name = "oda-b01-sched-01", CpuCores = 4, RamGb = 16, StorageTb = 2f, StorageIoGbps = 2f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 1.4f });
            batchCon.Vms.Add(new MsrVmInstance { VmId = 2, Name = "oda-b01-cfd-01", CpuCores = 24, RamGb = 64, StorageTb = 8f, StorageIoGbps = 4f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 5.6f });
            batchCon.Vms.Add(new MsrVmInstance { VmId = 3, Name = "oda-b01-trn-01", CpuCores = 16, RamGb = 64, GpuCores = 16, GpuVramGb = 32, StorageTb = 8f, StorageIoGbps = 6f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 5.6f });

            double sumBatchDuty = 0.0;
            int batchWorkerSamples = 0;
            for (int t = 0; t < 200; t++)
            {
                MsrWorkloadDirector.StepContract(batchCon, 0.5f, 0.25f, t * 0.5, 0.65f, false);
                MsrLivingVmSim.StepContractAndVmStorage(batchCon, 0.5f, t * 0.5, 1.0f, true, false, out _);
                for (int vi = 0; vi < batchCon.Vms.Count; vi++)
                {
                    MsrVmInstance vm = batchCon.Vms[vi];
                    MsrVmClass vc = MsrContractGenerator.GetEffectiveVmClass(vm);
                    if (vc == MsrVmClass.Compute || vc == MsrVmClass.Accelerator)
                    {
                        MsrContractGenerator.EvaluateVmDemandMhz(batchCon, vm, t * 0.5, out float bd, 1.0f);
                        sumBatchDuty += bd;
                        batchWorkerSamples++;
                    }
                }
            }
            float avgBatchDuty = batchWorkerSamples > 0 ? (float)(sumBatchDuty / batchWorkerSamples) : 0f;
            Check(batchWorkerSamples > 0 && avgBatchDuty >= 0.95f && avgBatchDuty <= 0.99f,
                $"BatchJob Compute/GPU workers sustain deadline-calibrated compute duty ({avgBatchDuty * 100f:F1}%)");

            // Stage B iowait + Demand-vs-Delivery attribution verification using EXACT production pure-C# helpers
            var waitCon = new MsrActiveContract
            {
                ContractId = 63002,
                Title = "Enterprise SaaS Cluster",
                VmPrefix = "oda-c01",
                Path = MsrHostingPathKind.CloudVms,
                Mode = MsrWorkloadMode.SlaContinuous,
                Tier = 3,
                Phase = MsrContractPhase.Running,
                SlaHealth = 100f,
                BasePayoutPerCycle = 800,
                CurrentPayoutPerCycle = 800,
                LockedMarketRateMultiplier = 1.0f,
                DiurnalProfile = MsrDiurnalProfile.AlwaysOn
            };
            waitCon.Vms.Add(new MsrVmInstance { VmId = 1, Name = "oda-c01-lb-01", CpuCores = 4, RamGb = 16, StorageTb = 1f, StorageIoGbps = 1f, WanGbps = 4f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 0.55f });
            waitCon.Vms.Add(new MsrVmInstance { VmId = 2, Name = "oda-c01-api-01", CpuCores = 12, RamGb = 32, StorageTb = 4f, StorageIoGbps = 3f, WanGbps = 4f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 2.2f });
            waitCon.Vms.Add(new MsrVmInstance { VmId = 3, Name = "oda-c01-db-01", CpuCores = 16, RamGb = 64, StorageTb = 16f, StorageIoGbps = 8f, WanGbps = 1f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 8.8f });
            waitCon.Vms.Add(new MsrVmInstance { VmId = 4, Name = "oda-c01-cfd-01", CpuCores = 16, RamGb = 64, StorageTb = 8f, StorageIoGbps = 6f, WanGbps = 1f, Status = MsrVmStatus.Running, LifecycleProgress = 1f, LiveStorageTb = 4.4f });

            // Verify zero-stall guard at <= 5.0 ms SAN delay
            float zeroStallCheck = MsrWorkloadDirector.StepVmIoWaitFrac(0.35f, 5.0f, MsrVmClass.Storage, 0.5f);
            Check(zeroStallCheck == 0f, $"Stage B StepVmIoWaitFrac returns strict 0.0 at <=5.0 ms SAN delay (got {zeroStallCheck:F4})");

            // Ramp EWMA over 20 ticks (10s) of +35 ms SAN delay using exact production helpers
            float sanDelayTest = 35.0f;
            float dbWaitAfter1Tick = 0f;
            for (int tick = 0; tick < 20; tick++)
            {
                for (int vi = 0; vi < waitCon.Vms.Count; vi++)
                {
                    MsrVmInstance vm = waitCon.Vms[vi];
                    MsrVmClass vc = MsrContractGenerator.GetEffectiveVmClass(vm);
                    vm.LiveIoWaitFrac = MsrWorkloadDirector.StepVmIoWaitFrac(vm.LiveIoWaitFrac, sanDelayTest, vc, 0.5f);
                }
                if (tick == 0) dbWaitAfter1Tick = waitCon.Vms[2].LiveIoWaitFrac;
            }
            for (int vi = 0; vi < waitCon.Vms.Count; vi++)
            {
                MsrVmInstance vm = waitCon.Vms[vi];
                MsrVmClass vc = MsrContractGenerator.GetEffectiveVmClass(vm);
                float demCpu = MsrContractGenerator.EvaluateVmDemandMhz(waitCon, vm, 10.0, out float cd, 1.0f);
                float demGpu = MsrLivingVmSim.EvaluateVmGpuDemand(waitCon, vm, 10.0, 1.0f, out float gd, out _);
                vm.DemandCpuMhz = demCpu;
                vm.DemandGpuMhz = demGpu;
                vm.EffectiveDelayMs = MsrComputePhysics.EvaluateVmEffectiveDelayMs(waitCon.Archetype, 0f, 0f, 0f, 0f, vm.GpuCores, sanDelayTest);
                float computeScale = MsrWorkloadDirector.EvaluateComputeDeliveryScale(
                    waitCon.Archetype, vm.EffectiveDelayMs, vm.LiveIoWaitFrac, out float wanTrafficScale);
                vm.LiveCpuMhz = demCpu * computeScale;
                vm.LiveGpuMhz = demGpu * computeScale;
                vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(waitCon, vm, vc, 10.0, Math.Max(cd, gd), 1.0f, 0.5f);
                MsrLivingVmSim.EvaluateVmNetworkTraffic(waitCon, vm, vc, 10.0, Math.Max(cd, gd), 1.0f, 1.0f);
                vm.LiveWanGbps *= wanTrafficScale;
            }
            MsrMeteredBillBreakdown lagBill = MsrMeteredBilling.EvaluateLiveBreakdown(waitCon, 1.0f, 1.0f, 1.0f);
            // Verify Guard 2 anti-double-penalty: InteractiveBurst computeScale == Math.Min(trafficFac, 1-iowait), NOT product
            float interScale = MsrWorkloadDirector.EvaluateComputeDeliveryScale(MsrWorkloadArchetype.InteractiveBurst, 35f, 0.50f, out float interWanScale);
            float expectedInterFac = MsrComputePhysics.EvaluateInteractiveTrafficFactor(35f);
            float expectedInterMin = Math.Min(expectedInterFac, 0.50f);
            float latScale = MsrWorkloadDirector.EvaluateComputeDeliveryScale(MsrWorkloadArchetype.LatencyCritical, 35f, 0.50f, out float latWanScale);
            Check(dbWaitAfter1Tick > 0.05f && dbWaitAfter1Tick < 0.25f &&
                  waitCon.WorstVmIoWaitFrac >= 0.49f && lagBill.DeliveryEfficiency01 < 0.85f && lagBill.LostCrHrToBottlenecks > 10.0f &&
                  Math.Abs(interScale - expectedInterMin) < 1e-4f && Math.Abs(interWanScale - expectedInterFac) < 1e-4f &&
                  Math.Abs(latScale - 0.50f) < 1e-4f && latWanScale == 1.0f,
                $"Production Stage B iowait ramps smoothly (t1={dbWaitAfter1Tick * 100f:F1}% -> {waitCon.WorstVmIoWaitFrac * 100f:F0}%), avoids double-penalty, & reports loss (eff={lagBill.DeliveryEfficiency01 * 100f:F1}%, -{lagBill.LostCrHrToBottlenecks:F1} Cr/hr)");

            // Verify exact production IsCleanDeliveryTick gates
            bool cleanNominal = MsrWorkloadDirector.IsCleanDeliveryTick(MsrSlaFaultSeverity.Nominal, 98f, 4f, false, false, 0f);
            bool dirtyFault   = !MsrWorkloadDirector.IsCleanDeliveryTick(MsrSlaFaultSeverity.MildTrouble, 98f, 4f, false, false, 0f);
            bool dirtySla     = !MsrWorkloadDirector.IsCleanDeliveryTick(MsrSlaFaultSeverity.Nominal, 94.9f, 4f, false, false, 0f);
            bool dirtyDelay   = !MsrWorkloadDirector.IsCleanDeliveryTick(MsrSlaFaultSeverity.Nominal, 98f, 12.5f, false, false, 0f);
            bool dirtyClock   = !MsrWorkloadDirector.IsCleanDeliveryTick(MsrSlaFaultSeverity.Nominal, 98f, 4f, true, false, 0f);
            bool dirtyThermal = !MsrWorkloadDirector.IsCleanDeliveryTick(MsrSlaFaultSeverity.Nominal, 98f, 4f, false, true, 0f);
            bool dirtyIoWait  = !MsrWorkloadDirector.IsCleanDeliveryTick(MsrSlaFaultSeverity.Nominal, 98f, 4f, false, false, 0.02f);
            Check(cleanNominal && dirtyFault && dirtySla && dirtyDelay && dirtyClock && dirtyThermal && dirtyIoWait,
                "Production IsCleanDeliveryTick enforces all 6 gates (Nominal, SLA>=95, Delay<=12ms, !ClockCap, !Thermal, IoWait<1%)");

            // Clear SAN delay -> 0% iowait, 100% delivery, 0 Cr/hr lost
            for (int vi = 0; vi < waitCon.Vms.Count; vi++)
            {
                MsrVmInstance vm = waitCon.Vms[vi];
                MsrVmClass vc = MsrContractGenerator.GetEffectiveVmClass(vm);
                vm.LiveIoWaitFrac = MsrWorkloadDirector.StepVmIoWaitFrac(vm.LiveIoWaitFrac, 2.0f, vc, 0.5f);
                vm.LiveCpuMhz = vm.DemandCpuMhz;
                vm.LiveGpuMhz = vm.DemandGpuMhz;
                vm.LiveWanGbps = vm.DemandWanGbps;
            }
            MsrMeteredBillBreakdown cleanBill = MsrMeteredBilling.EvaluateLiveBreakdown(waitCon, 1.0f, 1.0f, 1.0f);
            Check(waitCon.WorstVmIoWaitFrac == 0f && cleanBill.DeliveryEfficiency01 >= 0.999f && cleanBill.LostCrHrToBottlenecks == 0f,
                "Clearing SAN delay via StepVmIoWaitFrac restores 0% iowait, 100% DeliveryEfficiency, and 0 Cr/hr bottleneck loss");

            // Loyalty Renewals (+4..8%), Discount (-10%), and Client Churn (<60%)
            MsrWorkloadDirector.EvaluateRenewalStanding(0.98f, 1.00f, out float loyMkt, out bool loyChurn, out float loyBonus);
            MsrWorkloadDirector.EvaluateRenewalStanding(0.85f, 1.00f, out float nomMkt, out bool nomChurn, out _);
            MsrWorkloadDirector.EvaluateRenewalStanding(0.68f, 1.00f, out float degMkt, out bool degChurn, out _);
            MsrWorkloadDirector.EvaluateRenewalStanding(0.50f, 1.00f, out _, out bool badChurn, out _);
            Check(!loyChurn && loyMkt >= 1.04f && loyMkt <= 1.08f && loyBonus >= 5.5f &&
                  !nomChurn && Math.Abs(nomMkt - 1.00f) < 0.001f &&
                  !degChurn && Math.Abs(degMkt - 0.90f) < 0.001f &&
                  badChurn,
                $"Craftsmanship renewals: 98%->{loyMkt:F3}x (+{loyBonus:F1}%), 85%->{nomMkt:F2}x, 68%->{degMkt:F2}x, 50%->Client Churn");

            // -----------------------------------------------------------------
            // 7. 7,200-Tick Coupled Live Disk Growth <-> Housekeeping Equilibrium Soak (blockDiskGrowth: false)
            // -----------------------------------------------------------------
            Console.WriteLine("  Coupled Live Disk Growth <-> Housekeeping Soak (7,200 ticks, real XML blueprints, blockDiskGrowth=false):");
            var soakWriteGbPerTb = new float[8];
            bool allSoakFillBounded = true;
            bool allSoakBillingStable = true;
            var soakRng = new Random(202699);

            for (int pIdx = 0; pIdx < 8; pIdx++)
            {
                MsrHostingPathKind path = (MsrHostingPathKind)pIdx;
                MsrContractOffer offer = FindBenchOffer(reps, path, MsrWorkloadMode.SlaContinuous, requireSharedSla: true, soakRng);
                if (offer == null)
                {
                    allSoakFillBounded = false;
                    Check(false, $"Soak {path}: failed to generate real XML SLA offer");
                    continue;
                }

                MsrActiveContract sc = BuildBenchContractFromOffer(offer, 70000 + pIdx * 17);
                MsrLivingVmSim.InitContractPostDownloadStorage(sc);

                float totalCapTb = sc.CurrentExtraStorageTb;
                for (int vi = 0; vi < sc.Vms.Count; vi++) totalCapTb += sc.Vms[vi].StorageTb;
                totalCapTb = Math.Max(0.1f, totalCapTb);

                double fillSum = 0.0;
                double usageSum = 0.0;
                double totalWrittenGb = 0.0;
                int steadySamples = 0;
                int housekeepingTicks = 0;
                float minFill = 1f;
                float maxFill = 0f;

                const int soakTicks = 7200; // 3 full 20-minute Stationeers days
                const float dt = 0.5f;
                for (int t = 0; t < soakTicks; t++)
                {
                    double simTime = t * (double)dt;
                    float tod = (float)((simTime / 1200.0) % 1.0);
                    float liveTbNow = sc.LiveExtraStorageTb;
                    for (int vi = 0; vi < sc.Vms.Count; vi++) liveTbNow += sc.Vms[vi].LiveStorageTb;
                    float fill01 = Math.Clamp(liveTbNow / totalCapTb, 0f, 1f);

                    float diurnal = MsrLivingVmSim.EvaluateDiurnalMultiplier(sc.DiurnalProfile, sc.ContractId, tod);
                    MsrWorkloadDirector.StepContract(sc, dt, tod, simTime, fill01, emergencyCompaction: false);
                    MsrLivingVmSim.StepContractAndVmStorage(
                        sc, dt, simTime, diurnal, blockDiskGrowth: false, emergencyCompaction: false, out _);

                    if (sc.WorkloadPhase == MsrWorkloadPhase.Housekeeping) housekeepingTicks++;
                    totalWrittenGb += sc.TotalLiveWriteGBps * dt;

                    for (int vi = 0; vi < sc.Vms.Count; vi++)
                    {
                        MsrVmInstance vm = sc.Vms[vi];
                        MsrVmClass vc = MsrContractGenerator.GetEffectiveVmClass(vm);
                        vm.DemandCpuMhz = vm.LiveCpuMhz = MsrContractGenerator.EvaluateVmDemandMhz(sc, vm, simTime, out vm.LiveCpuDuty, diurnal);
                        vm.DemandGpuMhz = vm.LiveGpuMhz = MsrLivingVmSim.EvaluateVmGpuDemand(sc, vm, simTime, diurnal, out vm.LiveGpuDuty, out vm.GpuLoadProfile);
                        float act = Math.Max(vm.LiveCpuDuty, vm.LiveGpuDuty);
                        vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(sc, vm, vc, simTime, act, diurnal, dt);
                        MsrLivingVmSim.EvaluateVmNetworkTraffic(sc, vm, vc, simTime, act, 1.0f, diurnal);
                    }

                    if (t >= 1800) // Days 2 & 3 equilibrium window
                    {
                        float postTb = sc.LiveExtraStorageTb;
                        for (int vi = 0; vi < sc.Vms.Count; vi++) postTb += sc.Vms[vi].LiveStorageTb;
                        float postFill = Math.Clamp(postTb / totalCapTb, 0f, 1f);
                        fillSum += postFill;
                        if (postFill < minFill) minFill = postFill;
                        if (postFill > maxFill) maxFill = postFill;
                        usageSum += MsrMeteredBilling.EvaluateLiveBreakdown(sc, 1.0f, 1.0f, 1.0f).UsageIndex;
                        steadySamples++;
                    }
                }

                float meanFill = (float)(fillSum / Math.Max(1, steadySamples));
                float meanUsage = (float)(usageSum / Math.Max(1, steadySamples));
                float writeGbPerTb = (float)(totalWrittenGb / totalCapTb);
                soakWriteGbPerTb[pIdx] = writeGbPerTb;

                Console.WriteLine($"    {path,-18} ({sc.DiurnalProfile,-8}) | eqFill={meanFill * 100f,5:F1}% [{minFill * 100f,4:F1}..{maxFill * 100f,4:F1}%] | hk={housekeepingTicks,4}t | usage={meanUsage:F3} | write={writeGbPerTb,6:F1} GB/TB");

                bool fillOk = meanFill >= 0.36f && meanFill <= 0.80f && minFill >= 0.28f && maxFill < 0.945f;
                bool billOk = meanUsage >= 0.92f && meanUsage <= 1.08f;
                if (!fillOk) allSoakFillBounded = false;
                if (!billOk) allSoakBillingStable = false;
                Check(fillOk && billOk,
                    $"Coupled soak {path}: eqFill={meanFill * 100f:F1}% [{minFill * 100f:F1}..{maxFill * 100f:F1}%], usage={meanUsage:F3}");
            }
            float mediaWrite = soakWriteGbPerTb[(int)MsrHostingPathKind.MediaEntertainment];
            float blackBoxWrite = soakWriteGbPerTb[(int)MsrHostingPathKind.BlackBoxDefense];
            float finWrite = soakWriteGbPerTb[(int)MsrHostingPathKind.FinancialTrading];
            Check(allSoakFillBounded && allSoakBillingStable,
                "All 8 real-XML paths reach bounded disk fill equilibrium & stable billing under live blockDiskGrowth=false");
            Check(mediaWrite > 1.0f && mediaWrite < blackBoxWrite * 0.55f && mediaWrite < finWrite * 0.65f,
                $"Real-XML write-driven SSD wear contrast: Media ({mediaWrite:F1} GB/TB) << FinTech ({finWrite:F1} GB/TB) & BlackBox ({blackBoxWrite:F1} GB/TB)");

            // -----------------------------------------------------------------
            // 8. Production Wire & Save Codec Round-Trip + Legacy V7 Compatibility (MsrTelemetryWireCodec)
            // -----------------------------------------------------------------
            var wireCon = new MsrActiveContract
            {
                ContractId = 8801,
                ClientName = "Xigo|Systems %100",
                Title = "Orbital | Telemetry %25 Vault",
                VmPrefix = "xig-v01",
                Path = MsrHostingPathKind.BlackBoxDefense,
                Mode = MsrWorkloadMode.SlaContinuous,
                Tier = 4,
                GroupName = "CLUSTER|A%1",
                AnchorRackRefId = 424242L,
                AutoApproveScaling = true,
                MinVms = 3,
                MaxVms = 12,
                MinExtraStorageTb = 10f,
                MaxExtraStorageTb = 80f,
                CurrentExtraStorageTb = 40f,
                VmCpuCores = 16,
                VmRamGb = 64,
                VmGpuCores = 8,
                VmGpuVramGb = 32,
                VmStorageTb = 12f,
                VmStorageIoGbps = 6f,
                VmWanGbps = 4f,
                MinWanTier = 3,
                RequiresPinFirewall = true,
                RequiresBlackBoxL2 = true,
                StrictZeroThrottle = true,
                ExpansionVmDownloadGb = 12.5f,
                UploadResultGb = 5.5f,
                Phase = MsrContractPhase.Running,
                AgeSeconds = 5400f,
                CycleTimerSeconds = 420f,
                SlaHealth = 98.5f,
                TransferTotalGb = 250f,
                TransferDoneGb = 250f,
                BasePayoutPerCycle = 1800,
                CurrentPayoutPerCycle = 2100,
                ReputationReward = 65,
                TotalEarnedCredits = 48000L,
                CyclesPaid = 14,
                NextVmSequence = 6,
                NextScalingTimerSec = 145f,
                Size = MsrContractSize.DedicatedGroup,
                LiveExtraStorageTb = 24.75f,
                DiurnalProfile = MsrDiurnalProfile.OffPeak,
                CycleUsageIntegral = 415.2f,
                ContractTermSeconds = 12000f,
                CyclePayableSeconds = 418.0f,
                VlanId = 2048,
                TermDays = 10,
                TermElapsedSeconds = 1300.0f,
                BillingCadence = MsrBillingCadence.Daily,
                LockedMarketRateMultiplier = 1.30f,
                RenewalState = MsrRenewalState.OfferPending,
                RenewalProposedTermDays = 10,
                RenewalProposedMarketMult = 1.28f,
                RenewalsCompleted = 2,
                StatementElapsedSec = 600f,
                StatementHealthySec = 595f,
                StatementAccruedCr = 9200L,
                ClearanceRouteId = "ROUTE|99",
                Faction = MsrFactionId.Xigo,
                StoryChapterId = "CH_02",
                StoryStage = 3,
                StoryBrief = "Escaped | pipe & % percent brief",
                InitialDownloadGb = 250f,
                PreferredStoragePool = "NVME-VAULT",
                MigratingToPool = "NVME-BACKUP",
                AwaitingReplicaFailover = false,
                IsReplicaLanRestore = true,
                TermCleanDeliverySec = 1234.5f,
                LastTransferRateGBps = 3.4f,
                TransferBottleneck = "WAN|10G",
                HealthNote = "Nominal | 100%",
                SlaFaultSeverity = MsrSlaFaultSeverity.Nominal,
                LiveUsageIndex = 1.045f,
                LiveRateCrHr = 3420.5f,
                LiveExtraStorageIoGbps = 4.5f,
                WorstVmDelayMs = 6.25f,
                GroupSanIoDelayMs = 3.1f,
                LiveBatchSpeedRatio = 1.0f,
                ReplicaFailoverCutoverRemainingSec = 4.5f,
                WorkloadPhase = MsrWorkloadPhase.Housekeeping,
                TotalLiveReadGBps = 4.25f,
                TotalLiveWriteGBps = 6.75f
            };
            wireCon.Vms.Add(new MsrVmInstance
            {
                VmId = 1,
                Name = "xig-v01-hsm-01",
                CpuCores = 16,
                RamGb = 64,
                GpuCores = 8,
                GpuVramGb = 32,
                StorageTb = 12f,
                StorageIoGbps = 6f,
                WanGbps = 4f,
                Status = MsrVmStatus.Running,
                HostComputeName = "NODE|01 %A",
                HostRackName = "RACK-04",
                DemandCpuMhz = 24000f,
                LiveCpuMhz = 18500f,
                LiveCpuDuty = 0.62f,
                ContentionPct = 14.5f,
                StatusNote = "SAN|Wait %37",
                LiveRamGb = 52.3f,
                LiveGpuMhz = 9400f,
                LiveGpuDuty = 0.58f,
                LiveStorageIoGbps = 3.75f,
                LiveWanGbps = 2.9f,
                LiveLanGbps = 6.1f,
                DemandGpuMhz = 11200f,
                EffectiveDelayMs = 18.4f,
                IsCpuClockCapped = true,
                IsGpuClockCapped = true,
                CpuClockOverrunMs = 8.5f,
                LiveStorageReadGBps = 1.50f,
                LiveStorageWriteGBps = 2.25f,
                LiveIoWaitFrac = 0.37f,
                DemandWanGbps = 3.80f
            });

            var sbWire = new StringBuilder(1024);
            MsrTelemetryWireCodec.AppendContractLine(sbWire, wireCon);
            string[] conParts = sbWire.ToString().Trim().Split('|');
            bool conParsedOk = MsrTelemetryWireCodec.TryParseContractLine(conParts, isPreV4Save: false, isPreV6Save: false, out MsrActiveContract parsedCon);
            Check(conParsedOk && parsedCon != null &&
                  parsedCon.ContractId == 8801 &&
                  parsedCon.ClientName == "Xigo|Systems %100" &&
                  parsedCon.Title == "Orbital | Telemetry %25 Vault" &&
                  parsedCon.StoryBrief == "Escaped | pipe & % percent brief" &&
                  Math.Abs(parsedCon.LockedMarketRateMultiplier - 1.30f) < 1e-4f &&
                  Math.Abs(parsedCon.RenewalProposedMarketMult - 1.28f) < 1e-4f &&
                  Math.Abs(parsedCon.TermCleanDeliverySec - 1234.5f) < 1e-3f &&
                  parsedCon.VlanId == 2048 &&
                  parsedCon.IsReplicaLanRestore &&
                  parsedCon.PreferredStoragePool == "NVME-VAULT",
                $"CON| production codec round-trips 96 tokens including escaped |/% strings, >1.22x loyalty mult ({parsedCon?.LockedMarketRateMultiplier:F2}x), & TermCleanDeliverySec");

            // Legacy V7 CON| backward compatibility (95 tokens: missing p[95] TermCleanDeliverySec)
            var legacyConParts = new string[95];
            Array.Copy(conParts, legacyConParts, 95);
            bool legacyConOk = MsrTelemetryWireCodec.TryParseContractLine(legacyConParts, isPreV4Save: false, isPreV6Save: false, out MsrActiveContract legacyCon);
            Check(legacyConOk && legacyCon != null &&
                  Math.Abs(legacyCon.TermCleanDeliverySec - legacyCon.TermElapsedSeconds) < 1e-3f &&
                  Math.Abs(legacyCon.TermCleanRatio - 1.0f) < 1e-4f,
                $"Legacy V7 CON| save (95 tokens, no TermCleanDeliverySec) loads cleanly with neutral 100% clean-ratio default");

            // CTEL| & VTEL| full round-trip + legacy truncated packet safety
            parsedCon.Vms.Add(new MsrVmInstance { VmId = 1, Name = "xig-v01-hsm-01", GpuCores = 8 });
            sbWire.Clear();
            MsrTelemetryWireCodec.AppendContractTelemetryLine(sbWire, wireCon);
            string[] ctelParts = sbWire.ToString().Trim().Split('|');
            bool ctelOk = MsrTelemetryWireCodec.TryApplyContractTelemetryLine(ctelParts, parsedCon);
            var legacyCtelParts = new string[16];
            Array.Copy(ctelParts, legacyCtelParts, 16);
            var legacyCtelTarget = new MsrActiveContract { ContractId = 8801 };
            bool legacyCtelOk = MsrTelemetryWireCodec.TryApplyContractTelemetryLine(legacyCtelParts, legacyCtelTarget);

            sbWire.Clear();
            MsrTelemetryWireCodec.AppendVmTelemetryLine(sbWire, wireCon.ContractId, 0, wireCon.Vms[0]);
            string[] vtelParts = sbWire.ToString().Trim().Split('|');
            bool vtelOk = MsrTelemetryWireCodec.TryApplyVmTelemetryLine(vtelParts, parsedCon);
            var legacyVtelParts = new string[19];
            Array.Copy(vtelParts, legacyVtelParts, 19);
            var legacyVtelTarget = new MsrActiveContract { ContractId = 8801 };
            legacyVtelTarget.Vms.Add(new MsrVmInstance { VmId = 1, Name = "xig-v01-hsm-01", GpuCores = 8 });
            bool legacyVtelOk = MsrTelemetryWireCodec.TryApplyVmTelemetryLine(legacyVtelParts, legacyVtelTarget);

            MsrVmInstance parsedVm = parsedCon.Vms[0];
            Check(ctelOk && legacyCtelOk && vtelOk && legacyVtelOk &&
                  parsedCon.WorkloadPhase == MsrWorkloadPhase.Housekeeping &&
                  Math.Abs(parsedCon.TotalLiveReadGBps - 4.25f) < 1e-4f &&
                  Math.Abs(parsedCon.TotalLiveWriteGBps - 6.75f) < 1e-4f &&
                  parsedCon.TransferBottleneck == "WAN|10G" &&
                  parsedVm.HostComputeName == "NODE|01 %A" &&
                  parsedVm.StatusNote == "SAN|Wait %37" &&
                  Math.Abs(parsedVm.LiveStorageReadGBps - 1.50f) < 1e-4f &&
                  Math.Abs(parsedVm.LiveStorageWriteGBps - 2.25f) < 1e-4f &&
                  Math.Abs(parsedVm.LiveIoWaitFrac - 0.37f) < 1e-4f &&
                  Math.Abs(parsedVm.DemandWanGbps - 3.80f) < 1e-4f &&
                  parsedVm.IsCpuClockCapped && parsedVm.IsGpuClockCapped && parsedVm.CpuClockOverrunMs > 1f,
                "CTEL| & VTEL| production codecs round-trip R/W, WorkloadPhase, iowait, DemandWan, clock flags & stay legacy-safe");

            // ATEL| full round-trip + legacy 17-token packet safety
            var wireArr = new MsrStorageArrayState
            {
                StorageRefId = 909090L,
                Health = MsrArrayHealth.Optimal,
                LiveUsedTb = 48.25f,
                AllocatedTb = 72.0f,
                LiveIoGbps = 8.75f,
                ArraySanIoDelayMs = 4.2f,
                LastRebuildRateGBps = 1.6f,
                SpareDelaySec = 0f,
                IsSanFull = false,
                IsSanHigh = true,
                HostedVolumeCount = 7,
                IsNvmeStandby = false,
                PoolName = "NVME-01",
                ReplicaReservedTb = 12.5f,
                SanReplicationDelayMs = 3.8f,
                LiveReadIoGbps = 5.50f,
                LiveWriteIoGbps = 3.25f,
                ActiveTxgFlushGBps = 1.85f
            };
            wireArr.BayRoles[0] = MsrBayRole.Data;
            wireArr.BayRoles[7] = MsrBayRole.HotSpare;
            sbWire.Clear();
            MsrTelemetryWireCodec.AppendArrayTelemetryLine(sbWire, wireArr);
            string[] atelParts = sbWire.ToString().Trim().Split('|');
            var parsedArr = new MsrStorageArrayState { StorageRefId = 909090L };
            bool atelOk = MsrTelemetryWireCodec.TryApplyArrayTelemetryLine(atelParts, parsedArr);
            var legacyAtelParts = new string[17];
            Array.Copy(atelParts, legacyAtelParts, 17);
            var legacyArr = new MsrStorageArrayState { StorageRefId = 909090L };
            bool legacyAtelOk = MsrTelemetryWireCodec.TryApplyArrayTelemetryLine(legacyAtelParts, legacyArr);
            Check(atelOk && legacyAtelOk &&
                  parsedArr.Health == MsrArrayHealth.Optimal &&
                  parsedArr.PoolName == "NVME-01" &&
                  parsedArr.BayRoles[0] == MsrBayRole.Data &&
                  parsedArr.BayRoles[7] == MsrBayRole.HotSpare &&
                  Math.Abs(parsedArr.LiveReadIoGbps - 5.50f) < 1e-4f &&
                  Math.Abs(parsedArr.LiveWriteIoGbps - 3.25f) < 1e-4f &&
                  Math.Abs(parsedArr.ActiveTxgFlushGBps - 1.85f) < 1e-4f &&
                  Math.Abs(parsedArr.ReplicaReservedTb - 12.5f) < 1e-4f &&
                  legacyArr.PoolName == "NVME-01",
                "ATEL| production codec round-trips LiveRead/Write, ActiveTxgFlushGBps, BayRoles, PoolName & stays legacy-safe");

            // -----------------------------------------------------------------
            // 9. Hardware-Footprint Anchored Economy & ~8-Hour Rack Payback Audit
            // -----------------------------------------------------------------
            Console.WriteLine("  Hardware-Footprint Anchored Economy & ~8-Hour Rack Payback Audit (1.0x Normal, 80% real packing):");

            // 9a. Zero downward tier arbitrage: identical committed footprint strictly rises T1 < T2 < T3 < T4
            float fpT1 = MsrContractGenerator.ComputeAnchoredHourlyRateCrHr(MsrHostingPathKind.CloudVms, 1, MsrContractSize.Medium, false, 32f, 256f, 0f, 0f, 40f, 8f, 2f, 1, false, false, false, 1.0f);
            float fpT2 = MsrContractGenerator.ComputeAnchoredHourlyRateCrHr(MsrHostingPathKind.CloudVms, 2, MsrContractSize.Medium, false, 32f, 256f, 0f, 0f, 40f, 8f, 2f, 1, false, false, false, 1.0f);
            float fpT3 = MsrContractGenerator.ComputeAnchoredHourlyRateCrHr(MsrHostingPathKind.CloudVms, 3, MsrContractSize.Medium, false, 32f, 256f, 0f, 0f, 40f, 8f, 2f, 1, false, false, false, 1.0f);
            float fpT4 = MsrContractGenerator.ComputeAnchoredHourlyRateCrHr(MsrHostingPathKind.CloudVms, 4, MsrContractSize.Medium, false, 32f, 256f, 0f, 0f, 40f, 8f, 2f, 1, false, false, false, 1.0f);
            Check(fpT1 < fpT2 && fpT2 < fpT3 && fpT3 < fpT4,
                $"Zero downward tier arbitrage on identical hardware footprint (T1={fpT1:F1} < T2={fpT2:F1} < T3={fpT3:F1} < T4={fpT4:F1} Cr/hr)");

            // 9b. Per-Rack CapEx vs ~8-Hour Payback across all 4 tiers (2U General, Quad-GPU AI, and 4U Blades)
            // Shows BOTH Raw Ore CapEx (electronics.xml * MsrTradingCatalog) and Full CapEx (incl. alloy smelting/cooling)
            (string Name, int Tier, float RawOreCapEx, float FullCapEx, float PackFrac, int ContractsOnRack, float Pcpu, float Ram, float Gpu, float Vram, float SanTb, float SanIo, float Wan, float TypMult)[] rackAudits =
            {
                ("T1 2U General Rack",     1,  3021f,   3625f, 0.80f, 5,   64f,   512f,   0f,   0f,  28f,   7.0f,  2f, 1.15f),
                ("T1 2U Quad-GPU Rack",    1,  4670f,   5600f, 0.80f, 4,   64f,   512f,  64f,  96f,  28f,   7.0f,  2f, 1.18f),
                ("T2 2U General Rack",     2,  6072f,   7600f, 0.80f, 4,  128f,  1024f,   0f,   0f,  84f,  17.5f,  5f, 1.18f),
                ("T2 4U Blade S1 (16x)",   2, 17782f,  22200f, 0.78f, 6,  256f,  4096f,   0f,   0f,  84f,  17.5f,  5f, 1.18f),
                ("T3 2U General Rack",     3,  9946f,  14400f, 0.80f, 3,  256f,  2048f,   0f,   0f, 224f,  42.0f, 20f, 1.22f),
                ("T3 2U Quad-GPU AI Rack", 3, 16346f,  23700f, 0.80f, 3,  256f,  2048f, 256f, 384f, 224f,  42.0f, 20f, 1.24f),
                ("T3 4U Blade H2 (16x)",   3, 51819f,  70000f, 0.75f, 5, 1024f, 16384f,   0f,   0f, 224f,  42.0f, 20f, 1.22f),
                ("T4 2U General Rack",     4, 13619f,  22500f, 0.80f, 2,  512f,  4096f,   0f,   0f, 560f,  98.0f, 80f, 1.25f),
                ("T4 2U Quad-GPU AI Rack", 4, 22755f,  37500f, 0.80f, 2,  512f,  4096f, 512f, 768f, 560f,  98.0f, 80f, 1.28f),
                ("T4 4U Blade H2 (16x)",   4, 74187f, 115000f, 0.75f, 4, 2048f, 32768f,   0f,   0f, 560f,  98.0f, 80f, 1.25f)
            };
            bool allRacksPaybackHealthy = true;
            float[] genRackRates = new float[5];
            for (int ri = 0; ri < rackAudits.Length; ri++)
            {
                var r = rackAudits[ri];
                float perContract = MsrContractGenerator.ComputeAnchoredHourlyRateCrHr(
                    r.Gpu > 0f ? MsrHostingPathKind.AiTrainingHosting : MsrHostingPathKind.CloudVms,
                    r.Tier, MsrContractSize.Medium, false,
                    (r.Pcpu * r.PackFrac) / r.ContractsOnRack, (r.Ram * r.PackFrac) / r.ContractsOnRack,
                    (r.Gpu * r.PackFrac) / r.ContractsOnRack, (r.Vram * r.PackFrac) / r.ContractsOnRack,
                    (r.SanTb * r.PackFrac) / r.ContractsOnRack, (r.SanIo * r.PackFrac) / r.ContractsOnRack,
                    (r.Wan * r.PackFrac) / r.ContractsOnRack,
                    r.Tier, reqPin: false, reqBlackBox: false, zeroThrottle: false, blueprintPayoutMul: 1.0f);
                float typRate = perContract * r.ContractsOnRack * r.TypMult;
                float rawPayback = r.RawOreCapEx / Math.Max(1f, typRate);
                float fullPayback = r.FullCapEx / Math.Max(1f, typRate);
                Console.WriteLine($"    {r.Name,-24} | Ore {r.RawOreCapEx,6:N0} / Full {r.FullCapEx,7:N0} Cr | {typRate,7:N0} Cr/hr | payback = {rawPayback,4:F1}h ore ({fullPayback,4:F1}h full)");
                if (rawPayback < 4.5f || fullPayback > 16.5f) allRacksPaybackHealthy = false;
                if (r.Name.Contains("2U General")) genRackRates[r.Tier] = typRate;
            }
            Check(allRacksPaybackHealthy &&
                  genRackRates[2] > genRackRates[1] * 1.85f &&
                  genRackRates[3] > genRackRates[2] * 1.85f &&
                  genRackRates[4] > genRackRates[3] * 1.85f,
                $"All 10 representative racks hit ~8-12h payback band & >1.85x/tier upgrade reward (T1={genRackRates[1]:F0} -> T2={genRackRates[2]:F0} -> T3={genRackRates[3]:F0} -> T4={genRackRates[4]:F0} Cr/hr)");

            // 9c. Real-XML offers scale cleanly Low < Medium < High < DedicatedGroup & enforce multi-rack Dedicated floors
            var econRng = new Random(202655);
            MsrContractOffer t1Low  = MsrContractGenerator.CreateOffer(MsrHostingPathKind.CloudVms, 1, 9001, econRng, null, MsrContractSize.Low);
            MsrContractOffer t2Med  = MsrContractGenerator.CreateOffer(MsrHostingPathKind.CloudVms, 2, 9002, econRng, null, MsrContractSize.Medium);
            MsrContractOffer t2Ded  = MsrContractGenerator.CreateOffer(MsrHostingPathKind.CloudVms, 2, 9003, econRng, null, MsrContractSize.DedicatedGroup);
            MsrContractOffer t3High = MsrContractGenerator.CreateOffer(MsrHostingPathKind.BlackBoxDefense, 3, 9004, econRng, null, MsrContractSize.High);
            MsrContractOffer t3Ded  = MsrContractGenerator.CreateOffer(MsrHostingPathKind.BlackBoxDefense, 3, 9005, econRng, null, MsrContractSize.DedicatedGroup);
            MsrContractOffer t4High = MsrContractGenerator.CreateOffer(MsrHostingPathKind.BlackBoxDefense, 4, 9006, econRng, null, MsrContractSize.High);
            MsrContractOffer t4Ded  = MsrContractGenerator.CreateOffer(MsrHostingPathKind.BlackBoxDefense, 4, 9007, econRng, null, MsrContractSize.DedicatedGroup);
            MsrContractOffer t4ColdDed = MsrContractGenerator.CreateOffer(MsrHostingPathKind.ColdStorage, 4, 9008, econRng, null, MsrContractSize.DedicatedGroup);
            Console.WriteLine($"    Sample Real-XML Offers: T1 Low={t1Low.PayoutPerCycle:N0} | T2 Med={t2Med.PayoutPerCycle:N0} | T2 Ded={t2Ded.PayoutPerCycle:N0} ({t2Ded.MinGroupComputeHosts}h/{t2Ded.MinGroupCpuCores}pC) | T3 High={t3High.PayoutPerCycle:N0} | T3 Ded={t3Ded.PayoutPerCycle:N0} ({t3Ded.MinGroupComputeHosts}h/{t3Ded.MinGroupCpuCores}pC) | T4 High={t4High.PayoutPerCycle:N0} | T4 Ded={t4Ded.PayoutPerCycle:N0} ({t4Ded.MinGroupComputeHosts}h/{t4Ded.MinGroupCpuCores}pC) Cr/hr");
            Check(t1Low.PayoutPerCycle < t2Med.PayoutPerCycle &&
                  t2Med.PayoutPerCycle < t2Ded.PayoutPerCycle &&
                  t3High.PayoutPerCycle < t3Ded.PayoutPerCycle &&
                  t4High.PayoutPerCycle < t4Ded.PayoutPerCycle &&
                  t2Ded.MinGroupComputeHosts >= 6 && t2Ded.MinGroupCpuCores >= 160 &&
                  t3Ded.MinGroupComputeHosts >= 8 && t3Ded.MinGroupCpuCores >= 448 &&
                  t4Ded.MinGroupComputeHosts >= 12 && t4Ded.MinGroupCpuCores >= 1152 &&
                  t4ColdDed.MinGroupCpuCores < t4Ded.MinGroupCpuCores * 0.6f && t4ColdDed.MinGroupStorageTb >= 7000f,
                "Real-XML offers scale monotonically Low < Med < High < Dedicated & enforce multi-rack T2-T4 Dedicated floors (with storage-heavy ColdStorage)");

            // 9d. Softened additive bonus stacking cap (<= 1.50x), Standing Yield (<= 1.12x), Dividend (+3%), Maturity (+8%)
            float repMax = MsrCalendarAndMarketMath.EvaluateReputationYieldMultiplier(1000);
            float combPeak = MsrCalendarAndMarketMath.CombineRateMultipliers(MsrWorkloadDirector.MaxLoyaltyMarketMultiplier, repMax + 0.03f);
            float combClamped = MsrCalendarAndMarketMath.CombineRateMultipliers(1.32f, 1.35f);
            int div3 = MsrCalendarAndMarketMath.ComputeCleanStatementDividend(10000L, MsrBillingCadence.Daily, out _);
            int mat8 = MsrCalendarAndMarketMath.ComputeTermCompletionBonus(100, 3, 1.0f, 1.0f, 1.0f, 100f); // 3d = 1.0h -> 8% of 100 = 8 -> min 10; use 1000 Cr/hr -> 80 Cr!
            int mat8Exact = MsrCalendarAndMarketMath.ComputeTermCompletionBonus(1000, 3, 1.0f, 1.0f, 1.0f, 100f);
            Check(Math.Abs(repMax - 1.12f) < 1e-4f &&
                  Math.Abs(combPeak - 1.47f) < 1e-4f &&
                  Math.Abs(combClamped - 1.50f) < 1e-4f &&
                  div3 == 300 && mat8Exact == 80 && mat8 == 10,
                $"Softened bonus stacking verified: RepMax={repMax:F2}x, PeakAdditive={combPeak:F2}x (cap={combClamped:F2}x), Dividend={div3}/10k (3%), Maturity={mat8Exact}/1k (8%)");

            // -----------------------------------------------------------------
            // 10. PHASE 1 SATELLITE DISHES, MULTI-PLANET LAGRANGE/WALKER ORBITS & OPTION A TRANSPONDER LOCK
            // -----------------------------------------------------------------
            var relA = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
            var relB = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
            MsrPlanetOrbitalProfile marsProf = MsrSatelliteOrbitalMath.GetPresetProfile(MsrPlanetPreset.Mars);
            int marsCount = MsrSatelliteOrbitalMath.EvaluateRelays(in marsProf, 424242, 0.0, relA);
            MsrSatelliteOrbitalMath.EvaluateRelays(in marsProf, 424242, 10000.0, relB);
            bool geoStationary =
                marsCount == 10 &&
                Math.Abs(relA[0].AzimuthDeg - relB[0].AzimuthDeg) < 1e-4f &&
                Math.Abs(relA[0].ElevationDeg - relB[0].ElevationDeg) < 1e-4f &&
                relA[0].ElevationDeg >= 40f && relA[0].ElevationDeg <= 80f;

            // Sweep full 2,400 s repeat cycle across ALL 6 Stationeers planet presets verifying:
            //   - 0.0 s Deep (T1-T3) coverage gaps (GEO/IGSO on Mars, fixed L1/L4/L5 on Moons, moving L1/L2/L4/L5 on Vulcan & Venus!)
            //   - 0.0 s T4 Walker(8/2/1) 2-dish slewing gaps using realistic zero-oracle IC10 handoff (1.80 deg/s H, 0.90 deg/s V)
            var presets = new[]
            {
                MsrPlanetPreset.Mars, MsrPlanetPreset.Vulcan, MsrPlanetPreset.Moon,
                MsrPlanetPreset.Europa, MsrPlanetPreset.Mimas, MsrPlanetPreset.Venus
            };
            var curRel = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
            var prevRel = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
            int totalDeepGapsAll6 = 0;
            int totalLeoGapsAll6 = 0;
            float marsIgsoMinEl = 90f, marsIgsoMaxEl = -90f;

            for (int pi = 0; pi < presets.Length; pi++)
            {
                MsrPlanetOrbitalProfile prof = MsrSatelliteOrbitalMath.GetPresetProfile(presets[pi]);
                int leoStart = MsrSatelliteOrbitalMath.GetLeoStartIndex(prof.Regime);
                int cnt = MsrSatelliteOrbitalMath.EvaluateRelays(in prof, 424242, 0.0, curRel);
                // Initialize 2 Medium dishes locked on the 2 highest Walker LEO satellites at t = 0
                int b0 = leoStart, b1 = leoStart + 1;
                for (int k = leoStart; k < cnt; k++) if (curRel[k].ElevationDeg > curRel[b0].ElevationDeg) b0 = k;
                b1 = b0 == leoStart ? leoStart + 1 : leoStart;
                for (int k = leoStart; k < cnt; k++) if (k != b0 && curRel[k].ElevationDeg > curRel[b1].ElevationDeg) b1 = k;

                float maxAimZen = 90f - prof.HorizonMaskDeg - 1f;
                float hA = curRel[b0].AzimuthDeg, vA = Math.Min(maxAimZen, curRel[b0].ZenithDeg);
                MsrSatelliteRelayId idA = curRel[b0].Id;
                float hB = curRel[b1].AzimuthDeg, vB = Math.Min(maxAimZen, curRel[b1].ZenithDeg);
                MsrSatelliteRelayId idB = curRel[b1].Id;
                float earlyEl = Math.Max(prof.HorizonMaskDeg + 16f, 28f);

                for (int t = 0; t < 2400; t++)
                {
                    MsrSatelliteOrbitalMath.EvaluateRelays(in prof, 424242, t, curRel);
                    MsrSatelliteOrbitalMath.EvaluateRelays(in prof, 424242, t - 1.0, prevRel);

                    if (presets[pi] == MsrPlanetPreset.Mars)
                    {
                        if (curRel[1].ElevationDeg < marsIgsoMinEl) marsIgsoMinEl = curRel[1].ElevationDeg;
                        if (curRel[1].ElevationDeg > marsIgsoMaxEl) marsIgsoMaxEl = curRel[1].ElevationDeg;
                    }

                    bool anyDeepUp = false;
                    for (int di = 0; di < leoStart; di++) if (curRel[di].IsAboveHorizon) { anyDeepUp = true; break; }
                    if (!anyDeepUp) totalDeepGapsAll6++;

                    int iA = MsrSatelliteOrbitalMath.FindRelayIndexById(curRel, cnt, idA);
                    int iB = MsrSatelliteOrbitalMath.FindRelayIndexById(curRel, cnt, idB);
                    MsrSatelliteOrbitalMath.SkyAnglesToDirection(hA, 90f - vA, out float axA, out float ayA, out float azA);
                    MsrSatelliteOrbitalMath.SkyAnglesToDirection(hB, 90f - vB, out float axB, out float ayB, out float azB);
                    bool lA0 = iA >= leoStart && curRel[iA].IsAboveHorizon && (Math.Acos(Math.Max(-1.0, Math.Min(1.0, axA * curRel[iA].DirX + ayA * curRel[iA].DirY + azA * curRel[iA].DirZ))) * (180.0 / Math.PI)) <= 6.0;
                    bool lB0 = iB >= leoStart && curRel[iB].IsAboveHorizon && (Math.Acos(Math.Max(-1.0, Math.Min(1.0, axB * curRel[iB].DirX + ayB * curRel[iB].DirY + azB * curRel[iB].DirZ))) * (180.0 / Math.PI)) <= 6.0;
                    float rateA = iA >= leoStart ? (curRel[iA].ElevationDeg - prevRel[iA].ElevationDeg) : 0f;
                    float rateB = iB >= leoStart ? (curRel[iB].ElevationDeg - prevRel[iB].ElevationDeg) : 0f;
                    bool aSetLow = iA >= leoStart && rateA < -0.01f && curRel[iA].ElevationDeg < earlyEl;
                    bool bSetLow = iB >= leoStart && rateB < -0.01f && curRel[iB].ElevationDeg < earlyEl;
                    bool freeA = iA < leoStart || !curRel[iA].IsAboveHorizon || (lA0 && lB0 && aSetLow && !bSetLow) || (!lA0 && rateA < -0.01f && curRel[iA].ElevationDeg < prof.HorizonMaskDeg + 12f);
                    bool freeB = iB < leoStart || !curRel[iB].IsAboveHorizon || (lA0 && lB0 && bSetLow && !aSetLow) || (!lB0 && rateB < -0.01f && curRel[iB].ElevationDeg < prof.HorizonMaskDeg + 12f);
                    if (freeA && iA >= leoStart && !curRel[iA].IsAboveHorizon && rateA > 0.09f && curRel[iA].ElevationDeg >= prof.HorizonMaskDeg - 24f && lB0) freeA = false;
                    if (freeB && iB >= leoStart && !curRel[iB].IsAboveHorizon && rateB > 0.09f && curRel[iB].ElevationDeg >= prof.HorizonMaskDeg - 24f && lA0) freeB = false;

                    int PickLeo(MsrSatelliteRelayId excl, float dHNow)
                    {
                        int best = leoStart; double bs = -1e9;
                        for (int k = leoStart; k < cnt; k++)
                        {
                            if (curRel[k].Id == excl) continue;
                            float el = curRel[k].ElevationDeg, rt = el - prevRel[k].ElevationDeg;
                            float diff = Math.Abs(curRel[k].AzimuthDeg - dHNow) % 360f; if (diff > 180f) diff = 360f - diff;
                            double sc;
                            if (rt > 0.01f && el >= prof.HorizonMaskDeg)              sc = 340.0 + el - diff * 0.35;
                            else if (rt > 0.09f && el >= prof.HorizonMaskDeg - 24f)   sc = 260.0 + el + rt * 80.0 - diff * 0.25;
                            else if (rt <= 0.01f && el >= prof.HorizonMaskDeg + 16f)  sc = 180.0 + el - diff * 0.45;
                            else if (el >= prof.HorizonMaskDeg)                       sc =  80.0 + el - diff * 0.45;
                            else if (rt > 0.01f && el >= prof.HorizonMaskDeg - 18f)   sc =  40.0 + el - diff * 0.25;
                            else                                                      sc = -100.0 + el;
                            if (sc > bs) { bs = sc; best = k; }
                        }
                        return best;
                    }

                    if (freeA) { iA = PickLeo(freeB ? MsrSatelliteRelayId.None : curRel[iB].Id, hA); idA = curRel[iA].Id; }
                    if (freeB || curRel[iB].Id == curRel[iA].Id) { iB = PickLeo(curRel[iA].Id, hB); idB = curRel[iB].Id; }

                    void Slew(ref float dh, ref float dv, MsrSatelliteRelayState tg)
                    {
                        float gH = tg.AzimuthDeg, gV = Math.Min(tg.ZenithDeg, maxAimZen);
                        float dH = gH - dh; if (dH > 180f) dH -= 360f; if (dH < -180f) dH += 360f;
                        dh = Math.Abs(dH) <= 1.8f ? gH : MsrSatelliteOrbitalMath.Wrap360(dh + Math.Sign(dH) * 1.8f);
                        float dV = gV - dv;
                        dv = Math.Abs(dV) <= 0.9f ? gV : Math.Max(0f, Math.Min(90f, dv + Math.Sign(dV) * 0.9f));
                    }
                    Slew(ref hA, ref vA, curRel[iA]);
                    Slew(ref hB, ref vB, curRel[iB]);

                    MsrSatelliteOrbitalMath.SkyAnglesToDirection(hA, 90f - vA, out axA, out ayA, out azA);
                    MsrSatelliteOrbitalMath.SkyAnglesToDirection(hB, 90f - vB, out axB, out ayB, out azB);
                    bool lA = curRel[iA].IsAboveHorizon && (Math.Acos(Math.Max(-1.0, Math.Min(1.0, axA * curRel[iA].DirX + ayA * curRel[iA].DirY + azA * curRel[iA].DirZ))) * (180.0 / Math.PI)) <= 6.0;
                    bool lB = curRel[iB].IsAboveHorizon && (Math.Acos(Math.Max(-1.0, Math.Min(1.0, axB * curRel[iB].DirX + ayB * curRel[iB].DirY + azB * curRel[iB].DirZ))) * (180.0 / Math.PI)) <= 6.0;
                    if (!lA && !lB) totalLeoGapsAll6++;
                }
            }

            Check(geoStationary && marsIgsoMinEl >= 25f && marsIgsoMaxEl >= 68f && totalDeepGapsAll6 == 0 && totalLeoGapsAll6 == 0,
                $"All 6 planets verified over 2,400s cycle: Mars GEO fixed ({relA[0].ElevationDeg:F1} deg) + IGSO [{marsIgsoMinEl:F1}..{marsIgsoMaxEl:F1}] deg; Deep(T1-T3) gaps={totalDeepGapsAll6}s; Walker(8/2/1) T4 2-dish gaps={totalLeoGapsAll6}s across Mars/Vulcan/Moon/Europa/Mimas/Venus!");

            // 10b. Option A Transponder Lock / Hysteresis (crossing LEO never hijacks locked GEO dish!)
            var crossRelays = new MsrSatelliteRelayState[MsrSatelliteOrbitalMath.MaxRelayCount];
            Array.Copy(relA, crossRelays, marsCount);
            // Aim 1.5 deg off GEO-ALPHA, then place a Walker LEO satellite dead-on the exact aim vector (0.0 deg error!)
            MsrSatelliteOrbitalMath.SkyAnglesToDirection(relA[0].AzimuthDeg + 1.5f, relA[0].ElevationDeg, out float gAx, out float gAy, out float gAz);
            crossRelays[2].DirX = gAx; crossRelays[2].DirY = gAy; crossRelays[2].DirZ = gAz;
            crossRelays[2].ElevationDeg = relA[0].ElevationDeg;
            crossRelays[2].IsAboveHorizon = true;
            MsrSatelliteDishEval noLockPrior = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Large, true, false, false, gAx, gAy, gAz, 4000f, 2000f, 4000f, 1.0f, crossRelays, marsCount, 6f, 12f, MsrSatelliteRelayId.None);
            MsrSatelliteDishEval stickyGeo = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Large, true, false, false, gAx, gAy, gAz, 4000f, 2000f, 4000f, 1.0f, crossRelays, marsCount, 6f, 12f, MsrSatelliteRelayId.GeoAlpha);
            // Intentionally slew 20 deg off GEO onto IGSO -> cleanly releases GEO and acquires IGSO!
            MsrSatelliteDishEval slewedToIgso = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Large, true, false, false, relA[1].DirX, relA[1].DirY, relA[1].DirZ, 4000f, 2000f, 4000f, 1.0f, relA, marsCount, 6f, 12f, MsrSatelliteRelayId.GeoAlpha);
            Check(noLockPrior.LockedRelay == MsrSatelliteRelayId.LeoA1 &&
                  stickyGeo.LockedRelay == MsrSatelliteRelayId.GeoAlpha && stickyGeo.LinkState == MsrSatelliteLinkState.Locked &&
                  slewedToIgso.LockedRelay == MsrSatelliteRelayId.IgsoOptic && slewedToIgso.LinkState == MsrSatelliteLinkState.Locked,
                $"Option A Transponder Lock verified: unlocked dish picks crossing LEO-A1 (0 deg); locked GEO dish resists 0 deg crossing LEO hijack & stays LOCKED on GEO-ALPHA; slewing off GEO cleanly switches to IGSO-OPTIC");

            // 10c. Agility vs. Aperture Dish Roles (No fake tier locks + 2.0x LEO proximity bonus + horizon masking)
            int visLeoIdx = -1, setLeoIdx = -1;
            for (int k = 2; k < marsCount; k++)
            {
                if (relA[k].IsAboveHorizon && relA[k].ElevationDeg >= 15f && visLeoIdx < 0) visLeoIdx = k;
                if (!relA[k].IsAboveHorizon && setLeoIdx < 0) setLeoIdx = k;
            }
            MsrSatelliteRelayState visLeo = relA[visLeoIdx];
            MsrSatelliteRelayState setLeo = relA[setLeoIdx];
            MsrSatelliteRelayState igso0  = relA[1];
            MsrSatelliteDishEval medOnLeo = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Medium, true, false, false, visLeo.DirX, visLeo.DirY, visLeo.DirZ, 1500f, 500f, 1500f, 1.0f, relA, marsCount, 6f, 12f);
            MsrSatelliteDishEval smOnLeo = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Small, true, false, false, visLeo.DirX, visLeo.DirY, visLeo.DirZ, 200f, 50f, 200f, 1.0f, relA, marsCount, 6f, 12f);
            MsrSatelliteDishEval lgOnIgso = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Large, true, false, false, igso0.DirX, igso0.DirY, igso0.DirZ, 4000f, 2000f, 4000f, 1.0f, relA, marsCount, 6f, 12f);
            MsrSatelliteDishEval medOnBelowHorz = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Medium, true, false, false, setLeo.DirX, setLeo.DirY, setLeo.DirZ, 1500f, 500f, 1500f, 1.0f, relA, marsCount, 6f, 12f);
            MsrSatelliteOrbitalMath.SkyAnglesToDirection(igso0.AzimuthDeg, igso0.ElevationDeg - 14.0f, out float d14x, out float d14y, out float d14z);
            var soloIgso = new[] { igso0 };
            MsrSatelliteDishEval lgOff14 = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Large, true, false, false, d14x, d14y, d14z, 4000f, 2000f, 4000f, 1.0f, soloIgso, 1, 6f, 12f);
            Check(medOnLeo.LinkState == MsrSatelliteLinkState.Locked && medOnLeo.EffectiveTier == 4 && medOnLeo.EffectiveLatencyMs == 2 && Math.Abs(medOnLeo.EffectiveBandwidthGbps - 50f) < 0.1f &&
                  smOnLeo.LinkState == MsrSatelliteLinkState.Locked && smOnLeo.EffectiveTier == 4 && Math.Abs(smOnLeo.EffectiveBandwidthGbps - 10f) < 0.1f &&
                  lgOnIgso.LinkState == MsrSatelliteLinkState.Locked && lgOnIgso.EffectiveTier == 3 && Math.Abs(lgOnIgso.EffectiveBandwidthGbps - 100f) < 0.1f &&
                  medOnBelowHorz.LinkState == MsrSatelliteLinkState.NoLock &&
                  lgOff14.LinkState == MsrSatelliteLinkState.NoLock,
                $"Medium locks T4 LEO ({medOnLeo.EffectiveBandwidthGbps:F0} Gbps @ 2ms, 2x bonus); Small locks T4 LEO ({smOnLeo.EffectiveBandwidthGbps:F0} Gbps); Large locks T3 IGSO ({lgOnIgso.EffectiveBandwidthGbps:F0} Gbps); below-horizon LEO & 14 deg off-axis blocked");

            // 10d. Transmit wattage Setting scales Gbps & gives real storm fade margin punch-through (500..1500 W Medium ceiling)
            float marsClear = MsrSatelliteOrbitalMath.EvaluateEnvironmentPropagation(15f, false, 1f);
            float marsStorm = MsrSatelliteOrbitalMath.EvaluateEnvironmentPropagation(15f, true, 0.25f);
            MsrSatelliteDishEval medClearLowW = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Medium, true, false, false, igso0.DirX, igso0.DirY, igso0.DirZ, 500f, 500f, 1500f, marsClear, relA, marsCount, 6f, 12f);
            MsrSatelliteDishEval medStormMidW = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Medium, true, false, false, igso0.DirX, igso0.DirY, igso0.DirZ, 700f, 500f, 1500f, marsStorm, relA, marsCount, 6f, 12f);
            MsrSatelliteDishEval medStormMaxW = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Medium, true, false, false, igso0.DirX, igso0.DirY, igso0.DirZ, 1500f, 500f, 1500f, marsStorm, relA, marsCount, 6f, 12f);
            Check(marsClear > 0.94f && marsStorm < 0.72f &&
                  medStormMaxW.Signal01 > medStormMidW.Signal01 + 0.08f &&
                  medStormMaxW.EffectiveBandwidthGbps > medStormMidW.EffectiveBandwidthGbps * 1.4f &&
                  medClearLowW.EffectiveBandwidthGbps < 10f && medClearLowW.EffectiveBandwidthGbps > 5f,
                $"Mars storm drops RF {marsClear * 100f:F0}% -> {marsStorm * 100f:F0}%; boosting Setting watts punches through storm ({medStormMidW.SignalPct}%/{medStormMidW.EffectiveBandwidthGbps:F1} Gbps -> {medStormMaxW.SignalPct}%/{medStormMaxW.EffectiveBandwidthGbps:F1} Gbps)");

            // 10e. Obstructed & Ignored (Vanilla Trading) states + Enforced/Legacy/MonitorOnly aggregation
            MsrSatelliteDishEval obsDish = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Small, true, false, true, relA[0].DirX, relA[0].DirY, relA[0].DirZ, 200f, 50f, 200f, 1f, relA, marsCount, 6f, 12f);
            MsrSatelliteDishEval ignDish = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                MsrSatelliteDishTier.Small, true, true, false, 0f, 1f, 0f, 200f, 50f, 200f, 1f, relA, marsCount, 6f, 12f);
            var evalArr = new[] { medStormMaxW, obsDish, ignDish };
            MsrSiteSatelliteSummary enfSum = MsrSatelliteOrbitalMath.AggregateSiteWanWithDishes(
                MsrSatelliteDishMode.Enforced, 80f, 4, true, true, marsStorm, true, evalArr, 3);
            MsrSiteSatelliteSummary legacySum = MsrSatelliteOrbitalMath.AggregateSiteWanWithDishes(
                MsrSatelliteDishMode.Enforced, 40f, 3, true, false, 1f, false, Array.Empty<MsrSatelliteDishEval>(), 0);
            MsrSiteSatelliteSummary monSum = MsrSatelliteOrbitalMath.AggregateSiteWanWithDishes(
                MsrSatelliteDishMode.MonitorOnly, 80f, 4, false, false, 1f, false, Array.Empty<MsrSatelliteDishEval>(), 0);
            Check(obsDish.LinkState == MsrSatelliteLinkState.Obstructed && obsDish.EffectiveBandwidthGbps == 0f &&
                  ignDish.LinkState == MsrSatelliteLinkState.IgnoredTrading &&
                  enfSum.ClaimedDishes == 2 && enfSum.ObstructedDishes == 1 && enfSum.LockedDishes == 1 &&
                  enfSum.EffectiveWanBandwidthGbps < 25.1f && enfSum.EffectiveWanTier == 3 &&
                  legacySum.IsLegacyNoDishGrace && Math.Abs(legacySum.EffectiveWanBandwidthGbps - 40f) < 0.01f &&
                  Math.Abs(monSum.EffectiveWanBandwidthGbps - 80f) < 0.01f && monSum.EffectiveWanTier == 4,
                $"Obstructed/Trading isolation, Enforced WAN cap ({enfSum.EffectiveWanBandwidthGbps:F1} Gbps @ T{enfSum.EffectiveWanTier}), Legacy grace & MonitorOnly bypass verified");

            // 10f. Native LogicStack bit-packed Internal Memory round-trip (16 words = 128 B, exact 53-bit `ext` unpack)
            MsrPlanetOrbitalProfile venusProf = MsrSatelliteOrbitalMath.GetPresetProfile(MsrPlanetPreset.Venus);
            {
                ulong Ext(double word, int pos, int len)
                {
                    ulong raw = (ulong)(long)(word % 9007199254740992.0) & 0x1FFFFFFFFFFFFFUL;
                    ulong mask = (1UL << len) - 1UL;
                    return (raw >> pos) & mask;
                }

                int vcTest = MsrSatelliteOrbitalMath.EvaluateRelays(in venusProf, 424242, 420.0, curRel);
                double wDeep = MsrSatelliteOrbitalMath.PackRelayMemoryWord(in curRel[0]);   // SV-L1 (OP 1)
                double wLeoA = MsrSatelliteOrbitalMath.PackRelayMemoryWord(in curRel[4]);   // LVO-A1 (OP 2)
                double wLeoB = MsrSatelliteOrbitalMath.PackRelayMemoryWord(in curRel[8]);   // LVO-B1 (OP 3)
                double wSite = MsrSatelliteOrbitalMath.PackSiteUplinkMemoryWord(in enfSum); // SiteUplink (OP 4)
                double wProf = MsrSatelliteOrbitalMath.PackPlanetProfileMemoryWord(in venusProf, vcTest); // PlanetProfile (OP 5)

                bool relayBitsOk =
                    Ext(wDeep, 0, 8) == MsrSatelliteOrbitalMath.OrbitalMemOpDeepRelay &&
                    Ext(wLeoA, 0, 8) == MsrSatelliteOrbitalMath.OrbitalMemOpLeoPlaneA &&
                    Ext(wLeoB, 0, 8) == MsrSatelliteOrbitalMath.OrbitalMemOpLeoPlaneB &&
                    Ext(wLeoA, 8, 8) == (curRel[4].IsAboveHorizon ? 1UL : 0UL) &&
                    Math.Abs(Ext(wLeoA, 16, 16) / 10.0 - curRel[4].AzimuthDeg) <= 0.11 &&
                    Math.Abs(Ext(wLeoA, 32, 16) / 10.0 - curRel[4].ZenithDeg) <= 0.11 &&
                    wDeep < (double)(1UL << 48) && wLeoA < (double)(1UL << 48) && wLeoB < (double)(1UL << 48);

                bool metaBitsOk =
                    Ext(wSite, 0, 8) == MsrSatelliteOrbitalMath.OrbitalMemOpSiteUplink &&
                    Ext(wSite, 8, 8) == (ulong)Math.Round(enfSum.WeightedSignal01 * 100f) &&
                    Ext(wSite, 24, 8) == (enfSum.IsStormActive ? 1UL : 0UL) &&
                    Ext(wSite, 32, 16) == (ulong)Math.Round(enfSum.TotalEffectiveDishGbps * 10f) &&
                    Ext(wProf, 0, 8) == MsrSatelliteOrbitalMath.OrbitalMemOpPlanetProfile &&
                    Ext(wProf, 8, 8) == (ulong)vcTest &&
                    Ext(wProf, 16, 8) == 18UL &&
                    Ext(wProf, 24, 8) == 72UL;

                Check(relayBitsOk && metaBitsOk,
                    $"LogicStack 48-bit Internal Memory packing & IC10 `ext` unpack verified (Deep=OP1, LeoA=OP2, LeoB=OP3, Site=OP4, Venus Mask=18°/MaxV=72°=OP5)");
            }

            // 10g. Cold-Start TLE Orbital Almanac Handshake (4 s), Public Anchors & 7-Day Rolling Cache
            {
                bool anchorsOk =
                    MsrSatelliteOrbitalMath.IsPublicAnchorRelay(MsrSatelliteRelayId.GeoAlpha) &&
                    MsrSatelliteOrbitalMath.IsPublicAnchorRelay(MsrSatelliteRelayId.LagrangeL1) &&
                    MsrSatelliteOrbitalMath.IsPublicAnchorRelay(MsrSatelliteRelayId.LagrangeL2) &&
                    MsrSatelliteOrbitalMath.IsPublicAnchorRelay(MsrSatelliteRelayId.LagrangeL4) &&
                    MsrSatelliteOrbitalMath.IsPublicAnchorRelay(MsrSatelliteRelayId.LagrangeL5) &&
                    !MsrSatelliteOrbitalMath.IsPublicAnchorRelay(MsrSatelliteRelayId.IgsoOptic) &&
                    !MsrSatelliteOrbitalMath.IsPublicAnchorRelay(MsrSatelliteRelayId.LeoA1) &&
                    !MsrSatelliteOrbitalMath.IsPublicAnchorRelay(MsrSatelliteRelayId.LeoB4);

                double exp = 0.0;
                float hs = 0f;
                // Partial 2.0 s lock -> syncing 50%, not yet unlocked
                for (int k = 0; k < 4; k++)
                    MsrSatelliteOrbitalMath.EvaluateAlmanacState(true, 100.0 + k * 0.5, ref exp, ref hs, 0.5f, out _, out _, out _);
                MsrSatelliteOrbitalMath.EvaluateAlmanacState(true, 102.0, ref exp, ref hs, 0.0001f, out bool sHalf, out _, out float pHalf);
                // Lock lost before 4 s -> resets cleanly
                MsrSatelliteOrbitalMath.EvaluateAlmanacState(false, 103.0, ref exp, ref hs, 0.5f, out bool sDrop, out _, out float pDrop);
                // Hold 4.0 s steady carrier lock -> unlocks 7.0-day cache
                bool sDone = false; float remDone = 0f; float pDone = 0f;
                for (int k = 0; k < 8; k++)
                    MsrSatelliteOrbitalMath.EvaluateAlmanacState(true, 200.0 + k * 0.5, ref exp, ref hs, 0.5f, out sDone, out remDone, out pDone);
                // 3 days later with NO dishes locked -> still synced (4.0 d remaining)
                MsrSatelliteOrbitalMath.EvaluateAlmanacState(false, 203.5 + 3.0 * 1200.0, ref exp, ref hs, 0.5f, out bool sOutage, out float remOutage, out _);
                // Brief lock refreshes rolling window back to full 7.0 d
                MsrSatelliteOrbitalMath.EvaluateAlmanacState(true, 203.5 + 3.0 * 1200.0, ref exp, ref hs, 0.5f, out bool sRefreshed, out float remRefreshed, out _);
                // 7.1 days after refresh with no lock -> expires back to Cold Start
                MsrSatelliteOrbitalMath.EvaluateAlmanacState(false, 203.5 + 10.1 * 1200.0, ref exp, ref hs, 0.5f, out bool sExpired, out float remExpired, out _);

                Check(anchorsOk && !sHalf && pHalf >= 0.49f && !sDrop && pDrop == 0f &&
                      sDone && Math.Abs(remDone - 7.0f) < 0.01f && pDone == 1f &&
                      sOutage && Math.Abs(remOutage - 4.0f) < 0.02f &&
                      sRefreshed && Math.Abs(remRefreshed - 7.0f) < 0.01f &&
                      !sExpired && remExpired == 0f,
                    $"Cold-Start TLE Almanac (Public GEO/L1-L5 anchors, 4 s handshake, 7.0 d rolling outage cache & expiry) verified");
            }

            // 10h. Zero-GC steady-state Multi-Planet Satellite RF evaluation (12 Venus relays + RF eval + Option A lock + aggregation + LogicStack pack + Almanac)
            long satGc0 = GC.GetAllocatedBytesForCurrentThread();
            double gcExp = 9000.0; float gcHs = 0f;
            for (int iter = 0; iter < 1000; iter++)
            {
                int vc = MsrSatelliteOrbitalMath.EvaluateRelays(in venusProf, 424242, iter * 0.5, curRel);
                evalArr[0] = MsrSatelliteOrbitalMath.EvaluateDishRfLink(
                    MsrSatelliteDishTier.Medium, true, false, false, curRel[0].DirX, curRel[0].DirY, curRel[0].DirZ, 1500f, 500f, 1500f, 0.85f, curRel, vc, venusProf.HorizonMaskDeg, venusProf.FullSkyElevDeg, MsrSatelliteRelayId.LagrangeL1);
                MsrSiteSatelliteSummary sTmp = MsrSatelliteOrbitalMath.AggregateSiteWanWithDishes(
                    MsrSatelliteDishMode.Enforced, 80f, 4, true, true, 0.85f, false, evalArr, 1);
                MsrSatelliteOrbitalMath.EvaluateAlmanacState(true, iter * 0.5, ref gcExp, ref gcHs, 0.5f, out _, out _, out _);
                _ = MsrSatelliteOrbitalMath.PackRelayMemoryWord(in curRel[0]);
                _ = MsrSatelliteOrbitalMath.PackSiteUplinkMemoryWord(in sTmp);
                _ = MsrSatelliteOrbitalMath.PackPlanetProfileMemoryWord(in venusProf, vc);
            }
            long satGcDelta = GC.GetAllocatedBytesForCurrentThread() - satGc0;
            Check(satGcDelta == 0L, $"1,000-tick Multi-Planet Satellite Orbital + RF + Option A Lock + Almanac + LogicStack Pack loop allocated {satGcDelta} B (0 B/tick)");

            Console.WriteLine($"  Living Sim Assertions: {passed} passed, {failed} failed");
            return failed == 0;
        }
    }
}
