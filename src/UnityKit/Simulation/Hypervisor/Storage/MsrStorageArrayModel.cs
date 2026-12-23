using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    public enum MsrRaidMode : byte
    {
        Jbod   = 0,
        Raid5  = 1,
        Raid6  = 2,
        Raid10 = 3
    }

    public enum MsrBatchStorageOp : byte
    {
        SetRaidMode = 0,
        AutoAssignHotSpare = 1,
        ClearHotSpares = 2,
        SetMaintenance = 3
    }

    public enum MsrStoragePoolRedundancyMode : byte
    {
        SingleHostOpenZfs = 0, // Default (1x cross-host; VDEV-level RAIDZ/Mirrors/Stripe inside each shelf)
        HaMirrorRf2       = 1, // Synchronous 2-copy cross-shelf mirror (disjoint-host 50% cap, 1-host/rack tol)
        HaQuorumRf3       = 2  // Synchronous 3-copy cross-shelf quorum (disjoint-host 33% cap, 2-host/rack tol)
    }

    /// <summary>
    /// Physical Rack &amp; Stationeers CableNetwork power-bus fault domain for a 2U Storage Server.
    /// PowerFeedIndex 0 = UNWIRED (null PowerCable.CableNetwork); 1 = PWR-A, 2 = PWR-B, 3 = PWR-C...
    /// </summary>
    public readonly struct MsrStorageFaultDomain
    {
        public readonly long RackRefId;
        public readonly int PowerFeedIndex;

        public MsrStorageFaultDomain(long rackRefId, int powerFeedIndex)
        {
            RackRefId = rackRefId;
            PowerFeedIndex = powerFeedIndex > 0 ? powerFeedIndex : 0;
        }

        public bool IsWired => PowerFeedIndex > 0;

        public static string FormatPowerFeedShort(int powerFeedIndex)
        {
            if (powerFeedIndex <= 0) return "UNWIRED";
            if (powerFeedIndex <= 26)
                return "PWR-" + (char)('A' + (powerFeedIndex - 1));
            return "PWR-" + powerFeedIndex;
        }
    }

    /// <summary>
    /// Runtime + persisted Stage 2 ZFS Snapshot &amp; Async Replication state per (ScopeId, GroupName, PrimaryPoolName).
    /// </summary>
    public sealed class MsrZpoolReplicationState
    {
        public long ScopeId;
        public string GroupName = string.Empty;
        public string PrimaryPoolName = string.Empty; // "" = Default zpool
        public string ReplicaPoolName = string.Empty; // "" = Default zpool (when active)
        public float SeedDoneGb;
        public float SeedTotalGb;
        public float DirtyDeltaGb;            // Coalesced unique dirty blocks accumulated since last snapshot cut
        public float SnapshotSendTotalGb;     // Ephemeral point-in-time incremental snapshot transfer size (GB)
        public float SnapshotSendRemainingGb; // Ephemeral remaining GB for the currently streaming incremental snapshot
        public float SecondsSinceLastSnapshot;
        public float PrimaryOfflineSeconds;   // Advances toward 12 s ONLY while Replica zpool is online & healthy
        public float LastReplRateGBps;
        public float ReservedReplicaTb;       // PrimaryLiveTb * 1.08f reserved on Replica zpool arrays this tick
        public bool HasValidSnapshot;         // True once initial seed completes
        public bool IsPausedStale;            // True if Replica >= 95% full or unreachable

        public bool IsSeeding => SeedTotalGb > 0.01f && SeedDoneGb < SeedTotalGb - 0.01f;
        public float SeedFraction => SeedTotalGb > 0.01f
            ? MsrStorageArrayMath.Clamp01(SeedDoneGb / SeedTotalGb)
            : (HasValidSnapshot ? 1f : 0f);
        public bool IsSendingIncremental => HasValidSnapshot && !IsSeeding && (SnapshotSendRemainingGb > 0.001f || LastReplRateGBps > 0.01f);
        public float SnapshotSendFraction => SnapshotSendTotalGb > 0.01f
            ? MsrStorageArrayMath.Clamp01(1f - SnapshotSendRemainingGb / SnapshotSendTotalGb)
            : 0f;
    }

    public enum MsrStoragePoolOp : byte
    {
        UpsertPoolPolicy = 0,
        AssignServersToPool = 1,
        DeletePool = 2,
        RebalancePoolNow = 3,
        SetContractPool = 4,
        SetPoolTopology = 5,
        SetRdPool = 6,
        ReinitializeVdev = 7,
        DrainPoolToPool = 8,
        DrainAndMoveServersToPool = 9,
        ConfigureReplication = 10,
        FailoverToReplica = 11,
        RestoreFromReplica = 12,
        SetPoolRedundancyMode = 13
    }

    public enum MsrArrayHealth : byte
    {
        Optimal    = 0,
        Degraded   = 1,
        Rebuilding = 2,
        Offline    = 3,
        Empty      = 4
    }

    public enum MsrStorageDataLossCause : byte
    {
        VdevFaultInPlace      = 0,
        RecklessDrivePull     = 1,
        StorageHostDismantled = 2
    }

    public enum MsrBayRole : byte
    {
        Empty         = 0,
        Data          = 1,
        Parity        = 2,
        Mirror        = 3,
        HotSpare      = 4,
        Rebuilding    = 5,
        Failed        = 6,
        EvictedFailed = 7,
        Unassigned    = 8
    }

    /// <summary>
    /// Per-contract or R&amp;D Lab storage LUN extent bound to a specific 2U Storage Server and bay bitmask.
    /// Kept 100% pure C# (System only) so SimBench compiles MsrContractsModel.cs offline without UnityEngine.
    /// </summary>
    public sealed class MsrVolumeExtent
    {
        public long StorageRefId;
        public byte BayMask = 0xFF; // 0xFF for RAID; bits 0..7 for JBOD
        public float ShareWeight = 1.0f;
        public long MovingToStorageRefId; // 0 = stationary; == StorageRefId = intra-server JBOD bay evacuation
        public byte MovingToBayMask;
        public float MoveDoneGb;
        public float MoveTotalGb;
        public float LastMoveRateGBps;
        public bool NeedsResync;
        public bool IsBackgroundDrsMove;

        // Stage 3 Multi-Host HA Storage (RF=2 / RF=3) flat value fields — zero heap allocation!
        public long Replica1StorageRefId;      // 0 = none (RF=1); non-zero = 2nd shelf (RF=2+)
        public long Replica2StorageRefId;      // 0 = none (RF<=2); non-zero = 3rd shelf (RF=3)
        public byte Replica1BayMask = 0xFF;    // Per-bay mask on Replica1 (essential for Stripe + RF=2/3)
        public byte Replica2BayMask = 0xFF;    // Per-bay mask on Replica2 (essential for Stripe + RF=3)
        public byte ReplicaFlags;              // Bit 0 = Primary hw ok, Bit 1 = Rep1 hw ok, Bit 2 = Rep2 hw ok, Bit 3 = Healing
        public float PrimaryDirtyGb;           // Non-zero = stale Primary catching up after outage (NOT SyncHealthy until 0)
        public float Replica1DirtyGb;          // Non-zero = Rep1 catching up delta or full cross-peer heal
        public float Replica2DirtyGb;          // Non-zero = Rep2 catching up delta or full cross-peer heal
        public float OutageGraceSec;           // Counts to 30 s on degraded missing peer before cross-peer auto-heal

        public const byte FlagPrimaryHwOk  = 1 << 0;
        public const byte FlagReplica1HwOk = 1 << 1;
        public const byte FlagReplica2HwOk = 1 << 2;
        public const byte FlagHealing      = 1 << 3;

        public bool IsMoving => MovingToStorageRefId != 0L && MoveTotalGb > 0.01f;
        public bool IsIntraServerBayMove => IsMoving && MovingToStorageRefId == StorageRefId;
        public bool HasReplica1 => Replica1StorageRefId != 0L;
        public bool HasReplica2 => Replica2StorageRefId != 0L;
        public bool HasAnyReplica => Replica1StorageRefId != 0L || Replica2StorageRefId != 0L;
        public bool IsReplicaHealing => (ReplicaFlags & FlagHealing) != 0 || PrimaryDirtyGb > 0.001f || Replica1DirtyGb > 0.001f || Replica2DirtyGb > 0.001f;
        public float MoveFraction => MoveTotalGb > 0.01f
            ? MsrStorageArrayMath.Clamp01(MoveDoneGb / MoveTotalGb)
            : 0f;

        public bool ReferencesStorage(long storageRefId) =>
            storageRefId != 0L &&
            (StorageRefId == storageRefId ||
             Replica1StorageRefId == storageRefId ||
             Replica2StorageRefId == storageRefId ||
             MovingToStorageRefId == storageRefId);

        public MsrVolumeExtent Clone()
        {
            return new MsrVolumeExtent
            {
                StorageRefId = StorageRefId,
                BayMask = BayMask,
                ShareWeight = ShareWeight,
                MovingToStorageRefId = MovingToStorageRefId,
                MovingToBayMask = MovingToBayMask,
                MoveDoneGb = MoveDoneGb,
                MoveTotalGb = MoveTotalGb,
                LastMoveRateGBps = LastMoveRateGBps,
                NeedsResync = NeedsResync,
                IsBackgroundDrsMove = IsBackgroundDrsMove,
                Replica1StorageRefId = Replica1StorageRefId,
                Replica2StorageRefId = Replica2StorageRefId,
                Replica1BayMask = Replica1BayMask,
                Replica2BayMask = Replica2BayMask,
                ReplicaFlags = ReplicaFlags,
                PrimaryDirtyGb = PrimaryDirtyGb,
                Replica1DirtyGb = Replica1DirtyGb,
                Replica2DirtyGb = Replica2DirtyGb,
                OutageGraceSec = OutageGraceSec
            };
        }
    }

    /// <summary>
    /// Lock-free value-type snapshot stored directly on MsrStorageServer so background atmospheric
    /// ticks (GameManager.IsThread == true) compute RAID capacity and standby Hot Spare idle watts
    /// without touching MsrHypervisorContext dictionaries.
    /// </summary>
    public struct MsrStorageUnitArrayMirror
    {
        public bool HasInitializedState;
        public MsrRaidMode Mode;
        public MsrArrayHealth Health;
        public sbyte SpareBayIndex;       // -1 if none
        public byte MemberCount;          // 0..8
        public int PackedLogicalBays;     // 8 x 4-bit nibbles (0..7 = bay, 0xF = -1 missing)
        public int PackedLastKnownTiers;  // 8 x 4-bit nibbles (0..4)
        public byte EvictedFailedBayMask;
        public sbyte RebuildingBayIndex;  // -1 none, -2 array-wide parity init, -3 empty VDEV format init
        public byte ActiveMemberCount;
        public byte FaultCount;
        public float RebuildProgress01;

        public bool EqualsMirror(in MsrStorageUnitArrayMirror other)
        {
            return HasInitializedState == other.HasInitializedState &&
                   Mode == other.Mode &&
                   Health == other.Health &&
                   SpareBayIndex == other.SpareBayIndex &&
                   MemberCount == other.MemberCount &&
                   PackedLogicalBays == other.PackedLogicalBays &&
                   PackedLastKnownTiers == other.PackedLastKnownTiers &&
                   EvictedFailedBayMask == other.EvictedFailedBayMask &&
                   RebuildingBayIndex == other.RebuildingBayIndex &&
                   ActiveMemberCount == other.ActiveMemberCount &&
                   FaultCount == other.FaultCount &&
                   Math.Abs(RebuildProgress01 - other.RebuildProgress01) < 0.002f;
        }
    }

    /// <summary>
    /// Authoritative per-server hardware storage array state persisted via SARR| records.
    /// Uses fixed 8-element arrays to guarantee zero heap allocations on 0.5 s ticks and 5.0 s flushes.
    /// </summary>
    public sealed class MsrStorageArrayState
    {
        public const int BayCount = 8;
        public const sbyte ParityInitRebuildIndex = -2;
        public const sbyte VdevFormatInitIndex = -3;

        // Persisted (SARR|)
        public long StorageRefId;
        public MsrRaidMode Mode = MsrRaidMode.Jbod;
        public sbyte SpareBayIndex = -1;
        public byte MemberCount;
        public readonly sbyte[] LogicalMemberBays = new sbyte[BayCount] { -1, -1, -1, -1, -1, -1, -1, -1 };
        public readonly byte[] LastKnownMemberTiers = new byte[BayCount];
        public byte EvictedFailedBayMask;
        public sbyte RebuildingBayIndex = -1; // -1 none, 0..7 bay, -2 parity init
        public long RebuildingDriveRefId;
        public float RebuildDoneGb;
        public float RebuildTotalGb;
        public bool IsProactiveRebuild;
        public bool AutoAssignReplacementAsSpare = false;
        public string PoolName = string.Empty; // Empty = Cluster's Default Pool; non-empty = custom Named SAN Pool
        public bool HasPendingPoolMove;        // True while draining inside current zpool to auto-move to PendingPoolMoveTarget
        public string PendingPoolMoveTarget = string.Empty; // Empty = Default zpool; non-empty = target custom zpool

        // Runtime telemetry & zero-GC accumulators
        public readonly MsrBayRole[] BayRoles = new MsrBayRole[BayCount];
        public readonly float[] PendingWriteGbByBay = new float[BayCount];
        public readonly float[] LastFlushWriteGbByBay = new float[BayCount];
        public readonly byte[] LastBaySmartPct = new byte[BayCount];
        public readonly byte[] LastBayTier = new byte[BayCount];
        public readonly long[] LastBayDriveRefId = new long[BayCount];
        public readonly bool[] LastBayOccupied = new bool[BayCount];
        public readonly bool[] LastBayHealthy = new bool[BayCount];
        public readonly float[] JbodBayAllocatedTb = new float[BayCount];
        public readonly float[] JbodBayLiveUsedTb = new float[BayCount];

        public uint CachedBayStateRevision;
        public long ActiveScopeId;
        public string ActiveGroupName = string.Empty;
        public bool HasActiveBucketStamp;

        public MsrArrayHealth Health = MsrArrayHealth.Empty;
        public byte ProactivePullBayMask;
        public float SpareDelaySec;
        public float UsableTb;
        public float RawOnlineTb;
        public float EffectiveIoGbps;
        public float AllocatedTb;
        public float LiveUsedTb;
        public float PendingIncomingLiveTb; // Uncopied tail of in-flight Storage vMotion / ZVOL moves targeting this server
        public float ReplicaReservedTb;     // Stage 2: 1.08x snapshot reservation held on this shelf as a Replica target
        public float LiveIoGbps;
        public float LiveReadIoGbps;
        public float LiveWriteIoGbps;
        public float PendingTxgDirtyGb;     // Preserved across online ticks: ARC dirty write pool awaiting TXG commit
        public float TxgAgeSec;             // Preserved across online ticks: seconds since last TXG commit
        public float ActiveTxgFlushGBps;    // Preserved across online ticks: transient TXG flush rate
        public float ArraySanIoDelayMs;
        public float SanReplicationDelayMs; // Stage 3: East-West synchronous cross-rack LAN saturation penalty (ms, carried across tick for Pass B/C)
        public bool HadCrossRackSyncWriteThisTick;
        public bool IsSanFull;
        public bool IsSanHigh;
        public float LastRebuildRateGBps;
        public int HostedVolumeCount;
        public bool HasMovingVolume;
        public byte ActiveLogicalMembers;
        public byte ActiveLogicalFaults;
        public bool IsOnlineThisTick;
        public bool HasTelemetryFromSync;
        public bool IsNvmeStandby;
        public float MoveIoGbps;
        public float BackgroundMoveIoGbps;
        public float PrevTickLiveIoGbps;
        public float SmoothedLiveIoGbps;
        public float DrsSlowIoUtil01;       // 30 s EWMA foreground I/O utilization for calm DRS
        public float DrsHotSeconds;         // Legacy/max mirror of DrsHotIoSeconds & DrsHotCapSeconds
        public float DrsHotIoSeconds;       // Sustained hot-I/O timer (triggers at 25.0 s)
        public float DrsHotCapSeconds;      // Sustained hot-capacity timer (triggers at 15.0 s)
        public float DrsIdleSeconds;
        public float DrsCooldownSec;

        public bool IsParityInitRebuild => RebuildingBayIndex == ParityInitRebuildIndex && RebuildTotalGb > 0.01f;
        public bool IsVdevFormatInit => RebuildingBayIndex == VdevFormatInitIndex && RebuildTotalGb > 0.01f;
        public bool IsAnyRebuildActive => RebuildTotalGb > 0.01f &&
            (RebuildingBayIndex >= 0 || RebuildingBayIndex == ParityInitRebuildIndex || RebuildingBayIndex == VdevFormatInitIndex);
        public float RebuildProgress01 => RebuildTotalGb > 0.01f
            ? MsrStorageArrayMath.Clamp01(RebuildDoneGb / RebuildTotalGb)
            : 0f;

        public int GetLogicalMemberSlot(int bayIdx)
        {
            if (bayIdx < 0 || bayIdx >= BayCount) return -1;
            int n = MemberCount > BayCount ? BayCount : MemberCount;
            for (int m = 0; m < n; m++)
            {
                if (LogicalMemberBays[m] == bayIdx)
                    return m;
            }
            return -1;
        }

        public bool IsPhysicalBayInLogicalMembers(int bayIdx) => GetLogicalMemberSlot(bayIdx) >= 0;

        public void ResetLogicalMembers()
        {
            MemberCount = 0;
            for (int i = 0; i < BayCount; i++)
            {
                LogicalMemberBays[i] = -1;
                LastKnownMemberTiers[i] = 0;
            }
        }

        public void ClearTickTelemetry(float dt = 0.5f)
        {
            float fgIo = LiveIoGbps > MoveIoGbps ? (LiveIoGbps - MoveIoGbps) : 0f;
            PrevTickLiveIoGbps = fgIo;
            SmoothedLiveIoGbps = SmoothedLiveIoGbps <= 0.001f
                ? fgIo
                : (SmoothedLiveIoGbps * 0.72f + fgIo * 0.28f);

            // 30 s slow EWMA foreground I/O utilization for calm DRS (updated every tick on all online arrays)
            float fgUtil01 = EffectiveIoGbps > 0.01f ? MsrStorageArrayMath.Clamp01(fgIo / EffectiveIoGbps) : 0f;
            float slowAlpha = 1.0f - (float)Math.Exp(-Math.Max(0.05f, dt) / 30.0f);
            DrsSlowIoUtil01 = DrsSlowIoUtil01 <= 0.0001f && fgUtil01 > 0.001f
                ? fgUtil01 * slowAlpha
                : (DrsSlowIoUtil01 + (fgUtil01 - DrsSlowIoUtil01) * slowAlpha);

            AllocatedTb = 0f;
            LiveUsedTb = 0f;
            PendingIncomingLiveTb = 0f;
            ReplicaReservedTb = 0f;
            LiveIoGbps = 0f;
            LiveReadIoGbps = 0f;
            LiveWriteIoGbps = 0f;
            MoveIoGbps = 0f;
            BackgroundMoveIoGbps = 0f;
            ArraySanIoDelayMs = 0f;
            HadCrossRackSyncWriteThisTick = false;
            HostedVolumeCount = 0;
            HasMovingVolume = false;
            IsOnlineThisTick = false;
            ActiveScopeId = 0L;
            ActiveGroupName = string.Empty;
            HasActiveBucketStamp = false;
            for (int i = 0; i < BayCount; i++)
            {
                JbodBayAllocatedTb[i] = 0f;
                JbodBayLiveUsedTb[i] = 0f;
            }
        }

        public void ClearOfflineRuntimeState()
        {
            PendingTxgDirtyGb = 0f;
            TxgAgeSec = 0f;
            ActiveTxgFlushGBps = 0f;
            DrsSlowIoUtil01 = 0f;
            DrsHotSeconds = 0f;
            DrsHotIoSeconds = 0f;
            DrsHotCapSeconds = 0f;
            DrsIdleSeconds = 0f;
        }

        public MsrStorageUnitArrayMirror BuildMirror()
        {
            return new MsrStorageUnitArrayMirror
            {
                HasInitializedState = true,
                Mode = Mode,
                Health = Health,
                SpareBayIndex = SpareBayIndex,
                MemberCount = MemberCount,
                PackedLogicalBays = MsrStorageArrayMath.PackSignedNibbles(LogicalMemberBays),
                PackedLastKnownTiers = MsrStorageArrayMath.PackUnsignedNibbles(LastKnownMemberTiers),
                EvictedFailedBayMask = EvictedFailedBayMask,
                RebuildingBayIndex = RebuildingBayIndex,
                ActiveMemberCount = ActiveLogicalMembers,
                FaultCount = ActiveLogicalFaults,
                RebuildProgress01 = RebuildProgress01
            };
        }
    }
}
