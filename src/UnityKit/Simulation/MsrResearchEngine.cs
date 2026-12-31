using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.UI;
using HarmonyLib;
using ModularServerRack.Models;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    public enum MsrResearchBranch
    {
        Silicon      = 0,
        Chassis      = 1,
        SanAndFabric = 2,
        Firmware     = 3
    }

    public enum MsrResearchNodeId
    {
        None          = -1,
        SiliconCpuT2  = 0,
        SiliconGpuT2  = 1,
        SiliconT3     = 2,
        SiliconT4     = 3,
        BladesT2      = 4,
        BladeGpuT2    = 5,
        BladeHeavyT3  = 6,
        StorageT2     = 7,
        NetworkT2     = 8,
        StorageT3     = 9,
        NetworkT3     = 10,
        StorageT4     = 11,
        NetworkT4     = 12,
        AutoDrs            = 13,
        SanDedupT2         = 14,
        SchedTuningT3      = 15,
        TunnelCompT4       = 16,
        ZfsReplicationT2   = 17,
        HaDistributedSanT3 = 18
    }

    public enum MsrResearchPhase
    {
        Idle        = 0,
        Downloading = 1,
        Computing   = 2,
        Uploading   = 3,
        Verifying   = 4,
        Unlocked    = 5
    }

    public enum MsrResearchFundingTier : byte
    {
        Standard    = 0,
        Funded      = 1,
        Accelerated = 2
    }

    public enum MsrResearchRoleKind : byte
    {
        Control      = 0,
        Database     = 1,
        CpuSim       = 2,
        GpuAccel     = 3,
        SanBench     = 4,
        SanMeta      = 5,
        NetPacket    = 6,
        LatencyProbe = 7,
        ThermalSim   = 8,
        HeavyMem     = 9
    }

    public struct MsrResearchQueuedVm
    {
        public string Name;
        public MsrResearchRoleKind RoleKind;
        public int CpuCores;
        public int RamGb;
        public int GpuCores;
        public int GpuVramGb;
        public string MissingReason;
    }

    public sealed class MsrResearchNode
    {
        public MsrResearchNodeId Id;
        public MsrResearchBranch Branch;
        public int TargetTier; // 2, 3, 4
        /// <summary>
        /// Baseline silicon tier expected to run this research project without a Clock Cap warning.
        /// Researching Tier T (2, 3, 4) is balanced for Tier T-1 (1, 2, 3) hardware.
        /// </summary>
        public int ExpectedLabSiliconTier => Math.Max(1, TargetTier - 1);
        public bool IsSoftwareNode;
        public MsrResearchNodeId Prerequisite  = MsrResearchNodeId.None;
        public MsrResearchNodeId Prerequisite2 = MsrResearchNodeId.None;
        public string Title = string.Empty;
        public string ShortLabel = string.Empty;
        public string UnlocksSummary = string.Empty;
        public string AlloyHint = string.Empty;
        public string LabProfileSummary = string.Empty;

        // 4-Phase Baseline Requirements & Seed Grant
        public int BaseGrantCredits;
        public float DownloadDatasetGb;     // Phase 1: WAN -> Lab SAN ingest
        public double RequiredRp;           // Phase 2: Compute work
        public float RequiredStorageTb;     // Phase 2: Baseline peak SAN scratch
        public float UploadTelemetryGb;     // Phase 3: Uploaded SAN -> WAN to Lab
        public float VerificationSeconds;   // Phase 4: Baseline Orbital Lab verify

        // Live Persisted Progress & Funding
        public MsrResearchPhase Phase = MsrResearchPhase.Idle;
        public float DownloadDoneGb;
        public double ProgressRp;
        public float AccumulatedStorageTb;
        public float UploadDoneGb;
        public float VerificationDoneSec;
        public bool Unlocked;
        public MsrResearchFundingTier FundingTier = MsrResearchFundingTier.Standard;
        public int PaidGrantCredits;
        public float CleanScaleWeightedSum;
        public float CleanScaleSampleSec;

        // Live Transient Telemetry (updated every 0.5 s tick & synced to MP clients)
        public float LastTransferRateGBps;
        public string TransferBottleneck = string.Empty;
        public bool IsStorageStalled;
        public string PhaseStatusNote = string.Empty;
        public float LiveRpPerSec;
        public int CoreFleetTotal;
        public int CoreFleetRunning;
        public int SweepWorkerCount;
        public float AvgLabHostDelayMs;
        public float CtrlDbAvgDelayMs;
        public int ClockCappedVmCount;
        public int ContendedVmCount;
        public string ScaleOutAdvice = string.Empty;
        public readonly List<MsrResearchQueuedVm> QueuedVms = new List<MsrResearchQueuedVm>(8);

        // Transient dirty-key caches so steady ticks avoid re-allocating identical status / advice strings
        internal bool _hasAdviceCache;
        internal int _cachedAdvCtrlDelay;
        internal int _cachedAdvContended;
        internal int _cachedAdvAvgDelay;
        internal int _cachedAdvClockCap;
        internal int _cachedAdvSweep;
        internal int _cachedAdvCoreRun;
        internal int _cachedAdvCoreTot;
        internal bool _cachedAdvAnyGpu;

        internal int _cachedPhaseStage = -1;
        internal int _cachedPhasePctTenths = -1;
        internal int _cachedPhaseAccTenths = -1;
        internal int _cachedPhaseEffTenths = -1;

        internal void InvalidateAdviceCache() => _hasAdviceCache = false;
        internal void InvalidatePhaseNoteCache() => _cachedPhaseStage = -1;

        public float EffectiveStorageTb =>
            Math.Max(0.5f, RequiredStorageTb * MsrResearchEngine.GetSanMultiplier(FundingTier));

        public float EffectiveVerifySeconds =>
            Math.Max(10f, VerificationSeconds * MsrResearchEngine.GetVerifyTimeMultiplier(FundingTier));

        public float CleanScaleScore =>
            CleanScaleSampleSec > 0.5f ? Mathf.Clamp01(CleanScaleWeightedSum / CleanScaleSampleSec) : 1f;

        public float DownloadFraction => DownloadDatasetGb > 0.01f
            ? Mathf.Clamp01(DownloadDoneGb / DownloadDatasetGb) : 1f;

        public float ComputeFraction => RequiredRp > 1.0
            ? (Unlocked ? 1f : (float)Math.Min(1.0, Math.Max(0.0, ProgressRp / RequiredRp)))
            : (Unlocked ? 1f : 0f);

        public int ComputeStageIndex =>
            ComputeFraction < 0.25f ? 0 : (ComputeFraction < 0.70f ? 1 : 2);

        public float UploadFraction => UploadTelemetryGb > 0.01f
            ? Mathf.Clamp01(UploadDoneGb / UploadTelemetryGb) : 1f;

        public float VerifyFraction => EffectiveVerifySeconds > 0.01f
            ? Mathf.Clamp01(VerificationDoneSec / EffectiveVerifySeconds) : 1f;

        public float OverallFraction
        {
            get
            {
                if (Unlocked || Phase == MsrResearchPhase.Unlocked) return 1f;
                switch (Phase)
                {
                    case MsrResearchPhase.Downloading: return DownloadFraction * 0.10f;
                    case MsrResearchPhase.Computing:   return 0.10f + ComputeFraction * 0.75f;
                    case MsrResearchPhase.Uploading:   return 0.85f + UploadFraction * 0.10f;
                    case MsrResearchPhase.Verifying:   return 0.95f + VerifyFraction * 0.05f;
                    default:                           return 0f;
                }
            }
        }

        public double RemainingRp => (Unlocked || Phase >= MsrResearchPhase.Uploading)
            ? 0.0
            : Math.Max(0.0, RequiredRp - ProgressRp);

        public float RemainingVerifySec => Phase == MsrResearchPhase.Verifying
            ? Math.Max(0f, EffectiveVerifySeconds - VerificationDoneSec)
            : 0f;

        public bool HoldsSanData => !Unlocked && AccumulatedStorageTb > 0.01f &&
                                    (Phase == MsrResearchPhase.Downloading ||
                                     Phase == MsrResearchPhase.Computing ||
                                     Phase == MsrResearchPhase.Uploading);
    }

    public struct MsrGroupRdTelemetry
    {
        public long ScopeId;
        public string SiteName;
        public string GroupName;
        public bool RdEnabled;
        public float RpPerSec;
        public float Efficiency; // 0..1
        public int FreeCpuCores;
        public int FreeRamGb;
        public int FreeGpuCores;
        public float FreeGpuMhz;
        public float FreeStorageTb;
        public float PhysicalStorageTb;
        public float FreeStorageIoGbps;
        public float ReservedRdStorageTb;
        public int RunningVmCount;
        public int QueuedVmCount;
        public float AvgDelayMs;
        public string StatusNote;
    }

    /// <summary>
    /// 4-Track, 17-Node Living R&amp;D Engine with Dedicated R&amp;D Lab Clusters, Scale-Out VM Fleets,
    /// Credit Grant Funding Tiers, Clean Certification Rebates + Standing Yield XP, Zero-Rob WAN,
    /// Optional 2nd Concurrent Lab Slot (Low-Jitter Kernel), and Live Electronics Printer Gating.
    /// </summary>
    public static class MsrResearchEngine
    {
        public const int MinLabWanCapPct = 10;
        public const int MaxLabWanCapPct = 75;
        public const int DefaultLabWanCapPct = 25;

        public static readonly MsrResearchNode[] Nodes = CreateDefaultNodes();

        public static MsrResearchNodeId ActiveHwNodeId { get; private set; } = MsrResearchNodeId.None;
        public static MsrResearchNodeId ActiveSwNodeId { get; private set; } = MsrResearchNodeId.None;
        public static MsrResearchNodeId ActiveNodeId =>
            ActiveHwNodeId != MsrResearchNodeId.None ? ActiveHwNodeId : ActiveSwNodeId;

        public static int LabWanCapPct { get; private set; } = DefaultLabWanCapPct;
        public static float LabWanCapFraction => Mathf.Clamp(LabWanCapPct, MinLabWanCapPct, MaxLabWanCapPct) * 0.01f;
        public static bool HasParallelLabSlot => IsUnlocked(MsrResearchNodeId.SchedTuningT3);

        // Temporary set populated only while importing legacy (<V7) RGRP save lines before contract role migration
        public static readonly HashSet<string> RdEnabledGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static readonly Dictionary<string, MsrGroupRdTelemetry> GroupTelemetry =
            new Dictionary<string, MsrGroupRdTelemetry>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, float> RdStorageUsedByGroup =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        private static readonly List<MsrResearchNode> _activeNodesScratch = new List<MsrResearchNode>(2);
        private static readonly List<string> _distKeysScratch = new List<string>(16);
        private static readonly HashSet<long> _minLabComputeNetsScratch = new HashSet<long>();
        private static readonly HashSet<long> _minLabStorageNetsScratch = new HashSet<long>();
        private static readonly HashSet<long> _minLabWanNetsScratch = new HashSet<long>();
        private static readonly List<IMsrComputeHost> _minLabBladesScratch = new List<IMsrComputeHost>(8);

        public static float TotalWorldRpPerSec { get; private set; }
        public static float TotalWorldRdFreeStorageTb { get; private set; }
        public static float TotalWorldRdStorageIoGBps { get; private set; }
        public static float TotalWorldRdWanGBps { get; private set; }
        public static int ContributingGroupCount { get; private set; }
        public static int TotalLabRunningVms { get; private set; }
        public static int TotalLabQueuedVms { get; private set; }
        public static string LastUnlockBanner { get; private set; } = string.Empty;
        public static float LastUnlockBannerExpireTime { get; private set; }
        public static int ResearchRevision { get; private set; }

        private static MsrResearchNode[] CreateDefaultNodes()
        {
            return new[]
            {
                // =====================================================================
                // Track 1: Silicon & Compute (CPU, ECC RAM & GPU Accelerators)
                // =====================================================================
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.SiliconCpuT2, Branch = MsrResearchBranch.Silicon, TargetTier = 2,
                    Prerequisite = MsrResearchNodeId.None,
                    Title = "Tier 2 Compute Silicon",
                    ShortLabel = "CPU + RAM T2",
                    UnlocksSummary = "CPU T2 (16C @ 3.0 GHz) · ECC RAM T2 (32 GB)",
                    AlloyHint = "Steel & Electrum",
                    LabProfileSummary = "CPU + High RAM (rd-sim, rd-db)",
                    BaseGrantCredits = 1500,
                    DownloadDatasetGb = 4f,
                    RequiredRp = 5_000_000.0,
                    RequiredStorageTb = 120f,
                    UploadTelemetryGb = 4f,
                    VerificationSeconds = 150f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.SiliconGpuT2, Branch = MsrResearchBranch.Silicon, TargetTier = 2,
                    Prerequisite = MsrResearchNodeId.SiliconCpuT2,
                    Title = "Tier 2 GPU Accelerators",
                    ShortLabel = "GPU T2",
                    UnlocksSummary = "GPU T2 (16 pGPU @ 2.2 GHz / 24 GB VRAM)",
                    AlloyHint = "Steel & Electrum",
                    LabProfileSummary = "GPU + VRAM Compute (rd-gpu, rd-sim)",
                    BaseGrantCredits = 2200,
                    DownloadDatasetGb = 4f,
                    RequiredRp = 4_500_000.0,
                    RequiredStorageTb = 100f,
                    UploadTelemetryGb = 4f,
                    VerificationSeconds = 150f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.SiliconT3, Branch = MsrResearchBranch.Silicon, TargetTier = 3,
                    Prerequisite = MsrResearchNodeId.SiliconGpuT2,
                    Title = "Tier 3 Enterprise Silicon",
                    ShortLabel = "CPU/RAM/GPU T3",
                    UnlocksSummary = "CPU T3 (32C @ 3.7G) · RAM T3 (64 GB) · GPU T3 (32p @ 3.0G / 48 GB)",
                    AlloyHint = "Invar, Constantan & Solder",
                    LabProfileSummary = "High-Clock CPU + GPU + RAM",
                    BaseGrantCredits = 14000,
                    DownloadDatasetGb = 24f,
                    RequiredRp = 95_000_000.0,
                    RequiredStorageTb = 680f,
                    UploadTelemetryGb = 20f,
                    VerificationSeconds = 360f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.SiliconT4, Branch = MsrResearchBranch.Silicon, TargetTier = 4,
                    Prerequisite = MsrResearchNodeId.SiliconT3,
                    Title = "Tier 4 Flagship Silicon",
                    ShortLabel = "CPU/RAM/GPU T4",
                    UnlocksSummary = "CPU T4 (64C @ 4.4G) · RAM T4 (128 GB) · GPU T4 (64p @ 3.8G / 96 GB)",
                    AlloyHint = "Astroloy, Stellite & Waspaloy",
                    LabProfileSummary = "Flagship Multi-Rack CPU + GPU + RAM",
                    BaseGrantCredits = 65000,
                    DownloadDatasetGb = 110f,
                    RequiredRp = 1_150_000_000.0,
                    RequiredStorageTb = 1900f,
                    UploadTelemetryGb = 75f,
                    VerificationSeconds = 600f
                },

                // =====================================================================
                // Track 2: High-Density Chassis (4U Twin-Node Blades)
                // =====================================================================
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.BladesT2, Branch = MsrResearchBranch.Chassis, TargetTier = 2,
                    Prerequisite = MsrResearchNodeId.SiliconCpuT2,
                    Title = "4U Blade Ecosystem & S1",
                    ShortLabel = "4U Blades + S1",
                    UnlocksSummary = "4U Blade Enclosure · Blade Workbench · Compute Blade S1 (1C / 8R)",
                    AlloyHint = "Steel & Electrum",
                    LabProfileSummary = "High-Density Thermal & CPU (rd-therm, rd-sim)",
                    BaseGrantCredits = 2000,
                    DownloadDatasetGb = 3f,
                    RequiredRp = 3_000_000.0,
                    RequiredStorageTb = 65f,
                    UploadTelemetryGb = 3f,
                    VerificationSeconds = 120f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.BladeGpuT2, Branch = MsrResearchBranch.Chassis, TargetTier = 2,
                    Prerequisite = MsrResearchNodeId.BladesT2,
                    Prerequisite2 = MsrResearchNodeId.SiliconGpuT2,
                    Title = "Compute Blade G1",
                    ShortLabel = "Blade G1 (GPU)",
                    UnlocksSummary = "Compute Blade G1 (1C / 4R / 1G flat 90° PCIe riser)",
                    AlloyHint = "Steel & Electrum",
                    LabProfileSummary = "Single-GPU Thermal Duct (rd-gpu, rd-therm)",
                    BaseGrantCredits = 1800,
                    DownloadDatasetGb = 2.5f,
                    RequiredRp = 2_000_000.0,
                    RequiredStorageTb = 45f,
                    UploadTelemetryGb = 2.5f,
                    VerificationSeconds = 120f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.BladeHeavyT3, Branch = MsrResearchBranch.Chassis, TargetTier = 3,
                    Prerequisite = MsrResearchNodeId.BladesT2,
                    Prerequisite2 = MsrResearchNodeId.SiliconT3,
                    Title = "Compute Blade H2",
                    ShortLabel = "Blade H2 (2C/16R)",
                    UnlocksSummary = "Compute Blade H2 (2C / 16R tandem dual-socket)",
                    AlloyHint = "Invar, Constantan & Solder",
                    LabProfileSummary = "Heavy RAM + Dual-Socket Thermal (rd-sim, rd-mem)",
                    BaseGrantCredits = 12000,
                    DownloadDatasetGb = 14f,
                    RequiredRp = 45_000_000.0,
                    RequiredStorageTb = 280f,
                    UploadTelemetryGb = 12f,
                    VerificationSeconds = 300f
                },

                // =====================================================================
                // Track 3: All-Flash SAN & Optical Fabric (Storage & Networking)
                // =====================================================================
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.StorageT2, Branch = MsrResearchBranch.SanAndFabric, TargetTier = 2,
                    Prerequisite = MsrResearchNodeId.None,
                    Title = "Tier 2 All-Flash SAN",
                    ShortLabel = "SSD T2",
                    UnlocksSummary = "Enterprise SSD T2 (12 TB · 2.5 GB/s)",
                    AlloyHint = "Steel & Gold",
                    LabProfileSummary = "SAN I/O + RAM Metadata (rd-bench, rd-meta)",
                    BaseGrantCredits = 1400,
                    DownloadDatasetGb = 6f,
                    RequiredRp = 7_000_000.0,
                    RequiredStorageTb = 180f,
                    UploadTelemetryGb = 6f,
                    VerificationSeconds = 150f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.NetworkT2, Branch = MsrResearchBranch.SanAndFabric, TargetTier = 2,
                    Prerequisite = MsrResearchNodeId.None,
                    Title = "Tier 2 Optical Networking",
                    ShortLabel = "Net + FW T2",
                    UnlocksSummary = "LAN T2 (10 Acc / 6 Core) · WAN T2 (5G / 20 ms) · Firewall T2 (15 Gbps)",
                    AlloyHint = "Steel & Electrum",
                    LabProfileSummary = "High-GHz Fabric + Probe (rd-pkt, rd-lat)",
                    BaseGrantCredits = 1400,
                    DownloadDatasetGb = 6f,
                    RequiredRp = 7_000_000.0,
                    RequiredStorageTb = 140f,
                    UploadTelemetryGb = 6f,
                    VerificationSeconds = 150f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.StorageT3, Branch = MsrResearchBranch.SanAndFabric, TargetTier = 3,
                    Prerequisite = MsrResearchNodeId.StorageT2,
                    Title = "Tier 3 Enterprise SAN",
                    ShortLabel = "SSD T3",
                    UnlocksSummary = "Enterprise SSD T3 (32 TB · 6.0 GB/s)",
                    AlloyHint = "Invar, Constantan & Solder",
                    LabProfileSummary = "Heavy SAN I/O + Endurance Scrub (rd-bench, rd-meta)",
                    BaseGrantCredits = 11000,
                    DownloadDatasetGb = 32f,
                    RequiredRp = 70_000_000.0,
                    RequiredStorageTb = 900f,
                    UploadTelemetryGb = 28f,
                    VerificationSeconds = 360f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.NetworkT3, Branch = MsrResearchBranch.SanAndFabric, TargetTier = 3,
                    Prerequisite = MsrResearchNodeId.NetworkT2,
                    Title = "Tier 3 Optical Carrier Fabric",
                    ShortLabel = "Net + FW T3",
                    UnlocksSummary = "LAN T3 (16 Acc / 8 Core) · WAN T3 (20G / 8 ms) · Firewall T3 (50 Gbps)",
                    AlloyHint = "Invar, Constantan & Solder",
                    LabProfileSummary = "Carrier Packet + [LAT] Probe (rd-pkt, rd-lat)",
                    BaseGrantCredits = 11000,
                    DownloadDatasetGb = 36f,
                    RequiredRp = 70_000_000.0,
                    RequiredStorageTb = 720f,
                    UploadTelemetryGb = 28f,
                    VerificationSeconds = 360f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.StorageT4, Branch = MsrResearchBranch.SanAndFabric, TargetTier = 4,
                    Prerequisite = MsrResearchNodeId.StorageT3,
                    Title = "Tier 4 Flagship NVMe",
                    ShortLabel = "SSD T4",
                    UnlocksSummary = "Enterprise SSD T4 (80 TB · 14.0 GB/s)",
                    AlloyHint = "Astroloy & Stellite",
                    LabProfileSummary = "Petabyte-Class SAN Bench (rd-bench, rd-meta)",
                    BaseGrantCredits = 55000,
                    DownloadDatasetGb = 150f,
                    RequiredRp = 800_000_000.0,
                    RequiredStorageTb = 2600f,
                    UploadTelemetryGb = 95f,
                    VerificationSeconds = 600f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.NetworkT4, Branch = MsrResearchBranch.SanAndFabric, TargetTier = 4,
                    Prerequisite = MsrResearchNodeId.NetworkT3,
                    Title = "Tier 4 Quantum-Sync Fabric",
                    ShortLabel = "Net + FW T4",
                    UnlocksSummary = "LAN T4 (24 Acc / 12 Core) · WAN T4 (80G / 2 ms) · Firewall T4 (160 Gbps)",
                    AlloyHint = "Astroloy, Stellite & Waspaloy",
                    LabProfileSummary = "Quantum-Sync Optical Fabric (rd-pkt, rd-lat)",
                    BaseGrantCredits = 55000,
                    DownloadDatasetGb = 160f,
                    RequiredRp = 800_000_000.0,
                    RequiredStorageTb = 2200f,
                    UploadTelemetryGb = 100f,
                    VerificationSeconds = 600f
                },

                // =====================================================================
                // Track 4: MSR-VE Hypervisor & Firmware (Permanent ROI Software!)
                // =====================================================================
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.AutoDrs, Branch = MsrResearchBranch.Firmware, TargetTier = 2,
                    IsSoftwareNode = true,
                    Prerequisite = MsrResearchNodeId.None,
                    Title = "Auto-DRS & Latency Scheduler",
                    ShortLabel = "Auto-DRS T2",
                    UnlocksSummary = "Software: Auto-DRS (15s scheduler) + latency-aware offer placement",
                    AlloyHint = "No Blueprints — Pure Hypervisor Firmware",
                    LabProfileSummary = "Lightweight CPU Sandbox (2–3 VMs, 0 GPU)",
                    BaseGrantCredits = 600,
                    DownloadDatasetGb = 2.5f,
                    RequiredRp = 180_000.0,
                    RequiredStorageTb = 8f,
                    UploadTelemetryGb = 2f,
                    VerificationSeconds = 60f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.SanDedupT2, Branch = MsrResearchBranch.Firmware, TargetTier = 2,
                    IsSoftwareNode = true,
                    Prerequisite = MsrResearchNodeId.AutoDrs,
                    Title = "Live SAN Deduplication",
                    ShortLabel = "SAN Dedup T2",
                    UnlocksSummary = "Firmware: -12% live vDisk growth & +25% compaction speed on all clusters",
                    AlloyHint = "No Blueprints — Permanent SAN Efficiency ROI",
                    LabProfileSummary = "RAM + SAN Metadata Sandbox (rd-meta)",
                    BaseGrantCredits = 3500,
                    DownloadDatasetGb = 3f,
                    RequiredRp = 1_800_000.0,
                    RequiredStorageTb = 24f,
                    UploadTelemetryGb = 2.5f,
                    VerificationSeconds = 90f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.SchedTuningT3, Branch = MsrResearchBranch.Firmware, TargetTier = 3,
                    IsSoftwareNode = true,
                    Prerequisite = MsrResearchNodeId.SanDedupT2,
                    Title = "Low-Jitter Kernel",
                    ShortLabel = "Kernel + 2nd Lab",
                    UnlocksSummary = "Firmware: -20% Host CPU/GPU Delay (ms) + 2nd Parallel Lab Slot (1 HW + 1 SW)",
                    AlloyHint = "No Blueprints — Unlocks Concurrent HW + SW Research",
                    LabProfileSummary = "High-GHz [LAT] Timing Sandbox (rd-lat)",
                    BaseGrantCredits = 16000,
                    DownloadDatasetGb = 8f,
                    RequiredRp = 18_000_000.0,
                    RequiredStorageTb = 90f,
                    UploadTelemetryGb = 6f,
                    VerificationSeconds = 180f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.TunnelCompT4, Branch = MsrResearchBranch.Firmware, TargetTier = 4,
                    IsSoftwareNode = true,
                    Prerequisite = MsrResearchNodeId.SchedTuningT3,
                    Title = "Optical Tunnel Compression",
                    ShortLabel = "Tunnel +3% Yield",
                    UnlocksSummary = "Firmware: +50% Cross-Site WAN Migration speed + +3% Standing Yield bonus",
                    AlloyHint = "No Blueprints — Permanent Global Contract Yield Boost",
                    LabProfileSummary = "Multi-Node Fabric Sandbox (rd-pkt, rd-lat)",
                    BaseGrantCredits = 45000,
                    DownloadDatasetGb = 24f,
                    RequiredRp = 120_000_000.0,
                    RequiredStorageTb = 240f,
                    UploadTelemetryGb = 18f,
                    VerificationSeconds = 300f
                },

                // =====================================================================
                // Track 4B: Host-Level Storage HA Firmware (ZFS Replication & RF=2/3)
                // =====================================================================
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.ZfsReplicationT2, Branch = MsrResearchBranch.Firmware, TargetTier = 2,
                    IsSoftwareNode = true,
                    Prerequisite = MsrResearchNodeId.StorageT2,
                    Prerequisite2 = MsrResearchNodeId.SanDedupT2,
                    Title = "ZFS Snapshots & Async Replication",
                    ShortLabel = "ZFS Replication",
                    UnlocksSummary = "Firmware: Primary -> Replica zpool snapshots (RPO 30/60/120s), Failover (~4s RTO), LAN Restore & Auto-Failover",
                    AlloyHint = "No Blueprints — Survive Whole-Host & ZPool Destruction",
                    LabProfileSummary = "SAN Snapshot & Metadata Sandbox (rd-bench, rd-meta)",
                    BaseGrantCredits = 3800,
                    DownloadDatasetGb = 3.5f,
                    RequiredRp = 2_400_000.0,
                    RequiredStorageTb = 36f,
                    UploadTelemetryGb = 3.0f,
                    VerificationSeconds = 105f
                },
                new MsrResearchNode
                {
                    Id = MsrResearchNodeId.HaDistributedSanT3, Branch = MsrResearchBranch.Firmware, TargetTier = 3,
                    IsSoftwareNode = true,
                    Prerequisite = MsrResearchNodeId.ZfsReplicationT2,
                    Prerequisite2 = MsrResearchNodeId.StorageT3,
                    Title = "Multi-Host HA Storage (RF=2 / RF=3)",
                    ShortLabel = "HA Storage RF=2/3",
                    UnlocksSummary = "Firmware: Synchronous cross-host RF=2 Mirror & RF=3 Quorum zpools (0.0s blackout/dismantle survival + Rack/Power fault domains)",
                    AlloyHint = "No Blueprints — Zero-Downtime Whole-Rack Storage HA",
                    LabProfileSummary = "Distributed SAN + East-West Fabric (rd-bench, rd-pkt, rd-lat)",
                    BaseGrantCredits = 18000,
                    DownloadDatasetGb = 12f,
                    RequiredRp = 24_000_000.0,
                    RequiredStorageTb = 140f,
                    UploadTelemetryGb = 9f,
                    VerificationSeconds = 210f
                }
            };
        }

        // =====================================================================
        // FUNDING TIER CURVES (Standard = Free Self-Funded; Funded / Accelerated = Optional Boosters)
        // =====================================================================
        public static float GetGrantCostMultiplier(MsrResearchFundingTier tier)
        {
            switch (tier)
            {
                case MsrResearchFundingTier.Funded:      return 1.0f;
                case MsrResearchFundingTier.Accelerated: return 2.0f;
                default:                                 return 0.0f;
            }
        }

        public static float GetRpMultiplier(MsrResearchFundingTier tier)
        {
            switch (tier)
            {
                case MsrResearchFundingTier.Funded:      return 1.30f;
                case MsrResearchFundingTier.Accelerated: return 1.65f;
                default:                                 return 1.00f;
            }
        }

        public static float GetSanMultiplier(MsrResearchFundingTier tier)
        {
            switch (tier)
            {
                case MsrResearchFundingTier.Funded:      return 0.80f;
                case MsrResearchFundingTier.Accelerated: return 0.65f;
                default:                                 return 1.00f;
            }
        }

        public static float GetVerifyTimeMultiplier(MsrResearchFundingTier tier)
        {
            switch (tier)
            {
                case MsrResearchFundingTier.Funded:      return 0.65f;
                case MsrResearchFundingTier.Accelerated: return 0.40f;
                default:                                 return 1.00f;
            }
        }

        public static string GetFundingTierLabel(MsrResearchFundingTier tier)
        {
            switch (tier)
            {
                case MsrResearchFundingTier.Funded:      return "Funded (1.30x RP · -20% SAN)";
                case MsrResearchFundingTier.Accelerated: return "Accelerated (1.65x RP · -35% SAN)";
                default:                                 return "Standard (Free · 1.00x)";
            }
        }

        public static string GetFundingTierShort(MsrResearchFundingTier tier)
        {
            switch (tier)
            {
                case MsrResearchFundingTier.Funded:      return "Funded";
                case MsrResearchFundingTier.Accelerated: return "Accelerated";
                default:                                 return "Standard";
            }
        }

        public static int ComputeGrantCost(MsrResearchNode node, MsrResearchFundingTier tier)
        {
            if (node == null || node.BaseGrantCredits <= 0) return 0;
            float mult = GetGrantCostMultiplier(tier);
            if (mult <= 0f) return 0;
            return Math.Max(50, Mathf.RoundToInt(node.BaseGrantCredits * mult));
        }

        public static void SetLabWanCapPercent(int pct)
        {
            int clamped = ((Mathf.Clamp(pct, MinLabWanCapPct, MaxLabWanCapPct) + 2) / 5) * 5;
            if (clamped != LabWanCapPct)
            {
                LabWanCapPct = clamped;
                ResearchRevision++;
            }
        }

        public static bool IsNodeActive(MsrResearchNodeId id)
        {
            return id != MsrResearchNodeId.None && (ActiveHwNodeId == id || ActiveSwNodeId == id);
        }

        public static List<MsrResearchNode> FillActiveNodes(List<MsrResearchNode> dst = null)
        {
            var list = dst ?? _activeNodesScratch;
            list.Clear();
            MsrResearchNode hw = GetNode(ActiveHwNodeId);
            if (hw != null && !hw.Unlocked) list.Add(hw);
            MsrResearchNode sw = GetNode(ActiveSwNodeId);
            if (sw != null && !sw.Unlocked && sw != hw) list.Add(sw);
            return list;
        }

        public static bool AnyActiveStorageStalled()
        {
            MsrResearchNode hw = GetNode(ActiveHwNodeId);
            if (hw != null && !hw.Unlocked && hw.IsStorageStalled) return true;
            MsrResearchNode sw = GetNode(ActiveSwNodeId);
            if (sw != null && !sw.Unlocked && sw.IsStorageStalled) return true;
            return false;
        }

        public static void ResetAll()
        {
            ResetForNetworkSync();
            LastUnlockBanner = string.Empty;
            LastUnlockBannerExpireTime = 0f;
            ResearchRevision++;
            RefreshAllElectronicsPrinters();
        }

        internal static void ResetForNetworkSync()
        {
            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                n.Phase = MsrResearchPhase.Idle;
                n.DownloadDoneGb = 0f;
                n.ProgressRp = 0.0;
                n.AccumulatedStorageTb = 0f;
                n.UploadDoneGb = 0f;
                n.VerificationDoneSec = 0f;
                n.Unlocked = false;
                n.FundingTier = MsrResearchFundingTier.Standard;
                n.PaidGrantCredits = 0;
                n.CleanScaleWeightedSum = 0f;
                n.CleanScaleSampleSec = 0f;
                n.LastTransferRateGBps = 0f;
                n.TransferBottleneck = string.Empty;
                n.IsStorageStalled = false;
                n.PhaseStatusNote = string.Empty;
                n.LiveRpPerSec = 0f;
                n.CoreFleetTotal = 0;
                n.CoreFleetRunning = 0;
                n.SweepWorkerCount = 0;
                n.AvgLabHostDelayMs = 0f;
                n.CtrlDbAvgDelayMs = 0f;
                n.ClockCappedVmCount = 0;
                n.ContendedVmCount = 0;
                n.ScaleOutAdvice = string.Empty;
                n.QueuedVms.Clear();
                n.InvalidateAdviceCache();
                n.InvalidatePhaseNoteCache();
            }
            ActiveHwNodeId = MsrResearchNodeId.None;
            ActiveSwNodeId = MsrResearchNodeId.None;
            LabWanCapPct = DefaultLabWanCapPct;
            RdEnabledGroups.Clear();
            GroupTelemetry.Clear();
            RdStorageUsedByGroup.Clear();
            TotalWorldRpPerSec = 0f;
            TotalWorldRdFreeStorageTb = 0f;
            TotalWorldRdStorageIoGBps = 0f;
            TotalWorldRdWanGBps = 0f;
            ContributingGroupCount = 0;
            TotalLabRunningVms = 0;
            TotalLabQueuedVms = 0;
            ResearchRevision++;
        }

        internal static void SetPreviewActiveNodes(
            MsrResearchNodeId hwNodeId,
            MsrResearchNodeId swNodeId = MsrResearchNodeId.None,
            int labWanCapPct = DefaultLabWanCapPct)
        {
            ActiveHwNodeId = hwNodeId;
            ActiveSwNodeId = swNodeId;
            LabWanCapPct = ((Mathf.Clamp(labWanCapPct, MinLabWanCapPct, MaxLabWanCapPct) + 2) / 5) * 5;
            ResearchRevision++;
        }

        public static int GetUnlockedBitmask()
        {
            int mask = 0;
            for (int i = 0; i < Nodes.Length && i < 31; i++)
                if (Nodes[i].Unlocked) mask |= (1 << i);
            return mask;
        }

        internal static void ApplyClientUnlockDiff(int prevMask, int newMask)
        {
            int gained = newMask & ~prevMask;
            if (gained == 0) return;
            for (int i = Nodes.Length - 1; i >= 0; i--)
            {
                if ((gained & (1 << i)) != 0)
                {
                    LastUnlockBanner = Nodes[i].IsSoftwareNode
                        ? $"LAB VERIFIED: {Nodes[i].Title} activated across all MSR-VE clusters!"
                        : $"LAB VERIFIED: {Nodes[i].Title} unlocked in all Electronics Printers!";
                    LastUnlockBannerExpireTime = ModularServerRack.UI.MsrUiRuntime.UnscaledTime + 12f;
                    break;
                }
            }
        }

        internal static void RestoreBannerIfActive(string banner, float expireTime)
        {
            LastUnlockBanner = banner ?? string.Empty;
            LastUnlockBannerExpireTime = expireTime;
        }

        public static MsrResearchNode GetNode(MsrResearchNodeId id)
        {
            int idx = (int)id;
            return (idx >= 0 && idx < Nodes.Length) ? Nodes[idx] : null;
        }

        public static MsrResearchNode GetActiveNode() => GetNode(ActiveNodeId);

        public static bool IsUnlocked(MsrResearchNodeId id)
        {
            MsrResearchNode n = GetNode(id);
            return n != null && n.Unlocked;
        }

        public static bool CanStartNode(MsrResearchNodeId id, out string reason)
        {
            reason = string.Empty;
            MsrResearchNode n = GetNode(id);
            if (n == null)
            {
                reason = "Invalid research node";
                return false;
            }
            if (n.Unlocked || n.Phase == MsrResearchPhase.Unlocked)
            {
                reason = "Already unlocked";
                return false;
            }
            if (n.Phase == MsrResearchPhase.Verifying)
            {
                reason = "Currently verifying at Orbital Lab";
                return false;
            }
            if (n.Prerequisite != MsrResearchNodeId.None && !IsUnlocked(n.Prerequisite))
            {
                MsrResearchNode pre = GetNode(n.Prerequisite);
                reason = $"Requires {pre?.ShortLabel ?? n.Prerequisite.ToString()}";
                return false;
            }
            if (n.Prerequisite2 != MsrResearchNodeId.None && !IsUnlocked(n.Prerequisite2))
            {
                MsrResearchNode pre2 = GetNode(n.Prerequisite2);
                reason = $"Requires {pre2?.ShortLabel ?? n.Prerequisite2.ToString()}";
                return false;
            }
            return true;
        }

        public static float GetTotalAccumulatedRdStorageTb()
        {
            float sum = 0f;
            for (int i = 0; i < Nodes.Length; i++)
                if (Nodes[i].HoldsSanData)
                    sum += Nodes[i].AccumulatedStorageTb;
            return sum;
        }

        public static float GetGroupRdStorageUsedTb(string groupName) => GetGroupRdStorageUsedTb(0L, groupName);

        public static float GetGroupRdStorageUsedTb(long scopeId, string groupName)
        {
            string scoped = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, groupName);
            if (!string.IsNullOrEmpty(scoped) && RdStorageUsedByGroup.TryGetValue(scoped, out float v))
                return v;
            if (scopeId > 0L)
            {
                string legacy = MsrHypervisorEngine.MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && RdStorageUsedByGroup.TryGetValue(legacy, out v))
                    return v;
            }
            return 0f;
        }

        public static bool TryGetGroupTelemetry(long scopeId, string groupName, out MsrGroupRdTelemetry tel)
        {
            string scoped = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, groupName);
            if (!string.IsNullOrEmpty(scoped) && GroupTelemetry.TryGetValue(scoped, out tel))
                return true;
            if (scopeId > 0L)
            {
                string legacy = MsrHypervisorEngine.MakeScopedGroupKey(0L, groupName);
                if (!string.IsNullOrEmpty(legacy) && GroupTelemetry.TryGetValue(legacy, out tel))
                    return true;
            }
            tel = default;
            return false;
        }

        public static int CountVerifyingNodes()
        {
            int count = 0;
            for (int i = 0; i < Nodes.Length; i++)
                if (!Nodes[i].Unlocked && Nodes[i].Phase == MsrResearchPhase.Verifying)
                    count++;
            return count;
        }

        public static bool IsComponentUnlocked(MsrComponentKind kind, int tier)
        {
            if (tier <= 1 || kind == MsrComponentKind.None)
                return true;

            switch (kind)
            {
                case MsrComponentKind.Cpu:
                case MsrComponentKind.Ram:
                    if (tier == 2) return IsUnlocked(MsrResearchNodeId.SiliconCpuT2);
                    if (tier == 3) return IsUnlocked(MsrResearchNodeId.SiliconT3);
                    return IsUnlocked(MsrResearchNodeId.SiliconT4);

                case MsrComponentKind.Gpu:
                    if (tier == 2) return IsUnlocked(MsrResearchNodeId.SiliconGpuT2);
                    if (tier == 3) return IsUnlocked(MsrResearchNodeId.SiliconT3);
                    return IsUnlocked(MsrResearchNodeId.SiliconT4);

                case MsrComponentKind.Drive:
                    if (tier == 2) return IsUnlocked(MsrResearchNodeId.StorageT2);
                    if (tier == 3) return IsUnlocked(MsrResearchNodeId.StorageT3);
                    return IsUnlocked(MsrResearchNodeId.StorageT4);

                case MsrComponentKind.LanModule:
                case MsrComponentKind.WanModule:
                case MsrComponentKind.FirewallModule:
                    if (tier == 2) return IsUnlocked(MsrResearchNodeId.NetworkT2);
                    if (tier == 3) return IsUnlocked(MsrResearchNodeId.NetworkT3);
                    return IsUnlocked(MsrResearchNodeId.NetworkT4);

                default:
                    return true;
            }
        }

        public static int CountUnlockedNodes()
        {
            int c = 0;
            for (int i = 0; i < Nodes.Length; i++)
                if (Nodes[i].Unlocked) c++;
            return c;
        }

        public static int GetHighestUnlockedStorageTier()
        {
            if (IsUnlocked(MsrResearchNodeId.StorageT4)) return 4;
            if (IsUnlocked(MsrResearchNodeId.StorageT3)) return 3;
            if (IsUnlocked(MsrResearchNodeId.StorageT2)) return 2;
            return 1;
        }

        public static int GetHighestUnlockedNetworkTier()
        {
            if (IsUnlocked(MsrResearchNodeId.NetworkT4)) return 4;
            if (IsUnlocked(MsrResearchNodeId.NetworkT3)) return 3;
            if (IsUnlocked(MsrResearchNodeId.NetworkT2)) return 2;
            return 1;
        }

        public static int GetHighestUnlockedTier(MsrResearchBranch branch)
        {
            if (branch == MsrResearchBranch.SanAndFabric)
                return Math.Max(GetHighestUnlockedStorageTier(), GetHighestUnlockedNetworkTier());

            int highest = 1;
            for (int i = 0; i < Nodes.Length; i++)
                if (Nodes[i].Branch == branch && Nodes[i].Unlocked && Nodes[i].TargetTier > highest)
                    highest = Nodes[i].TargetTier;
            return highest;
        }

        public static bool IsGroupRdEnabled(string groupName) => IsGroupRdEnabled(0L, groupName);

        public static bool IsGroupRdEnabled(long scopeId, string groupName)
        {
            return MsrHypervisorContext.GetClusterRole(scopeId, groupName) == MsrClusterRole.ResearchLab;
        }

        public static void SetGroupRdEnabled(string groupName, bool enabled) => SetGroupRdEnabled(0L, groupName, enabled);

        public static void SetGroupRdEnabled(long scopeId, string groupName, bool enabled)
        {
            MsrHypervisorContext.SetClusterRole(
                scopeId, groupName, enabled ? MsrClusterRole.ResearchLab : MsrClusterRole.Production, out _);
            ResearchRevision++;
        }

        public static void OnGroupRenamed(string oldName, string newName) => OnGroupRenamed(0L, oldName, newName);

        public static void OnGroupRenamed(long scopeId, string oldName, string newName)
        {
            // Cluster Role is stored inside MsrVeClusterConfig, which MsrHypervisorContext rebinds on rename.
            ResearchRevision++;
        }

        public static void OnGroupDeleted(string groupName) => OnGroupDeleted(0L, groupName);

        public static void OnGroupDeleted(long scopeId, string groupName)
        {
            ResearchRevision++;
        }

        /// <summary>
        /// Checks Goal 2 minimal requirement: at least 1 R&amp;D Lab cluster with &gt;= 1 online Compute Host,
        /// &gt;= 1 online Storage Server, and online WAN access. Never gates on host count, RAM/GPU fit, or peak SAN!
        /// </summary>
        public static bool CheckHasMinimalLabOnline(out string missingReason)
        {
            missingReason = string.Empty;
            if (ModularServerRack.UI.MsrUiRuntime.IsCreative) return true;

            if (ModularServerRack.UI.MsrUiRuntime.IsPreviewMode)
            {
                foreach (var kv in GroupTelemetry)
                {
                    if (kv.Value.RdEnabled && kv.Value.PhysicalStorageTb > 0.01f && TotalWorldRdWanGBps > 0.001f)
                        return true;
                }
                missingReason = "No R&D Lab cluster configured — switch an empty cluster to R&D Lab in Research -> Clusters or MSR-VE.";
                return false;
            }

            bool hasAnyLabCluster = false;
            foreach (var kv in MsrHypervisorContext.ClusterConfigs)
            {
                if (kv.Value != null && kv.Value.Role == MsrClusterRole.ResearchLab)
                {
                    hasAnyLabCluster = true;
                    break;
                }
            }
            if (!hasAnyLabCluster)
            {
                missingReason = "No R&D Lab cluster configured — switch an empty cluster to R&D Lab in Research -> Clusters or MSR-VE.";
                return false;
            }

            bool hasCompute = false;
            bool hasStorage = false;
            bool hasWan = false;
            bool hasComputeAndStorageOnSameNetWithWan = false;

            // Group active racks by DataCableNetwork (or standalone) to inspect live hardware on R&D Lab clusters
            var labComputeNets = _minLabComputeNetsScratch;
            var labStorageNets = _minLabStorageNetsScratch;
            var wanNets = _minLabWanNetsScratch;
            labComputeNets.Clear();
            labStorageNets.Clear();
            wanNets.Clear();

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                if (!rack.IsEffectivelyOnline) continue;

                long scopeId = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;

                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                    if (unit is MsrNetworkChassis || unit is MsrWanRouter)
                    {
                        MsrUnitCapacity ncap = MsrHardwareSpecs.ComputeUnitCapacity(unit);
                        if (ncap.WanBandwidthGbps > 0.01f)
                        {
                            hasWan = true;
                            wanNets.Add(scopeId);
                        }
                    }
                    else if (unit is IMsrComputeHostContainer container)
                    {
                        var blades = _minLabBladesScratch;
                        blades.Clear();
                        container.CollectComputeHosts(blades);
                        for (int b = 0; b < blades.Count; b++)
                        {
                            IMsrComputeHost blade = blades[b];
                            if (MsrHypervisorContext.GetHostMaintenanceState(blade.HostRefId) != MsrHostMaintenanceState.Active) continue;
                            if (MsrHypervisorContext.GetClusterRole(scopeId, blade.HostGroupName) == MsrClusterRole.ResearchLab)
                            {
                                MsrUnitCapacity bCap = blade.ComputeHostCapacity();
                                if (bCap.CpuCores > 0 && bCap.RamGb > 0)
                                {
                                    hasCompute = true;
                                    labComputeNets.Add(scopeId);
                                }
                            }
                        }
                    }
                    else if (unit is IMsrComputeHost ch)
                    {
                        if (MsrHypervisorContext.GetHostMaintenanceState(ch.HostRefId) != MsrHostMaintenanceState.Active) continue;
                        if (MsrHypervisorContext.GetClusterRole(scopeId, ch.HostGroupName) == MsrClusterRole.ResearchLab)
                        {
                            MsrUnitCapacity cCap = ch.ComputeHostCapacity();
                            if (cCap.CpuCores > 0 && cCap.RamGb > 0)
                            {
                                hasCompute = true;
                                labComputeNets.Add(scopeId);
                            }
                        }
                    }
                    else if (unit is IMsrStorageHost sh)
                    {
                        if (MsrHypervisorContext.GetClusterRole(scopeId, sh.HostGroupName) == MsrClusterRole.ResearchLab)
                        {
                            MsrUnitCapacity sCap = sh.ComputeHostCapacity();
                            if (sCap.StorageTb > 0.01f)
                            {
                                hasStorage = true;
                                labStorageNets.Add(scopeId);
                            }
                        }
                    }
                }
            }

            foreach (long sid in labStorageNets)
            {
                if (wanNets.Contains(sid))
                {
                    hasComputeAndStorageOnSameNetWithWan = labComputeNets.Count > 0;
                    break;
                }
            }

            if (!hasCompute)
            {
                missingReason = "R&D Lab cluster needs >= 1 online Compute Host (CPU + RAM) in a pressurized active Rack.";
                return false;
            }
            if (!hasStorage)
            {
                missingReason = "R&D Lab cluster needs >= 1 online 2U Storage Server with >= 1 SSD.";
                return false;
            }
            if (!hasWan || !hasComputeAndStorageOnSameNetWithWan)
            {
                missingReason = "R&D Lab Storage network needs >= 1 online WAN Uplink Module to download & upload datasets.";
                return false;
            }

            return true;
        }

        public static bool SelectActiveNode(MsrResearchNodeId id, out string feedback)
        {
            return SelectActiveNode(id, MsrResearchFundingTier.Standard, out feedback);
        }

        public static bool SelectActiveNode(MsrResearchNodeId id, MsrResearchFundingTier fundingTier, out string feedback)
        {
            if (id == MsrResearchNodeId.None)
            {
                ActiveHwNodeId = MsrResearchNodeId.None;
                ActiveSwNodeId = MsrResearchNodeId.None;
                ResearchRevision++;
                feedback = "Paused active Research project(s) (all progress, credit grant & SAN data preserved).";
                return true;
            }

            if (!CanStartNode(id, out string reason))
            {
                feedback = reason;
                return false;
            }

            MsrResearchNode n = GetNode(id);

            // Upfront minimal Lab validation (only required when starting or resuming onto lab)
            if (!CheckHasMinimalLabOnline(out string labReason))
            {
                feedback = labReason;
                return false;
            }

            // Deduct Grant cost if starting from Idle (paid once per project)
            bool creativeFree = ModularServerRack.UI.MsrUiRuntime.IsCreative;
            int neededCost = 0;
            if (n.Phase == MsrResearchPhase.Idle && n.PaidGrantCredits <= 0)
            {
                neededCost = creativeFree ? 0 : ComputeGrantCost(n, fundingTier);
                if (neededCost > 0 && MsrHypervisorContext.AccountCredits < neededCost)
                {
                    feedback = $"Insufficient Account Credits: need {neededCost:N0} Cr Seed Grant (currently {MsrHypervisorContext.AccountCredits:N0} Cr).";
                    return false;
                }
                n.FundingTier = fundingTier;
                if (neededCost > 0)
                {
                    MsrHypervisorContext.AccountCredits -= neededCost;
                    n.PaidGrantCredits = neededCost;
                }
            }
            else if (fundingTier > n.FundingTier)
            {
                if (!UpgradeNodeFunding(id, fundingTier, out string upErr))
                {
                    feedback = upErr;
                    return false;
                }
            }

            if (n.Phase == MsrResearchPhase.Idle)
                n.Phase = MsrResearchPhase.Downloading;

            // Assign to HW or SW active slot
            if (n.IsSoftwareNode)
            {
                if (!HasParallelLabSlot)
                    ActiveHwNodeId = MsrResearchNodeId.None;
                ActiveSwNodeId = id;
            }
            else
            {
                if (!HasParallelLabSlot)
                    ActiveSwNodeId = MsrResearchNodeId.None;
                ActiveHwNodeId = id;
            }

            ResearchRevision++;
            feedback = neededCost > 0
                ? $"Started '{n.Title}' ({GetFundingTierShort(n.FundingTier)}, -{neededCost:N0} Cr Seed Grant)."
                : $"Active Research set to '{n.Title}' ({GetPhaseLabel(n.Phase)}).";
            return true;
        }

        public static bool PauseActiveNode(MsrResearchNodeId id, out string feedback)
        {
            if (id == MsrResearchNodeId.None)
                return SelectActiveNode(MsrResearchNodeId.None, out feedback);

            bool changed = false;
            if (ActiveHwNodeId == id) { ActiveHwNodeId = MsrResearchNodeId.None; changed = true; }
            if (ActiveSwNodeId == id) { ActiveSwNodeId = MsrResearchNodeId.None; changed = true; }

            if (!changed)
            {
                feedback = "Project is not currently running.";
                return false;
            }

            MsrResearchNode n = GetNode(id);
            ResearchRevision++;
            feedback = $"Paused '{n?.Title ?? id.ToString()}' (progress, grant & SAN data preserved).";
            return true;
        }

        public static bool UpgradeNodeFunding(MsrResearchNodeId id, MsrResearchFundingTier newTier, out string feedback)
        {
            MsrResearchNode n = GetNode(id);
            if (n == null || n.Unlocked)
            {
                feedback = "Project already unlocked.";
                return false;
            }
            if (newTier <= n.FundingTier)
            {
                feedback = "Choose a higher Funding Tier to upgrade.";
                return false;
            }

            int targetCost = ModularServerRack.UI.MsrUiRuntime.IsCreative ? 0 : ComputeGrantCost(n, newTier);
            int deltaCost = Math.Max(0, targetCost - n.PaidGrantCredits);
            if (deltaCost > 0 && MsrHypervisorContext.AccountCredits < deltaCost)
            {
                feedback = $"Insufficient Account Credits for funding upgrade: need +{deltaCost:N0} Cr ({MsrHypervisorContext.AccountCredits:N0} Cr available).";
                return false;
            }

            if (deltaCost > 0)
            {
                MsrHypervisorContext.AccountCredits -= deltaCost;
                n.PaidGrantCredits += deltaCost;
            }
            n.FundingTier = newTier;
            ResearchRevision++;
            feedback = deltaCost > 0
                ? $"Upgraded '{n.Title}' to {GetFundingTierShort(newTier)} (-{deltaCost:N0} Cr)."
                : $"Upgraded '{n.Title}' to {GetFundingTierShort(newTier)}.";
            return true;
        }

        public static bool CanCancelNode(MsrResearchNodeId id)
        {
            MsrResearchNode n = GetNode(id);
            if (n == null || n.Unlocked) return false;
            return n.Phase == MsrResearchPhase.Downloading
                || n.Phase == MsrResearchPhase.Computing
                || n.Phase == MsrResearchPhase.Uploading;
        }

        public static bool CancelResearchNode(MsrResearchNodeId id, out string feedback)
        {
            MsrResearchNode n = GetNode(id);
            if (n == null || !CanCancelNode(id))
            {
                feedback = "Research project is not currently in progress.";
                return false;
            }

            int refundCr = (n.Phase < MsrResearchPhase.Uploading && n.PaidGrantCredits > 0)
                ? n.PaidGrantCredits / 2
                : 0;
            if (refundCr > 0)
                MsrHypervisorContext.AccountCredits += refundCr;

            float freedTb = n.AccumulatedStorageTb;
            n.Phase = MsrResearchPhase.Idle;
            n.DownloadDoneGb = 0f;
            n.ProgressRp = 0.0;
            n.AccumulatedStorageTb = 0f;
            n.UploadDoneGb = 0f;
            n.VerificationDoneSec = 0f;
            n.FundingTier = MsrResearchFundingTier.Standard;
            n.PaidGrantCredits = 0;
            n.CleanScaleWeightedSum = 0f;
            n.CleanScaleSampleSec = 0f;
            n.LastTransferRateGBps = 0f;
            n.TransferBottleneck = string.Empty;
            n.IsStorageStalled = false;
            n.PhaseStatusNote = string.Empty;
            n.LiveRpPerSec = 0f;
            n.CoreFleetTotal = 0;
            n.CoreFleetRunning = 0;
            n.SweepWorkerCount = 0;
            n.AvgLabHostDelayMs = 0f;
            n.CtrlDbAvgDelayMs = 0f;
            n.ClockCappedVmCount = 0;
            n.ContendedVmCount = 0;
            n.ScaleOutAdvice = string.Empty;
            n.QueuedVms.Clear();
            n.InvalidateAdviceCache();
            n.InvalidatePhaseNoteCache();

            if (ActiveHwNodeId == n.Id) ActiveHwNodeId = MsrResearchNodeId.None;
            if (ActiveSwNodeId == n.Id) ActiveSwNodeId = MsrResearchNodeId.None;

            DistributeRdStorageToGroups();
            ResearchRevision++;
            string refundNote = refundCr > 0 ? $" · +{refundCr:N0} Cr (50% Grant refund)" : string.Empty;
            feedback = freedTb > 0.05f
                ? $"Cancelled '{n.Title}' — {MsrHardwareSpecs.FormatStorageTb(freedTb)} SAN freed{refundNote}."
                : $"Cancelled '{n.Title}'{refundNote}.";
            return true;
        }

        public static void SetCreativeUnlockAll(bool unlockAll)
        {
            if (!ModularServerRack.UI.MsrUiRuntime.IsCreative) return;
            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                n.Unlocked = unlockAll;
                n.Phase = unlockAll ? MsrResearchPhase.Unlocked : MsrResearchPhase.Idle;
                n.DownloadDoneGb = unlockAll ? n.DownloadDatasetGb : 0f;
                n.ProgressRp = unlockAll ? n.RequiredRp : 0.0;
                n.AccumulatedStorageTb = 0f;
                n.UploadDoneGb = unlockAll ? n.UploadTelemetryGb : 0f;
                n.VerificationDoneSec = unlockAll ? n.EffectiveVerifySeconds : 0f;
                n.IsStorageStalled = false;
                n.PhaseStatusNote = string.Empty;
                n.LiveRpPerSec = 0f;
                n.QueuedVms.Clear();
                n.InvalidateAdviceCache();
                n.InvalidatePhaseNoteCache();
                if (!unlockAll)
                {
                    n.FundingTier = MsrResearchFundingTier.Standard;
                    n.PaidGrantCredits = 0;
                    n.CleanScaleWeightedSum = 0f;
                    n.CleanScaleSampleSec = 0f;
                }
            }
            ActiveHwNodeId = MsrResearchNodeId.None;
            ActiveSwNodeId = MsrResearchNodeId.None;
            LastUnlockBanner = unlockAll
                ? "Creative Mode: All Tier 2–4 hardware & Firmware upgrades unlocked!"
                : "Creative Mode: Research reset to Tier 1 baseline.";
            LastUnlockBannerExpireTime = ModularServerRack.UI.MsrUiRuntime.UnscaledTime + 6f;
            ResearchRevision++;
            RefreshAllElectronicsPrinters();
        }

        public static string GetPhaseLabel(MsrResearchPhase phase)
        {
            switch (phase)
            {
                case MsrResearchPhase.Downloading: return "1. DOWNLOADING";
                case MsrResearchPhase.Computing:   return "2. COMPUTING";
                case MsrResearchPhase.Uploading:   return "3. UPLOADING";
                case MsrResearchPhase.Verifying:   return "4. VERIFYING";
                case MsrResearchPhase.Unlocked:    return "UNLOCKED";
                default:                           return "IDLE";
            }
        }

        // =====================================================================
        // LIVE 4-PHASE R&D TICK INTERFACE (Called by MsrResearchWorkerScheduler / MsrHypervisorEngine)
        // =====================================================================
        internal static void BeginTickTelemetry()
        {
            GroupTelemetry.Clear();
            TotalWorldRpPerSec = 0f;
            TotalWorldRdFreeStorageTb = 0f;
            TotalWorldRdStorageIoGBps = 0f;
            TotalWorldRdWanGBps = 0f;
            ContributingGroupCount = 0;
            TotalLabRunningVms = 0;
            TotalLabQueuedVms = 0;
        }

        internal static void AddWorldRdWanGBps(float wanGBps)
        {
            if (wanGBps > 0f)
                TotalWorldRdWanGBps += wanGBps;
        }

        internal static void OnRdScratchVolumeLost(string scopedGroupKey, float lostFraction)
        {
            if (string.IsNullOrEmpty(scopedGroupKey)) return;
            float frac = Mathf.Clamp01(lostFraction);
            float totalBefore = GetTotalAccumulatedRdStorageTb();
            float grpBefore = RdStorageUsedByGroup.TryGetValue(scopedGroupKey, out float gtb) ? gtb : totalBefore;
            float worldFrac = totalBefore > 0.05f ? frac * Mathf.Clamp01(grpBefore / totalBefore) : frac;
            float rollbackScale = Mathf.Clamp(0.10f * Math.Max(0.25f, worldFrac), 0.02f, 0.10f);

            var activeList = FillActiveNodes();
            bool anyChanged = false;
            for (int i = 0; i < activeList.Count; i++)
            {
                MsrResearchNode n = activeList[i];
                if (n == null || n.Unlocked) continue;
                if (n.Phase == MsrResearchPhase.Computing && n.ProgressRp > 0.0)
                {
                    double loss = n.RequiredRp * rollbackScale;
                    n.ProgressRp = Math.Max(0.0, n.ProgressRp - loss);
                    n.AccumulatedStorageTb = Math.Max(0.5f, n.AccumulatedStorageTb * (1f - rollbackScale));
                    n.PhaseStatusNote = "Lab scratch drive failed — rolled back 10% & re-bound to surviving SAN";
                    n.InvalidatePhaseNoteCache();
                    anyChanged = true;
                }
                else if (n.Phase == MsrResearchPhase.Downloading && n.DownloadDoneGb > 0.1f)
                {
                    n.DownloadDoneGb = Math.Max(0f, n.DownloadDoneGb * (1f - rollbackScale));
                    n.PhaseStatusNote = "Lab scratch drive failed — re-downloading damaged scratch chunk";
                    n.InvalidatePhaseNoteCache();
                    anyChanged = true;
                }
            }
            if (anyChanged)
            {
                if (GroupTelemetry.Count > 0)
                {
                    DistributeRdStorageToGroups();
                }
                else
                {
                    // Mid-tick invocation (GroupTelemetry cleared by BeginSimTick): scale existing group allocations in-place!
                    float totalAfter = GetTotalAccumulatedRdStorageTb();
                    float ratio = totalBefore > 0.01f ? Mathf.Clamp01(totalAfter / totalBefore) : 0f;
                    var keys = _distKeysScratch;
                    keys.Clear();
                    foreach (string k in RdStorageUsedByGroup.Keys)
                        keys.Add(k);
                    for (int i = 0; i < keys.Count; i++)
                    {
                        string k = keys[i];
                        RdStorageUsedByGroup[k] = RdStorageUsedByGroup[k] * ratio;
                    }
                }
                ResearchRevision++;
            }
        }

        internal static void RecordGroupContribution(long scopeId, MsrGroupRdTelemetry tel)
        {
            if (string.IsNullOrEmpty(tel.GroupName)) return;
            string key = MsrHypervisorEngine.MakeScopedGroupKey(scopeId, tel.GroupName);
            if (string.IsNullOrEmpty(key)) return;
            tel.ScopeId = scopeId;

            // O(1) incremental world rollup instead of O(G^2) full dictionary re-sum per cluster!
            if (GroupTelemetry.TryGetValue(key, out MsrGroupRdTelemetry prev) && prev.RdEnabled)
            {
                TotalWorldRpPerSec = Math.Max(0f, TotalWorldRpPerSec - prev.RpPerSec);
                TotalWorldRdFreeStorageTb = Math.Max(0f, TotalWorldRdFreeStorageTb - prev.FreeStorageTb);
                TotalWorldRdStorageIoGBps = Math.Max(0f, TotalWorldRdStorageIoGBps - prev.FreeStorageIoGbps);
                TotalLabRunningVms = Math.Max(0, TotalLabRunningVms - prev.RunningVmCount);
                TotalLabQueuedVms = Math.Max(0, TotalLabQueuedVms - prev.QueuedVmCount);
                ContributingGroupCount = Math.Max(0, ContributingGroupCount - 1);
            }

            GroupTelemetry[key] = tel;

            if (tel.RdEnabled)
            {
                TotalWorldRpPerSec += tel.RpPerSec;
                TotalWorldRdFreeStorageTb += tel.FreeStorageTb;
                TotalWorldRdStorageIoGBps += tel.FreeStorageIoGbps;
                TotalLabRunningVms += tel.RunningVmCount;
                TotalLabQueuedVms += tel.QueuedVmCount;
                ContributingGroupCount++;
            }
        }

        private static void AwardCleanCertificationRoi(MsrResearchNode n, out int rebateCr, out int xpPerPath)
        {
            rebateCr = 0;
            xpPerPath = 0;
            if (n == null || n.CleanScaleScore < 0.75f) return;

            if (n.PaidGrantCredits > 0)
            {
                rebateCr = Math.Max(25, Mathf.RoundToInt(n.PaidGrantCredits * 0.20f));
                MsrHypervisorContext.AccountCredits += rebateCr;
            }

            xpPerPath = n.TargetTier == 2 ? 20 : (n.TargetTier == 3 ? 55 : 130);
            if (n.IsSoftwareNode) xpPerPath = Math.Max(10, xpPerPath / 2);

            switch (n.Branch)
            {
                case MsrResearchBranch.Silicon:
                    AddPathStandingXp(MsrHostingPathKind.CloudVms, xpPerPath);
                    AddPathStandingXp(MsrHostingPathKind.ScientificSims, xpPerPath);
                    AddPathStandingXp(MsrHostingPathKind.AiTrainingHosting, xpPerPath);
                    break;
                case MsrResearchBranch.Chassis:
                    AddPathStandingXp(MsrHostingPathKind.CloudVms, xpPerPath);
                    AddPathStandingXp(MsrHostingPathKind.CadRendering, xpPerPath);
                    break;
                case MsrResearchBranch.SanAndFabric:
                    if (n.Id == MsrResearchNodeId.StorageT2 || n.Id == MsrResearchNodeId.StorageT3 || n.Id == MsrResearchNodeId.StorageT4)
                    {
                        AddPathStandingXp(MsrHostingPathKind.ColdStorage, xpPerPath);
                        AddPathStandingXp(MsrHostingPathKind.BlackBoxDefense, xpPerPath);
                    }
                    else
                    {
                        AddPathStandingXp(MsrHostingPathKind.FinancialTrading, xpPerPath);
                        AddPathStandingXp(MsrHostingPathKind.MediaEntertainment, xpPerPath);
                    }
                    break;
                case MsrResearchBranch.Firmware:
                    AddPathStandingXp(MsrHostingPathKind.CloudVms, xpPerPath);
                    AddPathStandingXp(MsrHostingPathKind.FinancialTrading, xpPerPath);
                    break;
            }
        }

        private static void AddPathStandingXp(MsrHostingPathKind path, int addXp)
        {
            int idx = (int)path;
            if (idx < 0 || idx >= MsrHypervisorContext.Reputations.Length || addXp <= 0) return;
            MsrPathReputation rep = MsrHypervisorContext.Reputations[idx];
            rep.Xp = Math.Min(1000, rep.Xp + addXp);
        }

        /// <summary>
        /// Advances background Orbital Verification (Phase 4) AND up to 2 concurrent active Lab projects
        /// (1 Hardware Track 1-3 + 1 Firmware Track 4 when Low-Jitter Kernel is unlocked).
        /// </summary>
        internal static void AdvanceActiveResearch(float dt)
        {
            float speedMult = MsrDifficultyProfile.EffectiveResearchSpeedMult;

            // 1. Background Phase 4 (Orbital Lab Verification) runs independently for ANY verifying nodes!
            bool anyUnlockedNow = false;
            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                if (n.Unlocked || n.Phase != MsrResearchPhase.Verifying) continue;

                float effVerifySec = n.EffectiveVerifySeconds;
                n.VerificationDoneSec = Math.Min(effVerifySec, n.VerificationDoneSec + dt * speedMult);
                n.PhaseStatusNote = $"Orbital Lab peer-reviewing ({n.VerifyFraction * 100f:F0}%)";
                if (n.VerificationDoneSec >= effVerifySec - 0.01f)
                {
                    n.VerificationDoneSec = effVerifySec;
                    n.Phase = MsrResearchPhase.Unlocked;
                    n.Unlocked = true;
                    n.AccumulatedStorageTb = 0f;
                    n.IsStorageStalled = false;
                    n.LiveRpPerSec = 0f;
                    n.QueuedVms.Clear();

                    AwardCleanCertificationRoi(n, out int rebateCr, out int bonusXp);
                    string roiSuffix = rebateCr > 0
                        ? $" (Clean Lab Rebate: +{rebateCr:N0} Cr & +{bonusXp} Standing XP!)"
                        : (bonusXp > 0 ? $" (Clean Lab: +{bonusXp} Standing XP!)" : string.Empty);

                    n.PhaseStatusNote = (n.IsSoftwareNode
                        ? "Certified & active across all MSR-VE clusters"
                        : "Certified & unlocked in Electronics Printer") + roiSuffix;

                    if (ActiveHwNodeId == n.Id) ActiveHwNodeId = MsrResearchNodeId.None;
                    if (ActiveSwNodeId == n.Id) ActiveSwNodeId = MsrResearchNodeId.None;

                    LastUnlockBanner = (n.IsSoftwareNode
                        ? $"LAB VERIFIED: {n.Title} activated across all MSR-VE clusters!"
                        : $"LAB VERIFIED: {n.Title} unlocked in all Electronics Printers!") + roiSuffix;
                    LastUnlockBannerExpireTime = ModularServerRack.UI.MsrUiRuntime.UnscaledTime + 12f;
                    anyUnlockedNow = true;
                    Debug.Log($"[ModularServerRack] Research verified & unlocked: {n.Title}{roiSuffix}");
                }
            }
            if (anyUnlockedNow)
            {
                ResearchRevision++;
                RefreshAllElectronicsPrinters();
            }

            // 2. Allocate currently stored R&D SAN telemetry across R&D Lab clusters
            DistributeRdStorageToGroups();

            // 3. Advance up to 2 concurrent Active Research nodes
            var activeList = FillActiveNodes();
            for (int ai = 0; ai < activeList.Count; ai++)
            {
                AdvanceSingleActiveNode(activeList[ai], dt, speedMult);
            }

            DistributeRdStorageToGroups();
        }

        private static void AdvanceSingleActiveNode(MsrResearchNode active, float dt, float speedMult)
        {
            if (active == null || active.Unlocked) return;

            if (active.Phase == MsrResearchPhase.Idle)
                active.Phase = MsrResearchPhase.Downloading;

            float totalOtherRdTb = Math.Max(0f, GetTotalAccumulatedRdStorageTb() - active.AccumulatedStorageTb);
            float availTbForActive = Math.Max(0f, TotalWorldRdFreeStorageTb - totalOtherRdTb);
            float effStorageTb = active.EffectiveStorageTb;

            if (active.Phase == MsrResearchPhase.Downloading)
            {
                active.IsStorageStalled = false;
                if (ContributingGroupCount <= 0)
                {
                    active.LastTransferRateGBps = 0f;
                    active.TransferBottleneck = "No R&D Lab cluster online";
                    active.PhaseStatusNote = "Paused — designate & power an R&D Lab cluster";
                    return;
                }
                if (TotalWorldRdWanGBps <= 0.001f)
                {
                    active.LastTransferRateGBps = 0f;
                    active.TransferBottleneck = "Yielding WAN to Production Contracts";
                    active.PhaseStatusNote = "Yielding WAN to Production Contracts (or no WAN Uplink)";
                    return;
                }
                if (TotalWorldRdStorageIoGBps <= 0.001f || availTbForActive < 0.5f)
                {
                    active.LastTransferRateGBps = 0f;
                    active.IsStorageStalled = true;
                    active.TransferBottleneck = "Need free SAN Storage in R&D Lab";
                    active.PhaseStatusNote = "Paused — add Storage Server to an R&D Lab cluster";
                    return;
                }

                float rate = Math.Min(TotalWorldRdWanGBps, TotalWorldRdStorageIoGBps) * speedMult;
                active.LastTransferRateGBps = rate;
                active.TransferBottleneck = TotalWorldRdWanGBps <= TotalWorldRdStorageIoGBps
                    ? $"Lab WAN ({rate:F2} GB/s)"
                    : $"Lab SAN Write ({rate:F2} GB/s)";
                active.DownloadDoneGb = Math.Min(active.DownloadDatasetGb, active.DownloadDoneGb + rate * dt);

                float seedTb = Math.Min(availTbForActive, effStorageTb * 0.05f * active.DownloadFraction);
                if (seedTb > active.AccumulatedStorageTb) active.AccumulatedStorageTb = seedTb;

                active.PhaseStatusNote = $"Downloading schematics {active.DownloadFraction * 100f:F0}% via {active.TransferBottleneck}";
                if (active.DownloadDoneGb >= active.DownloadDatasetGb - 0.001f)
                {
                    active.DownloadDoneGb = active.DownloadDatasetGb;
                    active.Phase = MsrResearchPhase.Computing;
                    active.LastTransferRateGBps = 0f;
                    active.PhaseStatusNote = "Computing & writing simulation telemetry to Lab SAN";
                    ResearchRevision++;
                }
            }
            else if (active.Phase == MsrResearchPhase.Computing)
            {
                float targetTbAtNow = effStorageTb * Mathf.Max(0.05f, active.ComputeFraction);
                if (availTbForActive + 0.05f < targetTbAtNow && active.AccumulatedStorageTb >= availTbForActive - 0.05f)
                {
                    active.IsStorageStalled = true;
                    active.PhaseStatusNote = $"SAN FULL (R&D): ({MsrHardwareSpecs.FormatStorageTb(active.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(effStorageTb)}) — add Storage to an R&D Lab!";
                    return;
                }

                active.IsStorageStalled = false;
                float nodeRp = active.LiveRpPerSec > 0.001f ? active.LiveRpPerSec : 0f;
                if (nodeRp <= 0.001f)
                {
                    active.PhaseStatusNote = ContributingGroupCount <= 0
                        ? "Waiting for an online R&D Lab cluster"
                        : (!string.IsNullOrEmpty(active.ScaleOutAdvice) ? active.ScaleOutAdvice : "Waiting for Compute hosts in R&D Lab");
                    return;
                }

                double gain = (double)nodeRp * dt * speedMult;
                double nextRp = Math.Min(active.RequiredRp, active.ProgressRp + gain);
                float nextFraction = (float)Math.Min(1.0, nextRp / Math.Max(1.0, active.RequiredRp));
                float neededTb = effStorageTb * Mathf.Max(0.05f, nextFraction);

                if (neededTb > availTbForActive + 0.05f)
                {
                    float maxFrac = Mathf.Clamp01(availTbForActive / Math.Max(0.1f, effStorageTb));
                    active.ProgressRp = Math.Max(active.ProgressRp, active.RequiredRp * maxFrac);
                    active.AccumulatedStorageTb = Math.Max(active.AccumulatedStorageTb, availTbForActive);
                    active.IsStorageStalled = true;
                    active.PhaseStatusNote = $"SAN FULL (R&D): ({MsrHardwareSpecs.FormatStorageTb(active.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(effStorageTb)}) — add Storage to R&D Lab!";
                    return;
                }

                active.ProgressRp = nextRp;
                active.AccumulatedStorageTb = Math.Max(active.AccumulatedStorageTb, neededTb);

                int stageNow = active.ComputeStageIndex;
                int pctTenths = Mathf.RoundToInt(active.ComputeFraction * 1000f);
                int accTenths = Mathf.RoundToInt(active.AccumulatedStorageTb * 10f);
                int effTenths = Mathf.RoundToInt(effStorageTb * 10f);
                if (active._cachedPhaseStage != stageNow ||
                    active._cachedPhasePctTenths != pctTenths ||
                    active._cachedPhaseAccTenths != accTenths ||
                    active._cachedPhaseEffTenths != effTenths ||
                    string.IsNullOrEmpty(active.PhaseStatusNote))
                {
                    active.PhaseStatusNote = $"Stage {(stageNow == 0 ? "A Model" : stageNow == 1 ? "B Sweep" : "C Validate")} {active.ComputeFraction * 100f:F1}% · {MsrHardwareSpecs.FormatStorageTb(active.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(effStorageTb)}";
                    active._cachedPhaseStage = stageNow;
                    active._cachedPhasePctTenths = pctTenths;
                    active._cachedPhaseAccTenths = accTenths;
                    active._cachedPhaseEffTenths = effTenths;
                }

                if (active.ProgressRp >= active.RequiredRp - 0.01)
                {
                    active.ProgressRp = active.RequiredRp;
                    active.AccumulatedStorageTb = effStorageTb;
                    active.Phase = MsrResearchPhase.Uploading;
                    active.UploadDoneGb = 0f;
                    active.IsStorageStalled = false;
                    active.LiveRpPerSec = 0f;
                    active.QueuedVms.Clear();
                    active.InvalidatePhaseNoteCache();
                    active.PhaseStatusNote = "Compute complete — uploading telemetry to Orbital Lab";
                    ResearchRevision++;
                }
            }
            else if (active.Phase == MsrResearchPhase.Uploading)
            {
                active.IsStorageStalled = false;
                if (TotalWorldRdWanGBps <= 0.001f)
                {
                    active.LastTransferRateGBps = 0f;
                    active.TransferBottleneck = "Yielding WAN to Production Contracts";
                    active.PhaseStatusNote = "Yielding WAN to Production Contracts (all compute & SAN intact)";
                    return;
                }
                if (TotalWorldRdStorageIoGBps <= 0.001f)
                {
                    active.LastTransferRateGBps = 0f;
                    active.TransferBottleneck = "R&D Lab SAN Offline";
                    active.PhaseStatusNote = "Paused — bring R&D Lab Storage Server online";
                    return;
                }

                float rate = Math.Min(TotalWorldRdWanGBps, TotalWorldRdStorageIoGBps) * speedMult;
                active.LastTransferRateGBps = rate;
                active.TransferBottleneck = TotalWorldRdWanGBps <= TotalWorldRdStorageIoGBps
                    ? $"Lab WAN ({rate:F2} GB/s)"
                    : $"Lab SAN Read ({rate:F2} GB/s)";
                active.UploadDoneGb = Math.Min(active.UploadTelemetryGb, active.UploadDoneGb + rate * dt);
                active.PhaseStatusNote = $"Uploading to Lab {active.UploadFraction * 100f:F0}% via {active.TransferBottleneck}";

                if (active.UploadDoneGb >= active.UploadTelemetryGb - 0.001f)
                {
                    active.UploadDoneGb = active.UploadTelemetryGb;
                    active.AccumulatedStorageTb = 0f;
                    active.LastTransferRateGBps = 0f;
                    active.Phase = MsrResearchPhase.Verifying;
                    active.VerificationDoneSec = 0f;
                    active.PhaseStatusNote = "Uploaded! Orbital Lab verifying (Lab servers freed)";
                    if (ActiveHwNodeId == active.Id) ActiveHwNodeId = MsrResearchNodeId.None;
                    if (ActiveSwNodeId == active.Id) ActiveSwNodeId = MsrResearchNodeId.None;
                    ResearchRevision++;
                }
            }
        }

        private static void DistributeRdStorageToGroups()
        {
            RdStorageUsedByGroup.Clear();
            float totalRdTb = GetTotalAccumulatedRdStorageTb();
            if (totalRdTb <= 0.01f) return;

            var keys = _distKeysScratch;
            keys.Clear();
            foreach (string k in GroupTelemetry.Keys)
                keys.Add(k);
            float assignedTotal = 0f;
            float enabledPhysicalSum = 0f;
            int enabledCount = 0;

            for (int i = 0; i < keys.Count; i++)
            {
                string g = keys[i];
                MsrGroupRdTelemetry tel = GroupTelemetry[g];
                if (!tel.RdEnabled) continue;
                enabledCount++;
                enabledPhysicalSum += Math.Max(0f, tel.PhysicalStorageTb);

                if (TotalWorldRdFreeStorageTb > 0.01f && tel.FreeStorageTb > 0.01f)
                {
                    float share = totalRdTb * (tel.FreeStorageTb / TotalWorldRdFreeStorageTb);
                    float assigned = Math.Min(tel.FreeStorageTb, share);
                    RdStorageUsedByGroup[g] = assigned;
                    tel.ReservedRdStorageTb = assigned;
                    GroupTelemetry[g] = tel;
                    assignedTotal += assigned;
                }
            }

            float remaining = totalRdTb - assignedTotal;
            if (remaining > 0.01f && enabledCount > 0)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    string g = keys[i];
                    MsrGroupRdTelemetry tel = GroupTelemetry[g];
                    if (!tel.RdEnabled) continue;

                    float frac = enabledPhysicalSum > 0.01f
                        ? (Math.Max(0f, tel.PhysicalStorageTb) / enabledPhysicalSum)
                        : (1f / enabledCount);
                    float extra = remaining * frac;
                    float cur = RdStorageUsedByGroup.TryGetValue(g, out float c) ? c : 0f;
                    float next = cur + extra;
                    RdStorageUsedByGroup[g] = next;
                    tel.ReservedRdStorageTb = next;
                    GroupTelemetry[g] = tel;
                }
            }
        }

        public static void RefreshAllElectronicsPrinters()
        {
            try
            {
                ElectronicsPrinter[] printers = UnityEngine.Object.FindObjectsOfType<ElectronicsPrinter>();
                if (printers == null) return;
                for (int i = 0; i < printers.Length; i++)
                {
                    if (printers[i] == null || printers[i].IsBeingDestroyed) continue;
                    printers[i].NeedsValidate = true;
                    printers[i].RefreshDynamicThings();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] RefreshAllElectronicsPrinters warning: {ex.Message}");
            }
        }

        // =====================================================================
        // SERIALIZATION (V7 + Clean V6 -> V7 10-Node Migration) & MULTIPLAYER TELEMETRY
        // =====================================================================
        internal static void AppendSerializedLines(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine($"RACT|{(int)ActiveHwNodeId}|{(int)ActiveSwNodeId}|{LabWanCapPct}");
            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                sb.AppendLine(string.Format(inv, "RNOD|{0}|{1:R}|{2}|{3}|{4:R}|{5:R}|{6:R}|{7:R}|{8}|{9}|{10:R}|{11:R}",
                    (int)n.Id, n.ProgressRp, n.Unlocked ? 1 : 0, (int)n.Phase,
                    n.DownloadDoneGb, n.AccumulatedStorageTb, n.UploadDoneGb, n.VerificationDoneSec,
                    (int)n.FundingTier, n.PaidGrantCredits, n.CleanScaleWeightedSum, n.CleanScaleSampleSec));
            }
        }

        internal static void AppendNetworkTelemetryLines(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine(string.Format(inv, "RWLD|{0:R}|{1:R}|{2:R}|{3:R}|{4}|{5}|{6}",
                TotalWorldRpPerSec, TotalWorldRdFreeStorageTb, TotalWorldRdStorageIoGBps,
                TotalWorldRdWanGBps, ContributingGroupCount, TotalLabRunningVms, TotalLabQueuedVms));

            for (int i = 0; i < Nodes.Length; i++)
            {
                MsrResearchNode n = Nodes[i];
                if (!n.Unlocked && (n.Phase != MsrResearchPhase.Idle || IsNodeActive(n.Id)))
                {
                    sb.AppendLine(string.Format(inv,
                        "RNTEL|{0}|{1:R}|{2}|{3}|{4}|{5:R}|{6}|{7}|{8}|{9:R}|{10}|{11}|{12}|{13:R}",
                        (int)n.Id,
                        n.LastTransferRateGBps,
                        MsrHypervisorEngine.Esc(n.TransferBottleneck),
                        n.IsStorageStalled ? 1 : 0,
                        MsrHypervisorEngine.Esc(n.PhaseStatusNote),
                        n.LiveRpPerSec,
                        n.CoreFleetTotal,
                        n.CoreFleetRunning,
                        n.SweepWorkerCount,
                        n.AvgLabHostDelayMs,
                        n.ClockCappedVmCount,
                        n.ContendedVmCount,
                        MsrHypervisorEngine.Esc(n.ScaleOutAdvice),
                        n.CtrlDbAvgDelayMs));

                    for (int q = 0; q < n.QueuedVms.Count; q++)
                    {
                        MsrResearchQueuedVm qv = n.QueuedVms[q];
                        sb.AppendLine(string.Format(inv, "RQVM|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                            (int)n.Id,
                            MsrHypervisorEngine.Esc(qv.Name),
                            (int)qv.RoleKind,
                            qv.CpuCores,
                            qv.RamGb,
                            qv.GpuCores,
                            qv.GpuVramGb,
                            MsrHypervisorEngine.Esc(qv.MissingReason)));
                    }
                }
            }

            foreach (var kv in GroupTelemetry)
            {
                MsrGroupRdTelemetry t = kv.Value;
                sb.AppendLine(string.Format(inv, "RGTEL|{0}|{1}|{2}|{3:R}|{4:R}|{5}|{6}|{7}|{8:R}|{9:R}|{10:R}|{11}|{12:R}|{13}|{14}|{15}|{16}|{17:R}",
                    MsrHypervisorEngine.Esc(kv.Key),
                    MsrHypervisorEngine.Esc(t.GroupName),
                    t.RdEnabled ? 1 : 0,
                    t.RpPerSec,
                    t.Efficiency,
                    t.FreeCpuCores,
                    t.FreeRamGb,
                    t.FreeGpuCores,
                    t.FreeStorageTb,
                    t.FreeStorageIoGbps,
                    t.ReservedRdStorageTb,
                    MsrHypervisorEngine.Esc(t.StatusNote),
                    t.FreeGpuMhz,
                    t.ScopeId,
                    MsrHypervisorEngine.Esc(t.SiteName),
                    t.RunningVmCount,
                    t.QueuedVmCount,
                    t.AvgDelayMs));
            }
        }

        internal static void ClearTransientTelemetryForSync()
        {
            for (int i = 0; i < Nodes.Length; i++)
                Nodes[i].QueuedVms.Clear();
            GroupTelemetry.Clear();
            RdStorageUsedByGroup.Clear();
        }

        internal static void ImportNetworkTelemetryLine(string[] p)
        {
            if (p == null || p.Length < 2) return;
            var inv = CultureInfo.InvariantCulture;
            switch (p[0])
            {
                case "RWLD":
                    if (p.Length >= 6)
                    {
                        if (float.TryParse(p[1], NumberStyles.Float, inv, out float rp)) TotalWorldRpPerSec = rp;
                        if (float.TryParse(p[2], NumberStyles.Float, inv, out float stb)) TotalWorldRdFreeStorageTb = stb;
                        if (float.TryParse(p[3], NumberStyles.Float, inv, out float sio)) TotalWorldRdStorageIoGBps = sio;
                        if (float.TryParse(p[4], NumberStyles.Float, inv, out float wan)) TotalWorldRdWanGBps = wan;
                        if (int.TryParse(p[5], NumberStyles.Integer, inv, out int cnt)) ContributingGroupCount = cnt;
                        if (p.Length >= 8)
                        {
                            if (int.TryParse(p[6], NumberStyles.Integer, inv, out int rv)) TotalLabRunningVms = rv;
                            if (int.TryParse(p[7], NumberStyles.Integer, inv, out int qv)) TotalLabQueuedVms = qv;
                        }
                    }
                    break;

                case "RNTEL":
                    if (p.Length >= 6 && int.TryParse(p[1], NumberStyles.Integer, inv, out int nid) && nid >= 0 && nid < Nodes.Length)
                    {
                        MsrResearchNode n = Nodes[nid];
                        if (float.TryParse(p[2], NumberStyles.Float, inv, out float rate)) n.LastTransferRateGBps = rate;
                        n.TransferBottleneck = MsrHypervisorEngine.Unesc(p[3]);
                        if (int.TryParse(p[4], NumberStyles.Integer, inv, out int stalled)) n.IsStorageStalled = stalled != 0;
                        n.PhaseStatusNote = MsrHypervisorEngine.Unesc(p[5]);
                        if (p.Length >= 14)
                        {
                            float.TryParse(p[6], NumberStyles.Float, inv, out n.LiveRpPerSec);
                            int.TryParse(p[7], NumberStyles.Integer, inv, out n.CoreFleetTotal);
                            int.TryParse(p[8], NumberStyles.Integer, inv, out n.CoreFleetRunning);
                            int.TryParse(p[9], NumberStyles.Integer, inv, out n.SweepWorkerCount);
                            float.TryParse(p[10], NumberStyles.Float, inv, out n.AvgLabHostDelayMs);
                            int.TryParse(p[11], NumberStyles.Integer, inv, out n.ClockCappedVmCount);
                            int.TryParse(p[12], NumberStyles.Integer, inv, out n.ContendedVmCount);
                            n.ScaleOutAdvice = MsrHypervisorEngine.Unesc(p[13]);
                            if (p.Length >= 15)
                                float.TryParse(p[14], NumberStyles.Float, inv, out n.CtrlDbAvgDelayMs);
                        }
                    }
                    break;

                case "RQVM":
                    if (p.Length >= 9 && int.TryParse(p[1], NumberStyles.Integer, inv, out int qnid) && qnid >= 0 && qnid < Nodes.Length)
                    {
                        int.TryParse(p[3], NumberStyles.Integer, inv, out int rk);
                        int.TryParse(p[4], NumberStyles.Integer, inv, out int cpu);
                        int.TryParse(p[5], NumberStyles.Integer, inv, out int ram);
                        int.TryParse(p[6], NumberStyles.Integer, inv, out int gpu);
                        int.TryParse(p[7], NumberStyles.Integer, inv, out int vram);
                        Nodes[qnid].QueuedVms.Add(new MsrResearchQueuedVm
                        {
                            Name = MsrHypervisorEngine.Unesc(p[2]),
                            RoleKind = (MsrResearchRoleKind)Mathf.Clamp(rk, 0, 9),
                            CpuCores = cpu,
                            RamGb = ram,
                            GpuCores = gpu,
                            GpuVramGb = vram,
                            MissingReason = MsrHypervisorEngine.Unesc(p[8])
                        });
                    }
                    break;

                case "RGTEL":
                    if (p.Length >= 13)
                    {
                        string key = MsrHypervisorEngine.Unesc(p[1]);
                        if (string.IsNullOrEmpty(key)) break;
                        float.TryParse(p[4], NumberStyles.Float, inv, out float rp);
                        float.TryParse(p[5], NumberStyles.Float, inv, out float eff);
                        int.TryParse(p[6], NumberStyles.Integer, inv, out int fCpu);
                        int.TryParse(p[7], NumberStyles.Integer, inv, out int fRam);
                        float.TryParse(p[8], NumberStyles.Float, inv, out float fGpuRaw);
                        int fGpuCores = Math.Max(0, Mathf.RoundToInt(fGpuRaw));
                        float fGpuMhz = p.Length >= 14 && float.TryParse(p[13], NumberStyles.Float, inv, out float gm) ? gm : 0f;
                        float.TryParse(p[9], NumberStyles.Float, inv, out float fTb);
                        float.TryParse(p[10], NumberStyles.Float, inv, out float fIo);
                        float.TryParse(p[11], NumberStyles.Float, inv, out float rTb);
                        int.TryParse(p[3], NumberStyles.Integer, inv, out int rdEn);

                        long scopeId = 0L;
                        string siteName = string.Empty;
                        int runVm = 0, qVm = 0;
                        float avgDelay = 0f;
                        if (p.Length >= 19)
                        {
                            long.TryParse(p[14], NumberStyles.Integer, inv, out scopeId);
                            siteName = MsrHypervisorEngine.Unesc(p[15]);
                            int.TryParse(p[16], NumberStyles.Integer, inv, out runVm);
                            int.TryParse(p[17], NumberStyles.Integer, inv, out qVm);
                            float.TryParse(p[18], NumberStyles.Float, inv, out avgDelay);
                        }

                        GroupTelemetry[key] = new MsrGroupRdTelemetry
                        {
                            ScopeId = scopeId,
                            SiteName = siteName,
                            GroupName = MsrHypervisorEngine.Unesc(p[2]),
                            RdEnabled = rdEn != 0,
                            RpPerSec = rp,
                            Efficiency = eff,
                            FreeCpuCores = fCpu,
                            FreeRamGb = fRam,
                            FreeGpuCores = fGpuCores,
                            FreeGpuMhz = fGpuMhz,
                            FreeStorageTb = fTb,
                            FreeStorageIoGbps = fIo,
                            ReservedRdStorageTb = rTb,
                            RunningVmCount = runVm,
                            QueuedVmCount = qVm,
                            AvgDelayMs = avgDelay,
                            StatusNote = MsrHypervisorEngine.Unesc(p[12])
                        };
                        if (rTb > 0.001f)
                            RdStorageUsedByGroup[key] = rTb;
                    }
                    break;
            }
        }

        private static MsrResearchNodeId MapLegacyActiveId(int legacyId)
        {
            switch (legacyId)
            {
                case 0: return MsrResearchNodeId.SiliconCpuT2;
                case 1: return MsrResearchNodeId.SiliconT3;
                case 2: return MsrResearchNodeId.SiliconT4;
                case 3: return MsrResearchNodeId.StorageT2;
                case 4: return MsrResearchNodeId.StorageT3;
                case 5: return MsrResearchNodeId.StorageT4;
                case 6: return MsrResearchNodeId.NetworkT2;
                case 7: return MsrResearchNodeId.NetworkT3;
                case 8: return MsrResearchNodeId.NetworkT4;
                case 9: return MsrResearchNodeId.AutoDrs;
                default: return MsrResearchNodeId.None;
            }
        }

        private static void UnlockLegacyTarget(MsrResearchNodeId id)
        {
            MsrResearchNode n = GetNode(id);
            if (n == null) return;
            n.Unlocked = true;
            n.Phase = MsrResearchPhase.Unlocked;
            n.ProgressRp = n.RequiredRp;
            n.DownloadDoneGb = n.DownloadDatasetGb;
            n.UploadDoneGb = n.UploadTelemetryGb;
            n.VerificationDoneSec = n.EffectiveVerifySeconds;
            n.AccumulatedStorageTb = 0f;
        }

        private static void ApplyV7NodeValues(
            MsrResearchNode n, double progRp, bool unlocked, int phaseInt, float dlDone, float accTb, float ulDone, float verifyDone,
            int fundingInt, int paidGrant, float cleanSum, float cleanSec)
        {
            if (n == null) return;
            n.Unlocked = unlocked;
            n.Phase = (MsrResearchPhase)Mathf.Clamp(phaseInt, 0, 5);
            n.ProgressRp = Math.Max(0.0, Math.Min(n.RequiredRp, progRp));
            n.DownloadDoneGb = Mathf.Clamp(dlDone, 0f, n.DownloadDatasetGb);
            n.AccumulatedStorageTb = Mathf.Clamp(accTb, 0f, n.EffectiveStorageTb);
            n.UploadDoneGb = Mathf.Clamp(ulDone, 0f, n.UploadTelemetryGb);
            n.FundingTier = (MsrResearchFundingTier)Mathf.Clamp(fundingInt, 0, 2);
            n.PaidGrantCredits = Math.Max(0, paidGrant);
            n.CleanScaleWeightedSum = Math.Max(0f, cleanSum);
            n.CleanScaleSampleSec = Math.Max(0f, cleanSec);
            n.VerificationDoneSec = Mathf.Clamp(verifyDone, 0f, n.EffectiveVerifySeconds);

            if (n.Unlocked)
            {
                n.Phase = MsrResearchPhase.Unlocked;
                n.ProgressRp = n.RequiredRp;
                n.AccumulatedStorageTb = 0f;
            }
        }

        internal static void ImportSerializedLine(string[] p, bool isPreV7Save = false)
        {
            if (p == null || p.Length < 2) return;
            var inv = CultureInfo.InvariantCulture;
            switch (p[0])
            {
                case "RACT":
                    if (isPreV7Save || p.Length <= 2)
                    {
                        if (int.TryParse(p[1], NumberStyles.Integer, inv, out int aid) && aid >= 0)
                        {
                            MsrResearchNodeId mapped = MapLegacyActiveId(aid);
                            if (mapped == MsrResearchNodeId.AutoDrs)
                                ActiveSwNodeId = mapped;
                            else if (mapped != MsrResearchNodeId.None)
                                ActiveHwNodeId = mapped;
                        }
                    }
                    else
                    {
                        if (int.TryParse(p[1], NumberStyles.Integer, inv, out int hw) && hw >= -1 && hw < Nodes.Length)
                            ActiveHwNodeId = (MsrResearchNodeId)hw;
                        if (int.TryParse(p[2], NumberStyles.Integer, inv, out int sw) && sw >= -1 && sw < Nodes.Length)
                            ActiveSwNodeId = (MsrResearchNodeId)sw;
                        if (p.Length >= 4 && int.TryParse(p[3], NumberStyles.Integer, inv, out int wanCap))
                            LabWanCapPct = ((Mathf.Clamp(wanCap, MinLabWanCapPct, MaxLabWanCapPct) + 2) / 5) * 5;
                    }
                    break;

                case "RNOD":
                    if (p.Length >= 4 && int.TryParse(p[1], NumberStyles.Integer, inv, out int nid))
                    {
                        double.TryParse(p[2], NumberStyles.Float, inv, out double prog);
                        int.TryParse(p[3], NumberStyles.Integer, inv, out int unl);
                        bool unlocked = unl != 0;

                        int ph = unlocked ? 5 : (prog > 0.5 ? 2 : 0);
                        float dl = 0f, accTb = 0f, ul = 0f, vf = 0f;
                        int fundInt = 0, paidGrant = 0;
                        float cleanSum = 0f, cleanSec = 0f;

                        if (p.Length >= 9)
                        {
                            int.TryParse(p[4], NumberStyles.Integer, inv, out ph);
                            float.TryParse(p[5], NumberStyles.Float, inv, out dl);
                            float.TryParse(p[6], NumberStyles.Float, inv, out accTb);
                            float.TryParse(p[7], NumberStyles.Float, inv, out ul);
                            float.TryParse(p[8], NumberStyles.Float, inv, out vf);
                        }
                        if (p.Length >= 13)
                        {
                            int.TryParse(p[9], NumberStyles.Integer, inv, out fundInt);
                            int.TryParse(p[10], NumberStyles.Integer, inv, out paidGrant);
                            float.TryParse(p[11], NumberStyles.Float, inv, out cleanSum);
                            float.TryParse(p[12], NumberStyles.Float, inv, out cleanSec);
                        }

                        if (!isPreV7Save && nid >= 0 && nid < Nodes.Length)
                        {
                            MsrResearchNode n = Nodes[nid];
                            if (p.Length < 9)
                            {
                                ph = unlocked ? 5 : (prog > 0.5 ? 2 : 0);
                                dl = ph >= 2 ? n.DownloadDatasetGb : 0f;
                                accTb = ph == 2 ? n.RequiredStorageTb * (float)Math.Min(1.0, prog / Math.Max(1.0, n.RequiredRp)) : 0f;
                            }
                            ApplyV7NodeValues(n, prog, unlocked, ph, dl, accTb, ul, vf, fundInt, paidGrant, cleanSum, cleanSec);
                        }
                        else if (isPreV7Save)
                        {
                            // Legacy 10-node V1..V6 -> V7 17-node mapping
                            double legacyReqRp = (nid == 0) ? 14_000_000.0
                                               : (nid == 1) ? 140_000_000.0
                                               : (nid == 2) ? 1_600_000_000.0
                                               : (nid == 3) ? 7_000_000.0
                                               : (nid == 4) ? 70_000_000.0
                                               : (nid == 5) ? 800_000_000.0
                                               : (nid == 6) ? 7_000_000.0
                                               : (nid == 7) ? 70_000_000.0
                                               : (nid == 8) ? 800_000_000.0
                                               : 180_000.0;
                            float frac = unlocked ? 1f : (float)Math.Max(0.0, Math.Min(1.0, prog / legacyReqRp));

                            if (nid == 0) // ComputeT2 -> SiliconCpuT2 (+ SiliconGpuT2, BladesT2, BladeGpuT2 if unlocked)
                            {
                                if (unlocked)
                                {
                                    UnlockLegacyTarget(MsrResearchNodeId.SiliconCpuT2);
                                    UnlockLegacyTarget(MsrResearchNodeId.SiliconGpuT2);
                                    UnlockLegacyTarget(MsrResearchNodeId.BladesT2);
                                    UnlockLegacyTarget(MsrResearchNodeId.BladeGpuT2);
                                }
                                else
                                {
                                    MsrResearchNode n = GetNode(MsrResearchNodeId.SiliconCpuT2);
                                    ApplyV7NodeValues(n, n.RequiredRp * frac, false, ph,
                                        Mathf.Clamp(dl, 0f, n.DownloadDatasetGb),
                                        Mathf.Clamp(accTb, 0f, n.RequiredStorageTb),
                                        Mathf.Clamp(ul, 0f, n.UploadTelemetryGb),
                                        Mathf.Clamp(vf, 0f, n.VerificationSeconds), 0, 0, 0f, 0f);
                                }
                            }
                            else if (nid == 1) // ComputeT3 -> SiliconT3 + BladeHeavyT3
                            {
                                if (unlocked)
                                {
                                    UnlockLegacyTarget(MsrResearchNodeId.SiliconT3);
                                    UnlockLegacyTarget(MsrResearchNodeId.BladeHeavyT3);
                                }
                                else
                                {
                                    MsrResearchNode n = GetNode(MsrResearchNodeId.SiliconT3);
                                    ApplyV7NodeValues(n, n.RequiredRp * frac, false, ph,
                                        Mathf.Clamp(dl, 0f, n.DownloadDatasetGb),
                                        Mathf.Clamp(accTb, 0f, n.RequiredStorageTb),
                                        Mathf.Clamp(ul, 0f, n.UploadTelemetryGb),
                                        Mathf.Clamp(vf, 0f, n.VerificationSeconds), 0, 0, 0f, 0f);
                                }
                            }
                            else if (nid == 2) // ComputeT4 -> SiliconT4
                            {
                                if (unlocked)
                                    UnlockLegacyTarget(MsrResearchNodeId.SiliconT4);
                                else
                                {
                                    MsrResearchNode n = GetNode(MsrResearchNodeId.SiliconT4);
                                    ApplyV7NodeValues(n, n.RequiredRp * frac, false, ph,
                                        Mathf.Clamp(dl, 0f, n.DownloadDatasetGb),
                                        Mathf.Clamp(accTb, 0f, n.RequiredStorageTb),
                                        Mathf.Clamp(ul, 0f, n.UploadTelemetryGb),
                                        Mathf.Clamp(vf, 0f, n.VerificationSeconds), 0, 0, 0f, 0f);
                                }
                            }
                            else
                            {
                                MsrResearchNodeId mapped = MapLegacyActiveId(nid);
                                MsrResearchNode n = GetNode(mapped);
                                if (n != null)
                                    ApplyV7NodeValues(n, n.RequiredRp * frac, unlocked, ph, dl, accTb, ul, vf, 0, 0, 0f, 0f);
                            }
                        }
                    }
                    break;

                case "RGRP":
                {
                    string raw = p[1].Replace("%7C", "|").Replace("%25", "%");
                    if (MsrHypervisorEngine.TryParseScopedGroupKey(raw, out long rScope, out string rGrp))
                    {
                        string key = MsrHypervisorEngine.MakeScopedGroupKey(rScope, rGrp);
                        if (!string.IsNullOrEmpty(key))
                            RdEnabledGroups.Add(key);
                    }
                    break;
                }
            }
        }

        public static bool IsPrefabUnlocked(DynamicThing thing)
        {
            if (thing == null) return true;
            if (thing is MsrComponentItem comp)
                return IsComponentUnlocked(comp.Kind, comp.Tier);

            string pName = thing.PrefabName;
            if (string.IsNullOrEmpty(pName)) return true;

            if (pName == MsrPrefabNames.KitBladeChassis4U ||
                pName == MsrPrefabNames.KitBladeWorkbench ||
                pName == MsrPrefabNames.BladeStandard)
            {
                return IsUnlocked(MsrResearchNodeId.BladesT2);
            }

            if (pName == MsrPrefabNames.BladeGpu)
                return IsUnlocked(MsrResearchNodeId.BladeGpuT2);

            if (pName == MsrPrefabNames.BladeHeavy)
                return IsUnlocked(MsrResearchNodeId.BladeHeavyT3);

            return true;
        }

        public static string FormatRp(double rp)
        {
            if (rp >= 1_000_000_000.0) return $"{rp / 1_000_000_000.0:F2}B RP";
            if (rp >= 1_000_000.0) return $"{rp / 1_000_000.0:F2}M RP";
            if (rp >= 1_000.0) return $"{rp / 1_000.0:F1}k RP";
            return $"{rp:F0} RP";
        }
    }

    /// <summary>
    /// Live Electronics Printer recipe gate: hides unresearched T2/T3/T4 server component blueprints
    /// from the Printer's scroll dial, IC10 RecipeHash selection, AND the Search Recipe popup (InputPrefabs)
    /// until unlocked via Server R&amp;D.
    /// </summary>
    [HarmonyPatch(typeof(SimpleFabricatorBase), nameof(SimpleFabricatorBase.GetValidDynamicThings))]
    internal static class ResearchPrinterRecipeGatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(SimpleFabricatorBase __instance, ref List<DynamicThing> list)
        {
            if (!(__instance is ElectronicsPrinter) || list == null || list.Count == 0)
                return;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (!MsrResearchEngine.IsPrefabUnlocked(list[i]))
                    list.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Hides unresearched T2/T3/T4 blueprints completely from the Electronics Printer's Search Recipe popup
    /// (InputPrefabs.ShowInputPanel reads ElectronicsPrinter.DynamicThings directly rather than ValidDynamicThings).
    /// Creative Spawn Menu uses ShowInputPanelAllDynamicThings and is intentionally unaffected.
    /// </summary>
    [HarmonyPatch(typeof(InputPrefabs), nameof(InputPrefabs.GetAllDynamicThings))]
    internal static class ResearchInputPrefabsGatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref List<DynamicThing> list)
        {
            if (!(InputPrefabs.Fabricator is ElectronicsPrinter) || list == null || list.Count == 0)
                return;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                DynamicThing item = list[i];
                if (!MsrResearchEngine.IsPrefabUnlocked(item))
                {
                    if (item != null &&
                        InputPrefabs.PrefabReferences != null &&
                        InputPrefabs.PrefabReferences.TryGetValue(item.PrefabHash, out PrefabReference prefRef) &&
                        prefRef != null)
                    {
                        prefRef.SetVisible(false);
                    }
                    list.RemoveAt(i);
                }
            }
        }
    }
}
