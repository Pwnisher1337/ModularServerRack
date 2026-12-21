using System;
using System.Diagnostics;
using System.Threading;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack
{
    internal enum MsrPerfSection
    {
        SimTotal        = 0,
        SimTopology     = 1,
        SimSanState     = 2,
        SimTransfers    = 3,
        SimVmSla        = 4,
        SimResearch     = 5,
        SimPower        = 6,
        SimNetSync      = 7,
        RackAudio       = 8,
        RackAtmoBatch   = 9,
        SnapshotCapture = 10,
        ConsoleUi       = 11,
        Count           = 12
    }

    internal struct MsrPerfSectionSnapshot
    {
        public string Label;
        public string Cadence;
        public bool IsSimSubPhase;
        public float LastMs;
        public float AvgMs;
        public float P95Ms;
        public float MaxMs;
        public int Samples;
    }

    /// <summary>
    /// Zero-allocation, thread-safe runtime performance profiler gated behind <see cref="MsrConfig.EnablePerfDiagnostics"/>.
    /// Measures 0.5 s hypervisor sub-phases, per-frame 3D audio, worker-thread atmospheric thermal ticks,
    /// snapshot capture, ImGui Console draw time, and managed GC allocation pressure.
    /// </summary>
    internal static class MsrPerfProfiler
    {
        private const int WindowSize = 60;
        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

        private sealed class SectionRing
        {
            public readonly string Label;
            public readonly string Cadence;
            public readonly bool IsSimSubPhase;
            public readonly float[] Ring = new float[WindowSize];
            public int Head;
            public int Count;
            public float LastMs;
            public float MaxMs;
            public double SumMs;

            public SectionRing(string label, string cadence, bool isSimSubPhase)
            {
                Label = label;
                Cadence = cadence;
                IsSimSubPhase = isSimSubPhase;
            }

            public void Record(float ms)
            {
                if (ms < 0f) ms = 0f;
                LastMs = ms;
                if (ms > MaxMs) MaxMs = ms;

                if (Count < WindowSize)
                {
                    Ring[Head] = ms;
                    SumMs += ms;
                    Head = (Head + 1) % WindowSize;
                    Count++;
                }
                else
                {
                    SumMs -= Ring[Head];
                    Ring[Head] = ms;
                    SumMs += ms;
                    Head = (Head + 1) % WindowSize;
                }
            }

            public void Reset()
            {
                Head = 0;
                Count = 0;
                LastMs = 0f;
                MaxMs = 0f;
                SumMs = 0.0;
            }

            public MsrPerfSectionSnapshot BuildSnapshot(float[] scratchSort)
            {
                float avg = Count > 0 ? (float)(SumMs / Count) : 0f;
                float p95 = 0f;
                if (Count > 0)
                {
                    Array.Copy(Ring, 0, scratchSort, 0, Count);
                    Array.Sort(scratchSort, 0, Count);
                    int idx = Mathf.Clamp((int)Math.Ceiling(Count * 0.95) - 1, 0, Count - 1);
                    p95 = scratchSort[idx];
                }
                return new MsrPerfSectionSnapshot
                {
                    Label = Label,
                    Cadence = Cadence,
                    IsSimSubPhase = IsSimSubPhase,
                    LastMs = LastMs,
                    AvgMs = avg,
                    P95Ms = p95,
                    MaxMs = MaxMs,
                    Samples = Count
                };
            }
        }

        private static readonly SectionRing[] Sections =
        {
            new SectionRing("Sim Tick Total",      "0.5 s",     false),
            new SectionRing("  Topology & Buckets","0.5 s",     true),
            new SectionRing("  SAN & RAID Arrays", "0.5 s",     true),
            new SectionRing("  WAN & Migrations",  "0.5 s",     true),
            new SectionRing("  VMs, DRS & Billing","0.5 s",     true),
            new SectionRing("  R&D Workers",       "0.5 s",     true),
            new SectionRing("  Power & LEDs",      "0.5 s",     true),
            new SectionRing("MP Net Sync",         "1.0 s",     false),
            new SectionRing("3D Rack Audio",       "Frame",     false),
            new SectionRing("Rack Atmo (Worker)",  "0.5 s sum", false),
            new SectionRing("Snapshot Capture",    "0.5 s UI",  false),
            new SectionRing("Console ImGui Draw",  "Frame UI",  false)
        };

        private static readonly float[] SortScratch = new float[WindowSize];

        // Rolling 120-sample plot buffers for the detachable Perf Diagnostics popup
        public static readonly MsrRingSeries SimTickMsSeries   = new MsrRingSeries(120);
        public static readonly MsrRingSeries ConsoleUiMsSeries = new MsrRingSeries(120);
        public static readonly MsrRingSeries AudioMsSeries     = new MsrRingSeries(120);

        // Thread-safe accumulators for Stationeers' atmospheric worker thread (OnAtmosphericTick)
        private static long _atmoAccumTicks;
        private static int _atmoAccumRackCount;

        // World scale & GC counters (updated on each StepSimulation)
        public static int LastRackCount { get; private set; }
        public static int LastComputeCount { get; private set; }
        public static int LastStorageCount { get; private set; }
        public static int LastGroupCount { get; private set; }
        public static int LastContractCount { get; private set; }
        public static int LastVmCount { get; private set; }
        public static int LastRdVmCount { get; private set; }
        public static int LastAtmoRackTicks { get; private set; }

        public static float LastTickAllocKb { get; private set; }
        public static float AvgTickAllocKb { get; private set; }
        public static float MaxTickAllocKb { get; private set; }
        public static float TotalManagedMb { get; private set; }
        public static int Gen0Delta { get; private set; }
        public static int Gen1Delta { get; private set; }
        public static int Gen2Delta { get; private set; }
        public static int TotalSimTicks { get; private set; }

        private static int _gen0Baseline;
        private static int _gen1Baseline;
        private static int _gen2Baseline;
        private static bool _gcBaselineSet;
        private static readonly float[] AllocKbRing = new float[WindowSize];
        private static int _allocHead;
        private static int _allocCount;
        private static double _allocSum;
        private static float _autoLogTimer;

        public static bool Enabled => MsrConfig.EnablePerfDiagnostics;

        public static long Begin()
        {
            return Enabled ? Stopwatch.GetTimestamp() : 0L;
        }

        public static float End(MsrPerfSection section, long startStamp)
        {
            if (startStamp == 0L || !Enabled) return 0f;
            float ms = (float)((Stopwatch.GetTimestamp() - startStamp) * TicksToMs);
            RecordMs(section, ms);
            return ms;
        }

        public static void RecordMs(MsrPerfSection section, float ms)
        {
            if (!Enabled) return;
            int idx = (int)section;
            if (idx < 0 || idx >= (int)MsrPerfSection.Count) return;

            Sections[idx].Record(ms);
            if (section == MsrPerfSection.SimTotal)
                SimTickMsSeries.Push(ms);
            else if (section == MsrPerfSection.ConsoleUi)
                ConsoleUiMsSeries.Push(ms);
            else if (section == MsrPerfSection.RackAudio)
                AudioMsSeries.Push(ms);
        }

        /// <summary>
        /// Thread-safe timing recorder for Stationeers' atmospheric worker thread (<see cref="MsrRack12U.OnAtmosphericTick"/>).
        /// </summary>
        public static void RecordAtmoWorkerEnd(long startStamp)
        {
            if (startStamp == 0L || !Enabled) return;
            long delta = Stopwatch.GetTimestamp() - startStamp;
            if (delta > 0L)
                Interlocked.Add(ref _atmoAccumTicks, delta);
            Interlocked.Increment(ref _atmoAccumRackCount);
        }

        /// <summary>
        /// Called at the end of <c>StepSimulation</c> on the main thread to flush worker-thread atmo totals,
        /// update scale &amp; GC counters, and emit optional periodic BepInEx log summaries.
        /// </summary>
        public static void CompleteSimTick(
            float dt,
            long simStartStamp,
            long memBytesBefore,
            int rackCount,
            int computeCount,
            int storageCount,
            int groupCount,
            int contractCount,
            int vmCount,
            int rdVmCount)
        {
            if (!Enabled) return;

            if (simStartStamp != 0L)
                End(MsrPerfSection.SimTotal, simStartStamp);

            long atmoTicks = Interlocked.Exchange(ref _atmoAccumTicks, 0L);
            int atmoRacks = Interlocked.Exchange(ref _atmoAccumRackCount, 0);
            if (atmoRacks > 0)
            {
                LastAtmoRackTicks = atmoRacks;
                RecordMs(MsrPerfSection.RackAtmoBatch, (float)(atmoTicks * TicksToMs));
            }

            LastRackCount = rackCount;
            LastComputeCount = computeCount;
            LastStorageCount = storageCount;
            LastGroupCount = groupCount;
            LastContractCount = contractCount;
            LastVmCount = vmCount;
            LastRdVmCount = rdVmCount;
            TotalSimTicks++;

            long memAfter = GC.GetTotalMemory(false);
            TotalManagedMb = memAfter / (1024f * 1024f);
            if (memBytesBefore > 0L && memAfter >= memBytesBefore)
            {
                float kb = (memAfter - memBytesBefore) / 1024f;
                LastTickAllocKb = kb;
                if (kb > MaxTickAllocKb) MaxTickAllocKb = kb;
                if (_allocCount < WindowSize)
                {
                    AllocKbRing[_allocHead] = kb;
                    _allocSum += kb;
                    _allocHead = (_allocHead + 1) % WindowSize;
                    _allocCount++;
                }
                else
                {
                    _allocSum -= AllocKbRing[_allocHead];
                    AllocKbRing[_allocHead] = kb;
                    _allocSum += kb;
                    _allocHead = (_allocHead + 1) % WindowSize;
                }
                AvgTickAllocKb = _allocCount > 0 ? (float)(_allocSum / _allocCount) : 0f;
            }

            int g0 = GC.CollectionCount(0);
            int g1 = GC.CollectionCount(1);
            int g2 = GC.CollectionCount(2);
            if (!_gcBaselineSet)
            {
                _gen0Baseline = g0;
                _gen1Baseline = g1;
                _gen2Baseline = g2;
                _gcBaselineSet = true;
            }
            Gen0Delta = Math.Max(0, g0 - _gen0Baseline);
            Gen1Delta = Math.Max(0, g1 - _gen1Baseline);
            Gen2Delta = Math.Max(0, g2 - _gen2Baseline);

            float autoSec = MsrConfig.PerfAutoLogSeconds;
            if (autoSec >= 1f)
            {
                _autoLogTimer += dt;
                if (_autoLogTimer >= autoSec)
                {
                    _autoLogTimer = 0f;
                    LogSummaryNow("AutoPerf");
                }
            }
            else
            {
                _autoLogTimer = 0f;
            }
        }

        public static MsrPerfSectionSnapshot GetSnapshot(MsrPerfSection section)
        {
            int idx = (int)section;
            if (idx < 0 || idx >= (int)MsrPerfSection.Count) return default;
            return Sections[idx].BuildSnapshot(SortScratch);
        }

        public static void ResetAll()
        {
            for (int i = 0; i < Sections.Length; i++)
                Sections[i].Reset();
            SimTickMsSeries.Clear();
            ConsoleUiMsSeries.Clear();
            AudioMsSeries.Clear();
            Interlocked.Exchange(ref _atmoAccumTicks, 0L);
            Interlocked.Exchange(ref _atmoAccumRackCount, 0);
            LastTickAllocKb = 0f;
            AvgTickAllocKb = 0f;
            MaxTickAllocKb = 0f;
            _allocHead = 0;
            _allocCount = 0;
            _allocSum = 0.0;
            TotalSimTicks = 0;
            _autoLogTimer = 0f;
            _gen0Baseline = GC.CollectionCount(0);
            _gen1Baseline = GC.CollectionCount(1);
            _gen2Baseline = GC.CollectionCount(2);
            _gcBaselineSet = true;
            Gen0Delta = 0;
            Gen1Delta = 0;
            Gen2Delta = 0;
            MsrRenderPerfMonitor.ResetStats();
        }

        public static string FormatOneLineSummary()
        {
            MsrPerfSectionSnapshot sim   = GetSnapshot(MsrPerfSection.SimTotal);
            MsrPerfSectionSnapshot topo  = GetSnapshot(MsrPerfSection.SimTopology);
            MsrPerfSectionSnapshot san   = GetSnapshot(MsrPerfSection.SimSanState);
            MsrPerfSectionSnapshot vmSla = GetSnapshot(MsrPerfSection.SimVmSla);
            MsrPerfSectionSnapshot rd    = GetSnapshot(MsrPerfSection.SimResearch);
            MsrPerfSectionSnapshot pwr   = GetSnapshot(MsrPerfSection.SimPower);
            MsrPerfSectionSnapshot aud   = GetSnapshot(MsrPerfSection.RackAudio);
            MsrPerfSectionSnapshot atmo  = GetSnapshot(MsrPerfSection.RackAtmoBatch);
            MsrPerfSectionSnapshot snap  = GetSnapshot(MsrPerfSection.SnapshotCapture);
            MsrPerfSectionSnapshot ui    = GetSnapshot(MsrPerfSection.ConsoleUi);

            return $"Scale[Racks={LastRackCount} C={LastComputeCount} S={LastStorageCount} Grp={LastGroupCount} Con={LastContractCount} VMs={LastVmCount}+{LastRdVmCount}RD] " +
                   $"Sim0.5s[avg={sim.AvgMs:F2}ms p95={sim.P95Ms:F2}ms max={sim.MaxMs:F2}ms | topo={topo.AvgMs:F2} san={san.AvgMs:F2} vm={vmSla.AvgMs:F2} rd={rd.AvgMs:F2} pwr={pwr.AvgMs:F2}] " +
                   $"Audio[avg={aud.AvgMs:F3}ms p95={aud.P95Ms:F3}ms] AtmoSum[avg={atmo.AvgMs:F2}ms/{LastAtmoRackTicks}r] " +
                   $"Snap[avg={snap.AvgMs:F2}ms] UI[avg={ui.AvgMs:F2}ms] Alloc[avg={AvgTickAllocKb:F1}KB/tick max={MaxTickAllocKb:F1}KB GC={Gen0Delta}/{Gen1Delta}/{Gen2Delta}] " +
                   MsrRenderPerfMonitor.FormatShortSummary();
        }

        public static void LogSummaryNow(string tag = "Perf")
        {
            string line = $"[ModularServerRack {tag}] {FormatOneLineSummary()}";
            if (ModularServerRackPlugin.Log != null)
                ModularServerRackPlugin.Log.LogInfo(line);
        }
    }
}
