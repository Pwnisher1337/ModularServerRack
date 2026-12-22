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
        DrainAndMoveServersToPool = 9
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

        public bool IsMoving => MovingToStorageRefId != 0L && MoveTotalGb > 0.01f;
        public bool IsIntraServerBayMove => IsMoving && MovingToStorageRefId == StorageRefId;
        public float MoveFraction => MoveTotalGb > 0.01f
            ? MsrStorageArrayMath.Clamp01(MoveDoneGb / MoveTotalGb)
            : 0f;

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
                IsBackgroundDrsMove = IsBackgroundDrsMove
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
        public float LiveIoGbps;
        public float ArraySanIoDelayMs;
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
        public float DrsHotSeconds;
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

        public void ClearTickTelemetry()
        {
            float fgIo = LiveIoGbps > MoveIoGbps ? (LiveIoGbps - MoveIoGbps) : 0f;
            PrevTickLiveIoGbps = fgIo;
            SmoothedLiveIoGbps = SmoothedLiveIoGbps <= 0.001f
                ? fgIo
                : (SmoothedLiveIoGbps * 0.72f + fgIo * 0.28f);
            AllocatedTb = 0f;
            LiveUsedTb = 0f;
            PendingIncomingLiveTb = 0f;
            LiveIoGbps = 0f;
            MoveIoGbps = 0f;
            BackgroundMoveIoGbps = 0f;
            ArraySanIoDelayMs = 0f;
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
