using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    public enum MsrWorkloadMode
    {
        SlaContinuous = 0,
        BatchJob      = 1
    }

    /// <summary>
    /// Contract scale &amp; tenancy tier, orthogonal to Hardware Tier (T1-T4):
    ///   Low (3-8 VMs), Medium (8-16 VMs), High (16-28 VMs) run on shared Server Groups;
    ///   DedicatedGroup exclusively leases an entire Server Group with minimum hardware specs
    ///   and runs an autonomous dynamic VM &amp; SAN orchestrator inside it!
    /// </summary>
    public enum MsrContractSize
    {
        Low            = 0,
        Medium         = 1,
        High           = 2,
        DedicatedGroup = 3
    }

    public enum MsrContractPhase
    {
        Downloading = 0, // Initial WAN -> Group SAN payload ingest
        Running     = 1, // Active VMs hosted on Group Compute/Storage pool
        Migrating   = 2, // Contract-level Live Migration (Source Group -> Dest Group over LAN + SAN)
        Uploading   = 3, // Batch Job result upload (Group SAN -> WAN)
        Completed   = 4,
        Failed      = 5,
        Terminating = 6  // Graceful SLA termination notice: exporting VMs & SAN off-world over WAN + staggered shutdown
    }

    public enum MsrVmStatus
    {
        Downloading  = 0, // Initial or expansion VM image downloading over WAN
        Running      = 1, // Hosted on an online physical 2U Compute Server
        Migrating    = 2, // Live migrating with its parent Contract
        Degraded     = 3, // Host throttling, LAN over-subscribed, or partial resource shortfall
        Offline      = 4, // Missing online Compute / Storage / WAN / Security requirement
        Provisioning = 5, // Cloning from SAN golden template & booting OS onto host
        ShuttingDown = 6  // Gracefully draining sessions/state & shutting down
    }

    /// <summary>
    /// Enterprise VM hardware class derived from each VM's microservice role so lightweight control/identity
    /// nodes stay compact (2-4 vCPU, 0 GPU) while databases pull heavy RAM/SAN and accelerators hold GPU load.
    /// </summary>
    public enum MsrVmClass
    {
        Control     = 0, // CTL: lb, gw, auth, dir, ctrl, sched, disp, ps, fix, kms, hsm, aud, mon, alrt, pub, norm, rep
        App         = 1, // APP: web, portal, api, erp, app, wrk, nav, sync, scada, asr, meteo, tok, eval, val, emb, c2, enc, airg, cryp, rel, vr
        Memory      = 2, // MEM: db, tsdb, cache, ledg, book, setl, clr, bio, shrd, spec, ephem, lake
        Storage     = 3, // STO: idx, cat, meta, vault, arch, mirr, repl, scrub, seq, comp, org, drm, vlt, tex
        EdgeNet     = 4, // NET: ing, cdn, edge, mux, feed, sig, rdr
        Compute     = 5, // HPC: cfd, nbody, assay, therm, mesh, fem, rad, calc, seis, grid, clim, hydro, arb, mtch, exec, risk, dec, tac
        Accelerator = 6  // GPU: vis, hvac, trn, rl, diff, llm, inf, rsn, rnd, rt, bake, fea, cad, sim, den, xcod, fold, mhd, plasma, mag, qnt, gpu
    }

    public enum MsrGpuLoadProfile
    {
        None   = 0,
        Light  = 1, // 15%-35%, bursts to 55%
        Medium = 2, // 45%-70%, waves to 85%
        Heavy  = 3  // 85%-100% sustained
    }

    public enum MsrDiurnalProfile
    {
        DayPeak  = 0, // DAY:   0.55x..1.15x (peaks midday, dips overnight; 0.85x mean)
        OffPeak  = 1, // NIGHT: 0.55x..1.15x (peaks overnight, quiet midday; 0.85x mean)
        AlwaysOn = 2  // 24/7:  1.00x steady round-the-clock demand
    }

    public enum MsrSlaFaultSeverity
    {
        Nominal     = 0, // Recovers SLA toward 100%; full metered pay when SlaHealth >= 80%
        MildTrouble = 1, // Standard SLA only: bi-directionally converges SLA toward 85%; partial metered pay when SlaHealth >= 80%
        SevereFault = 2  // Drains SLA toward 0% (0.25%/s, or 0.45%/s Strict/Black-Box); 0 Cr/hr immediately
    }

    public readonly struct MsrVmSpec
    {
        public readonly string Role;
        public readonly MsrVmClass Class;
        public readonly int CpuCores;
        public readonly int RamGb;
        public readonly int GpuCores;
        public readonly int GpuVramGb;
        public readonly float StorageTb;
        public readonly float StorageIoGbps;
        public readonly float WanGbps;

        public MsrVmSpec(
            string role, MsrVmClass vmClass,
            int cpuCores, int ramGb, int gpuCores, int gpuVramGb,
            float storageTb, float storageIoGbps, float wanGbps)
        {
            Role = role ?? string.Empty;
            Class = vmClass;
            CpuCores = cpuCores;
            RamGb = ramGb;
            GpuCores = gpuCores;
            GpuVramGb = gpuVramGb;
            StorageTb = storageTb;
            StorageIoGbps = storageIoGbps;
            WanGbps = wanGbps;
        }
    }

    public readonly struct MsrVmAggregateSpec
    {
        public readonly int CpuCores;
        public readonly int RamGb;
        public readonly int GpuCores;
        public readonly int GpuVramGb;
        public readonly float StorageTb;
        public readonly float StorageIoGbps;
        public readonly float WanGbps;

        public MsrVmAggregateSpec(
            int cpuCores, int ramGb, int gpuCores, int gpuVramGb,
            float storageTb, float storageIoGbps, float wanGbps)
        {
            CpuCores = cpuCores;
            RamGb = ramGb;
            GpuCores = gpuCores;
            GpuVramGb = gpuVramGb;
            StorageTb = storageTb;
            StorageIoGbps = storageIoGbps;
            WanGbps = wanGbps;
        }
    }

    /// <summary>
    /// Individual Virtual Machine / Workload Node spawned by an active Contract.
    /// Placed onto a specific online 2U Compute Server inside its Contract's Server Group
    /// (with automatic N+1 failover onto spare servers in the same Group).
    /// </summary>
    public sealed class MsrVmInstance
    {
        public int VmId;
        public string Name = "vm-01";

        public int CpuCores;
        public int RamGb;
        public int GpuCores;
        public int GpuVramGb;
        public float StorageTb;
        public float StorageIoGbps;
        public float WanGbps;

        public MsrVmStatus Status = MsrVmStatus.Downloading;
        public string StatusNote = string.Empty;

        // Live physical host placement inside the Contract's Server Group
        public long HostComputeRefId;
        public string HostComputeName = string.Empty;
        public string HostRackName = string.Empty;
        public bool IsHostPinned;

        // Per-VM download progress (used when a Scale-Up Change Order spawns additional VMs on a Running contract)
        public float DownloadTotalGb;
        public float DownloadDoneGb;

        // Per-VM template cloning / graceful shutdown progress (0..1)
        public float LifecycleProgress;
        public float LifecycleDurationSec;

        // Live role-driven CPU MHz telemetry (transient, computed each hypervisor tick!)
        public float DemandCpuMhz; // Desired MHz based on VM microservice role + traffic waves/bursts
        public float LiveCpuMhz;   // Delivered MHz after physical host/cluster contention cap
        public float LiveCpuDuty;  // Current busyness duty cycle (0..1)
        public float ContentionPct;// CPU Ready starvation percentage (0..100%) when overcommitted cluster > 100% MHz

        // Persisted live vDisk usage (TB) & runtime compaction state
        public float LiveStorageTb;
        public float CompactionTimerSec;
        public float CompactionBurstRemainingSec;
        public float CompactionDrainTbPerSec;
        public int CompactionCycleCount;

        // Live virtual device telemetry (vRAM, vGPU, vDisk I/O, vNIC — computed each 0.5 s tick)
        public float LiveRamGb;
        public MsrGpuLoadProfile GpuLoadProfile;
        public float DemandGpuMhz;
        public float LiveGpuMhz;
        public float LiveGpuDuty;
        public float LiveStorageIoGbps;
        public float LiveStorageReadGBps;
        public float LiveStorageWriteGBps;
        public float DemandWanGbps;
        public float LiveWanGbps;
        public float LiveLanGbps;

        // Transient Living VM micro-jitter, micro-life beats & Stage B iowait (0 B/tick)
        public float VmIoJitter;
        public float VmComputeJitter;
        public byte VmMicroEvent;
        public float VmMicroTimerSec;
        public float LiveIoWaitFrac;

        // Compute physics & per-VM latency telemetry (transient per tick)
        public float HostRunnableCpuMhz;
        public float HostRunnableGpuMhz;
        public float EffectiveDelayMs;
        public float CpuClockOverrunMs;
        public float GpuClockOverrunMs;
        public bool IsCpuClockCapped;
        public bool IsGpuClockCapped;
        public bool IsMaintenanceParked;
        public float DirtyRecoveryRemainingSec;

        // Transient role & workload-profile cache (populated on first tick per VM Name, zero allocations)
        internal string _cachedRoleForName;
        internal MsrVmClass _cachedBaseClass;
        internal MsrContractGenerator.MsrVmRoleProfile _cachedRoleProfile;
        internal MsrHostingPathKind _cachedProfilePath;
        internal bool _hasCachedProfile;

        // Transient running status-note cache so unchanged MHz/duty% never re-allocates strings every 0.5 s
#pragma warning disable 0649
        internal bool _cachedRunNoteIsGpu;
        internal int _cachedRunNoteFreqBucket;
        internal int _cachedRunNoteCpuPct = -1;
        internal int _cachedRunNoteGpuPct = -1;
#pragma warning restore 0649

        public bool IsDownloadingExpansion => Status == MsrVmStatus.Downloading && DownloadTotalGb > 0.01f && DownloadDoneGb < DownloadTotalGb;
        public float DownloadFraction => DownloadTotalGb > 0.01f ? Math.Min(1f, Math.Max(0f, DownloadDoneGb / DownloadTotalGb)) : 1f;

        /// <summary>
        /// True when this VM is actively occupying Compute CPU/RAM/GPU pool slots
        /// (excludes VMs still waiting in the clone queue or in final shutdown teardown).
        /// </summary>
        public bool IsHoldingPoolResources =>
            Status == MsrVmStatus.Running ||
            Status == MsrVmStatus.Migrating ||
            Status == MsrVmStatus.Degraded ||
            Status == MsrVmStatus.Downloading ||
            (Status == MsrVmStatus.Provisioning && LifecycleProgress > 0.001f) ||
            (Status == MsrVmStatus.ShuttingDown && LifecycleProgress < 0.65f);
    }

    /// <summary>
    /// Customer Scale-Up or Scale-Down ticket strictly within the Contract's declared Min..Max bounds.
    /// Players can review capacity, migrate other contracts if needed, and Approve/Decline —
    /// or enable per-Contract Auto-Approve when the Group has sufficient headroom.
    /// </summary>
    public sealed class MsrChangeOrder
    {
        public int OrderId;
        public int DeltaVms;              // >0 scale-up, <0 scale-down
        public float DeltaExtraStorageTb; // >0 add SAN volume TB, <0 release SAN TB
        public int DeltaPayoutPerCycle;
        public float ExpiresInSeconds;
        public float TotalWindowSeconds;
        public string Reason = string.Empty;

        public bool IsScaleDown => DeltaVms < 0 || (DeltaVms == 0 && DeltaExtraStorageTb < -0.01f);
        public bool IsScaleUp => !IsScaleDown;
    }

    /// <summary>
    /// Available Client Contract offer listed on the Contract Board.
    /// Declares upfront Min-Max VM and Storage bounds, per-VM hardware footprint,
    /// initial WAN download size, and security/latency gates.
    /// </summary>
    public sealed class MsrContractOffer
    {
        public int OfferId;
        public string BlueprintId = string.Empty;
        public MsrFactionId Faction = MsrFactionId.None;
        public string ClientName = string.Empty;
        public string Title = string.Empty;
        public string VmPrefix = "vm";
        public string StoryBrief = string.Empty;
        public string StoryChapterId = string.Empty;
        public int StoryStage; // 0 = regular commercial contract; 1..N = faction story arc chapter
        public bool IsStoryArc => !string.IsNullOrEmpty(StoryChapterId);
        public MsrHostingPathKind Path;
        public MsrWorkloadMode Mode;
        public int Tier = 1; // 1..4
        public MsrContractSize Size = MsrContractSize.Low;
        public MsrDiurnalProfile DiurnalProfile = MsrDiurnalProfile.AlwaysOn;
        public bool IsDedicatedGroup => Size == MsrContractSize.DedicatedGroup;

        // Dedicated Group minimum hardware floor (non-zero only when Size == DedicatedGroup)
        public int MinGroupComputeHosts;
        public int MinGroupCpuCores;
        public int MinGroupRamGb;
        public int MinGroupGpuCores;
        public int MinGroupGpuVramGb;
        public float MinGroupStorageTb;
        public float MinGroupStorageIoGbps;
        public int MaxGroupOvercommitRatio; // 0 = any cap; >0 = group vCPU:pCPU cap must be <= this value

        // Upfront Min-Max scaling envelope
        public int MinVms = 1;
        public int StartVms = 1;
        public int MaxVms = 1;
        public float MinExtraStorageTb;
        public float StartExtraStorageTb;
        public float MaxExtraStorageTb;

        // Per-VM hardware footprint
        public int VmCpuCores = 4;
        public int VmRamGb = 8;
        public int VmGpuCores;
        public int VmGpuVramGb;
        public float VmStorageTb = 1f;
        public float VmStorageIoGbps = 0.5f;
        public float VmWanGbps = 0.25f;

        // Network & Security requirements
        public int MinWanTier;
        public bool RequiresPinFirewall;
        public bool RequiresBlackBoxL2;
        public bool StrictZeroThrottle;
        public bool RequiresDedicatedFirewall =>
            MsrNetworkFabricMath.DoesContractRequireDedicatedFirewall(Path, Tier, Size, RequiresBlackBoxL2);

        // WAN-calibrated transfers & checkpointed Batch campaign metadata
        public float InitialDownloadGb = 4f;
        public float ExpansionVmDownloadGb = 1.5f;
        public float UploadResultGb;
        public float BatchComputeWorkUnits;
        public float BatchDeadlineSeconds;
        public bool BatchForbidInterruptions;
        public float BatchDeadlineMargin = 1.35f;

        // Economy, Fixed-Term & Progression
        public int PayoutPerCycle = 25; // SLA credit rate in Cr/hour (accrued every 60 s), or Batch completion reward
        public int ReputationReward = 25;
        public int TermDays; // 0 for BatchJob; 3..50 Contract Days for SlaContinuous
        public MsrBillingCadence BillingCadence = MsrBillingCadence.Daily;

        // Route Commissioning Qualification Trial link (empty for regular commercial offers)
        public string ClearanceRouteId = string.Empty;
        public bool IsClearanceTrial => !string.IsNullOrEmpty(ClearanceRouteId);

        // Organic Rolling Tender Board bidding window (persisted across save/reload)
        public float RemainingWindowSec;
        public float TotalWindowSec;
        public float AgeOnBoardSec;
        public bool IsFreshTender => !IsClearanceTrial && AgeOnBoardSec >= 0f && AgeOnBoardSec <= 180f;
        public bool IsExpiringSoon => !IsClearanceTrial && TotalWindowSec > 1f && RemainingWindowSec > 0f && RemainingWindowSec <= 300f;

        public float TermSeconds => TermDays * MsrCalendarAndMarketMath.ContractDaySeconds;

        public MsrWorkloadArchetype Archetype => MsrComputePhysics.ResolveWorkloadArchetype(Path, Mode, StrictZeroThrottle);
        public int StartCpuCores => MsrContractGenerator.ComputeOfferAggregate(this, StartVms).CpuCores;
        public int StartRamGb => MsrContractGenerator.ComputeOfferAggregate(this, StartVms).RamGb;
        public int StartGpuCores => MsrContractGenerator.ComputeOfferAggregate(this, StartVms).GpuCores;
        public int StartGpuVramGb => MsrContractGenerator.ComputeOfferAggregate(this, StartVms).GpuVramGb;
        public float StartTotalStorageTb => MsrContractGenerator.ComputeOfferAggregate(this, StartVms).StorageTb + StartExtraStorageTb;
        public float StartStorageIoGbps => MsrContractGenerator.ComputeOfferAggregate(this, StartVms).StorageIoGbps;
        public float StartWanGbps => MsrContractGenerator.ComputeOfferAggregate(this, StartVms).WanGbps;

        public int MaxCpuCores => MsrContractGenerator.ComputeOfferAggregate(this, MaxVms).CpuCores;
        public int MaxRamGb => MsrContractGenerator.ComputeOfferAggregate(this, MaxVms).RamGb;
        public int MaxGpuCores => MsrContractGenerator.ComputeOfferAggregate(this, MaxVms).GpuCores;
        public int MaxGpuVramGb => MsrContractGenerator.ComputeOfferAggregate(this, MaxVms).GpuVramGb;
        public float MinTotalStorageTb => MsrContractGenerator.ComputeOfferAggregate(this, MinVms).StorageTb + MinExtraStorageTb;
        public float MaxTotalStorageTb => MsrContractGenerator.ComputeOfferAggregate(this, MaxVms).StorageTb + MaxExtraStorageTb;
    }

    /// <summary>
    /// Live active Contract owned by a Server Group. All VMs of a Contract live together in one
    /// Server Group and Live Migrate together across Groups over LAN + Storage.
    /// </summary>
    public sealed class MsrActiveContract
    {
        public int ContractId;
        public MsrFactionId Faction = MsrFactionId.None;
        public string ClientName = string.Empty;
        public string Title = string.Empty;
        public string VmPrefix = "vm";
        public string StoryBrief = string.Empty;
        public string StoryChapterId = string.Empty;
        public int StoryStage;
        public bool IsStoryArc => !string.IsNullOrEmpty(StoryChapterId);
        public MsrHostingPathKind Path;
        public MsrWorkloadMode Mode;
        public int Tier = 1;
        public MsrContractSize Size = MsrContractSize.Low;
        public MsrDiurnalProfile DiurnalProfile = MsrDiurnalProfile.AlwaysOn;
        public bool IsDedicatedGroup => Size == MsrContractSize.DedicatedGroup;

        // Dedicated Group minimum hardware floor & autonomous orchestrator state
        public int MinGroupComputeHosts;
        public int MinGroupCpuCores;
        public int MinGroupRamGb;
        public int MinGroupGpuCores;
        public int MinGroupGpuVramGb;
        public float MinGroupStorageTb;
        public float MinGroupStorageIoGbps;
        public int MaxGroupOvercommitRatio;
        public float DynamicOrchestratorTimerSec = 45f;
        public float DynamicTargetLoadFrac = 0.55f;

        // Group binding (empty OwnerAnchorRackId = unbound fallback; normal contracts bind to a GroupName + anchor rack)
        public string GroupName = string.Empty;
        public long AnchorRackRefId;
        public bool AutoApproveScaling;

        // Phase 2 Enterprise Security: optional 1:1 Dedicated 1U Firewall Appliance enclave binding & soft legacy grace
        public long DedicatedFirewallRefId;
        public bool IsLegacyNetworkGrace;
        public bool RequiresDedicatedFirewall =>
            MsrNetworkFabricMath.DoesContractRequireDedicatedFirewall(Path, Tier, Size, RequiresBlackBoxL2);

        // Scaling envelope
        public int MinVms = 1;
        public int MaxVms = 1;
        public float MinExtraStorageTb;
        public float MaxExtraStorageTb;
        public float CurrentExtraStorageTb;
        public float LiveExtraStorageTb;
        public float LiveExtraStorageIoGbps;
        public float LiveExtraStorageReadGBps;
        public float LiveExtraStorageWriteGBps;
        public float ExtraCompactionTimerSec;
        public float ExtraCompactionBurstRemainingSec;
        public float ExtraCompactionDrainTbPerSec;
        public int ExtraCompactionCycleCount;

        // Transient Workload Director state (0 B/tick; seeded deterministically from ContractId + Calendar/Age)
        public MsrWorkloadPhase WorkloadPhase;
        public float WorkloadPhaseRemainingSec;
        public float WorkloadPhaseDurationSec;
        public ulong WorkloadRngState;
        public float EnvCpuMult = 1.0f;
        public float EnvGpuMult = 1.0f;
        public float EnvRamMult = 1.0f;
        public float EnvReadMult = 1.0f;
        public float EnvWriteMult = 1.0f;
        public float EnvWanMult = 1.0f;
        public float EnvDownstreamMult = 1.0f;
        public float JitterCompute;
        public float JitterStorage;
        public float JitterNetwork;

        // Live contract-level split storage telemetry (synced via CTEL|; recomputed after Pass 1C on host)
        public float TotalLiveReadGBps;
        public float TotalLiveWriteGBps;

        // Per-VM template (used when approving +VM scale-up Change Orders)
        public int VmCpuCores = 4;
        public int VmRamGb = 8;
        public int VmGpuCores;
        public int VmGpuVramGb;
        public float VmStorageTb = 1f;
        public float VmStorageIoGbps = 0.5f;
        public float VmWanGbps = 0.25f;

        // Network & Security requirements
        public int MinWanTier;
        public bool RequiresPinFirewall;
        public bool RequiresBlackBoxL2;
        public bool StrictZeroThrottle;

        public float ExpansionVmDownloadGb = 1.5f;
        public float UploadResultGb;

        // Live Phase & Timers
        public MsrContractPhase Phase = MsrContractPhase.Downloading;
        public float AgeSeconds;
        public float CycleTimerSeconds;
        public float SlaHealth = 100f; // 0..100%

        // Download / Upload progress (WAN <-> SAN) & Two-Stage Graceful Offboarding Notice
        public float InitialDownloadGb = 4f;
        public float TransferTotalGb;
        public float TransferDoneGb;
        public float LastTransferRateGBps;
        public string TransferBottleneck = string.Empty;
        public float OffboardNoticeRemainingSec;
        public float OffboardNoticeTotalSec;

        // Batch Job compute tracking & checkpointed campaign state
        public float BatchTotalUnits;
        public float BatchProgressUnits;
        public float BatchDeadlineRemainingSec;
        public float BatchInitialDeadlineSeconds;
        public float BatchLastCheckpointUnits;
        public bool BatchForbidInterruptions;
        public float BatchCheckpointBurstRemainingSec;
        public float BatchFaultDebounceSec;
        public bool BatchRolledBackThisOutage;

        // Contract-Level Live Migration (Source Group -> MigratingToGroup over LAN + Storage)
        public string MigratingToGroup = string.Empty;
        public string MigratingToPool = string.Empty;
        public float MigrationTotalGb;
        public float MigrationDoneGb;
        public float LastMigrationRateGBps;
        public string MigrationBottleneck = string.Empty;

        // Economy & Payouts (SLA: Cr/hour accrued smoothly every 60 s; Batch: completion payout)
        public int BasePayoutPerCycle = 25;
        public int CurrentPayoutPerCycle = 25;
        public int ReputationReward = 25;
        public long TotalEarnedCredits;
        public int CyclesPaid;
        public float FractionalCreditRemainder;
        public float CycleUsageIntegral;  // Persisted V3 accrued (UsageIndex * slaFactor * dt) in current 60 s SLA cycle
        public float CyclePayableSeconds; // Persisted V3 accrued (slaFactor * dt) in current 60 s SLA cycle
        public float ContractTermSeconds; // Total contract term duration in seconds (TermDays * 1200 s)

        // Milestone E: Fixed-Term, Calendar Statements, Market Lock-In & Renewal State
        public int TermDays;
        public float TermElapsedSeconds;
        public MsrBillingCadence BillingCadence = MsrBillingCadence.Daily;
        public float LockedMarketRateMultiplier = 1.0f;
        public MsrRenewalState RenewalState = MsrRenewalState.None;
        public int RenewalProposedTermDays;
        public float RenewalProposedMarketMult = 1.0f;
        public int RenewalsCompleted;
        public bool EarlyBreakPenaltyApplied;
        public float StatementElapsedSec;
        public float StatementHealthySec;
        public long StatementAccruedCr;
        public float TermCleanDeliverySec; // Persisted (CON| p[95]): clean 0-bottleneck seconds in current term

        public float TermCleanRatio => TermElapsedSeconds > 1f
            ? Math.Min(1f, Math.Max(0f, TermCleanDeliverySec / TermElapsedSeconds))
            : 1.0f;

        // Route Commissioning Qualification Trial link (empty for regular commercial contracts)
        public string ClearanceRouteId = string.Empty;
        public bool IsClearanceTrial => !string.IsNullOrEmpty(ClearanceRouteId);

        public float TermRemainingSeconds => Mode == MsrWorkloadMode.SlaContinuous && ContractTermSeconds > 1f
            ? Math.Max(0f, ContractTermSeconds - TermElapsedSeconds)
            : 0f;

        public float TermFraction => Mode == MsrWorkloadMode.SlaContinuous && ContractTermSeconds > 1f
            ? Math.Min(1f, Math.Max(0f, TermElapsedSeconds / ContractTermSeconds))
            : 0f;

        public bool IsInRenewalWindow => RenewalState != MsrRenewalState.None;

        public float GetEffectiveRateMultiplier(float liveRepYieldMult)
        {
            return MsrCalendarAndMarketMath.CombineRateMultipliers(LockedMarketRateMultiplier, liveRepYieldMult);
        }

        // Live Status Summary & Metered Billing Telemetry
        public string HealthNote = string.Empty;
        public bool IsDedicatedFloorBreached;
        public MsrSlaFaultSeverity SlaFaultSeverity;
        public float LiveUsageIndex = 1f;
        public float LiveRateCrHr;
        public float WorstVmDelayMs;
        public float GroupSanIoDelayMs;
        public int VlanId = 1;
        public long MigratingToScopeId;
        public int MigratingToVlanId = 1;

        public float LiveBatchSpeedRatio = 1f;

        // Per-contract Storage LUN extents (bound across one or more 2U Storage Servers in a SAN Pool)
        public string PreferredStoragePool = string.Empty; // Empty = Auto Pool; "Default" = Default Pool; or custom SAN Pool name
        public bool AwaitingReplicaFailover;               // Stage 2: tick-0 data-loss breach intercepted while paired Replica holds valid snapshot
        public float ReplicaFailoverCutoverRemainingSec;   // Stage 2: transient ~4.0 s remount RTO window after Failover to Replica
        public bool IsReplicaLanRestore;                   // Stage 2: local LAN/SAN restore from online Replica (5-40 GB/s, bypasses WAN cap)
        public readonly List<MsrVolumeExtent> VolumeExtents = new List<MsrVolumeExtent>(4);
        public readonly List<MsrVolumeExtent> MigrationDestExtents = new List<MsrVolumeExtent>(4);

        public bool HasAnyVolumeNeedingResync
        {
            get
            {
                for (int i = 0; i < VolumeExtents.Count; i++)
                    if (VolumeExtents[i].NeedsResync) return true;
                return false;
            }
        }

        public bool HasMovingVolume
        {
            get
            {
                for (int i = 0; i < VolumeExtents.Count; i++)
                    if (VolumeExtents[i].IsMoving) return true;
                return false;
            }
        }

        public MsrWorkloadArchetype Archetype => MsrComputePhysics.ResolveWorkloadArchetype(Path, Mode, StrictZeroThrottle);

        // Spawned VMs & Pending Customer Change Order
        public int NextVmSequence = 1;
        public readonly List<MsrVmInstance> Vms = new List<MsrVmInstance>();
        public MsrChangeOrder PendingOrder;
        public float NextScalingTimerSec = 90f;

        // Transient running health-note cache so steady-state ticks never re-allocate c.HealthNote strings
#pragma warning disable 0649
        internal string _cachedHealthNoteRef;
        internal byte _cachedHealthNoteKind;
        internal int _cachedHealthNoteA;
        internal int _cachedHealthNoteB;
        internal int _cachedHealthNoteC;
        internal int _cachedHealthNoteD;
#pragma warning restore 0649

        // Computed aggregate footprints
        public int TotalCpuCores
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].CpuCores;
                return sum;
            }
        }

        public int TotalRamGb
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].RamGb;
                return sum;
            }
        }

        public int TotalGpuCores
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].GpuCores;
                return sum;
            }
        }

        public int TotalGpuVramGb
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].GpuVramGb;
                return sum;
            }
        }

        public float RawTotalStorageTb
        {
            get
            {
                float sum = CurrentExtraStorageTb;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].StorageTb;
                return sum;
            }
        }

        public float TotalStorageTb
        {
            get
            {
                float raw = RawTotalStorageTb;
                if (Phase == MsrContractPhase.Terminating)
                    return raw * Math.Max(0f, 1f - TransferFraction);
                return raw;
            }
        }

        public float TotalStorageIoGbps
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].StorageIoGbps;
                return sum;
            }
        }

        public float TotalWanGbps
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].WanGbps;
                return sum;
            }
        }

        public float TotalLiveCpuMhz
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].LiveCpuMhz;
                return sum;
            }
        }

        public float TotalDemandCpuMhz
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].DemandCpuMhz;
                return sum;
            }
        }

        public float TotalLiveRamGb
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].LiveRamGb;
                return sum;
            }
        }

        public float TotalLiveGpuMhz
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].LiveGpuMhz;
                return sum;
            }
        }

        public float TotalDemandGpuMhz
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].DemandGpuMhz;
                return sum;
            }
        }

        public float RawLiveStorageTb
        {
            get
            {
                float sum = LiveExtraStorageTb;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].LiveStorageTb;
                return sum;
            }
        }

        public float TotalLiveStorageTb
        {
            get
            {
                float raw = RawLiveStorageTb;
                if (Phase == MsrContractPhase.Terminating)
                    return raw * Math.Max(0f, 1f - TransferFraction);
                return raw;
            }
        }

        public float TotalLiveStorageIoGbps
        {
            get
            {
                float sum = LiveExtraStorageIoGbps;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].LiveStorageIoGbps;
                return sum;
            }
        }

        public float TotalLiveWanGbps
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].LiveWanGbps;
                return sum;
            }
        }

        public float TotalDemandWanGbps
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].DemandWanGbps;
                return sum;
            }
        }

        /// <summary>
        /// Pre-throttle offered live WAN demand in Gbps across active VMs (statistical live traffic,
        /// not the static sum of peak vNIC ceilings). Falls back to persisted LiveWanGbps or a 35%
        /// baseline on the very first tick after load/boot before EvaluateVmNetworkTraffic runs.
        /// </summary>
        public float GetOfferedWanGbps()
        {
            float peak = TotalWanGbps;
            if (peak <= 0.01f) return 0f;
            float dem = TotalDemandWanGbps;
            if (dem > 0.001f) return dem;
            float live = TotalLiveWanGbps;
            if (live > 0.001f) return live;
            for (int i = 0; i < Vms.Count; i++)
            {
                MsrVmStatus st = Vms[i].Status;
                if (st == MsrVmStatus.Running || st == MsrVmStatus.Degraded ||
                    st == MsrVmStatus.Migrating || st == MsrVmStatus.ShuttingDown)
                    return peak * 0.35f;
            }
            return 0f;
        }

        public float WorstVmIoWaitFrac
        {
            get
            {
                float maxW = 0f;
                for (int i = 0; i < Vms.Count; i++)
                    if (Vms[i].LiveIoWaitFrac > maxW) maxW = Vms[i].LiveIoWaitFrac;
                return maxW;
            }
        }

        public float TotalLiveLanGbps
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Vms.Count; i++) sum += Vms[i].LiveLanGbps;
                return sum;
            }
        }

        public int RunningVmCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Vms.Count; i++)
                    if (Vms[i].Status == MsrVmStatus.Running || Vms[i].Status == MsrVmStatus.Migrating)
                        count++;
                return count;
            }
        }

        public int ActiveVmCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Vms.Count; i++)
                    if (Vms[i].Status != MsrVmStatus.ShuttingDown)
                        count++;
                return count;
            }
        }

        public bool CanScale => Mode == MsrWorkloadMode.SlaContinuous && !IsDedicatedGroup &&
                                (MaxVms > MinVms || (MaxExtraStorageTb - MinExtraStorageTb) >= 0.5f);

        public float TransferFraction => TransferTotalGb > 0.01f
            ? Math.Min(1f, Math.Max(0f, TransferDoneGb / TransferTotalGb))
            : 1f;

        public float MigrationFraction => MigrationTotalGb > 0.01f
            ? Math.Min(1f, Math.Max(0f, MigrationDoneGb / MigrationTotalGb))
            : 1f;

        public float BatchFraction => BatchTotalUnits > 0.01f
            ? Math.Min(1f, Math.Max(0f, BatchProgressUnits / BatchTotalUnits))
            : 0f;

        /// <summary>
        /// Compact active working-set + compressed disk payload (in GB) transferred over LAN + SAN during Live Migration.
        /// Scales sub-linearly for massive Storage/AI vaults so migrations stay dramatic (~1-3 min) without locking up.
        /// </summary>
        public float ComputeMigrationPayloadGb()
        {
            float ramGb = TotalRamGb;
            float rawTb = RawTotalStorageTb;
            float diskActiveGb = rawTb <= 32f
                ? rawTb * 12f
                : 384f + (rawTb - 32f) * 3.5f;
            return Math.Max(8f, ramGb + diskActiveGb);
        }

        /// <summary>
        /// Off-world WAN export payload (GB) when gracefully terminating a long-term SLA Contract
        /// so the customer migrates their VMs and SAN volumes away over WAN before shutdown.
        /// </summary>
        public bool IsInOffboardNotice => Phase == MsrContractPhase.Terminating && OffboardNoticeRemainingSec > 0.01f;

        public float OffboardNoticeFraction => OffboardNoticeTotalSec > 0.01f
            ? Math.Min(1f, Math.Max(0f, 1f - (OffboardNoticeRemainingSec / OffboardNoticeTotalSec)))
            : 1f;

        /// <summary>
        /// True during initial post-download cluster spin-up on non-Dedicated SLA contracts
        /// while every VM is still Provisioning or Downloading (scales down only when all VMs are booting).
        /// </summary>
        public bool IsDeployingInitialCluster
        {
            get
            {
                if (Mode != MsrWorkloadMode.SlaContinuous || Phase != MsrContractPhase.Running || IsDedicatedGroup || Vms.Count == 0)
                    return false;
                for (int i = 0; i < Vms.Count; i++)
                {
                    MsrVmStatus st = Vms[i].Status;
                    if (st != MsrVmStatus.Provisioning && st != MsrVmStatus.Downloading)
                        return false;
                }
                return true;
            }
        }

        /// <summary>
        /// True when an active SLA contract has its hourly credit payouts suspended due to
        /// low SLA health (&lt; 80%), Severe faults, Offline VMs, or initial cluster deployment.
        /// Note: Standard SLA Mild Trouble with SlaHealth &gt;= 80% DOES pay partial metered Cr/hr.
        /// Derived purely from synced fields so multiplayer clients and saves stay consistent.
        /// </summary>
        public bool IsSlaPayoutSuspended
        {
            get
            {
                if (Mode != MsrWorkloadMode.SlaContinuous) return false;
                if (Phase != MsrContractPhase.Running && Phase != MsrContractPhase.Migrating && !IsInOffboardNotice) return false;
                if (IsDeployingInitialCluster) return true;
                if (IsDedicatedFloorBreached || SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth) return true;
                if (SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault) return true;
                for (int i = 0; i < Vms.Count; i++)
                {
                    if (Vms[i].Status == MsrVmStatus.Offline)
                        return true;
                }
                return false;
            }
        }

        public float ComputeOffboardPayloadGb()
        {
            float vmStateGb = TotalRamGb * 0.08f;
            float sanExportGb = RawTotalStorageTb * 0.18f;
            return Math.Max(4f, Math.Min(450f, vmStateGb + sanExportGb));
        }
    }

    public sealed class MsrPathReputation
    {
        public const int MaxXp = 1000; // Rank 4 threshold is 800; 200 XP cushion keeps Rank 4 demotion meaningful

        public MsrHostingPathKind Path;
        public int Xp;
        public int CompletedContracts;

        public int Rank
        {
            get
            {
                if (Xp >= 800) return 4;
                if (Xp >= 350) return 3;
                if (Xp >= 100) return 2;
                return 1;
            }
        }

        public int NextRankXp
        {
            get
            {
                if (Xp >= 800) return 800;
                if (Xp >= 350) return 800;
                if (Xp >= 100) return 350;
                return 100;
            }
        }

        public int CurrentRankFloorXp
        {
            get
            {
                if (Xp >= 800) return 800;
                if (Xp >= 350) return 350;
                if (Xp >= 100) return 100;
                return 0;
            }
        }

        public float RankProgress
        {
            get
            {
                if (Rank >= 4) return 1f;
                int span = Math.Max(1, NextRankXp - CurrentRankFloorXp);
                return Math.Min(1f, Math.Max(0f, (float)(Xp - CurrentRankFloorXp) / span));
            }
        }
    }

    public sealed class MsrCompletedLogEntry
    {
        public int ContractId;
        public string Title = string.Empty;
        public string ClientName = string.Empty;
        public MsrHostingPathKind Path;
        public bool Succeeded;
        public long TotalEarnedCredits;
        public int RepDelta;
        public string OutcomeNote = string.Empty;
    }

    /// <summary>
    /// Committed + Reserved resource totals currently allocated against a Server Group
    /// (includes both active Contracts hosted in this Group AND incoming Live Migrations reserving headroom).
    /// </summary>
    public struct MsrGroupAllocation
    {
        public int ActiveContractCount;
        public int IncomingMigrationCount;
        public int TotalVmCount;
        public int RunningVmCount;
        public int PendingOrderCount;

        public int CommittedCpuCores; // Allocated customer vCPUs
        public int CommittedRamGb;
        public int CommittedGpuCores; // Allocated customer vGPUs
        public int CommittedGpuVramGb;
        public float CommittedStorageTb;
        public float RdStorageTb;
        public float SanThinRatio;               // Configured SAN Thin Provisioning ratio (1.0, 1.5, 2.0, or 3.0)
        public float CommittedCustomerStorageTb; // Reserved customer SAN quota (excludes R&D scratch)
        public float LiveCustomerStorageTb;      // Live physical customer SAN usage (vDisks + shared SAN)
        public bool IsSanHigh;                   // >= 85% physical live SAN AND oversubscribed (CommittedStorageTb > OnlinePhysicalSanTb)
        public bool IsSanFull;                   // >= 100% physical live SAN (or 0 online SAN with customer storage)
        public float CommittedStorageIoGbps;
        public float CommittedWanGbps;
        public float LiveRamGb;
        public float ContractDemandGpuMhz;       // Live customer demanded GPU MHz across Group
        public float ContractLiveGpuMhz;         // Live customer delivered GPU MHz across Group
        public float RdLiveGpuMhz;               // Live R&D Worker GPU MHz absorbing remaining free GPU GHz
        public bool HasGpuContention;            // True when customer GPU demand > 100% of Group physical GPU MHz
        public float GroupSanIoDelayMs;
        public float WorstHostCpuDelayMs;
        public float WorstHostGpuDelayMs;
        public float LiveStorageIoGbps;
        public float LiveWanGbps;
        public float LiveLanGbps;

        // Live real physical CPU MHz utilization & Overcommit policy telemetry
        public int OvercommitCapRatio;      // Configured max vCPU:pCPU ratio (1, 2, 4, or 6)
        public float ContractDemandCpuMhz;  // Live customer demanded MHz across Group
        public float ContractLiveCpuMhz;    // Live customer delivered MHz across Group
        public float RdLiveCpuMhz;          // Live R&D Worker MHz absorbing remaining free GHz
        public float EstimatedPeakCpuMhz;   // Peak 1.15x diurnal window customer CPU MHz (accounts for DAY + NIGHT offset)
        public bool HasCpuContention;       // True when customer demand > 100% of Group physical MHz

        // Preemptible R&D Worker VMs currently absorbing free headroom (never blocks Contracts!)
        public int RdVmCount;
        public int RdCpuCores;
        public int RdRamGb;
        public int RdGpuCores;
        public int RdGpuVramGb;

        public int TotalUsedCpuCores => CommittedCpuCores + RdCpuCores;
        public float TotalLiveCpuMhz => ContractLiveCpuMhz + RdLiveCpuMhz;
        public float TotalDemandCpuMhz => ContractDemandCpuMhz + RdLiveCpuMhz;
        public int TotalUsedRamGb => CommittedRamGb + RdRamGb;
        public int TotalUsedGpuCores => CommittedGpuCores + RdGpuCores;
        public float TotalLiveGpuMhz => ContractLiveGpuMhz + RdLiveGpuMhz;
        public float TotalDemandGpuMhz => ContractDemandGpuMhz + RdLiveGpuMhz;
        public float LiveGpuMhz => TotalLiveGpuMhz;
        public int TotalUsedGpuVramGb => CommittedGpuVramGb + RdGpuVramGb;
        public float LiveTotalStorageTb => LiveCustomerStorageTb + RdStorageTb;
    }
}
