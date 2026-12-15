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
            public float CapCpuMhz;
            public int CapRamGb;
            public float CapGpuTf;
            public float DemandCpuMhz;
            public float DeliveredCpuMhz;
            public float LiveRamGb;
            public float LiveGpuTf;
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

            // Build synthetic compute hosts (~4 Compute Servers per rack, T2-T4 mix)
            int hostCount = Math.Max(4, sc.Racks * 4);
            var hosts = new List<BenchHost>(hostCount);
            for (int h = 0; h < hostCount; h++)
            {
                int tier = 2 + (h % 3); // T2, T3, T4
                float cpuMhz = tier == 4 ? 563_200f : tier == 3 ? 230_400f : 96_000f;
                int ramGb = tier == 4 ? 1024 : tier == 3 ? 512 : 256;
                float gpuTf = tier == 4 ? 960f : tier == 3 ? 400f : 160f;
                hosts.Add(new BenchHost
                {
                    RefId = 10000L + h,
                    CapCpuMhz = cpuMhz,
                    CapRamGb = ramGb,
                    CapGpuTf = gpuTf,
                    PerfScale = (h % 17 == 0) ? 0.85f : 1.0f // ~6% hosts mildly warm/throttled
                });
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
                        Size = o.Size,
                        Tier = o.Tier,
                        GroupName = $"Pool-{(nextContractId % Math.Max(1, sc.Racks / 3)) + 1}",
                        DiurnalProfile = o.DiurnalProfile,
                        MinVms = o.MinVms,
                        MaxVms = o.MaxVms,
                        VmCpuCores = o.VmCpuCores,
                        VmRamGb = o.VmRamGb,
                        VmGpuTflops = o.VmGpuTflops,
                        VmGpuVramGb = o.VmGpuVramGb,
                        VmStorageTb = o.VmStorageTb,
                        VmStorageIoGbps = o.VmStorageIoGbps,
                        VmWanGbps = o.VmWanGbps,
                        MinExtraStorageTb = o.MinExtraStorageTb,
                        MaxExtraStorageTb = o.MaxExtraStorageTb,
                        CurrentExtraStorageTb = o.StartExtraStorageTb,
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
                            GpuTflops = spec.GpuTflops,
                            GpuVramGb = spec.GpuVramGb,
                            StorageTb = spec.StorageTb,
                            StorageIoGbps = spec.StorageIoGbps,
                            WanGbps = spec.WanGbps,
                            Status = MsrVmStatus.Running,
                            HostComputeRefId = host.RefId
                        };
                        c.Vms.Add(vm);
                        host.HostedVms.Add(vm);
                    }

                    MsrLivingVmSim.InitContractPostDownloadStorage(c);
                    contracts.Add(c);
                    totalVms += c.Vms.Count;
                }
            }

            // Warm up JIT & caches
            double simTime = 1200.0;
            for (int w = 0; w < 30; w++)
                StepBenchTick(hosts, contracts, 0.5f, ref simTime);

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
                StepBenchTick(hosts, contracts, 0.5f, ref simTime);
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

        private static float StepBenchTick(List<BenchHost> hosts, List<MsrActiveContract> contracts, float dt, ref double simTime)
        {
            simTime += dt;
            float timeOfDay01 = (float)((simTime / 1200.0) % 1.0); // 20-minute station day

            for (int h = 0; h < hosts.Count; h++)
            {
                BenchHost bh = hosts[h];
                bh.DemandCpuMhz = 0f;
                bh.DeliveredCpuMhz = 0f;
                bh.LiveRamGb = 0f;
                bh.LiveGpuTf = 0f;
            }

            // Pass 1: Living VM demand + storage growth/compaction + host accumulation
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                float diurnal = MsrLivingVmSim.EvaluateDiurnalMultiplier(c.DiurnalProfile, c.ContractId, timeOfDay01);

                MsrLivingVmSim.StepContractAndVmStorage(
                    c, dt, simTime, diurnal,
                    blockDiskGrowth: false,
                    emergencyCompaction: false,
                    out _);

                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    MsrVmClass vmClass = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops);

                    float demMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, simTime, out float cpuDuty, diurnal);
                    vm.DemandCpuMhz = demMhz;
                    vm.LiveCpuDuty = cpuDuty;

                    float demGpu = MsrLivingVmSim.EvaluateVmGpuDemand(c, vm, simTime, diurnal, out float gpuDuty, out MsrGpuLoadProfile gpuProf);
                    vm.GpuLoadProfile = gpuProf;
                    vm.LiveGpuDuty = gpuDuty;

                    float actDuty = Math.Max(cpuDuty, gpuDuty);
                    vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, vmClass, simTime, actDuty, diurnal);
                    MsrLivingVmSim.EvaluateVmNetworkTraffic(c, vm, vmClass, simTime, actDuty, wanAvailScale: 1f, diurnal);

                    int hIdx = (int)(vm.HostComputeRefId - 10000L);
                    if (hIdx >= 0 && hIdx < hosts.Count)
                    {
                        BenchHost host = hosts[hIdx];
                        host.DemandCpuMhz += demMhz;
                        host.LiveRamGb += vm.LiveRamGb;
                        float delGpu = demGpu * host.PerfScale;
                        vm.LiveGpuTflops = delGpu;
                        host.LiveGpuTf += delGpu;
                    }
                }
            }

            // Pass 2: Host CPU fair-sharing + single-application thermal clock scaling + component watts
            float sinkWatts = 0f;
            for (int h = 0; h < hosts.Count; h++)
            {
                BenchHost host = hosts[h];
                float share = host.DemandCpuMhz > host.CapCpuMhz && host.DemandCpuMhz > 1f
                    ? (host.CapCpuMhz / host.DemandCpuMhz)
                    : 1f;

                float delivered = 0f;
                for (int vi = 0; vi < host.HostedVms.Count; vi++)
                {
                    MsrVmInstance vm = host.HostedVms[vi];
                    float del = vm.DemandCpuMhz * share * host.PerfScale;
                    vm.LiveCpuMhz = del;
                    vm.ContentionPct = (1f - share) * 100f;
                    delivered += del;
                }
                host.DeliveredCpuMhz = delivered;

                float cpuR = host.CapCpuMhz > 1f ? Math.Clamp(delivered / host.CapCpuMhz, 0f, 1f) : 0f;
                float ramR = host.CapRamGb > 0 ? Math.Clamp(host.LiveRamGb / host.CapRamGb, 0f, 1f) : 0f;
                float gpuR = host.CapGpuTf > 0.01f ? Math.Clamp(host.LiveGpuTf / host.CapGpuTf, 0f, 1f) : 0f;
                host.CurrentWatts = 35f + (90f + 160f * cpuR) + (16f + 40f * ramR) + (88f + 332f * gpuR);
                sinkWatts += host.CurrentWatts;
            }

            // Pass 3: Hybrid Metered Billing breakdown for every SLA contract
            float sinkIncome = 0f;
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    MsrMeteredBillBreakdown bill = MsrMeteredBilling.EvaluateLiveBreakdown(c, payoutMult: 1f, marketMult: 1f);
                    sinkIncome += bill.LiveRateCrHr;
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
