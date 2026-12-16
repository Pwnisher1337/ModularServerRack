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
    }
}
