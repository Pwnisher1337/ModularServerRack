using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Handcrafted contract archetype describing a unique off-world hosting contract's identity,
    /// microservice VM roles, workload shape multipliers, and security/latency gates.
    /// Multipliers scale around the balanced Path+Tier baseline in <see cref="MsrContractGenerator"/>.
    /// </summary>
    public sealed class MsrContractBlueprint
    {
        public readonly string Title;
        public readonly MsrHostingPathKind Path;
        public readonly int Tier;
        public readonly MsrWorkloadMode Mode;
        public readonly string[] CoreRoles;
        public readonly string[] ScaleRoles;

        // Workload shape multipliers relative to Path+Tier baseline
        public readonly float VmCountMul;
        public readonly float MaxScaleMul;
        public readonly float CpuMul;
        public readonly float RamMul;
        public readonly float GpuMul;
        public readonly float AddGpuBaseTflops; // Adds GPU requirements to non-GPU paths (e.g. GPU Sci/Fin/Media)
        public readonly float StorageMul;
        public readonly float IoMul;
        public readonly float WanMul;
        public readonly float BatchDurationMul;
        public readonly float PayoutMul;

        // Optional security / latency overrides (only tighten beyond path baseline)
        public readonly int ExtraMinWanTier;
        public readonly bool RequirePin;
        public readonly bool RequireBlackBox;
        public readonly bool RequireZeroThrottle;

        public MsrContractBlueprint(
            string title,
            MsrHostingPathKind path,
            int tier,
            MsrWorkloadMode mode,
            string[] coreRoles,
            string[] scaleRoles,
            float vmCountMul = 1f,
            float maxScaleMul = 1f,
            float cpuMul = 1f,
            float ramMul = 1f,
            float gpuMul = 1f,
            float addGpuBaseTflops = 0f,
            float storageMul = 1f,
            float ioMul = 1f,
            float wanMul = 1f,
            float batchDurationMul = 1f,
            float payoutMul = 1f,
            int extraMinWanTier = 0,
            bool requirePin = false,
            bool requireBlackBox = false,
            bool requireZeroThrottle = false)
        {
            Title = title;
            Path = path;
            Tier = tier;
            Mode = mode;
            CoreRoles = coreRoles;
            ScaleRoles = scaleRoles;
            VmCountMul = vmCountMul;
            MaxScaleMul = maxScaleMul;
            CpuMul = cpuMul;
            RamMul = ramMul;
            GpuMul = gpuMul;
            AddGpuBaseTflops = addGpuBaseTflops;
            StorageMul = storageMul;
            IoMul = ioMul;
            WanMul = wanMul;
            BatchDurationMul = batchDurationMul;
            PayoutMul = payoutMul;
            ExtraMinWanTier = extraMinWanTier;
            RequirePin = requirePin;
            RequireBlackBox = requireBlackBox;
            RequireZeroThrottle = requireZeroThrottle;
        }
    }

    /// <summary>
    /// Complete 104-contract catalog across all 8 Hosting Paths (13 distinct blueprints per path:
    /// 24 Tier 1, 32 Tier 2, 24 Tier 3, 24 Tier 4) plus 48 sector-matched off-world clients.
    /// Preserves all 32 original contract titles and 15 original clients for 100% save compatibility.
    /// </summary>
    public static class MsrContractCatalog
    {
        public readonly struct ClientEntry
        {
            public readonly string Name;
            public readonly string Slug;
            public readonly MsrHostingPathKind PrimaryPath;

            public ClientEntry(string name, string slug, MsrHostingPathKind primaryPath)
            {
                Name = name;
                Slug = slug;
                PrimaryPath = primaryPath;
            }
        }

        // 48 distinct off-world clients (6 per Hosting Path; preserves all 15 original clients & exact slugs)
        public static readonly ClientEntry[] Clients =
        {
            // 1. Cloud / Colonial Infrastructure
            new ClientEntry("Ares Orbital Logistics",     "ares", MsrHostingPathKind.CloudVms),
            new ClientEntry("Ceres Habitat Trust",        "cers", MsrHostingPathKind.CloudVms),
            new ClientEntry("Polaris Hydroponics",        "plrs", MsrHostingPathKind.CloudVms),
            new ClientEntry("Hyperion Telemetry",         "hypr", MsrHostingPathKind.CloudVms),
            new ClientEntry("Phobos Port Authority",      "phbs", MsrHostingPathKind.CloudVms),
            new ClientEntry("Olympus Civic Mesh",         "olym", MsrHostingPathKind.CloudVms),

            // 2. Scientific & Terraforming
            new ClientEntry("Novus Terraforming Guild",   "novs", MsrHostingPathKind.ScientificSims),
            new ClientEntry("Helios Mining Corp",         "hlio", MsrHostingPathKind.ScientificSims),
            new ClientEntry("Vulcan Geothermics",         "vlcn", MsrHostingPathKind.ScientificSims),
            new ClientEntry("Mimas Cryo Observatory",     "mims", MsrHostingPathKind.ScientificSims),
            new ClientEntry("Loulan Atmos Research",      "loua", MsrHostingPathKind.ScientificSims),
            new ClientEntry("Triton Astro-Physics",       "trtn", MsrHostingPathKind.ScientificSims),

            // 3. Archival & Cold Storage
            new ClientEntry("Jovian Archival Bureau",     "jovn", MsrHostingPathKind.ColdStorage),
            new ClientEntry("Europa Cryo-Genetics",       "euro", MsrHostingPathKind.ColdStorage),
            new ClientEntry("Ganymede Seed Vault",        "gnym", MsrHostingPathKind.ColdStorage),
            new ClientEntry("Sol Historical Registry",    "solh", MsrHostingPathKind.ColdStorage),
            new ClientEntry("Vesta Core Repository",      "vsta", MsrHostingPathKind.ColdStorage),
            new ClientEntry("Borealis Bio-Bank",          "brls", MsrHostingPathKind.ColdStorage),

            // 4. AI & Autonomous Systems
            new ClientEntry("Meridian AI Labs",           "mrid", MsrHostingPathKind.AiTrainingHosting),
            new ClientEntry("Valkyrie Deep-Space Comms",  "valk", MsrHostingPathKind.AiTrainingHosting),
            new ClientEntry("Synapse Robotics",           "synp", MsrHostingPathKind.AiTrainingHosting),
            new ClientEntry("Cortex Colony Systems",      "crtx", MsrHostingPathKind.AiTrainingHosting),
            new ClientEntry("Turing Orbital Lab",         "trng", MsrHostingPathKind.AiTrainingHosting),
            new ClientEntry("Aether Autonomy",            "aeth", MsrHostingPathKind.AiTrainingHosting),

            // 5. Financial & Interplanetary Trading
            new ClientEntry("Kestrel Quant Trading",      "kstr", MsrHostingPathKind.FinancialTrading),
            new ClientEntry("Vanguard Orbital Insurance", "vngd", MsrHostingPathKind.FinancialTrading),
            new ClientEntry("Sol Clearing Consortium",    "solc", MsrHostingPathKind.FinancialTrading),
            new ClientEntry("Belt Freight Exchange",      "belt", MsrHostingPathKind.FinancialTrading),
            new ClientEntry("Apex Arbitrage Group",       "apex", MsrHostingPathKind.FinancialTrading),
            new ClientEntry("Luna Reserve Bank",          "luna", MsrHostingPathKind.FinancialTrading),

            // 6. Media, VR & Colony Entertainment
            new ClientEntry("Sol-Net Media Syndicate",    "soln", MsrHostingPathKind.MediaEntertainment),
            new ClientEntry("OrbitCast Entertainment",    "orbc", MsrHostingPathKind.MediaEntertainment),
            new ClientEntry("Zero-G Sports League",       "zgsn", MsrHostingPathKind.MediaEntertainment),
            new ClientEntry("Luna Holo-Cinema",           "lhcn", MsrHostingPathKind.MediaEntertainment),
            new ClientEntry("Nebula VR Studios",          "nebl", MsrHostingPathKind.MediaEntertainment),
            new ClientEntry("Frontier Broadcast Net",     "frnt", MsrHostingPathKind.MediaEntertainment),

            // 7. CAD, Shipyards & Heavy Engineering
            new ClientEntry("Titan Foundry CAD",          "titn", MsrHostingPathKind.CadRendering),
            new ClientEntry("Callisto Drydock Works",     "clst", MsrHostingPathKind.CadRendering),
            new ClientEntry("Red-Rock Habitat Design",    "rdrv", MsrHostingPathKind.CadRendering),
            new ClientEntry("Icarus Propulsion Lab",      "icrs", MsrHostingPathKind.CadRendering),
            new ClientEntry("Deimos Heavy Fabricators",   "deim", MsrHostingPathKind.CadRendering),
            new ClientEntry("Kepler Hull Engineering",    "kplr", MsrHostingPathKind.CadRendering),

            // 8. Encrypted Black Box Defense
            new ClientEntry("Aegis Colonial Defense",     "aegs", MsrHostingPathKind.BlackBoxDefense),
            new ClientEntry("Bastion Orbital Security",   "bstn", MsrHostingPathKind.BlackBoxDefense),
            new ClientEntry("Sentinel Signal Corps",      "sntl", MsrHostingPathKind.BlackBoxDefense),
            new ClientEntry("Ironclad Enclave Authority", "irnc", MsrHostingPathKind.BlackBoxDefense),
            new ClientEntry("Citadel Fleet Command",      "ctdl", MsrHostingPathKind.BlackBoxDefense),
            new ClientEntry("Obsidian Cryptographic Ops", "obsd", MsrHostingPathKind.BlackBoxDefense)
        };

        // 104 distinct handcrafted contracts (13 per Hosting Path: 3 T1, 4 T2, 3 T3, 3 T4)
        public static readonly MsrContractBlueprint[] All =
        {
            // =================================================================
            // 1. CLOUD PROVIDER (VMs) — 13 Contracts
            // =================================================================
            // Tier 1 (3)
            new MsrContractBlueprint(
                "Colony ERP Microservices", MsrHostingPathKind.CloudVms, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "api", "erp", "db", "auth" }, new[] { "erp", "wrk" }),
            new MsrContractBlueprint(
                "Habitat Telemetry API", MsrHostingPathKind.CloudVms, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "ing", "tsdb", "api" }, new[] { "ing", "api" },
                cpuMul: 0.90f, storageMul: 1.25f, ioMul: 1.25f, wanMul: 1.35f, payoutMul: 1.05f),
            new MsrContractBlueprint(
                "Airlock Access Directory", MsrHostingPathKind.CloudVms, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "auth", "dir", "aud" }, new[] { "auth", "dir" },
                vmCountMul: 1.30f, cpuMul: 0.75f, ramMul: 0.75f, storageMul: 0.80f, payoutMul: 1.08f,
                requirePin: true),

            // Tier 2 (4)
            new MsrContractBlueprint(
                "Orbital Fleet Portal", MsrHostingPathKind.CloudVms, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "portal", "nav", "db" }, new[] { "portal", "sync" }),
            new MsrContractBlueprint(
                "Multi-Tenant Web Cluster", MsrHostingPathKind.CloudVms, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "web", "db", "cache" }, new[] { "web", "app" },
                vmCountMul: 1.25f, maxScaleMul: 1.40f, cpuMul: 0.88f, payoutMul: 1.08f),
            new MsrContractBlueprint(
                "Hydroponics Sensor Mesh", MsrHostingPathKind.CloudVms, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "ing", "tsdb", "alrt" }, new[] { "ing", "tsdb" },
                storageMul: 1.55f, ioMul: 1.45f, wanMul: 1.25f, payoutMul: 1.12f),
            new MsrContractBlueprint(
                "Cargo Manifest Redis Grid", MsrHostingPathKind.CloudVms, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "cache", "sync", "db" }, new[] { "cache", "sync" },
                vmCountMul: 0.80f, ramMul: 1.75f, ioMul: 1.30f, payoutMul: 1.15f),

            // Tier 3 (3)
            new MsrContractBlueprint(
                "Inter-Base Logistics Cloud", MsrHostingPathKind.CloudVms, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "api", "erp", "db", "cache" }, new[] { "api", "wrk" },
                vmCountMul: 1.25f, maxScaleMul: 1.35f, wanMul: 1.25f, payoutMul: 1.14f),
            new MsrContractBlueprint(
                "Medical Records Cloud Mesh", MsrHostingPathKind.CloudVms, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "auth", "api", "db" }, new[] { "api", "db" },
                ramMul: 1.40f, storageMul: 1.50f, ioMul: 1.35f, payoutMul: 1.24f,
                requirePin: true),
            new MsrContractBlueprint(
                "Colony Digital-Twin SaaS", MsrHostingPathKind.CloudVms, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "api", "sim", "db" }, new[] { "api", "sim" },
                addGpuBaseTflops: 25f, ramMul: 1.25f, payoutMul: 1.30f),

            // Tier 4 (3)
            new MsrContractBlueprint(
                "System-Wide Federation Core", MsrHostingPathKind.CloudVms, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "gw", "api", "db", "cache" }, new[] { "api", "wrk" },
                vmCountMul: 1.30f, maxScaleMul: 1.40f, wanMul: 1.35f, payoutMul: 1.32f,
                extraMinWanTier: 2, requirePin: true, requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Planetary Grid SCADA Cloud", MsrHostingPathKind.CloudVms, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "scada", "tsdb", "alrt" }, new[] { "scada", "tsdb" },
                ramMul: 1.45f, ioMul: 1.50f, wanMul: 1.25f, payoutMul: 1.28f,
                requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Orbital Shipyard Cloud ERP", MsrHostingPathKind.CloudVms, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "erp", "db", "cad" }, new[] { "erp", "db" },
                cpuMul: 1.35f, ramMul: 1.50f, storageMul: 1.80f, ioMul: 1.40f, payoutMul: 1.28f),

            // =================================================================
            // 2. SCIENTIFIC & TERRAFORMING SIMS — 13 Contracts
            // =================================================================
            // Tier 1 (3)
            new MsrContractBlueprint(
                "Atmospheric Diffusion Model", MsrHostingPathKind.ScientificSims, 1, MsrWorkloadMode.BatchJob,
                new[] { "ctrl", "cfd", "mesh" }, new[] { "cfd" }),
            new MsrContractBlueprint(
                "Regolith Ore Assay Batch", MsrHostingPathKind.ScientificSims, 1, MsrWorkloadMode.BatchJob,
                new[] { "sched", "assay", "spec" }, new[] { "assay" },
                cpuMul: 0.85f, storageMul: 0.85f, batchDurationMul: 0.72f, payoutMul: 0.84f),
            new MsrContractBlueprint(
                "Solar Flare Dosimetry Run", MsrHostingPathKind.ScientificSims, 1, MsrWorkloadMode.BatchJob,
                new[] { "ctrl", "rad", "calc" }, new[] { "rad" },
                cpuMul: 1.25f, storageMul: 0.75f, batchDurationMul: 1.10f, payoutMul: 1.12f),

            // Tier 2 (4)
            new MsrContractBlueprint(
                "Ice-Core Thermal Simulation", MsrHostingPathKind.ScientificSims, 2, MsrWorkloadMode.BatchJob,
                new[] { "ctrl", "therm", "fem" }, new[] { "therm" }),
            new MsrContractBlueprint(
                "Subsurface Aquifer Mapping", MsrHostingPathKind.ScientificSims, 2, MsrWorkloadMode.BatchJob,
                new[] { "sched", "seis", "grid" }, new[] { "seis" },
                storageMul: 2.20f, ioMul: 1.50f, batchDurationMul: 1.15f, payoutMul: 1.20f),
            new MsrContractBlueprint(
                "Greenhouse Genome Folding", MsrHostingPathKind.ScientificSims, 2, MsrWorkloadMode.BatchJob,
                new[] { "ctrl", "fold", "bio" }, new[] { "fold" },
                addGpuBaseTflops: 20f, ramMul: 1.25f, payoutMul: 1.30f),
            new MsrContractBlueprint(
                "Mars Dust-Storm Forecast", MsrHostingPathKind.ScientificSims, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "meteo", "cfd", "db" }, new[] { "cfd" },
                maxScaleMul: 1.00f, storageMul: 1.40f, wanMul: 1.40f, payoutMul: 1.10f),

            // Tier 3 (3)
            new MsrContractBlueprint(
                "Orbital Mechanics Solver", MsrHostingPathKind.ScientificSims, 3, MsrWorkloadMode.BatchJob,
                new[] { "ctrl", "nbody", "ephem" }, new[] { "nbody" },
                cpuMul: 1.25f, payoutMul: 1.15f),
            new MsrContractBlueprint(
                "Fusion Plasma Containment", MsrHostingPathKind.ScientificSims, 3, MsrWorkloadMode.BatchJob,
                new[] { "ctrl", "mhd", "plasma" }, new[] { "mhd" },
                addGpuBaseTflops: 60f, cpuMul: 1.15f, batchDurationMul: 1.25f, payoutMul: 1.40f),
            new MsrContractBlueprint(
                "Terraforming Carbon Budget", MsrHostingPathKind.ScientificSims, 3, MsrWorkloadMode.BatchJob,
                new[] { "sched", "clim", "mesh", "db" }, new[] { "clim" },
                storageMul: 2.50f, ioMul: 1.50f, batchDurationMul: 1.35f, payoutMul: 1.34f),

            // Tier 4 (3)
            new MsrContractBlueprint(
                "Europa Ocean Circulation", MsrHostingPathKind.ScientificSims, 4, MsrWorkloadMode.BatchJob,
                new[] { "ctrl", "hydro", "cfd", "mesh" }, new[] { "cfd" },
                vmCountMul: 1.30f, storageMul: 2.20f, ioMul: 1.50f, batchDurationMul: 1.35f, payoutMul: 1.40f),
            new MsrContractBlueprint(
                "Magnetosphere Shield Model", MsrHostingPathKind.ScientificSims, 4, MsrWorkloadMode.BatchJob,
                new[] { "ctrl", "mag", "plasma", "fem" }, new[] { "plasma" },
                addGpuBaseTflops: 140f, cpuMul: 1.20f, batchDurationMul: 1.25f, payoutMul: 1.46f,
                requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Live Terraforming Twin", MsrHostingPathKind.ScientificSims, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "ctrl", "clim", "tsdb", "cfd" }, new[] { "cfd" },
                maxScaleMul: 1.20f, ramMul: 1.35f, storageMul: 2.00f, wanMul: 1.40f, payoutMul: 1.28f),

            // =================================================================
            // 3. OFF-WORLD ARCHIVAL / COLD STORAGE — 13 Contracts
            // =================================================================
            // Tier 1 (3)
            new MsrContractBlueprint(
                "Colonial Census Vault", MsrHostingPathKind.ColdStorage, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "idx", "vault", "repl" }, new[] { "vault" }),
            new MsrContractBlueprint(
                "Deep-Space Probe Archive", MsrHostingPathKind.ColdStorage, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "cat", "arch", "scrub" }, new[] { "arch" },
                cpuMul: 0.75f, storageMul: 1.30f, payoutMul: 1.12f),
            new MsrContractBlueprint(
                "Habitat Blackbox Log Sink", MsrHostingPathKind.ColdStorage, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "meta", "ing", "vault" }, new[] { "vault" },
                maxScaleMul: 1.40f, storageMul: 0.85f, ioMul: 1.35f, wanMul: 1.30f, payoutMul: 0.96f),

            // Tier 2 (4)
            new MsrContractBlueprint(
                "Genomic Seed Backup", MsrHostingPathKind.ColdStorage, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "idx", "seq", "mirr" }, new[] { "mirr" },
                storageMul: 1.10f, payoutMul: 1.18f, requirePin: true),
            new MsrContractBlueprint(
                "Long-Term Telemetry Cold Lake", MsrHostingPathKind.ColdStorage, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "meta", "lake", "comp" }, new[] { "lake" },
                maxScaleMul: 1.40f, storageMul: 1.20f, ioMul: 1.25f, payoutMul: 1.14f),
            new MsrContractBlueprint(
                "Asteroid Core Sample Index", MsrHostingPathKind.ColdStorage, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "idx", "cat", "arch", "db" }, new[] { "arch" },
                vmCountMul: 1.50f, storageMul: 0.90f, ioMul: 1.45f, payoutMul: 1.10f),
            new MsrContractBlueprint(
                "Orbital Legal Escrow Vault", MsrHostingPathKind.ColdStorage, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "kms", "vault", "aud" }, new[] { "vault" },
                storageMul: 1.00f, ioMul: 1.20f, payoutMul: 1.22f, requirePin: true),

            // Tier 3 (3)
            new MsrContractBlueprint(
                "Jovian Deep-Survey Archive", MsrHostingPathKind.ColdStorage, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "cat", "arch", "repl", "scrub" }, new[] { "arch" },
                storageMul: 1.35f, wanMul: 1.25f, payoutMul: 1.26f),
            new MsrContractBlueprint(
                "Interplanetary Patent Mirror", MsrHostingPathKind.ColdStorage, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "idx", "mirr", "repl", "aud" }, new[] { "mirr" },
                ioMul: 1.50f, wanMul: 1.35f, payoutMul: 1.22f, requirePin: true),
            new MsrContractBlueprint(
                "Cryo-Biobank Repository", MsrHostingPathKind.ColdStorage, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "idx", "seq", "vault", "scrub" }, new[] { "vault" },
                storageMul: 1.25f, payoutMul: 1.30f, requirePin: true, requireZeroThrottle: true),

            // Tier 4 (3)
            new MsrContractBlueprint(
                "Sol System Heritage Vault", MsrHostingPathKind.ColdStorage, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "idx", "cat", "arch", "repl" }, new[] { "arch" },
                maxScaleMul: 1.35f, storageMul: 1.40f, payoutMul: 1.36f),
            new MsrContractBlueprint(
                "Deep-Space Telescope Lake", MsrHostingPathKind.ColdStorage, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "ing", "lake", "comp", "scrub" }, new[] { "lake" },
                storageMul: 1.25f, ioMul: 1.80f, wanMul: 1.50f, payoutMul: 1.36f, extraMinWanTier: 2),
            new MsrContractBlueprint(
                "Encrypted Sovereign Archive", MsrHostingPathKind.ColdStorage, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "kms", "vault", "enc", "aud" }, new[] { "vault" },
                storageMul: 1.15f, payoutMul: 1.44f, requirePin: true, requireBlackBox: true),

            // =================================================================
            // 4. AI TRAINING & HOSTING — 25 Contracts (18 Inference SLA + 7 Training Batch)
            // =================================================================
            // Tier 1 (6: 5 Inference SLA, 1 Training Batch)
            new MsrContractBlueprint(
                "Autonomous Rover Vision Train", MsrHostingPathKind.AiTrainingHosting, 1, MsrWorkloadMode.BatchJob,
                new[] { "ps", "vis", "eval" }, new[] { "vis" }),
            new MsrContractBlueprint(
                "Colony Copilot Inference", MsrHostingPathKind.AiTrainingHosting, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "rt", "llm", "emb" }, new[] { "llm" }),
            new MsrContractBlueprint(
                "Ore-Sorter Vision Inference", MsrHostingPathKind.AiTrainingHosting, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "vis", "inf" }, new[] { "vis" },
                maxScaleMul: 1.30f, gpuMul: 0.80f, storageMul: 0.80f, payoutMul: 0.90f),
            new MsrContractBlueprint(
                "Airlock Anomaly Vision API", MsrHostingPathKind.AiTrainingHosting, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "vis", "ing", "inf" }, new[] { "inf" },
                maxScaleMul: 1.35f, gpuMul: 0.75f, storageMul: 0.65f, wanMul: 1.35f, payoutMul: 0.94f),
            new MsrContractBlueprint(
                "Habitat Maintenance RAG Bot", MsrHostingPathKind.AiTrainingHosting, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "llm", "rag", "emb" }, new[] { "llm" },
                ramMul: 1.30f, gpuMul: 0.85f, storageMul: 1.15f, ioMul: 1.35f, payoutMul: 1.04f),
            new MsrContractBlueprint(
                "Medical Triage Voice AI", MsrHostingPathKind.AiTrainingHosting, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "llm", "asr", "auth" }, new[] { "llm" },
                gpuMul: 0.90f, storageMul: 0.70f, wanMul: 1.25f, payoutMul: 1.10f, requirePin: true),

            // Tier 2 (7: 4 Inference SLA, 3 Training Batch)
            new MsrContractBlueprint(
                "Predictive HVAC Neural Net", MsrHostingPathKind.AiTrainingHosting, 2, MsrWorkloadMode.BatchJob,
                new[] { "ps", "hvac", "val" }, new[] { "hvac" }),
            new MsrContractBlueprint(
                "Orbital Docking LLM Host", MsrHostingPathKind.AiTrainingHosting, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "inf", "tok" }, new[] { "inf" },
                payoutMul: 1.16f, requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Botany Yield Vision Trainer", MsrHostingPathKind.AiTrainingHosting, 2, MsrWorkloadMode.BatchJob,
                new[] { "ps", "vis", "bio", "eval" }, new[] { "vis" },
                storageMul: 1.35f, batchDurationMul: 1.20f, payoutMul: 1.24f),
            new MsrContractBlueprint(
                "Mining Drone Swarm Policy", MsrHostingPathKind.AiTrainingHosting, 2, MsrWorkloadMode.BatchJob,
                new[] { "ps", "rl", "sim", "eval" }, new[] { "rl" },
                gpuMul: 1.30f, cpuMul: 1.20f, payoutMul: 1.26f),
            new MsrContractBlueprint(
                "Autonomous Drill Guidance API", MsrHostingPathKind.AiTrainingHosting, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "inf", "vis", "mon" }, new[] { "inf" },
                gpuMul: 1.05f, storageMul: 0.75f, wanMul: 1.30f, payoutMul: 1.18f, requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Colony Code-Agent Inference", MsrHostingPathKind.AiTrainingHosting, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "llm", "cache", "tok" }, new[] { "llm" },
                maxScaleMul: 1.40f, ramMul: 1.25f, gpuMul: 1.20f, storageMul: 0.80f, payoutMul: 1.20f),
            new MsrContractBlueprint(
                "Orbital Traffic Vision Hub", MsrHostingPathKind.AiTrainingHosting, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "vlm", "ing", "alrt" }, new[] { "vlm" },
                vmCountMul: 1.25f, storageMul: 0.90f, wanMul: 1.45f, payoutMul: 1.16f),

            // Tier 3 (6: 5 Inference SLA, 1 Training Batch)
            new MsrContractBlueprint(
                "Multi-Modal Station Assistant", MsrHostingPathKind.AiTrainingHosting, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "llm", "emb", "tok" }, new[] { "llm" },
                maxScaleMul: 1.30f, ramMul: 1.30f, gpuMul: 1.25f, payoutMul: 1.26f),
            new MsrContractBlueprint(
                "Autonomous Freight Foundation", MsrHostingPathKind.AiTrainingHosting, 3, MsrWorkloadMode.BatchJob,
                new[] { "ps", "trn", "vis", "eval" }, new[] { "trn" },
                gpuMul: 1.30f, storageMul: 1.35f, batchDurationMul: 1.30f, payoutMul: 1.38f),
            new MsrContractBlueprint(
                "Voice & Translation Neural Hub", MsrHostingPathKind.AiTrainingHosting, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "asr", "llm", "tok" }, new[] { "llm" },
                storageMul: 0.75f, wanMul: 1.50f, payoutMul: 1.18f, extraMinWanTier: 2),
            new MsrContractBlueprint(
                "Multi-Tenant LLM Token Cloud", MsrHostingPathKind.AiTrainingHosting, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "llm", "tok", "gw", "emb" }, new[] { "llm" },
                vmCountMul: 1.35f, maxScaleMul: 1.50f, storageMul: 0.75f, wanMul: 1.55f, payoutMul: 1.28f, extraMinWanTier: 2),
            new MsrContractBlueprint(
                "Enterprise Private RAG Enclave", MsrHostingPathKind.AiTrainingHosting, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "rag", "llm", "auth" }, new[] { "llm" },
                ramMul: 1.45f, gpuMul: 1.15f, storageMul: 1.35f, ioMul: 1.55f, payoutMul: 1.32f, requirePin: true),
            new MsrContractBlueprint(
                "Realtime Holo-Avatar Engine", MsrHostingPathKind.AiTrainingHosting, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "vlm", "tts", "llm" }, new[] { "vlm" },
                gpuMul: 1.30f, storageMul: 0.85f, wanMul: 1.60f, payoutMul: 1.36f, extraMinWanTier: 2, requireZeroThrottle: true),

            // Tier 4 (6: 4 Inference SLA, 2 Training Batch)
            new MsrContractBlueprint(
                "Frontier Foundation Model Run", MsrHostingPathKind.AiTrainingHosting, 4, MsrWorkloadMode.BatchJob,
                new[] { "ps", "trn", "shrd", "eval" }, new[] { "trn" },
                gpuMul: 1.35f, storageMul: 1.40f, batchDurationMul: 1.35f, payoutMul: 1.45f),
            new MsrContractBlueprint(
                "Colony-Wide Reasoning Cluster", MsrHostingPathKind.AiTrainingHosting, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "llm", "rsn", "emb" }, new[] { "llm" },
                vmCountMul: 1.25f, gpuMul: 1.25f, wanMul: 1.40f, payoutMul: 1.40f,
                requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Synthetic Genomics Diffusion", MsrHostingPathKind.AiTrainingHosting, 4, MsrWorkloadMode.BatchJob,
                new[] { "ps", "diff", "bio", "eval" }, new[] { "diff" },
                ramMul: 1.35f, gpuMul: 1.40f, storageMul: 1.25f, payoutMul: 1.42f),
            new MsrContractBlueprint(
                "Sol-Wide Frontier LLM API", MsrHostingPathKind.AiTrainingHosting, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "llm", "rsn", "tok", "gw" }, new[] { "llm" },
                vmCountMul: 1.35f, maxScaleMul: 1.50f, gpuMul: 1.30f, storageMul: 0.80f, wanMul: 1.65f, payoutMul: 1.44f,
                extraMinWanTier: 3, requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Deep-Space Fleet Autonomy Host", MsrHostingPathKind.AiTrainingHosting, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "vlm", "rsn", "mon" }, new[] { "rsn" },
                ramMul: 1.30f, gpuMul: 1.40f, wanMul: 1.40f, payoutMul: 1.46f,
                requirePin: true, requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Air-Gapped Sovereign LLM Core", MsrHostingPathKind.AiTrainingHosting, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "hsm", "rag", "llm", "rsn" }, new[] { "llm" },
                ramMul: 1.45f, gpuMul: 1.35f, storageMul: 1.30f, payoutMul: 1.50f,
                requirePin: true, requireBlackBox: true, requireZeroThrottle: true),

            // =================================================================
            // 5. INTERPLANETARY TRADING / FINANCIAL NODES — 13 Contracts
            // =================================================================
            // Tier 1 (3)
            new MsrContractBlueprint(
                "Interplanetary Clearing Node", MsrHostingPathKind.FinancialTrading, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "fix", "clr", "ledg", "aud" }, new[] { "clr" }),
            new MsrContractBlueprint(
                "Colony Credit Ledger Node", MsrHostingPathKind.FinancialTrading, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "ledg", "db", "aud" }, new[] { "ledg" },
                ramMul: 1.35f, storageMul: 1.60f, wanMul: 0.85f, payoutMul: 0.96f),
            new MsrContractBlueprint(
                "Ore Futures Price Feed", MsrHostingPathKind.FinancialTrading, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "feed", "norm", "pub", "mon" }, new[] { "feed" },
                cpuMul: 0.80f, wanMul: 1.40f, payoutMul: 1.06f),

            // Tier 2 (4)
            new MsrContractBlueprint(
                "HFT Commodity Arbitrage", MsrHostingPathKind.FinancialTrading, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "feed", "arb", "exec", "risk" }, new[] { "arb" },
                wanMul: 1.25f, payoutMul: 1.18f),
            new MsrContractBlueprint(
                "Orbital Exchange Matcher", MsrHostingPathKind.FinancialTrading, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "mtch", "book", "risk" }, new[] { "mtch" },
                cpuMul: 1.20f, payoutMul: 1.15f),
            new MsrContractBlueprint(
                "Fuel & Ice Futures Desk", MsrHostingPathKind.FinancialTrading, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "fix", "exec", "book", "risk" }, new[] { "exec" },
                vmCountMul: 1.25f, maxScaleMul: 1.35f, payoutMul: 1.16f),
            new MsrContractBlueprint(
                "Freight Insurance Actuarial", MsrHostingPathKind.FinancialTrading, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "risk", "ledg", "db" }, new[] { "risk" },
                ramMul: 1.60f, storageMul: 2.00f, ioMul: 1.40f, payoutMul: 1.14f),

            // Tier 3 (3)
            new MsrContractBlueprint(
                "Low-Latency Settlement Core", MsrHostingPathKind.FinancialTrading, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "fix", "setl", "ledg", "rep" }, new[] { "setl" },
                cpuMul: 1.20f, wanMul: 1.30f, payoutMul: 1.20f),
            new MsrContractBlueprint(
                "Quant Alpha GPU Signal Grid", MsrHostingPathKind.FinancialTrading, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "feed", "qnt", "arb", "risk" }, new[] { "qnt" },
                addGpuBaseTflops: 45f, wanMul: 1.25f, payoutMul: 1.38f),
            new MsrContractBlueprint(
                "Belt Commodity Dark Pool", MsrHostingPathKind.FinancialTrading, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "fix", "mtch", "enc", "aud" }, new[] { "mtch" },
                payoutMul: 1.36f, requirePin: true, requireBlackBox: true),

            // Tier 4 (3)
            new MsrContractBlueprint(
                "Sol-Wide Sovereign Clearing", MsrHostingPathKind.FinancialTrading, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "fix", "clr", "setl", "ledg", "aud" }, new[] { "clr" },
                vmCountMul: 1.35f, wanMul: 1.40f, payoutMul: 1.40f, extraMinWanTier: 4),
            new MsrContractBlueprint(
                "Quantum-Hedged HFT Core", MsrHostingPathKind.FinancialTrading, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "feed", "arb", "mtch", "qnt" }, new[] { "arb" },
                addGpuBaseTflops: 100f, cpuMul: 1.25f, wanMul: 1.35f, payoutMul: 1.48f, extraMinWanTier: 4),
            new MsrContractBlueprint(
                "Interplanetary Reserve Audit", MsrHostingPathKind.FinancialTrading, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "gw", "ledg", "aud", "db" }, new[] { "ledg" },
                ramMul: 1.50f, storageMul: 3.00f, ioMul: 1.80f, payoutMul: 1.34f),

            // =================================================================
            // 6. MEDIA / VR / COLONY ENTERTAINMENT — 13 Contracts
            // =================================================================
            // Tier 1 (3)
            new MsrContractBlueprint(
                "Colony Holostream Edge", MsrHostingPathKind.MediaEntertainment, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "ing", "edge", "xcod", "cdn" }, new[] { "edge" }),
            new MsrContractBlueprint(
                "Habitat Radio & Podcast CDN", MsrHostingPathKind.MediaEntertainment, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "org", "cdn", "cache" }, new[] { "cdn" },
                cpuMul: 0.75f, storageMul: 1.25f, wanMul: 0.80f, payoutMul: 0.88f),
            new MsrContractBlueprint(
                "Outpost Morale Vid-Library", MsrHostingPathKind.MediaEntertainment, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "org", "cdn", "xcod", "drm" }, new[] { "cdn" },
                storageMul: 1.60f, ioMul: 1.25f, payoutMul: 1.08f),

            // Tier 2 (4)
            new MsrContractBlueprint(
                "Zero-G VR Sports Relay", MsrHostingPathKind.MediaEntertainment, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "sync", "vr", "rel", "edge" }, new[] { "vr" },
                wanMul: 1.25f, payoutMul: 1.22f, requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Habitat Cinema CDN", MsrHostingPathKind.MediaEntertainment, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "org", "cdn", "xcod", "drm" }, new[] { "cdn" },
                storageMul: 1.50f, payoutMul: 1.12f),
            new MsrContractBlueprint(
                "4K Transcode Pipeline", MsrHostingPathKind.MediaEntertainment, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "ing", "xcod", "mux", "edge" }, new[] { "xcod" },
                addGpuBaseTflops: 15f, ioMul: 1.25f, payoutMul: 1.28f),
            new MsrContractBlueprint(
                "Colony Esports Broadcast", MsrHostingPathKind.MediaEntertainment, 2, MsrWorkloadMode.BatchJob,
                new[] { "ing", "mux", "rel", "edge" }, new[] { "edge" },
                wanMul: 1.40f, batchDurationMul: 0.90f, payoutMul: 1.25f),

            // Tier 3 (3)
            new MsrContractBlueprint(
                "Live Colony Broadcast Hub", MsrHostingPathKind.MediaEntertainment, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "enc", "mux", "rel", "edge" }, new[] { "rel" },
                wanMul: 1.35f, payoutMul: 1.20f),
            new MsrContractBlueprint(
                "Shared VR Social Metaverse", MsrHostingPathKind.MediaEntertainment, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "lb", "vr", "sync", "edge" }, new[] { "vr" },
                vmCountMul: 1.35f, maxScaleMul: 1.40f, ramMul: 1.40f, payoutMul: 1.28f),
            new MsrContractBlueprint(
                "8K Volumetric Holo-Vault", MsrHostingPathKind.MediaEntertainment, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "org", "cdn", "xcod", "lake" }, new[] { "cdn" },
                storageMul: 2.20f, ioMul: 1.60f, payoutMul: 1.30f),

            // Tier 4 (3)
            new MsrContractBlueprint(
                "System-Wide HoloNet Backbone", MsrHostingPathKind.MediaEntertainment, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "ing", "mux", "cdn", "edge" }, new[] { "edge" },
                vmCountMul: 1.30f, wanMul: 1.45f, payoutMul: 1.42f, extraMinWanTier: 4),
            new MsrContractBlueprint(
                "Full-Dive VR Championship", MsrHostingPathKind.MediaEntertainment, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "sync", "vr", "xcod", "edge" }, new[] { "vr" },
                addGpuBaseTflops: 80f, wanMul: 1.30f, payoutMul: 1.48f, extraMinWanTier: 4, requireZeroThrottle: true),
            new MsrContractBlueprint(
                "Sol Cultural Cinema Mirror", MsrHostingPathKind.MediaEntertainment, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "org", "cdn", "repl", "drm" }, new[] { "cdn" },
                storageMul: 2.50f, ioMul: 1.80f, payoutMul: 1.36f),

            // =================================================================
            // 7. CAD & BLUEPRINT RENDERING FARMS — 13 Contracts
            // =================================================================
            // Tier 1 (3)
            new MsrContractBlueprint(
                "Station Module Stress Render", MsrHostingPathKind.CadRendering, 1, MsrWorkloadMode.BatchJob,
                new[] { "disp", "fea", "rnd" }, new[] { "rnd" }),
            new MsrContractBlueprint(
                "Airlock Seal Part Preview", MsrHostingPathKind.CadRendering, 1, MsrWorkloadMode.BatchJob,
                new[] { "disp", "cad", "rnd" }, new[] { "rnd" },
                gpuMul: 0.85f, batchDurationMul: 0.70f, payoutMul: 0.82f),
            new MsrContractBlueprint(
                "Solar Array Shadow Bake", MsrHostingPathKind.CadRendering, 1, MsrWorkloadMode.BatchJob,
                new[] { "disp", "bake", "sim" }, new[] { "bake" },
                cpuMul: 1.35f, gpuMul: 0.80f, payoutMul: 1.02f),

            // Tier 2 (4)
            new MsrContractBlueprint(
                "Hull Blueprint Raytrace", MsrHostingPathKind.CadRendering, 2, MsrWorkloadMode.BatchJob,
                new[] { "disp", "rt", "den" }, new[] { "rt" },
                gpuMul: 1.20f, payoutMul: 1.18f),
            new MsrContractBlueprint(
                "Thruster Nozzle CFD Bake", MsrHostingPathKind.CadRendering, 2, MsrWorkloadMode.BatchJob,
                new[] { "disp", "bake", "sim" }, new[] { "bake" },
                cpuMul: 1.30f, storageMul: 1.30f, payoutMul: 1.16f),
            new MsrContractBlueprint(
                "Rover Suspension FEA Suite", MsrHostingPathKind.CadRendering, 2, MsrWorkloadMode.BatchJob,
                new[] { "disp", "fea", "mesh" }, new[] { "fea" },
                cpuMul: 1.25f, ramMul: 1.60f, payoutMul: 1.14f),
            new MsrContractBlueprint(
                "Habitat Interior Walkthru", MsrHostingPathKind.CadRendering, 2, MsrWorkloadMode.BatchJob,
                new[] { "disp", "rt", "den" }, new[] { "rt" },
                gpuMul: 1.10f, batchDurationMul: 0.80f, payoutMul: 1.04f),

            // Tier 3 (3)
            new MsrContractBlueprint(
                "Dome Truss CAD Render Farm", MsrHostingPathKind.CadRendering, 3, MsrWorkloadMode.BatchJob,
                new[] { "disp", "cad", "rnd" }, new[] { "rnd" },
                vmCountMul: 1.25f, payoutMul: 1.20f),
            new MsrContractBlueprint(
                "Orbital Freighter Raytrace", MsrHostingPathKind.CadRendering, 3, MsrWorkloadMode.BatchJob,
                new[] { "disp", "rt", "den", "tex" }, new[] { "rt" },
                gpuMul: 1.35f, storageMul: 2.00f, batchDurationMul: 1.30f, payoutMul: 1.40f),
            new MsrContractBlueprint(
                "Shipyard Live Render Queue", MsrHostingPathKind.CadRendering, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "disp", "cad", "rnd", "cache" }, new[] { "rnd" },
                maxScaleMul: 1.20f, storageMul: 1.60f, payoutMul: 1.24f),

            // Tier 4 (3)
            new MsrContractBlueprint(
                "Capital Hull Stress Raytrace", MsrHostingPathKind.CadRendering, 4, MsrWorkloadMode.BatchJob,
                new[] { "disp", "fea", "rt", "den" }, new[] { "rt" },
                cpuMul: 1.35f, gpuMul: 1.35f, batchDurationMul: 1.35f, payoutMul: 1.45f),
            new MsrContractBlueprint(
                "O'Neill Cylinder Photoreal", MsrHostingPathKind.CadRendering, 4, MsrWorkloadMode.BatchJob,
                new[] { "disp", "bake", "rt", "tex" }, new[] { "rt" },
                gpuMul: 1.40f, storageMul: 2.50f, batchDurationMul: 1.40f, payoutMul: 1.48f),
            new MsrContractBlueprint(
                "Interplanetary Render Cloud", MsrHostingPathKind.CadRendering, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "disp", "cad", "rt", "den" }, new[] { "rt" },
                vmCountMul: 1.25f, maxScaleMul: 1.30f, gpuMul: 1.25f, payoutMul: 1.38f,
                requireZeroThrottle: true),

            // =================================================================
            // 8. ENCRYPTED "BLACK BOX" DEFENSE HOSTING — 13 Contracts
            // =================================================================
            // Tier 1 (3)
            new MsrContractBlueprint(
                "Classified Signal Decryption", MsrHostingPathKind.BlackBoxDefense, 1, MsrWorkloadMode.BatchJob,
                new[] { "hsm", "sig", "dec", "airg" }, new[] { "dec" },
                cpuMul: 1.15f, batchDurationMul: 0.95f, payoutMul: 1.18f),
            new MsrContractBlueprint(
                "Encrypted Defense Vault", MsrHostingPathKind.BlackBoxDefense, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "kms", "vlt", "enc", "mon" }, new[] { "vlt" },
                cpuMul: 0.85f, storageMul: 2.20f, payoutMul: 1.06f),
            new MsrContractBlueprint(
                "Perimeter Sensor Enclave", MsrHostingPathKind.BlackBoxDefense, 1, MsrWorkloadMode.SlaContinuous,
                new[] { "hsm", "sig", "enc", "mon" }, new[] { "enc" },
                cpuMul: 0.85f, wanMul: 1.25f, payoutMul: 0.96f),

            // Tier 2 (4)
            new MsrContractBlueprint(
                "Air-Gapped Command Enclave", MsrHostingPathKind.BlackBoxDefense, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "hsm", "c2", "enc", "aud" }, new[] { "enc" }),
            new MsrContractBlueprint(
                "Deep-Space Cipher Crack", MsrHostingPathKind.BlackBoxDefense, 2, MsrWorkloadMode.BatchJob,
                new[] { "hsm", "dec", "cryp", "airg" }, new[] { "dec" },
                addGpuBaseTflops: 25f, batchDurationMul: 1.05f, payoutMul: 1.32f),
            new MsrContractBlueprint(
                "Classified Telemetry Blackbox", MsrHostingPathKind.BlackBoxDefense, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "kms", "vlt", "ing", "aud" }, new[] { "vlt" },
                storageMul: 2.60f, ioMul: 1.40f, payoutMul: 1.18f),
            new MsrContractBlueprint(
                "Orbital Defense Radar Fusion", MsrHostingPathKind.BlackBoxDefense, 2, MsrWorkloadMode.SlaContinuous,
                new[] { "hsm", "rdr", "tac", "enc" }, new[] { "rdr" },
                cpuMul: 1.25f, wanMul: 1.20f, payoutMul: 1.24f, requireZeroThrottle: true),

            // Tier 3 (3)
            new MsrContractBlueprint(
                "Zero-RF Orbital C2 Cluster", MsrHostingPathKind.BlackBoxDefense, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "hsm", "c2", "tac", "cryp" }, new[] { "tac" },
                payoutMul: 1.20f),
            new MsrContractBlueprint(
                "Hostile Signal Cryptanalysis", MsrHostingPathKind.BlackBoxDefense, 3, MsrWorkloadMode.BatchJob,
                new[] { "hsm", "sig", "dec", "gpu" }, new[] { "dec" },
                gpuMul: 1.35f, batchDurationMul: 1.25f, payoutMul: 1.40f),
            new MsrContractBlueprint(
                "Fleet Tactical Sim Vault", MsrHostingPathKind.BlackBoxDefense, 3, MsrWorkloadMode.SlaContinuous,
                new[] { "hsm", "tac", "sim", "vlt" }, new[] { "tac" },
                ramMul: 1.40f, storageMul: 2.00f, payoutMul: 1.30f),

            // Tier 4 (3)
            new MsrContractBlueprint(
                "Sovereign Defense C2 Core", MsrHostingPathKind.BlackBoxDefense, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "hsm", "c2", "tac", "cryp", "aud" }, new[] { "tac" },
                vmCountMul: 1.35f, cpuMul: 1.30f, payoutMul: 1.42f, extraMinWanTier: 3),
            new MsrContractBlueprint(
                "Deep-Black Threat AI Enclave", MsrHostingPathKind.BlackBoxDefense, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "hsm", "llm", "tac", "enc" }, new[] { "tac" },
                ramMul: 1.35f, gpuMul: 1.40f, payoutMul: 1.48f),
            new MsrContractBlueprint(
                "System-Wide SIGINT Archive", MsrHostingPathKind.BlackBoxDefense, 4, MsrWorkloadMode.SlaContinuous,
                new[] { "kms", "dec", "vlt", "sig" }, new[] { "vlt" },
                storageMul: 3.00f, ioMul: 1.60f, payoutMul: 1.36f)
        };

        private static readonly Dictionary<string, MsrContractBlueprint> ByTitle;
        private static readonly Dictionary<string, string> SlugByClient;
        private static readonly List<string>[] ClientsByPath;

        static MsrContractCatalog()
        {
            ByTitle = new Dictionary<string, MsrContractBlueprint>(All.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < All.Length; i++)
                ByTitle[All[i].Title] = All[i];

            SlugByClient = new Dictionary<string, string>(Clients.Length, StringComparer.OrdinalIgnoreCase);
            ClientsByPath = new List<string>[8];
            for (int p = 0; p < 8; p++) ClientsByPath[p] = new List<string>(8);

            for (int i = 0; i < Clients.Length; i++)
            {
                SlugByClient[Clients[i].Name] = Clients[i].Slug;
                int pi = (int)Clients[i].PrimaryPath;
                if (pi >= 0 && pi < 8)
                    ClientsByPath[pi].Add(Clients[i].Name);
            }
        }

        public static bool TryGetBlueprint(string title, out MsrContractBlueprint bp)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                bp = null;
                return false;
            }
            return ByTitle.TryGetValue(title.Trim(), out bp);
        }

        public static bool TryGetClientSlug(string clientName, out string slug)
        {
            if (string.IsNullOrWhiteSpace(clientName))
            {
                slug = null;
                return false;
            }
            return SlugByClient.TryGetValue(clientName.Trim(), out slug);
        }

        /// <summary>
        /// Picks a sector-authentic off-world client for the given Hosting Path.
        /// Defense &amp; Financial always use their own domain clients; other paths pick 80% domain-matched, 20% cross-sector.
        /// </summary>
        public static string PickClientForPath(MsrHostingPathKind path, System.Random rng)
        {
            int pi = (int)path;
            bool strictDomain = path == MsrHostingPathKind.BlackBoxDefense || path == MsrHostingPathKind.FinancialTrading;
            if (pi >= 0 && pi < 8 && ClientsByPath[pi].Count > 0 && (strictDomain || rng.Next(100) < 82))
            {
                var bucket = ClientsByPath[pi];
                return bucket[rng.Next(bucket.Count)];
            }
            return Clients[rng.Next(Clients.Length)].Name;
        }

        /// <summary>
        /// Selects a blueprint matching (path, tier) while avoiding titles already in <paramref name="excludeTitles"/>.
        /// Falls back smoothly: exact tier (unexcluded) -> adjacent tier <= tier (unexcluded) -> any tier in path (unexcluded) -> exact tier (any).
        /// Uses fixed catalog array iteration so RNG order is 100% deterministic in multiplayer!
        /// </summary>
        public static MsrContractBlueprint PickBlueprint(
            MsrHostingPathKind path,
            int tier,
            System.Random rng,
            HashSet<string> excludeTitles = null)
        {
            // Pass 1: exact (path, tier) not in excludeTitles
            MsrContractBlueprint pick = PickFromPass(path, tier, exactTier: true, upToTier: false, rng, excludeTitles);
            if (pick != null) return pick;

            // Pass 2: same path, tier <= target (or tier+1 if tier==1) not in excludeTitles
            pick = PickFromPass(path, tier, exactTier: false, upToTier: true, rng, excludeTitles);
            if (pick != null) return pick;

            // Pass 3: any tier in same path not in excludeTitles
            pick = PickFromPass(path, tier, exactTier: false, upToTier: false, rng, excludeTitles);
            if (pick != null) return pick;

            // Pass 4: exact (path, tier) allowing repeats (only when player already runs/sees every blueprint in this path!)
            pick = PickFromPass(path, tier, exactTier: true, upToTier: false, rng, null);
            if (pick != null) return pick;

            return All[0];
        }

        private static MsrContractBlueprint PickFromPass(
            MsrHostingPathKind path,
            int tier,
            bool exactTier,
            bool upToTier,
            System.Random rng,
            HashSet<string> excludeTitles)
        {
            int matchCount = 0;
            MsrContractBlueprint chosen = null;

            for (int i = 0; i < All.Length; i++)
            {
                MsrContractBlueprint bp = All[i];
                if (bp.Path != path) continue;
                if (exactTier && bp.Tier != tier) continue;
                if (upToTier && bp.Tier > tier) continue;
                if (excludeTitles != null && excludeTitles.Contains(bp.Title)) continue;

                matchCount++;
                // Reservoir sampling of size 1: O(1) memory, zero allocations, 100% uniform & deterministic!
                if (rng.Next(matchCount) == 0)
                    chosen = bp;
            }
            return chosen;
        }
    }
}
