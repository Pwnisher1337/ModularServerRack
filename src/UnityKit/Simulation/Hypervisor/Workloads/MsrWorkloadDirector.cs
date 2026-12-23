using System;

namespace ModularServerRack.Simulation
{
    public enum MsrWorkloadPhase : byte
    {
        Baseline     = 0,
        QuietLull    = 1,
        TrafficSurge = 2,
        WriteIngest  = 3,
        ReadScan     = 4,
        ComputeEpoch = 5,
        Checkpoint   = 6,
        OltpBurst    = 7,
        Housekeeping = 8
    }

    /// <summary>
    /// Pure-C# unified per-Contract Markov Workload Director + SplitMix64 Ornstein-Uhlenbeck (AR(1)) micro-jitter,
    /// 24-hour diurnal &amp; calendar phase-bias, tier propagation lag, per-VM micro-life beats, and zero-GC domain
    /// activity labels. Contains zero UnityEngine scene dependencies so tools/SimBench compiles it directly.
    /// </summary>
    public static class MsrWorkloadDirector
    {
        public const int PhaseCount = 9;
        public const int PathCount = 8;
        public const int VmClassCount = 7;

        public const byte MicroEventNone          = 0;
        public const byte MicroEventCronHeartbeat = 1;
        public const byte MicroEventHotShard      = 2;
        public const byte MicroEventCacheWarm     = 3;

        private readonly struct PhaseSpec
        {
            public readonly float Weight;
            public readonly float MinDurSec;
            public readonly float MaxDurSec;
            public readonly float CpuMult;
            public readonly float GpuMult;
            public readonly float RamMult;
            public readonly float ReadMult;
            public readonly float WriteMult;
            public readonly float WanMult;

            public PhaseSpec(
                float weight, float minDurSec, float maxDurSec,
                float cpuMult, float gpuMult, float ramMult,
                float readMult, float writeMult, float wanMult)
            {
                Weight = weight;
                MinDurSec = minDurSec;
                MaxDurSec = maxDurSec;
                CpuMult = cpuMult;
                GpuMult = gpuMult;
                RamMult = ramMult;
                ReadMult = readMult;
                WriteMult = writeMult;
                WanMult = wanMult;
            }

            public float MeanDurSec => 0.5f * (MinDurSec + MaxDurSec);
        }

        private sealed class PathProfile
        {
            public readonly float BaseReadFrac;
            public readonly float BaseAppendRatio;
            public readonly PhaseSpec[] Phases;

            // Pre-normalized phase multipliers (stationary mean == 1.000 per resource)
            public readonly float[] NormCpu = new float[PhaseCount];
            public readonly float[] NormGpu = new float[PhaseCount];
            public readonly float[] NormRam = new float[PhaseCount];
            public readonly float[] NormRead = new float[PhaseCount];
            public readonly float[] NormWrite = new float[PhaseCount];
            public readonly float[] NormWan = new float[PhaseCount];
            public readonly float[] StationaryTimeFrac = new float[PhaseCount];

            // Per-VmClass post-coupling normalization so every (Path, VmClass) maintains stationary mean == 1.000
            public readonly float[] ClassCpuScale = new float[VmClassCount];
            public readonly float[] ClassIoScale = new float[VmClassCount];
            public readonly float[] ClassWanScale = new float[VmClassCount];

            public PathProfile(float baseReadFrac, float baseAppendRatio, PhaseSpec[] phases)
            {
                BaseReadFrac = baseReadFrac;
                BaseAppendRatio = baseAppendRatio;
                Phases = phases;
            }
        }

        private static readonly PathProfile[] Profiles = new PathProfile[PathCount];

        // Static zero-GC domain activity labels indexed by [path, phase]
        private static readonly string[,] ActivityLabels = new string[PathCount, PhaseCount]
        {
            // 0: CloudVms
            {
                "Cloud services nominal",
                "Off-peak quiet window",
                "Colony shift login rush",
                "Ingesting app state logs",
                "Running analytics query",
                "Scaling microservice compute",
                "Committing database WAL",
                "Handling transaction spike",
                "Vacuuming DB & rotating logs"
            },
            // 1: ScientificSims
            {
                "Solver cluster nominal",
                "Inter-run staging lull",
                "Streaming sensor telemetry",
                "Writing simulation output",
                "Staging input mesh dataset",
                "Executing solver epoch",
                "Flushing state checkpoint",
                "Converging adaptive grid",
                "Pruning scratch artifacts"
            },
            // 2: ColdStorage
            {
                "Vault indexing nominal",
                "Cold archive idle",
                "Serving colony retrieval",
                "Receiving colony backup dump",
                "Auditing & restoring archive",
                "Verifying archive parity",
                "Sealing archive snapshot",
                "Indexing metadata burst",
                "Compacting archive blocks"
            },
            // 3: AiTrainingHosting
            {
                "Inference & cluster nominal",
                "Inter-epoch cooldown lull",
                "Serving inference traffic surge",
                "Saving fine-tune shards",
                "Loading training dataset",
                "Training epoch (GPU hot)",
                "Flushing model weights to SAN",
                "Serving burst inference",
                "Pruning old checkpoints"
            },
            // 4: FinancialTrading
            {
                "Market quotes nominal",
                "After-hours quiet book",
                "Market feed traffic surge",
                "Archiving audit trail",
                "Replaying tick history",
                "Running risk models",
                "Settling clearing ledger",
                "Order-book volatility spike",
                "Compacting ledger journal"
            },
            // 5: MediaEntertainment
            {
                "Media delivery nominal",
                "Off-hours low viewership",
                "Prime-time stream peak",
                "Ingesting broadcast reels",
                "Pre-warming CDN origin",
                "Transcoding media masters",
                "Finalizing media manifest",
                "Live event chat & stream burst",
                "Purging expired CDN cache"
            },
            // 6: CadRendering
            {
                "Render farm nominal",
                "Queue idle between shots",
                "Syncing CAD workspace",
                "Exporting rendered frames",
                "Loading 3D hull geometry",
                "Raytracing frame pass",
                "Baking lighting checkpoint",
                "Interactive viewport burst",
                "Clearing render scratch"
            },
            // 7: BlackBoxDefense
            {
                "Enclave monitoring nominal",
                "Low-traffic watch window",
                "Relay uplink burst",
                "Recording encrypted telemetry",
                "Decrypting archive sweep",
                "Running tactical simulation",
                "Sealing black-box vault",
                "Processing radar burst",
                "Rotating encrypted journals"
            }
        };

        static MsrWorkloadDirector()
        {
            // 0: CloudVms (Balanced 55% R / 45% W, Append 0.35)
            Profiles[(int)MsrHostingPathKind.CloudVms] = BuildProfile(MsrHostingPathKind.CloudVms, 0.55f, 0.35f, new[]
            {
                /* Baseline     */ new PhaseSpec(0.45f, 22f, 44f, 1.00f, 1.00f, 1.00f, 1.00f, 1.00f, 1.00f),
                /* QuietLull    */ new PhaseSpec(0.18f, 18f, 36f, 0.68f, 0.72f, 0.88f, 0.44f, 0.36f, 0.65f),
                /* TrafficSurge */ new PhaseSpec(0.25f, 16f, 34f, 1.32f, 1.18f, 1.12f, 1.58f, 1.24f, 1.42f),
                /* WriteIngest  */ new PhaseSpec(0.08f, 16f, 30f, 1.02f, 0.95f, 1.05f, 0.52f, 2.35f, 1.18f),
                /* ReadScan     */ new PhaseSpec(0.00f, 12f, 22f, 1.05f, 0.95f, 1.05f, 1.95f, 0.00f, 0.85f),
                /* ComputeEpoch */ new PhaseSpec(0.00f, 25f, 45f, 1.25f, 1.20f, 1.10f, 0.65f, 0.55f, 0.80f),
                /* Checkpoint   */ new PhaseSpec(0.00f,  6f, 10f, 0.92f, 0.88f, 1.04f, 0.40f, 2.40f, 0.75f),
                /* OltpBurst    */ new PhaseSpec(0.00f,  8f, 18f, 1.28f, 1.10f, 1.08f, 1.35f, 1.65f, 1.20f),
                /* Housekeeping */ new PhaseSpec(0.04f, 12f, 18f, 0.82f, 0.75f, 0.82f, 1.25f, 1.15f, 0.70f)
            });

            // 1: ScientificSims (52% R / 48% W, Append 0.55)
            Profiles[(int)MsrHostingPathKind.ScientificSims] = BuildProfile(MsrHostingPathKind.ScientificSims, 0.52f, 0.55f, new[]
            {
                /* Baseline     */ new PhaseSpec(0.20f, 20f, 38f, 0.96f, 0.96f, 0.98f, 0.95f, 0.85f, 1.00f),
                /* QuietLull    */ new PhaseSpec(0.07f, 14f, 26f, 0.72f, 0.78f, 0.88f, 0.45f, 0.35f, 0.70f),
                /* TrafficSurge */ new PhaseSpec(0.00f, 14f, 26f, 1.15f, 1.05f, 1.05f, 1.30f, 0.90f, 1.35f),
                /* WriteIngest  */ new PhaseSpec(0.00f, 16f, 28f, 0.92f, 0.88f, 1.02f, 0.45f, 2.15f, 1.15f),
                /* ReadScan     */ new PhaseSpec(0.18f, 12f, 24f, 0.94f, 0.88f, 1.04f, 2.10f, 0.00f, 1.10f),
                /* ComputeEpoch */ new PhaseSpec(0.45f, 40f, 80f, 1.14f, 1.10f, 1.08f, 0.55f, 0.38f, 0.92f),
                /* Checkpoint   */ new PhaseSpec(0.10f,  6f, 12f, 0.86f, 0.85f, 1.02f, 0.35f, 2.75f, 0.95f),
                /* OltpBurst    */ new PhaseSpec(0.00f,  8f, 16f, 1.15f, 1.05f, 1.04f, 1.25f, 1.40f, 1.05f),
                /* Housekeeping */ new PhaseSpec(0.00f, 12f, 18f, 0.80f, 0.78f, 0.84f, 1.25f, 1.05f, 0.75f)
            });

            // 2: ColdStorage (50% R / 50% W avg with dramatic ingest/restore peaks, Append 0.85)
            Profiles[(int)MsrHostingPathKind.ColdStorage] = BuildProfile(MsrHostingPathKind.ColdStorage, 0.50f, 0.85f, new[]
            {
                /* Baseline     */ new PhaseSpec(0.22f, 20f, 40f, 0.98f, 1.00f, 1.00f, 0.95f, 0.90f, 1.00f),
                /* QuietLull    */ new PhaseSpec(0.45f, 24f, 48f, 0.72f, 0.80f, 0.92f, 0.32f, 0.22f, 0.55f),
                /* TrafficSurge */ new PhaseSpec(0.00f, 16f, 30f, 1.20f, 1.00f, 1.06f, 1.65f, 0.60f, 1.45f),
                /* WriteIngest  */ new PhaseSpec(0.18f, 24f, 52f, 1.32f, 1.10f, 1.12f, 0.45f, 2.70f, 1.62f),
                /* ReadScan     */ new PhaseSpec(0.11f, 18f, 36f, 1.25f, 1.05f, 1.08f, 2.85f, 0.00f, 1.42f),
                /* ComputeEpoch */ new PhaseSpec(0.00f, 20f, 40f, 1.20f, 1.10f, 1.05f, 0.80f, 0.50f, 0.80f),
                /* Checkpoint   */ new PhaseSpec(0.00f,  6f, 12f, 0.95f, 0.95f, 1.02f, 0.40f, 2.40f, 0.90f),
                /* OltpBurst    */ new PhaseSpec(0.00f, 10f, 18f, 1.18f, 1.00f, 1.04f, 1.40f, 1.35f, 1.15f),
                /* Housekeeping */ new PhaseSpec(0.04f, 12f, 18f, 1.05f, 0.95f, 0.86f, 1.35f, 1.25f, 0.72f)
            });

            // 3: AiTrainingHosting (50% R / 50% W epochal: ReadScan -> ComputeEpoch -> Checkpoint, Append 0.65)
            Profiles[(int)MsrHostingPathKind.AiTrainingHosting] = BuildProfile(MsrHostingPathKind.AiTrainingHosting, 0.50f, 0.65f, new[]
            {
                /* Baseline     */ new PhaseSpec(0.05f, 14f, 24f, 0.95f, 0.95f, 0.98f, 0.95f, 0.85f, 1.00f),
                /* QuietLull    */ new PhaseSpec(0.10f, 12f, 22f, 0.72f, 0.78f, 0.88f, 0.40f, 0.30f, 0.75f),
                /* TrafficSurge */ new PhaseSpec(0.00f, 14f, 26f, 1.20f, 1.12f, 1.06f, 1.30f, 0.80f, 1.40f),
                /* WriteIngest  */ new PhaseSpec(0.00f, 14f, 26f, 0.95f, 0.90f, 1.02f, 0.45f, 2.20f, 1.15f),
                /* ReadScan     */ new PhaseSpec(0.18f, 12f, 22f, 1.02f, 0.88f, 1.06f, 2.45f, 0.00f, 1.25f),
                /* ComputeEpoch */ new PhaseSpec(0.55f, 45f, 90f, 1.12f, 1.12f, 1.06f, 0.52f, 0.28f, 0.92f),
                /* Checkpoint   */ new PhaseSpec(0.12f,  6f, 12f, 0.82f, 0.82f, 1.02f, 0.30f, 3.10f, 1.02f),
                /* OltpBurst    */ new PhaseSpec(0.00f,  8f, 16f, 1.18f, 1.10f, 1.04f, 1.20f, 1.20f, 1.15f),
                /* Housekeeping */ new PhaseSpec(0.00f, 12f, 18f, 0.82f, 0.80f, 0.84f, 1.25f, 1.10f, 0.78f)
            });

            // 4: FinancialTrading (45% R / 55% W, overwrite-heavy Append 0.15)
            Profiles[(int)MsrHostingPathKind.FinancialTrading] = BuildProfile(MsrHostingPathKind.FinancialTrading, 0.45f, 0.15f, new[]
            {
                /* Baseline     */ new PhaseSpec(0.42f, 18f, 36f, 0.96f, 0.98f, 1.00f, 0.95f, 0.95f, 0.98f),
                /* QuietLull    */ new PhaseSpec(0.18f, 14f, 28f, 0.68f, 0.78f, 0.90f, 0.48f, 0.42f, 0.65f),
                /* TrafficSurge */ new PhaseSpec(0.00f, 12f, 24f, 1.22f, 1.10f, 1.06f, 1.35f, 1.25f, 1.38f),
                /* WriteIngest  */ new PhaseSpec(0.00f, 12f, 22f, 0.98f, 0.95f, 1.04f, 0.50f, 2.00f, 1.10f),
                /* ReadScan     */ new PhaseSpec(0.00f, 10f, 18f, 1.02f, 0.95f, 1.04f, 1.90f, 0.00f, 0.90f),
                /* ComputeEpoch */ new PhaseSpec(0.00f, 20f, 36f, 1.20f, 1.12f, 1.06f, 0.70f, 0.65f, 0.90f),
                /* Checkpoint   */ new PhaseSpec(0.06f,  6f, 10f, 0.88f, 0.90f, 1.02f, 0.42f, 2.35f, 0.85f),
                /* OltpBurst    */ new PhaseSpec(0.34f,  8f, 22f, 1.26f, 1.14f, 1.06f, 1.48f, 1.55f, 1.30f),
                /* Housekeeping */ new PhaseSpec(0.00f, 12f, 18f, 0.82f, 0.82f, 0.86f, 1.20f, 1.10f, 0.72f)
            });

            // 5: MediaEntertainment (82% R / 18% W, Append 0.60)
            Profiles[(int)MsrHostingPathKind.MediaEntertainment] = BuildProfile(MsrHostingPathKind.MediaEntertainment, 0.82f, 0.60f, new[]
            {
                /* Baseline     */ new PhaseSpec(0.30f, 20f, 40f, 0.96f, 0.96f, 1.00f, 0.95f, 0.80f, 0.96f),
                /* QuietLull    */ new PhaseSpec(0.17f, 18f, 36f, 0.66f, 0.72f, 0.88f, 0.48f, 0.35f, 0.60f),
                /* TrafficSurge */ new PhaseSpec(0.38f, 20f, 44f, 1.22f, 1.18f, 1.08f, 1.46f, 0.55f, 1.32f),
                /* WriteIngest  */ new PhaseSpec(0.11f, 16f, 32f, 1.08f, 1.12f, 1.06f, 0.55f, 3.10f, 1.12f),
                /* ReadScan     */ new PhaseSpec(0.00f, 14f, 24f, 1.05f, 1.00f, 1.04f, 1.85f, 0.00f, 1.15f),
                /* ComputeEpoch */ new PhaseSpec(0.00f, 24f, 48f, 1.20f, 1.22f, 1.08f, 0.75f, 0.65f, 0.85f),
                /* Checkpoint   */ new PhaseSpec(0.00f,  6f, 10f, 0.90f, 0.88f, 1.02f, 0.45f, 2.40f, 0.80f),
                /* OltpBurst    */ new PhaseSpec(0.00f, 10f, 20f, 1.18f, 1.12f, 1.06f, 1.40f, 1.00f, 1.28f),
                /* Housekeeping */ new PhaseSpec(0.04f, 12f, 18f, 0.80f, 0.75f, 0.84f, 1.10f, 1.35f, 0.68f)
            });

            // 6: CadRendering (55% R / 45% W, ReadScan -> ComputeEpoch -> WriteIngest, Append 0.70)
            Profiles[(int)MsrHostingPathKind.CadRendering] = BuildProfile(MsrHostingPathKind.CadRendering, 0.55f, 0.70f, new[]
            {
                /* Baseline     */ new PhaseSpec(0.00f, 16f, 30f, 0.96f, 0.96f, 0.98f, 0.95f, 0.90f, 1.00f),
                /* QuietLull    */ new PhaseSpec(0.22f, 16f, 32f, 0.70f, 0.76f, 0.88f, 0.42f, 0.32f, 0.72f),
                /* TrafficSurge */ new PhaseSpec(0.00f, 14f, 26f, 1.15f, 1.05f, 1.05f, 1.30f, 0.85f, 1.35f),
                /* WriteIngest  */ new PhaseSpec(0.18f, 14f, 28f, 0.96f, 0.90f, 1.04f, 0.48f, 2.45f, 1.32f),
                /* ReadScan     */ new PhaseSpec(0.15f, 12f, 22f, 1.02f, 0.88f, 1.06f, 2.40f, 0.00f, 1.18f),
                /* ComputeEpoch */ new PhaseSpec(0.45f, 38f, 76f, 1.16f, 1.14f, 1.06f, 0.56f, 0.42f, 0.92f),
                /* Checkpoint   */ new PhaseSpec(0.00f,  6f, 10f, 0.88f, 0.85f, 1.02f, 0.35f, 2.50f, 0.95f),
                /* OltpBurst    */ new PhaseSpec(0.00f,  8f, 16f, 1.18f, 1.08f, 1.04f, 1.20f, 1.25f, 1.10f),
                /* Housekeeping */ new PhaseSpec(0.00f, 12f, 18f, 0.82f, 0.78f, 0.84f, 1.20f, 1.05f, 0.75f)
            });

            // 7: BlackBoxDefense (30% R / 70% W write-heavy telemetry, Append 0.78)
            Profiles[(int)MsrHostingPathKind.BlackBoxDefense] = BuildProfile(MsrHostingPathKind.BlackBoxDefense, 0.30f, 0.78f, new[]
            {
                /* Baseline     */ new PhaseSpec(0.38f, 20f, 40f, 0.96f, 0.96f, 1.00f, 0.95f, 0.90f, 0.96f),
                /* QuietLull    */ new PhaseSpec(0.00f, 14f, 26f, 0.74f, 0.80f, 0.90f, 0.55f, 0.45f, 0.72f),
                /* TrafficSurge */ new PhaseSpec(0.00f, 14f, 26f, 1.18f, 1.08f, 1.06f, 1.30f, 1.15f, 1.35f),
                /* WriteIngest  */ new PhaseSpec(0.32f, 22f, 44f, 1.06f, 1.02f, 1.04f, 0.52f, 1.50f, 1.14f),
                /* ReadScan     */ new PhaseSpec(0.10f, 12f, 22f, 0.98f, 0.95f, 1.04f, 2.60f, 0.00f, 0.92f),
                /* ComputeEpoch */ new PhaseSpec(0.00f, 24f, 48f, 1.18f, 1.12f, 1.06f, 0.70f, 0.65f, 0.90f),
                /* Checkpoint   */ new PhaseSpec(0.00f,  6f, 10f, 0.90f, 0.88f, 1.02f, 0.40f, 2.20f, 0.85f),
                /* OltpBurst    */ new PhaseSpec(0.15f, 10f, 22f, 1.26f, 1.16f, 1.06f, 1.25f, 1.35f, 1.24f),
                /* Housekeeping */ new PhaseSpec(0.05f, 12f, 18f, 0.84f, 0.82f, 0.84f, 1.35f, 0.95f, 0.76f)
            });
        }

        private static PathProfile BuildProfile(MsrHostingPathKind path, float baseReadFrac, float baseAppendRatio, PhaseSpec[] phases)
        {
            var prof = new PathProfile(baseReadFrac, baseAppendRatio, phases);

            // Build exact neutral embedded Markov transition matrix T[i, j] matching PickNextPhase
            // (including 0.25x non-repeat factor and chained pipelines) so stationary normalization is exact!
            var trans = new float[PhaseCount, PhaseCount];
            for (int i = 0; i < PhaseCount; i++)
            {
                MsrWorkloadPhase cur = (MsrWorkloadPhase)i;
                if (path == MsrHostingPathKind.AiTrainingHosting)
                {
                    if (cur == MsrWorkloadPhase.ReadScan) trans[i, (int)MsrWorkloadPhase.ComputeEpoch] = 1f;
                    else if (cur == MsrWorkloadPhase.ComputeEpoch) trans[i, (int)MsrWorkloadPhase.Checkpoint] = 1f;
                    else if (cur == MsrWorkloadPhase.Checkpoint)
                    {
                        trans[i, (int)MsrWorkloadPhase.QuietLull] = 0.22f;
                        trans[i, (int)MsrWorkloadPhase.ReadScan] = 0.78f;
                    }
                    else trans[i, (int)MsrWorkloadPhase.ReadScan] = 1f;
                    continue;
                }
                if (path == MsrHostingPathKind.CadRendering)
                {
                    if (cur == MsrWorkloadPhase.ReadScan) trans[i, (int)MsrWorkloadPhase.ComputeEpoch] = 1f;
                    else if (cur == MsrWorkloadPhase.ComputeEpoch) trans[i, (int)MsrWorkloadPhase.WriteIngest] = 1f;
                    else if (cur == MsrWorkloadPhase.WriteIngest)
                    {
                        trans[i, (int)MsrWorkloadPhase.QuietLull] = 0.42f;
                        trans[i, (int)MsrWorkloadPhase.ReadScan] = 0.58f;
                    }
                    else trans[i, (int)MsrWorkloadPhase.ReadScan] = 1f;
                    continue;
                }

                float rowSum = 0f;
                for (int j = 0; j < PhaseCount; j++)
                {
                    float w = Math.Max(0f, phases[j].Weight);
                    if (j == i && j != (int)MsrWorkloadPhase.Baseline && w > 0f)
                        w *= 0.25f;
                    trans[i, j] = w;
                    rowSum += w;
                }
                if (rowSum > 0.0001f)
                {
                    for (int j = 0; j < PhaseCount; j++) trans[i, j] /= rowSum;
                }
                else
                {
                    trans[i, 0] = 1f;
                }

                if (path == MsrHostingPathKind.ScientificSims && cur == MsrWorkloadPhase.ComputeEpoch)
                {
                    for (int j = 0; j < PhaseCount; j++) trans[i, j] *= 0.45f;
                    trans[i, (int)MsrWorkloadPhase.Checkpoint] += 0.55f;
                }
            }

            // Power iteration for exact embedded chain stationary visits v = v * T
            var visits = new float[PhaseCount];
            var nextVisits = new float[PhaseCount];
            for (int i = 0; i < PhaseCount; i++) visits[i] = 1f / PhaseCount;
            for (int iter = 0; iter < 64; iter++)
            {
                for (int j = 0; j < PhaseCount; j++) nextVisits[j] = 0f;
                for (int i = 0; i < PhaseCount; i++)
                {
                    float vi = visits[i];
                    if (vi <= 0f) continue;
                    for (int j = 0; j < PhaseCount; j++)
                        nextVisits[j] += vi * trans[i, j];
                }
                for (int j = 0; j < PhaseCount; j++) visits[j] = nextVisits[j];
            }

            // Renewal-reward exact stationary time fraction: pi_s = (v_s * MeanDur_s) / sum(v_k * MeanDur_k)
            float sumTime = 0f;
            for (int s = 0; s < PhaseCount; s++)
            {
                float t = Math.Max(0f, visits[s]) * phases[s].MeanDurSec;
                prof.StationaryTimeFrac[s] = t;
                sumTime += t;
            }
            if (sumTime <= 0.0001f) sumTime = 1f;
            for (int s = 0; s < PhaseCount; s++)
                prof.StationaryTimeFrac[s] /= sumTime;

            float meanCpu = 0f, meanGpu = 0f, meanRam = 0f, meanRead = 0f, meanWrite = 0f, meanWan = 0f;
            for (int s = 0; s < PhaseCount; s++)
            {
                float pi = prof.StationaryTimeFrac[s];
                float arcBypass = GetArcMissMultiplier((MsrWorkloadPhase)s, MsrVmStatus.Running);
                meanCpu   += pi * phases[s].CpuMult;
                meanGpu   += pi * phases[s].GpuMult;
                meanRam   += pi * phases[s].RamMult;
                meanRead  += pi * phases[s].ReadMult * arcBypass;
                meanWrite += pi * phases[s].WriteMult;
                meanWan   += pi * phases[s].WanMult;
            }

            float invCpu   = meanCpu   > 0.001f ? (1f / meanCpu)   : 1f;
            float invGpu   = meanGpu   > 0.001f ? (1f / meanGpu)   : 1f;
            float invRam   = meanRam   > 0.001f ? (1f / meanRam)   : 1f;
            float invRead  = meanRead  > 0.001f ? (1f / meanRead)  : 1f;
            float invWrite = meanWrite > 0.001f ? (1f / meanWrite) : 1f;
            float invWan   = meanWan   > 0.001f ? (1f / meanWan)   : 1f;

            for (int s = 0; s < PhaseCount; s++)
            {
                prof.NormCpu[s]   = phases[s].CpuMult   * invCpu;
                prof.NormGpu[s]   = phases[s].GpuMult   * invGpu;
                prof.NormRam[s]   = phases[s].RamMult   * invRam;
                prof.NormRead[s]  = phases[s].ReadMult  * invRead;
                prof.NormWrite[s] = phases[s].WriteMult * invWrite;
                prof.NormWan[s]   = phases[s].WanMult   * invWan;
            }

            // Precompute exact per-VmClass normalization using each class's real read/write split and ARC bypass!
            for (int cIdx = 0; cIdx < VmClassCount; cIdx++)
            {
                MsrVmClass vc = (MsrVmClass)cIdx;
                float clsReadFrac = ComputeEffectiveReadFraction(baseReadFrac, vc);
                float clsWriteFrac = 1f - clsReadFrac;
                float sumC = 0f, sumIo = 0f, sumW = 0f;
                for (int s = 0; s < PhaseCount; s++)
                {
                    float pi = prof.StationaryTimeFrac[s];
                    MsrWorkloadPhase ph = (MsrWorkloadPhase)s;
                    float arcBypass = GetArcMissMultiplier(ph, MsrVmStatus.Running);
                    GetRawClassPhaseFactors(vc, ph, out float cFac, out float rFac, out float wFac, out float wanFac);
                    sumC  += pi * prof.NormCpu[s] * cFac;
                    sumIo += pi * (clsReadFrac * prof.NormRead[s] * rFac * arcBypass + clsWriteFrac * prof.NormWrite[s] * wFac);
                    sumW  += pi * prof.NormWan[s] * wanFac;
                }
                prof.ClassCpuScale[cIdx] = sumC  > 0.01f ? (1f / sumC)  : 1f;
                prof.ClassIoScale[cIdx]  = sumIo > 0.01f ? (1f / sumIo) : 1f;
                prof.ClassWanScale[cIdx] = sumW  > 0.01f ? (1f / sumW)  : 1f;
            }

            return prof;
        }

        private static PathProfile GetProfile(MsrHostingPathKind path)
        {
            int idx = (int)path;
            if (idx < 0 || idx >= PathCount) idx = 0;
            return Profiles[idx];
        }

        private static void GetRawClassPhaseFactors(
            MsrVmClass vmClass,
            MsrWorkloadPhase phase,
            out float cpuFactor,
            out float readFactor,
            out float writeFactor,
            out float wanFactor)
        {
            cpuFactor = 1f;
            readFactor = 1f;
            writeFactor = 1f;
            wanFactor = 1f;

            switch (phase)
            {
                case MsrWorkloadPhase.TrafficSurge:
                    if (vmClass == MsrVmClass.EdgeNet || vmClass == MsrVmClass.App) { cpuFactor = 1.18f; wanFactor = 1.15f; }
                    else if (vmClass == MsrVmClass.Memory || vmClass == MsrVmClass.Storage) { readFactor = 1.15f; }
                    else if (vmClass == MsrVmClass.Accelerator) { cpuFactor = 0.90f; }
                    break;

                case MsrWorkloadPhase.ComputeEpoch:
                    if (vmClass == MsrVmClass.Accelerator || vmClass == MsrVmClass.Compute) { cpuFactor = 1.12f; }
                    else if (vmClass == MsrVmClass.Storage) { readFactor = 0.72f; writeFactor = 0.65f; cpuFactor = 0.85f; }
                    break;

                case MsrWorkloadPhase.Checkpoint:
                case MsrWorkloadPhase.WriteIngest:
                    if (vmClass == MsrVmClass.Storage || vmClass == MsrVmClass.Memory) { writeFactor = 1.25f; cpuFactor = 1.06f; }
                    else if (vmClass == MsrVmClass.EdgeNet) { wanFactor = 1.12f; }
                    else if (vmClass == MsrVmClass.Compute || vmClass == MsrVmClass.Accelerator) { cpuFactor = 0.88f; }
                    break;

                case MsrWorkloadPhase.ReadScan:
                    if (vmClass == MsrVmClass.Storage || vmClass == MsrVmClass.Memory) { readFactor = 1.25f; writeFactor = 0.00f; }
                    else if (vmClass == MsrVmClass.Compute) { cpuFactor = 1.06f; writeFactor = 0.00f; }
                    else { writeFactor = 0.00f; }
                    break;

                case MsrWorkloadPhase.Housekeeping:
                    if (vmClass == MsrVmClass.Storage || vmClass == MsrVmClass.Memory) { readFactor = 1.20f; writeFactor = 1.15f; }
                    break;
            }
        }

        // =====================================================================
        // FAST DETERMINISTIC SPLITMIX64 PRNG (ZERO GC)
        // =====================================================================
        public static ulong SeedFromContract(int contractId, double calendarSeconds, float ageSeconds)
        {
            unchecked
            {
                ulong seed = (ulong)(uint)contractId * 0x9E3779B97F4A7C15UL
                           ^ (ulong)(long)calendarSeconds * 0xBF58476D1CE4E5B9UL
                           ^ (ulong)(long)(ageSeconds * 10f) * 0x94D049BB133111EBUL
                           ^ 0xD1B54A32D192ED03UL;
                if (seed == 0UL) seed = 0x9E3779B97F4A7C15UL;
                NextU64(ref seed);
                return seed;
            }
        }

        public static ulong NextU64(ref ulong state)
        {
            unchecked
            {
                if (state == 0UL) state = 0x9E3779B97F4A7C15UL;
                ulong z = (state += 0x9E3779B97F4A7C15UL);
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        public static float NextFloat01(ref ulong state)
        {
            return (NextU64(ref state) >> 40) * (1.0f / 16777216.0f);
        }

        private static float NextIrwinHallGaussian(ref ulong state)
        {
            // Sum of 3 uniforms minus 1.5 -> mean 0, stdDev 0.5, range [-1.5, +1.5], zero trig/log calls!
            return (NextFloat01(ref state) + NextFloat01(ref state) + NextFloat01(ref state)) - 1.5f;
        }

        private static float StepOrnsteinUhlenbeck(float cur, float dt, float tauSec, float sigma, ref ulong rng)
        {
            float decay = (float)Math.Exp(-dt / Math.Max(0.25f, tauSec));
            float xi = NextIrwinHallGaussian(ref rng);
            return Clamp(cur * decay + sigma * xi, -1.0f, 1.0f);
        }

        // =====================================================================
        // PER-CONTRACT STEP (CALLED ONCE PER TICK IN PASS 1A BEFORE VM EVAL)
        // =====================================================================
        public static void StepContract(
            MsrActiveContract c,
            float dt,
            float timeOfDay01,
            double calendarSeconds,
            float contractFill01,
            bool emergencyCompaction)
        {
            if (c == null || dt <= 0f) return;

            PathProfile prof = GetProfile(c.Path);

            // 1. Auto-seed deterministic SplitMix64 state on first tick or load, with staggered initial timer
            if (c.WorkloadRngState == 0UL)
            {
                c.WorkloadRngState = SeedFromContract(c.ContractId, calendarSeconds, c.AgeSeconds);
                if (c.Mode == MsrWorkloadMode.BatchJob)
                {
                    c.WorkloadPhase = MsrWorkloadPhase.ComputeEpoch;
                    c.WorkloadPhaseDurationSec = 60f;
                }
                else
                {
                    c.WorkloadPhase = PickNextPhase(c, prof, timeOfDay01, calendarSeconds, contractFill01, emergencyCompaction, isInit: true);
                    PhaseSpec initSpec = prof.Phases[(int)c.WorkloadPhase];
                    c.WorkloadPhaseDurationSec = Lerp(initSpec.MinDurSec, initSpec.MaxDurSec, NextFloat01(ref c.WorkloadRngState));
                }
                // Stagger remaining timer across [15%..100%] so 20 loaded contracts never transition in unison on tick 1
                c.WorkloadPhaseRemainingSec = c.WorkloadPhaseDurationSec * (0.15f + 0.85f * NextFloat01(ref c.WorkloadRngState));

                int pIdx = (int)c.WorkloadPhase;
                c.EnvCpuMult        = prof.NormCpu[pIdx];
                c.EnvGpuMult        = prof.NormGpu[pIdx];
                c.EnvRamMult        = prof.NormRam[pIdx];
                c.EnvReadMult       = prof.NormRead[pIdx];
                c.EnvWriteMult      = prof.NormWrite[pIdx];
                c.EnvWanMult        = prof.NormWan[pIdx];
                c.EnvDownstreamMult = 0.5f * (c.EnvCpuMult + c.EnvWanMult);
            }

            // 2. Advance Markov phase timer (with BatchJob milestone & SAN FULL emergency preemption)
            if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                if (c.BatchCheckpointBurstRemainingSec > 0.01f)
                {
                    c.WorkloadPhase = MsrWorkloadPhase.Checkpoint;
                    c.WorkloadPhaseRemainingSec = c.BatchCheckpointBurstRemainingSec;
                    c.WorkloadPhaseDurationSec = 6.0f;
                }
                else if (emergencyCompaction && c.WorkloadPhase != MsrWorkloadPhase.Housekeeping)
                {
                    c.WorkloadPhase = MsrWorkloadPhase.Housekeeping;
                    c.WorkloadPhaseDurationSec = 14f;
                    c.WorkloadPhaseRemainingSec = 14f;
                }
                else
                {
                    c.WorkloadPhaseRemainingSec -= dt;
                    if (c.WorkloadPhaseRemainingSec <= 0f || c.WorkloadPhase == MsrWorkloadPhase.Checkpoint)
                    {
                        if (c.WorkloadPhase == MsrWorkloadPhase.ComputeEpoch)
                        {
                            c.WorkloadPhase = MsrWorkloadPhase.ReadScan;
                            c.WorkloadPhaseDurationSec = Lerp(10f, 16f, NextFloat01(ref c.WorkloadRngState));
                        }
                        else
                        {
                            c.WorkloadPhase = MsrWorkloadPhase.ComputeEpoch;
                            c.WorkloadPhaseDurationSec = Lerp(45f, 80f, NextFloat01(ref c.WorkloadRngState));
                        }
                        c.WorkloadPhaseRemainingSec = c.WorkloadPhaseDurationSec;
                    }
                }
            }
            else
            {
                // Immediate emergency compaction preemption when backing VDEV hits 100% SAN FULL!
                if (emergencyCompaction && c.WorkloadPhase != MsrWorkloadPhase.Housekeeping)
                {
                    c.WorkloadPhase = MsrWorkloadPhase.Housekeeping;
                    c.WorkloadPhaseDurationSec = 14f;
                    c.WorkloadPhaseRemainingSec = 14f;
                }
                else
                {
                    c.WorkloadPhaseRemainingSec -= dt;
                    if (c.WorkloadPhaseRemainingSec <= 0f)
                    {
                        c.WorkloadPhase = PickNextPhase(c, prof, timeOfDay01, calendarSeconds, contractFill01, emergencyCompaction, isInit: false);
                        PhaseSpec nextSpec = prof.Phases[(int)c.WorkloadPhase];
                        c.WorkloadPhaseDurationSec = Lerp(nextSpec.MinDurSec, nextSpec.MaxDurSec, NextFloat01(ref c.WorkloadRngState));
                        c.WorkloadPhaseRemainingSec = c.WorkloadPhaseDurationSec;
                    }
                }
            }

            // 3. Exponentially ease contract envelopes toward current phase targets (with tier propagation lag!)
            int curIdx = (int)c.WorkloadPhase;
            bool sharpPhase = c.WorkloadPhase == MsrWorkloadPhase.Checkpoint || c.WorkloadPhase == MsrWorkloadPhase.OltpBurst;
            bool calmPhase  = c.WorkloadPhase == MsrWorkloadPhase.Baseline || c.WorkloadPhase == MsrWorkloadPhase.QuietLull;

            float wanTau  = sharpPhase ? 1.1f : (calmPhase ? 3.8f : 2.4f);
            float mainTau = sharpPhase ? 1.2f : (calmPhase ? 4.5f : 3.5f);
            float downTau = sharpPhase ? 2.0f : 3.2f;

            float alphaWan  = 1f - (float)Math.Exp(-dt / wanTau);
            float alphaMain = 1f - (float)Math.Exp(-dt / mainTau);
            float alphaDown = 1f - (float)Math.Exp(-dt / downTau);

            float tCpu   = prof.NormCpu[curIdx];
            float tGpu   = prof.NormGpu[curIdx];
            float tRam   = prof.NormRam[curIdx];
            float tRead  = prof.NormRead[curIdx];
            float tWrite = prof.NormWrite[curIdx];
            float tWan   = prof.NormWan[curIdx];

            if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                // Keep Batch compute/GPU sustained while storage R/W reflects ReadScan / ComputeEpoch / Checkpoint!
                tCpu = 1.0f;
                tGpu = 1.0f;
                tRam = 1.04f;
                if (c.WorkloadPhase == MsrWorkloadPhase.Checkpoint) { tRead = 0.35f; tWrite = 2.60f; }
                else if (c.WorkloadPhase == MsrWorkloadPhase.ReadScan) { tRead = 2.15f; tWrite = 0.00f; }
                else if (c.WorkloadPhase == MsrWorkloadPhase.Housekeeping) { tRead = 1.25f; tWrite = 1.15f; }
                else { tRead = 0.65f; tWrite = 0.55f; }
            }

            c.EnvWanMult        = LerpUnclamped(c.EnvWanMult, tWan, alphaWan);
            c.EnvCpuMult        = LerpUnclamped(c.EnvCpuMult, tCpu, alphaMain);
            c.EnvGpuMult        = LerpUnclamped(c.EnvGpuMult, tGpu, alphaMain);
            c.EnvRamMult        = LerpUnclamped(c.EnvRamMult, tRam, alphaMain);
            c.EnvReadMult       = LerpUnclamped(c.EnvReadMult, tRead, alphaMain);
            c.EnvWriteMult      = LerpUnclamped(c.EnvWriteMult, tWrite, alphaMain);
            c.EnvDownstreamMult = LerpUnclamped(c.EnvDownstreamMult, 0.5f * (c.EnvCpuMult + c.EnvWanMult), alphaDown);

            // 4. Advance slow contract-level Ornstein-Uhlenbeck (AR(1)) stochastic jitter
            c.JitterCompute = StepOrnsteinUhlenbeck(c.JitterCompute, dt, tauSec: 6.0f, sigma: 0.24f, ref c.WorkloadRngState);
            c.JitterStorage = StepOrnsteinUhlenbeck(c.JitterStorage, dt, tauSec: 5.5f, sigma: 0.26f, ref c.WorkloadRngState);
            c.JitterNetwork = StepOrnsteinUhlenbeck(c.JitterNetwork, dt, tauSec: 5.0f, sigma: 0.26f, ref c.WorkloadRngState);
        }

        private static MsrWorkloadPhase PickNextPhase(
            MsrActiveContract c,
            PathProfile prof,
            float timeOfDay01,
            double calendarSeconds,
            float contractFill01,
            bool emergencyCompaction,
            bool isInit)
        {
            if (emergencyCompaction)
                return MsrWorkloadPhase.Housekeeping;

            // Natural chained pipelines for epochal paths (AI Training, CAD Rendering, Scientific Sims)
            if (!isInit)
            {
                if (c.Path == MsrHostingPathKind.AiTrainingHosting)
                {
                    if (c.WorkloadPhase == MsrWorkloadPhase.ReadScan) return MsrWorkloadPhase.ComputeEpoch;
                    if (c.WorkloadPhase == MsrWorkloadPhase.ComputeEpoch) return MsrWorkloadPhase.Checkpoint;
                    if (c.WorkloadPhase == MsrWorkloadPhase.Checkpoint)
                    {
                        if (contractFill01 > 0.74f || (contractFill01 > 0.62f && NextFloat01(ref c.WorkloadRngState) < 0.50f))
                            return MsrWorkloadPhase.Housekeeping;
                        return NextFloat01(ref c.WorkloadRngState) < 0.22f ? MsrWorkloadPhase.QuietLull : MsrWorkloadPhase.ReadScan;
                    }
                    if (c.WorkloadPhase == MsrWorkloadPhase.QuietLull || c.WorkloadPhase == MsrWorkloadPhase.Housekeeping || c.WorkloadPhase == MsrWorkloadPhase.Baseline)
                        return MsrWorkloadPhase.ReadScan;
                }
                else if (c.Path == MsrHostingPathKind.CadRendering)
                {
                    if (c.WorkloadPhase == MsrWorkloadPhase.ReadScan) return MsrWorkloadPhase.ComputeEpoch;
                    if (c.WorkloadPhase == MsrWorkloadPhase.ComputeEpoch) return MsrWorkloadPhase.WriteIngest;
                    if (c.WorkloadPhase == MsrWorkloadPhase.WriteIngest)
                    {
                        if (contractFill01 > 0.74f || (contractFill01 > 0.62f && NextFloat01(ref c.WorkloadRngState) < 0.50f))
                            return MsrWorkloadPhase.Housekeeping;
                        return NextFloat01(ref c.WorkloadRngState) < 0.42f ? MsrWorkloadPhase.QuietLull : MsrWorkloadPhase.ReadScan;
                    }
                    if (c.WorkloadPhase == MsrWorkloadPhase.QuietLull || c.WorkloadPhase == MsrWorkloadPhase.Housekeeping)
                        return MsrWorkloadPhase.ReadScan;
                }
                else if (c.Path == MsrHostingPathKind.ScientificSims)
                {
                    if (c.WorkloadPhase == MsrWorkloadPhase.ComputeEpoch && NextFloat01(ref c.WorkloadRngState) < 0.55f)
                        return MsrWorkloadPhase.Checkpoint;
                }
            }

            // Compute local colony time-of-day (0.00 = Sunrise, 0.25 = Solar Noon, 0.50 = Sunset, 0.75 = Midnight)
            float tz = MsrLivingVmSim.ComputeTimezoneOffsetDays(c.ContractId);
            float tod = timeOfDay01 - tz;
            tod -= (float)Math.Floor(tod);
            bool isDayWindow     = tod < 0.44f;
            bool isEveningWindow = tod >= 0.46f && tod < 0.72f;
            bool isDeepNight     = tod >= 0.68f && tod < 0.94f;

            MsrCalendarDate cal = MsrCalendarAndMarketMath.DecomposeDate(calendarSeconds);

            float totalW = 0f;
            // Stack-allocated 9-element weights (zero GC!)
            float w0 = 0f, w1 = 0f, w2 = 0f, w3 = 0f, w4 = 0f, w5 = 0f, w6 = 0f, w7 = 0f, w8 = 0f;
            for (int s = 0; s < PhaseCount; s++)
            {
                float w = prof.Phases[s].Weight;
                MsrWorkloadPhase ph = (MsrWorkloadPhase)s;

                // Avoid repeating the exact same phase consecutively (except Baseline) for lively transitions
                if (!isInit && ph == c.WorkloadPhase && ph != MsrWorkloadPhase.Baseline && w > 0f)
                    w *= 0.25f;

                // Organic fill-driven Housekeeping: silent below 54% (lets slow writers grow naturally), ramps cleanly above 60-76%
                if (ph == MsrWorkloadPhase.Housekeeping)
                {
                    if (contractFill01 > 0.76f) w = Math.Max(w, 0.55f);
                    else if (contractFill01 > 0.68f) w = Math.Max(w, 0.24f);
                    else if (contractFill01 > 0.60f) w = Math.Max(w, 0.10f);
                    else if (contractFill01 < 0.54f) w = 0f;
                }

                // 24-hour mean-preserving Diurnal Phase-Bias (Stationeers day/night rhythm!)
                if (c.DiurnalProfile == MsrDiurnalProfile.DayPeak)
                {
                    if (isDayWindow)
                    {
                        if (ph == MsrWorkloadPhase.TrafficSurge || ph == MsrWorkloadPhase.OltpBurst || ph == MsrWorkloadPhase.ComputeEpoch)
                            w *= 1.45f;
                        else if (ph == MsrWorkloadPhase.QuietLull)
                            w *= 0.55f;
                    }
                    else if (isDeepNight)
                    {
                        if (ph == MsrWorkloadPhase.QuietLull)
                            w *= 1.65f;
                        else if (ph == MsrWorkloadPhase.Housekeeping && contractFill01 > 0.52f)
                            w = Math.Max(w * 1.85f, 0.14f); // 2 AM DB vacuum & log rotation!
                        else if (ph == MsrWorkloadPhase.TrafficSurge || ph == MsrWorkloadPhase.OltpBurst)
                            w *= 0.55f;
                    }
                }
                else if (c.DiurnalProfile == MsrDiurnalProfile.OffPeak)
                {
                    if (isEveningWindow && c.Path == MsrHostingPathKind.MediaEntertainment)
                    {
                        if (ph == MsrWorkloadPhase.TrafficSurge) w *= 1.55f;
                        else if (ph == MsrWorkloadPhase.QuietLull) w *= 0.50f;
                    }
                    else if (isDeepNight && c.Path == MsrHostingPathKind.ColdStorage)
                    {
                        if (ph == MsrWorkloadPhase.WriteIngest || ph == MsrWorkloadPhase.ReadScan) w *= 1.65f;
                        else if (ph == MsrWorkloadPhase.QuietLull) w *= 0.65f;
                    }
                    else if (isDayWindow)
                    {
                        if (ph == MsrWorkloadPhase.QuietLull) w *= 1.45f;
                        else if (ph == MsrWorkloadPhase.TrafficSurge || ph == MsrWorkloadPhase.WriteIngest) w *= 0.65f;
                    }
                }

                // Calendar synergy (Month-End Closing & Weekend)
                if (cal.IsMonthEndClosing && (c.Path == MsrHostingPathKind.FinancialTrading || c.Path == MsrHostingPathKind.CloudVms))
                {
                    if (ph == MsrWorkloadPhase.OltpBurst || ph == MsrWorkloadPhase.Checkpoint) w *= 1.35f;
                }
                if (cal.IsWeekend)
                {
                    if (c.Path == MsrHostingPathKind.MediaEntertainment && ph == MsrWorkloadPhase.TrafficSurge) w *= 1.25f;
                    if (c.Path == MsrHostingPathKind.CloudVms && ph == MsrWorkloadPhase.Housekeeping && contractFill01 > 0.55f) w *= 1.40f;
                }

                if (w < 0f) w = 0f;
                switch (s)
                {
                    case 0: w0 = w; break; case 1: w1 = w; break; case 2: w2 = w; break;
                    case 3: w3 = w; break; case 4: w4 = w; break; case 5: w5 = w; break;
                    case 6: w6 = w; break; case 7: w7 = w; break; case 8: w8 = w; break;
                }
                totalW += w;
            }

            if (totalW <= 0.0001f) return MsrWorkloadPhase.Baseline;

            float roll = NextFloat01(ref c.WorkloadRngState) * totalW;
            float acc = w0; if (roll <= acc) return MsrWorkloadPhase.Baseline;
            acc += w1; if (roll <= acc) return MsrWorkloadPhase.QuietLull;
            acc += w2; if (roll <= acc) return MsrWorkloadPhase.TrafficSurge;
            acc += w3; if (roll <= acc) return MsrWorkloadPhase.WriteIngest;
            acc += w4; if (roll <= acc) return MsrWorkloadPhase.ReadScan;
            acc += w5; if (roll <= acc) return MsrWorkloadPhase.ComputeEpoch;
            acc += w6; if (roll <= acc) return MsrWorkloadPhase.Checkpoint;
            acc += w7; if (roll <= acc) return MsrWorkloadPhase.OltpBurst;
            return MsrWorkloadPhase.Housekeeping;
        }

        // =====================================================================
        // PER-VM MICRO-JITTER & MICRO-LIFE BEATS (0 B/TICK)
        // =====================================================================
        public static void StepVmMicroDynamics(MsrActiveContract c, MsrVmInstance vm, MsrVmClass vmClass, float dt)
        {
            if (c == null || vm == null || dt <= 0f) return;

            vm.VmIoJitter      = StepOrnsteinUhlenbeck(vm.VmIoJitter,      dt, tauSec: 2.5f, sigma: 0.34f, ref c.WorkloadRngState);
            vm.VmComputeJitter = StepOrnsteinUhlenbeck(vm.VmComputeJitter, dt, tauSec: 3.5f, sigma: 0.28f, ref c.WorkloadRngState);

            // Per-VM micro-life beat state machine
            if (vm.VmMicroTimerSec <= 0f)
            {
                if (vm.VmMicroEvent != MicroEventNone)
                {
                    // Return to quiet interval
                    vm.VmMicroEvent = MicroEventNone;
                    vm.VmMicroTimerSec = vmClass == MsrVmClass.Control
                        ? Lerp(42f, 75f, NextFloat01(ref c.WorkloadRngState))
                        : Lerp(75f, 165f, NextFloat01(ref c.WorkloadRngState));
                }
                else
                {
                    // Trigger role-authentic micro-beat
                    if (vmClass == MsrVmClass.Control)
                    {
                        vm.VmMicroEvent = MicroEventCronHeartbeat;
                        vm.VmMicroTimerSec = 2.5f;
                    }
                    else if (vmClass == MsrVmClass.Memory)
                    {
                        vm.VmMicroEvent = MicroEventCacheWarm;
                        vm.VmMicroTimerSec = Lerp(10f, 15f, NextFloat01(ref c.WorkloadRngState));
                    }
                    else if (vmClass == MsrVmClass.App || vmClass == MsrVmClass.Compute)
                    {
                        vm.VmMicroEvent = MicroEventHotShard;
                        vm.VmMicroTimerSec = Lerp(6f, 11f, NextFloat01(ref c.WorkloadRngState));
                    }
                    else
                    {
                        vm.VmMicroTimerSec = Lerp(60f, 120f, NextFloat01(ref c.WorkloadRngState));
                    }
                }
            }
            else
            {
                vm.VmMicroTimerSec -= dt;
            }
        }

        // =====================================================================
        // COUPLED RESOURCE MULTIPLIER QUERIES (ZERO GC)
        // =====================================================================
        public static float GetEffectiveCpuMult(MsrActiveContract c, MsrVmInstance vm, MsrVmClass vmClass)
        {
            if (c == null) return 1f;
            PathProfile prof = GetProfile(c.Path);
            GetRawClassPhaseFactors(vmClass, c.WorkloadPhase, out float cFac, out _, out _, out _);

            // Tier propagation lag: EdgeNet leads via EnvWanMult, App/Compute follow EnvCpuMult, Memory/Storage lag via EnvDownstreamMult
            float baseEnv = vmClass == MsrVmClass.EdgeNet ? (0.45f * c.EnvWanMult + 0.55f * c.EnvCpuMult)
                          : (vmClass == MsrVmClass.Memory || vmClass == MsrVmClass.Storage) ? (0.55f * c.EnvCpuMult + 0.45f * c.EnvDownstreamMult)
                          : c.EnvCpuMult;

            float normMult = baseEnv * cFac * prof.ClassCpuScale[(int)vmClass];
            float jitter = 1.0f + c.JitterCompute * 0.08f + (vm != null ? vm.VmComputeJitter * 0.09f : 0f);
            float micro = 1.0f;
            if (vm != null)
            {
                if (vm.VmMicroEvent == MicroEventCronHeartbeat) micro = 1.25f;
                else if (vm.VmMicroEvent == MicroEventHotShard) micro = 1.20f;
            }
            return Clamp(normMult * jitter * micro, 0.25f, 1.85f);
        }

        public static float GetEffectiveGpuMult(MsrActiveContract c, MsrVmInstance vm, MsrGpuLoadProfile gpuProfile)
        {
            if (c == null) return 1f;
            float env = c.EnvGpuMult;
            // Heavy GPUs sit at 0.915 base vs 0.99 ceiling: compress deviation to prevent asymmetric ceiling clipping!
            float effEnv = gpuProfile == MsrGpuLoadProfile.Heavy
                ? (1.0f + (env - 1.0f) * 0.20f)
                : gpuProfile == MsrGpuLoadProfile.Medium
                    ? (1.0f + (env - 1.0f) * 0.72f)
                    : env;

            float jitterAmp = gpuProfile == MsrGpuLoadProfile.Heavy ? 0.03f : 0.08f;
            float jitter = 1.0f + (c.JitterCompute * 0.5f + (vm != null ? vm.VmComputeJitter * 0.5f : 0f)) * jitterAmp;
            return Clamp(effEnv * jitter, 0.30f, 1.65f);
        }

        public static float GetEffectiveWanMult(MsrActiveContract c, MsrVmInstance vm, MsrVmClass vmClass)
        {
            if (c == null) return 1f;
            PathProfile prof = GetProfile(c.Path);
            GetRawClassPhaseFactors(vmClass, c.WorkloadPhase, out _, out _, out _, out float wanFac);

            float env = vmClass == MsrVmClass.EdgeNet || vmClass == MsrVmClass.App
                ? c.EnvWanMult
                : (0.60f * c.EnvWanMult + 0.40f * c.EnvDownstreamMult);

            float normMult = env * wanFac * prof.ClassWanScale[(int)vmClass];
            // EdgeNet base WAN sits near ~0.68 vs 1.00 ceiling: compress upward/downward spread symmetrically to prevent ceiling clipping
            if (vmClass == MsrVmClass.EdgeNet)
                normMult = 1.0f + (normMult - 1.0f) * 0.72f;
            float jitter = 1.0f + c.JitterNetwork * 0.09f + (vm != null ? vm.VmIoJitter * 0.08f : 0f);
            return Clamp(normMult * jitter, 0.20f, 1.85f);
        }

        public static void GetEffectiveStorageIoMultipliers(
            MsrActiveContract c,
            MsrVmInstance vm,
            MsrVmClass vmClass,
            out float readFrac,
            out float readMult,
            out float writeMult)
        {
            if (c == null)
            {
                readFrac = 0.55f;
                readMult = 1f;
                writeMult = 1f;
                return;
            }

            PathProfile prof = GetProfile(c.Path);
            readFrac = GetEffectiveReadFraction(c.Path, vmClass);
            GetRawClassPhaseFactors(vmClass, c.WorkloadPhase, out _, out float rFac, out float wFac, out _);
            float clsScale = prof.ClassIoScale[(int)vmClass];

            float jitter = 1.0f + c.JitterStorage * 0.09f + (vm != null ? vm.VmIoJitter * 0.14f : 0f);
            float microRead = (vm != null && vm.VmMicroEvent == MicroEventCacheWarm) ? 1.25f : 1.0f;
            float microWrite = (vm != null && vm.VmMicroEvent == MicroEventCronHeartbeat) ? 1.15f : 1.0f;

            // Blend small downstream lag on storage writes so writes trail traffic surges naturally
            float lagBlend = 0.85f + 0.15f * Clamp(c.EnvDownstreamMult, 0.4f, 1.6f);

            readMult  = Clamp(c.EnvReadMult  * rFac * clsScale * jitter * microRead,  0.05f, 3.20f);
            writeMult = c.WorkloadPhase == MsrWorkloadPhase.ReadScan
                ? 0.0f
                : Clamp(c.EnvWriteMult * wFac * clsScale * jitter * microWrite * (0.90f + 0.10f * lagBlend), 0.0f, 3.20f);
        }

        public static float GetEffectiveReadFraction(MsrHostingPathKind path, MsrVmClass vmClass)
        {
            return ComputeEffectiveReadFraction(GetProfile(path).BaseReadFrac, vmClass);
        }

        private static float ComputeEffectiveReadFraction(float baseRead, MsrVmClass vmClass)
        {
            switch (vmClass)
            {
                case MsrVmClass.EdgeNet: return Clamp(baseRead + 0.10f, 0.15f, 0.92f);
                case MsrVmClass.Memory:  return Clamp(baseRead - 0.08f, 0.15f, 0.90f);
                case MsrVmClass.Control: return Clamp(baseRead + 0.06f, 0.20f, 0.90f);
                default:                 return baseRead;
            }
        }

        public static float GetPathReadFraction(MsrHostingPathKind path) => GetProfile(path).BaseReadFrac;

        public static float GetPathAppendRatio(MsrHostingPathKind path, MsrWorkloadPhase phase)
        {
            float baseAppend = GetProfile(path).BaseAppendRatio;
            switch (phase)
            {
                case MsrWorkloadPhase.WriteIngest:  return Clamp(baseAppend * 1.20f, 0.15f, 0.95f);
                case MsrWorkloadPhase.Checkpoint:   return Clamp(baseAppend * 1.10f, 0.15f, 0.90f);
                case MsrWorkloadPhase.OltpBurst:    return Clamp(baseAppend * 0.65f, 0.10f, 0.65f);
                case MsrWorkloadPhase.ReadScan:
                case MsrWorkloadPhase.Housekeeping: return 0f;
                default:                            return baseAppend;
            }
        }

        public static float GetArcMissMultiplier(MsrWorkloadPhase phase, MsrVmStatus status)
        {
            if (status == MsrVmStatus.Provisioning) return 1.35f;
            switch (phase)
            {
                case MsrWorkloadPhase.ReadScan:     return 1.28f; // Cold scans bypass ARC and hit VDEV disks harder
                case MsrWorkloadPhase.Housekeeping: return 1.15f;
                case MsrWorkloadPhase.QuietLull:    return 0.88f; // Warm working set fits mostly in ARC
                default:                            return 1.00f;
            }
        }

        // =====================================================================
        // ZERO-GC DOMAIN ACTIVITY LABELS & OFFER SIGNATURES
        // =====================================================================
        public static string GetLiveActivityLabel(MsrHostingPathKind path, MsrWorkloadPhase phase)
        {
            int pi = (int)path;
            int si = (int)phase;
            if (pi < 0 || pi >= PathCount) pi = 0;
            if (si < 0 || si >= PhaseCount) si = 0;
            return ActivityLabels[pi, si];
        }

        public static string GetZvolPhaseBadge(MsrWorkloadPhase phase)
        {
            switch (phase)
            {
                case MsrWorkloadPhase.Housekeeping: return "COMPACTING";
                case MsrWorkloadPhase.WriteIngest:  return "INGEST";
                case MsrWorkloadPhase.Checkpoint:   return "CHECKPOINT";
                case MsrWorkloadPhase.ReadScan:     return "SCANNING";
                default:                            return "ONLINE";
            }
        }

        public static string GetOfferWorkloadSignature(MsrHostingPathKind path, MsrWorkloadMode mode, MsrDiurnalProfile diurnal)
        {
            string sched = diurnal == MsrDiurnalProfile.DayPeak ? "Day Peak (Solar)"
                         : diurnal == MsrDiurnalProfile.OffPeak ? "Night Peak (Battery)"
                         : "24/7 Baseload";
            if (mode == MsrWorkloadMode.BatchJob)
                return $"Sustained HPC · 20% SAN Checkpoints · {sched}";

            switch (path)
            {
                case MsrHostingPathKind.CloudVms:           return $"55% R / 45% W · Shift surges & night vacuums · {sched}";
                case MsrHostingPathKind.ScientificSims:     return $"52% R / 48% W · Long compute epochs -> dumps · {sched}";
                case MsrHostingPathKind.ColdStorage:        return $"50% R / 50% W · Heavy append backups & scans · {sched}";
                case MsrHostingPathKind.AiTrainingHosting:  return $"50% R / 50% W · Epochal GPU -> SAN checkpoints · {sched}";
                case MsrHostingPathKind.FinancialTrading:   return $"45% R / 55% W · Overwrite OLTP (high SSD wear) · {sched}";
                case MsrHostingPathKind.MediaEntertainment: return $"82% R / 18% W · Read stream surges (low wear) · {sched}";
                case MsrHostingPathKind.CadRendering:       return $"55% R / 45% W · GPU render -> frame exports · {sched}";
                case MsrHostingPathKind.BlackBoxDefense:    return $"30% R / 70% W · Heavy append telemetry (high wear) · {sched}";
                default:                                    return $"Balanced R/W · {sched}";
            }
        }

        // =====================================================================
        // PURE-C# STAGE B IOWAIT BACKPRESSURE & CLEAN-TICK HELPERS (SHARED W/ SIMBENCH)
        // =====================================================================
        /// <summary>
        /// Advances EWMA-smoothed SAN/HA-LAN iowait stall fraction [0..0.72] for one VM.
        /// Strictly 0.0 when sanDelayMs &lt;= 5.0 ms (healthy pools below the 75% I/O &amp; 80% CoW knees).
        /// </summary>
        public static float StepVmIoWaitFrac(float currentIoWaitFrac, float sanDelayMs, MsrVmClass vmClass, float dt)
        {
            float sanWaitFrac = sanDelayMs <= 5.0f
                ? 0f
                : Clamp((sanDelayMs - 5.0f) / 60.0f, 0f, 0.70f);
            float ioSens = (vmClass == MsrVmClass.Storage || vmClass == MsrVmClass.Memory) ? 1.00f
                         : (vmClass == MsrVmClass.Compute || vmClass == MsrVmClass.Accelerator) ? 0.65f
                         : (vmClass == MsrVmClass.App) ? 0.55f
                         : 0.25f;
            float targetWait = Clamp(sanWaitFrac * ioSens, 0f, 0.72f);
            if (targetWait <= 0.001f)
                return 0f;
            float alpha = dt > 0f ? (1.0f - (float)Math.Exp(-dt / 2.0f)) : 1.0f;
            return Lerp(currentIoWaitFrac, targetWait, alpha);
        }

        /// <summary>
        /// Coordinates SAN iowait stall with InteractiveBurst traffic drop via Math.Min so Interactive workloads
        /// are never double-penalized while still slowing WAN traffic proportionally under delay.
        /// </summary>
        public static float EvaluateComputeDeliveryScale(
            MsrWorkloadArchetype archetype,
            float vmEffectiveDelayMs,
            float vmIoWaitFrac,
            out float wanTrafficScale)
        {
            float activeComputeScale = 1.0f - Clamp(vmIoWaitFrac, 0f, 0.72f);
            wanTrafficScale = 1.0f;
            if (archetype == MsrWorkloadArchetype.InteractiveBurst)
            {
                float trafficFactor = MsrComputePhysics.EvaluateInteractiveTrafficFactor(vmEffectiveDelayMs);
                if (trafficFactor < 0.999f)
                {
                    wanTrafficScale = trafficFactor;
                    return Math.Min(trafficFactor, activeComputeScale);
                }
            }
            return activeComputeScale;
        }

        /// <summary>
        /// Returns true when a tick counts toward <see cref="MsrActiveContract.TermCleanDeliverySec"/>
        /// for Loyalty Renewal premiums (+6-12%) and faster Scale-Up upsells.
        /// </summary>
        public static bool IsCleanDeliveryTick(
            MsrSlaFaultSeverity faultSeverity,
            float slaHealth,
            float worstVmDelayMs,
            bool anyClockCappedVm,
            bool anyThermalThrottling,
            float worstVmIoWaitFrac)
        {
            return faultSeverity == MsrSlaFaultSeverity.Nominal
                && slaHealth >= 95f
                && worstVmDelayMs <= 12f
                && !anyClockCappedVm
                && !anyThermalThrottling
                && worstVmIoWaitFrac < 0.01f;
        }

        // =====================================================================
        // PURE-C# LOYALTY RENEWAL & CLIENT CHURN EVALUATOR (SHARED W/ SIMBENCH)
        // =====================================================================
        public const float MaxLoyaltyMarketMultiplier = 1.32f;

        /// <summary>
        /// Evaluates renewal pricing and client churn from a contract's clean-delivery ratio:
        ///   - &gt;= 0.95: Loyalty Renewal Premium (+4%..+8% above spot, clamped &lt;= 1.32x)
        ///   - 0.75..0.95: Standard spot market renewal (1.00x spot)
        ///   - 0.60..0.75: Discounted renewal (0.90x spot due to recurring bottlenecks)
        ///   - &lt; 0.60: Client declines renewal (WillExpire)
        /// </summary>
        public static void EvaluateRenewalStanding(
            float termCleanRatio,
            float spotMarketMult,
            out float proposedMarketMult,
            out bool clientDeclinesRenewal,
            out float loyaltyBonusPct)
        {
            float r = Clamp(termCleanRatio, 0f, 1f);
            float safeSpot = spotMarketMult > 0.01f ? spotMarketMult : 1.0f;

            if (r >= 0.95f)
            {
                float t = Clamp((r - 0.95f) / 0.05f, 0f, 1f);
                float bonusFrac = 0.04f + 0.04f * t; // +4% .. +8%
                proposedMarketMult = Clamp(safeSpot * (1.0f + bonusFrac), 0.50f, MaxLoyaltyMarketMultiplier);
                clientDeclinesRenewal = false;
                loyaltyBonusPct = bonusFrac * 100f;
            }
            else if (r >= 0.75f)
            {
                proposedMarketMult = Clamp(safeSpot, 0.50f, MaxLoyaltyMarketMultiplier);
                clientDeclinesRenewal = false;
                loyaltyBonusPct = 0f;
            }
            else if (r >= 0.60f)
            {
                proposedMarketMult = Clamp(safeSpot * 0.90f, 0.50f, MaxLoyaltyMarketMultiplier);
                clientDeclinesRenewal = false;
                loyaltyBonusPct = -10f;
            }
            else
            {
                proposedMarketMult = Clamp(safeSpot * 0.90f, 0.50f, MaxLoyaltyMarketMultiplier);
                clientDeclinesRenewal = true;
                loyaltyBonusPct = -10f;
            }
        }

        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);
        private static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
    }
}
